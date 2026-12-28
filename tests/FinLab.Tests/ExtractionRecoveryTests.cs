using FinLab.Core;
using System.Text;
using System.Text.Json;

namespace FinLab.Tests;
public sealed class ExtractionRecoveryTests
{
    [Theory]
    [InlineData("Fatura de serviços: 23,50 €", "sparse-text")]
    [InlineData("Movimentos da conta / Descrição: transferência 145,23 €","text")]
    [InlineData("\uE000\uE001\uE002\uE003\uE004\uE005\uE006\uE007","unusable-text")]
    [InlineData("\uFFFD\uFFFD\uFFFD\uFFFD\uFFFD\uFFFD","unusable-text")]
    public void TextQualityRejectsBadMappingsButAllowsPortuguese(string value,string expected)
        =>Assert.Equal(expected,TextQuality.Status([new(value,30,50,120,10)],595,842));

    [Fact]
    public void LongTokensAndOffPageTextRejected()
    {
        Assert.Equal("unusable-text",TextQuality.Status([new(new string('Q',400),30,50,500,10)],595,842));
        Assert.Equal("unusable-text",TextQuality.Status([new("NORMAL",40,4800,60,10)],595,842));
    }

    [Fact]
    public void BboxUsesBottomLeftAndHandlesXmlEntities()
    {
        var xml="""
            <!DOCTYPE html SYSTEM "http://example.invalid/no-fetch.dtd">
            <html xmlns="http://www.w3.org/1999/xhtml"><body><page width="600" height="800">
            <word xMin="10" yMin="20" xMax="70" yMax="32">Débito &amp; Crédito</word>
            </page></body></html>
            """;
        var recovered=LocalPdfRecovery.ParseBbox(Encoding.UTF8.GetBytes(xml));
        var word=Assert.Single(recovered.Words);
        Assert.Equal("Débito & Crédito",word.Text);Assert.Equal(10,word.X);Assert.Equal(768,word.Y);
        Assert.Equal(60,word.Width);Assert.Equal(12,word.Height);
    }

    [Fact]
    public void OcrTsvCoordinatesConvertedAndInvalidRowsIgnored()
    {
        var value="level\tpage_num\tblock_num\tpar_num\tline_num\tword_num\tleft\ttop\twidth\theight\tconf\ttext\n"
            +"5\t1\t1\t1\t1\t1\t100\t200\t80\t40\t82.5\tDébito\n"
            +"5\t1\t1\t1\t1\t2\t100\t200\t80\t40\t-1\tIgnored\n"
            +"5\t1\t1\t1\t1\t3\t990\t200\t80\t40\t95\tOutside\n";
        var recovered=LocalPdfRecovery.ParseTsv(value,500,750,1000,1500);
        var word=Assert.Single(recovered.Words);
        Assert.Equal(50,word.X);Assert.Equal(630,word.Y);Assert.Equal(40,word.Width);Assert.Equal(20,word.Height);
        Assert.Equal(82.5,recovered.OcrConfidence);
    }

    [Fact]
    public void CorruptFixtureDoesNotExposeGibberishInNativeInspection()
    {
        var bytes=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"samples","ocr-recovery-demo.pdf"));
        var result=new PdfInspector().Inspect(bytes,mode:ExtractionMode.Native);
        var page=Assert.Single(result.Pages);
        Assert.Contains(page.TextStatus,new[]{"no-text","unusable-text"});
        Assert.Empty(page.Words);Assert.Equal(0,result.CandidateRows);
        Assert.DoesNotContain(new string('Q',10),JsonSerializer.Serialize(result.Layout));
    }

    [Fact]
    public void CleanNativePageIsNotReplacedByOcrInAutoMode()
    {
        var bytes=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"samples","revolut-demo.pdf"));
        var result=new PdfInspector().Inspect(bytes,mode:ExtractionMode.Auto);
        Assert.Equal("native",Assert.Single(result.Pages).ExtractionMethod);
        Assert.Equal(3,result.CandidateRows);
    }
}
