using System.Text.Json;
using FinLab.Core;
using FinLab.Api;

namespace FinLab.Tests;

public sealed class InspectorTests
{
    private static byte[] Sample(string name) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "samples", name));

    [Theory]
    [InlineData("revolut-demo.pdf", "Revolut")]
    [InlineData("activobank-demo.pdf", "ActivoBank")]
    [InlineData("novo-banco-demo.pdf", "Novo Banco")]
    public void TextStatementFindsBankAndThreeCandidateRows(string name, string bank)
    {
        var report = new PdfInspector().Inspect(Sample(name));
        Assert.Equal(bank, report.BankHint);
        Assert.Equal("Statement", report.DocumentHint);
        Assert.Equal(1, report.PageCount);
        Assert.Equal(0, report.PagesWithoutText);
        Assert.Equal(3, report.CandidateRows);
        Assert.Equal(64, report.Sha256.Length);
        Assert.All(report.Pages[0].Words, w => Assert.False(string.IsNullOrWhiteSpace(w.Text)));
    }

    [Fact]
    public void InvoiceIsAnInvoiceNotAStatement()
    {
        var report = new PdfInspector().Inspect(Sample("invoice-demo.pdf"));
        Assert.Equal("Invoice", report.DocumentHint);
        Assert.Equal("Unknown", report.BankHint);
        Assert.Equal(0, report.CandidateRows);
    }

    [Fact]
    public void ImageOnlyIsFlaggedButNotMisrepresentedAsOcr()
    {
        var report = new PdfInspector().Inspect(Sample("scan-demo.pdf"));
        Assert.Equal(1, report.PagesWithoutText);
        Assert.Equal("no-text", report.Pages[0].TextStatus);
        Assert.Empty(report.Pages[0].Words);
    }

    [Fact]
    public void MixedPdfFlagsOnlyImagePage()
    {
        var report = new PdfInspector().Inspect(Sample("mixed-demo.pdf"));
        Assert.Equal(2, report.PageCount);
        Assert.Equal(1, report.PagesWithoutText);
        Assert.Equal("text", report.Pages[0].TextStatus);
        Assert.Equal("no-text", report.Pages[1].TextStatus);
    }

    [Fact]
    public void LayoutExportDoesNotContainExtractedWordsOrFileHash()
    {
        var report = new PdfInspector().Inspect(Sample("activobank-demo.pdf"));
        var json = JsonSerializer.Serialize(report.Layout, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.DoesNotContain("COMPRA", json);
        Assert.DoesNotContain("1.045,25", json);
        Assert.DoesNotContain("sha256", json);
        Assert.DoesNotContain(report.Sha256, json);
        Assert.DoesNotContain("\"text\":", json);
    }

    [Fact]
    public void NonPdfRejected()
    {
        Assert.Throws<InspectionException>(() => new PdfInspector().Inspect("not a pdf"u8.ToArray()));
    }

    [Fact]
    public void OversizeRejected()
    {
        Assert.Throws<InspectionException>(() => new PdfInspector().Inspect(new byte[PdfInspector.MaxBytes+1]));
    }

    [Theory]
    [InlineData("01/12/2026 COMPRA 15,99", true)]
    [InlineData("01 Dec 2026 STORE EUR 15.99", true)]
    [InlineData("2026-12-01 STORE -15.99", true)]
    [InlineData("Saldo inicial 1.000,00", false)]
    [InlineData("01/12/2026", false)]
    public void MovementHintIsOnlyDateAndAmount(string line, bool expected) =>
        Assert.Equal(expected, DocumentHints.IsCandidateMovement(line));

    [Fact]
    public void ConflictingBanksAreNotAutoAssigned() =>
        Assert.Equal("Ambiguous", DocumentHints.Detect("Extrato Novo Banco transferência Revolut").Bank);

    [Fact]
    public void LinesSortByYThenX()
    {
        PdfWord[] words = [new("world",120,600,20,10),new("lower",50,550,20,10),new("Hello",50,600,20,10)];
        var lines=LayoutLines.Group(words);
        Assert.Equal(2,lines.Count);
        Assert.Equal("Hello",lines[0][0].Text);
        Assert.Equal("world",lines[0][1].Text);
        Assert.Equal("lower",lines[1][0].Text);
    }

    [Fact]
    public void SqlitePersistsOnlyMetadataAndDeduplicates()
    {
        var dir = Path.Combine(Path.GetTempPath(), "finlab-test-"+Guid.NewGuid());
        try
        {
            var database = Path.Combine(dir, "test.db");
            var report = new PdfInspector().Inspect(Sample("revolut-demo.pdf"));
            var store = new InspectionStore(database);
            Assert.False(store.Record(report));
            Assert.True(store.Record(report));
            var reopened = new InspectionStore(database);
            var row = Assert.Single(reopened.History());
            Assert.Equal(report.Sha256,row.Sha256);
            Assert.Equal("Revolut",row.BankHint);
            Assert.DoesNotContain("Grocer Demo", JsonSerializer.Serialize(row));
            Assert.True(reopened.Delete(report.Sha256));
            Assert.Empty(reopened.History());
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir,true); }
    }
}
