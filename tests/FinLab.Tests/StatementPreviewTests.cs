using FinLab.Core;

namespace FinLab.Tests;

public class StatementPreviewTests
{
    private static ColumnMapping C(string field,double from,double to)=>new(field,from,to);
    private static StatementLayout Layout(string bank="Novo Banco") => bank switch
    {
        "Revolut" => new(bank,"EUR",".","month-en","dm",null,"ascending",
            [C("bookingDate",35,130),C("description",130,300),C("debit",300,391),C("credit",391,470),C("balance",470,580)],
            "1000.00","1045.25"),
        "ActivoBank" => new(bank,"EUR",",","dmy","dm",2026,"ascending",
            [C("bookingDate",35,105),C("valueDate",105,168),C("description",168,345),C("debit",345,420),C("credit",420,480),C("balance",480,580)],
            "1.000,00","1.045,25"),
        _ => new(bank,"EUR",",","iso","dm",null,"ascending",
            [C("bookingDate",35,130),C("description",130,350),C("amount",350,465),C("balance",465,580)],
            "1.000,00","1.045,25")
    };
    private static SourcePage[] Extract(string file)
    {
        var report=new PdfInspector().Inspect(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"samples",file)));
        return report.Pages.Select(p=>new SourcePage(p.Number,p.Width,p.Height,p.Words)).ToArray();
    }
    private static StatementPreview Parse(string file, StatementLayout layout) =>
        new ConfigurableStatementParser().Parse(new(layout,Extract(file)));

    [Theory]
    [InlineData("novo-banco-demo.pdf","Novo Banco")]
    [InlineData("activobank-demo.pdf","ActivoBank")]
    [InlineData("revolut-demo.pdf","Revolut")]
    public void SyntheticLayoutsReconcile(string file,string bank)
    {
        var r=Parse(file,Layout(bank));
        Assert.Equal(3,r.ParsedCount);
        Assert.Equal(0,r.ReviewCount);
        Assert.Equal(100m,r.Credits);
        Assert.Equal(54.75m,r.Debits);
        Assert.Equal(45.25m,r.Net);
        Assert.Equal(1045.25m,r.Balance.CalculatedClosing);
        Assert.Equal("Matches",r.Balance.Status);
        Assert.Equal(3,r.Balance.RunningChecks);
        Assert.Equal(0,r.Balance.RunningMismatches);
        var rows=r.Rows.Where(x=>x.Status=="Parsed").ToArray();
        Assert.Equal(new DateOnly(2026,11,1),rows[0].BookingDate);
        Assert.Equal(-5m,rows[0].Amount);
        Assert.Equal(-49.75m,rows[1].Amount);
        Assert.Equal(100m,rows[2].Amount);
        if(bank=="ActivoBank") Assert.Equal(new DateOnly(2026,11,1), rows[0].ValueDate);
        Assert.All(rows,row=>Assert.Single(row.SourceLines));
    }

    [Theory]
    [InlineData("1.234,56",",",1234.56)]
    [InlineData("1 234,56",",",1234.56)]
    [InlineData("-5,00",",",-5)]
    [InlineData("+100,00",",",100)]
    [InlineData("(5,00)",",",-5)]
    [InlineData("1,234.56",".",1234.56)]
    [InlineData("€ 100,00",",",100)]
    [InlineData("100,00 EUR",",",100)]
    public void MoneyUsesExplicitCulture(string text,string separator,double expected)
    {
        Assert.True(ConfigurableStatementParser.TryMoney(text,separator,"EUR",out var amount));
        Assert.Equal((decimal)expected,amount);
    }
    [Theory]
    [InlineData("1.234,56",".")]
    [InlineData("1,234.56",",")]
    [InlineData("1.2.3,45",",")]
    [InlineData("12.34,56",",")]
    [InlineData("1,23 EUR EUR",",")]
    [InlineData("12,345",",")]
    [InlineData("USD 12,34",",")]
    public void AmbiguousOrMalformedMoneyRejected(string amount,string separator) =>
        Assert.False(ConfigurableStatementParser.TryMoney(amount,separator,"EUR",out _));

    [Theory]
    [InlineData("01/11/2026","dmy",null)]
    [InlineData("1.11.2026","dmy",null)]
    [InlineData("2026-11-01","iso",null)]
    [InlineData("01 Nov 2026","month-en",null)]
    [InlineData("01 novembro 2026","month-pt",null)]
    [InlineData("01/11","dm",2026)]
    [InlineData("01 Nov","month-en-no-year",2026)]
    public void DatePreservesSpecifiedFormat(string text,string format,int? year)
    {
        Assert.True(ConfigurableStatementParser.TryDate(text,format,year,out var d));
        Assert.Equal(new DateOnly(2026,11,1),d);
    }
    [Theory]
    [InlineData("31/02/2026","dmy",null)]
    [InlineData("01/11","dm",null)]
    [InlineData("11/01/26","dmy",null)]
    [InlineData("01/11/2026","iso",null)]
    public void InvalidOrAmbiguousDateRejected(string text,string format,int? year) =>
        Assert.False(ConfigurableStatementParser.TryDate(text,format,year,out _));

    [Fact]
    public void ClosingMismatchAndMissingBalanceAreDifferent()
    {
        var r=Parse("novo-banco-demo.pdf",Layout() with {ClosingBalance="1050,00"});
        Assert.Equal("Mismatch",r.Balance.Status);
        Assert.Equal(-4.75m,r.Balance.Difference);
        var partial=Parse("novo-banco-demo.pdf",Layout() with {OpeningBalance="",ClosingBalance=""});
        Assert.Equal("Partial",partial.Balance.Status);
        Assert.Null(partial.Balance.Difference);
        Assert.Equal(2,partial.Balance.RunningChecks);
    }
    [Fact]
    public void IncorrectNumberFormatProducesReviewRows()
    {
        var r=Parse("novo-banco-demo.pdf",Layout() with {DecimalSeparator=".",OpeningBalance="",ClosingBalance=""});
        Assert.Equal(0,r.ParsedCount);
        Assert.Equal(3,r.ReviewCount);
        Assert.Equal("Incomplete",r.Balance.Status);
    }
    [Fact]
    public void NoTextCannotBeReconciled()
    {
        var r=Parse("scan-demo.pdf",Layout() with {ClosingBalance="1.000,00"});
        Assert.Equal(1,r.PagesWithoutText);
        Assert.Equal(0,r.ParsedCount);
        Assert.Equal("Incomplete",r.Balance.Status);
    }
    [Fact]
    public void OverlappingColumnsRejected()
    {
        var layout=Layout() with {Columns=[C("bookingDate",20,140),C("description",130,350),C("amount",350,465)]};
        Assert.Throws<InspectionException>(()=>Parse("novo-banco-demo.pdf",layout));
    }
    [Fact]
    public void MissingYearRejectedForYearlessValueDate() =>
        Assert.Throws<InspectionException>(()=>Parse("activobank-demo.pdf",Layout("ActivoBank") with {Year=null}));
    [Fact]
    public void ReversedOrderFailsRunningChecks()
    {
        var r=Parse("novo-banco-demo.pdf",Layout() with {Order="descending"});
        Assert.Equal("Mismatch",r.Balance.Status);
        Assert.True(r.Balance.RunningMismatches>0);
    }
    [Fact]
    public void SourceLinesNotSilentlyDroppedOrDeduplicated()
    {
        var page=Extract("novo-banco-demo.pdf").Single();
        var r=new ConfigurableStatementParser().Parse(new(Layout() with{OpeningBalance="",ClosingBalance=""},[page,page with{Number=2}]));
        Assert.Equal(6,r.ParsedCount);
        Assert.Equal(2*LayoutLines.Group(page.Words).Count,r.Rows.Count);
    }
    [Fact]
    public void ExclusionIsTraceableAndRecalculatesTotals()
    {
        var pages=Extract("novo-banco-demo.pdf");
        var parser=new ConfigurableStatementParser();
        var initial=parser.Parse(new(Layout(),pages));
        var target=initial.Rows.First(r=>r.Status=="Parsed");
        var result=parser.Parse(new(Layout(),pages,[new SourceLineRef(target.Page,target.Line)]));
        Assert.Equal(2,result.ParsedCount);
        Assert.Equal(1,result.ExcludedCount);
        Assert.Equal("Mismatch",result.Balance.Status);
        Assert.Equal("Excluded",result.Rows.Single(r=>r.Page==target.Page&&r.Line==target.Line).Status);
    }

    [Fact]
    public void ContinuationMergingIsExplicitAndTraceable()
    {
        PdfWord[] words=[new("2026-11-01",40,600,60,10),new("SHOP",150,600,40,10),new("-5,00",380,600,40,10),new("995,00",480,600,40,10),new("ADDITIONAL DESCRIPTION",150,586,90,10)];
        var lay=Layout() with{ClosingBalance="995,00"};
        var req=new StatementPreviewRequest(lay,[new SourcePage(1,595,842,words)]);
        var parser=new ConfigurableStatementParser();
        Assert.Equal(1,parser.Parse(req).ReviewCount);
        var result=parser.Parse(req with{Layout=lay with{MergeContinuation=true}});
        Assert.Equal(1,result.ParsedCount);
        Assert.Equal(1,result.ContinuationCount);
        var row=result.Rows.Single(r=>r.Status=="Parsed");
        Assert.Equal("SHOP ADDITIONAL DESCRIPTION",row.Description);
        Assert.Equal(2,row.SourceLines.Count);
    }
}
