using System.Text.Json;
using FinLab.Core;

if (args.Length == 0 || args.Contains("--help") || args.Contains("-h"))
{
    Console.WriteLine("""
        FinLab PDF Inspector 0.2.6
        Usage: dotnet run --project src/FinLab.Inspector -- <file.pdf> [--mode auto|native|poppler|ocr] [--private] [--out <file.json>]
        Default: layout-only JSON (contains geometry and counts, not extracted words).
        --private: include full extracted text and file hash; keep the result on your machine.
        --out: write a new JSON file instead of printing it; refuses to overwrite an existing file.
        """);
    return 0;
}

try
{
    var file = args[0];
    string? output = null;
    var includePrivate = false;
    var mode = ExtractionMode.Auto;
    for (var i = 1; i < args.Length; i++)
    {
        if (args[i] == "--private") includePrivate = true;
        else if (args[i] == "--mode" && i + 1 < args.Length)
        {
            mode = args[++i] switch
            {
                "auto"=>ExtractionMode.Auto,"native"=>ExtractionMode.Native,"poppler"=>ExtractionMode.Poppler,"ocr"=>ExtractionMode.Ocr,
                _=>throw new InspectionException("Unknown extraction mode.")
            };
        }
        else if (args[i] == "--out" && i + 1 < args.Length && !args[i + 1].StartsWith("--")) output = args[++i];
        else { Console.Error.WriteLine("Invalid arguments. Run with --help."); return 2; }
    }
    var info = new FileInfo(file);
    if (!info.Exists || info.Length is 0 or > PdfInspector.MaxBytes)
        throw new InspectionException("Choose an existing, non-empty PDF up to 25 MiB.");
    var report = new PdfInspector().Inspect(await File.ReadAllBytesAsync(file),mode:mode);
    var json = JsonSerializer.Serialize(includePrivate ? (object)report : report.Layout,
        new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
    if (output is null) Console.WriteLine(json);
    else
    {
        await using var stream = new FileStream(output, FileMode.CreateNew);
        await using var writer = new StreamWriter(stream);
        await writer.WriteAsync(json);
        Console.Error.WriteLine("Report written locally.");
    }
    return 0;
}
catch (InspectionException ex) { Console.Error.WriteLine(ex.Message); return 1; }
catch (Exception) { Console.Error.WriteLine("Inspection failed. Check the PDF, path and output permissions. Existing output files will not be overwritten."); return 1; }
