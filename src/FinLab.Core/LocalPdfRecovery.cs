using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace FinLab.Core;

public enum ExtractionMode { Native, Auto, Poppler, Ocr }
public sealed record RecoveredPage(double Width,double Height,IReadOnlyList<PdfWord> Words,double? OcrConfidence=null);

/// <summary>Optional local command-line engines. PDF and raster bytes travel over pipes;
/// no shell, named temporary documents, network calls or child stderr in app diagnostics.</summary>
public sealed class LocalPdfRecovery
{
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private readonly string? _text=Find("FINLAB_PDFTOTEXT","pdftotext");
    private readonly string? _render=Find("FINLAB_PDFTOPPM","pdftoppm");
    private readonly string? _ocr=Find("FINLAB_TESSERACT","tesseract");
    private readonly string _languages=Environment.GetEnvironmentVariable("FINLAB_OCR_LANG")??"por+eng";
    private bool? _languagesReady;
    public const int MaxOcrPages=20;

    private static string? Find(string setting,string name)
    {
        var path=Environment.GetEnvironmentVariable(setting);
        if(!string.IsNullOrWhiteSpace(path))return Path.IsPathFullyQualified(path)&&File.Exists(path)?path:null;
        var executable=OperatingSystem.IsWindows()?name+".exe":name;
        foreach(var directory in (Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator,StringSplitOptions.RemoveEmptyEntries))
        {
            var dir=directory.Trim('"');
            if(!Path.IsPathFullyQualified(dir))continue;
            var candidate=Path.Combine(dir,executable);
            if(File.Exists(candidate))return candidate;
        }
        return null;
    }

    public RecoveredPage Text(byte[] pdf,int page,CancellationToken ct)
    {
        if(_text is null)throw new InspectionException("Poppler pdftotext is not configured. See local extraction setup.");
        var p=page.ToString(Inv);
        var xml=Run(_text,["-f",p,"-l",p,"-bbox","-cropbox","-enc","UTF-8","-","-"],pdf,16*1024*1024,ct);
        return ParseBbox(xml);
    }

    public RecoveredPage Ocr(byte[] pdf,int page,double width,double height,CancellationToken ct)
    {
        if(_render is null||_ocr is null)throw new InspectionException("Local OCR needs pdftoppm and Tesseract. See local extraction setup.");
        if(_languagesReady is null)
        {
            var requested=_languages.Split('+',StringSplitOptions.RemoveEmptyEntries);
            var installed=Encoding.UTF8.GetString(Run(_ocr,["--list-langs"],[],64*1024,ct))
                .Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries).Select(l=>l.Trim()).ToHashSet(StringComparer.Ordinal);
            _languagesReady=requested.Length>0&&requested.All(l=>l.Length<=20&&l.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_')&&installed.Contains(l));
        }
        if(_languagesReady!=true)throw new InspectionException("Required OCR language data is missing. Install por and eng, or configure FINLAB_OCR_LANG.");
        var p=page.ToString(Inv);
        var png=Run(_render,["-f",p,"-l",p,"-cropbox","-scale-to","3500","-singlefile","-png","-"],pdf,32*1024*1024,ct);
        if(png.Length<24||!png.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))
            throw new InspectionException("PDF rasterisation did not return a valid PNG.");
        var iw=BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16,4));var ih=BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20,4));
        if(iw<=0||ih<=0||iw>3600||ih>3600)throw new InspectionException("PDF raster dimensions exceed the OCR limit.");
        // The rendered cropbox is used as the coordinate reference. Use its aspect
        // ratio to account for rotation if the native PDF reader reports dimensions differently.
        if(Math.Abs(width/height-(double)iw/ih)>0.05 && Math.Abs(height/width-(double)iw/ih)<0.05)(width,height)=(height,width);
        if(!double.IsFinite(width)||!double.IsFinite(height)||width<=0||height<=0||Math.Abs(width/height-(double)iw/ih)>0.05)
            throw new InspectionException("Rendered page coordinates do not match the PDF page dimensions.");
        var tsv=Run(_ocr,["stdin","stdout","-l",_languages,"--psm","11","tsv"],png,16*1024*1024,ct);
        return ParseTsv(Encoding.UTF8.GetString(tsv),width,height,iw,ih);
    }

    public static RecoveredPage ParseBbox(byte[] data)
    {
        using var buffer=new MemoryStream(data);
        using var reader=XmlReader.Create(buffer,new XmlReaderSettings{DtdProcessing=DtdProcessing.Ignore,XmlResolver=null,MaxCharactersInDocument=16*1024*1024});
        var doc=XDocument.Load(reader);
        var page=doc.Descendants().SingleOrDefault(e=>e.Name.LocalName=="page")??throw new InspectionException("Alternative extraction returned no page.");
        double N(XElement e,string key)=>double.Parse(e.Attribute(key)?.Value??"",NumberStyles.Float,Inv);
        var w=N(page,"width");var h=N(page,"height");
        var words=page.Descendants().Where(e=>e.Name.LocalName=="word"&&!string.IsNullOrWhiteSpace(e.Value)).Select(e=>
            new PdfWord(e.Value,N(e,"xMin"),h-N(e,"yMax"),N(e,"xMax")-N(e,"xMin"),N(e,"yMax")-N(e,"yMin"))).ToArray();
        return new(w,h,words);
    }

    public static RecoveredPage ParseTsv(string tsv,double width,double height,int imageWidth,int imageHeight)
    {
        var words=new List<PdfWord>();double confidence=0;
        foreach(var line in tsv.Split('\n'))
        {
            var v=line.TrimEnd('\r').Split('\t',12);
            if(v.Length!=12||v[0]!="5"||string.IsNullOrWhiteSpace(v[11]))continue;
            if(!int.TryParse(v[6],out var x)||!int.TryParse(v[7],out var y)||!int.TryParse(v[8],out var w)||!int.TryParse(v[9],out var h)||
                !double.TryParse(v[10],NumberStyles.Float,Inv,out var c)||!double.IsFinite(c)||c<0||c>100)continue;
            if(x<0||y<0||w<=0||h<=0||x+(long)w>imageWidth||y+(long)h>imageHeight)continue;
            words.Add(new(v[11],x*width/imageWidth,height-(y+h)*height/imageHeight,w*width/imageWidth,h*height/imageHeight));
            confidence+=c;
        }
        return new(width,height,words,words.Count==0?null:Math.Round(confidence/words.Count,1));
    }

    private static byte[] Run(string executable,string[] arguments,byte[] input,int maxOutput,CancellationToken ct)
        =>RunAsync(executable,arguments,input,maxOutput,ct).GetAwaiter().GetResult();

    private static async Task<byte[]> RunAsync(string executable,string[] arguments,byte[] input,int maxOutput,CancellationToken ct)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));
        var token=deadline.Token;
        var start=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        // Avoid excessive CPU use by Tesseract on a local workstation.
        start.Environment["OMP_THREAD_LIMIT"]="2";
        foreach(var arg in arguments)start.ArgumentList.Add(arg);
        using var process=new Process{StartInfo=start};
        try
        {
            if(!process.Start())throw new InspectionException("Could not start the local extraction engine.");
        }
        catch(System.ComponentModel.Win32Exception){throw new InspectionException("Could not start the configured local extraction engine.");}
        try
        {
            using var registration=token.Register(()=>{try{if(!process.HasExited)process.Kill(true);}catch{}});
            async Task Feed()
            {
                try{await process.StandardInput.BaseStream.WriteAsync(input,token);}
                catch(IOException){} // Process may exit before reading the entire input.
                finally{try{process.StandardInput.Close();}catch(IOException){}}
            }
            async Task<byte[]> Read()
            {
                using var result=new MemoryStream();var chunk=new byte[65536];
                int n;
                while((n=await process.StandardOutput.BaseStream.ReadAsync(chunk,token))>0)
                {
                    if(result.Length+n>maxOutput){deadline.Cancel();throw new InspectionException("Local extraction exceeded its output limit.");}
                    result.Write(chunk,0,n);
                }
                return result.ToArray();
            }
            var feed=Feed();var capture=Read();var drain=process.StandardError.BaseStream.CopyToAsync(Stream.Null,token);
            await Task.WhenAll(feed,capture,drain,process.WaitForExitAsync(token));
            if(process.ExitCode!=0)throw new InspectionException("A local extraction engine could not read this page.");
            return await capture;
        }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested)
        {throw new InspectionException("Local extraction exceeded its time or output limit.");}
        finally{try{if(!process.HasExited)process.Kill(true);}catch{}}
    }
}
