using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FinLab.Core;

public sealed record ActivoBankRequest(string SourceHash,IReadOnlyList<SourceLineRef>? ExcludedLines=null);

/// <summary>Single-account ActivoBank combined statements. Dates in the table are MM.dd;
/// the printed full-date statement period is authoritative. Carry rows are checkpoints,
/// not movements. This layout does not print statement debit/credit totals.</summary>
public sealed partial class ActivoBankStatementParser
{
    private sealed record Line(int Number,IReadOnlyList<PdfWord> Words,string Text);
    private sealed record Header(int End,IReadOnlyList<ColumnMapping> Columns);
    private sealed record Page(SourcePage Source,Line[] Lines,Header[] Headers);
    public const string NoPrintedTotals="Not printed";

    private static string Fold(string s)=>string.Join(" ",new string(s.Normalize(NormalizationForm.FormD)
        .Where(c=>CharUnicodeInfo.GetUnicodeCategory(c)!=UnicodeCategory.NonSpacingMark).ToArray())
        .ToUpperInvariant().Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
    private static string Token(string s)=>Fold(s).TrimEnd('.',':');
    private static double Center(PdfWord w)=>w.X+w.Width/2;
    private static bool Money(string s,out decimal value)=>ConfigurableStatementParser.TryMoney(s,".","EUR",out value);
    private static bool Optional(string s,out decimal value){value=0;return s.Length==0||Money(s,out value);}

    [GeneratedRegex(@"\bEXTRATO\s+DE\s+(\d{4}[/.-]\d{1,2}[/.-]\d{1,2})\s+A\s+(\d{4}[/.-]\d{1,2}[/.-]\d{1,2})\b",RegexOptions.CultureInvariant)]
    private static partial Regex Period();
    [GeneratedRegex(@"\bMOEDA\s*:\s*([A-Z]+)\b",RegexOptions.CultureInvariant)]
    private static partial Regex Currency();
    [GeneratedRegex(@"^(\d{1,2})\.(\d{1,2})$",RegexOptions.CultureInvariant)]
    private static partial Regex ShortDate();
    [GeneratedRegex(@"^\s*\d{1,4}[./-]\d{1,2}",RegexOptions.CultureInvariant)]
    private static partial Regex DateLike();

    // Match complete date/decimal tokens anywhere in a line, including misplaced
    // columns. Do not treat a hyphenated reference/postcode as a short date.
    [GeneratedRegex(@"(?<![\d.,/\-])(?:\d{4}[./-]\d{1,2}[./-]\d{1,2}|\d{1,2}[./-]\d{1,2}(?:[./-]\d{2,4})?)(?![\d.,/\-])",RegexOptions.CultureInvariant)]
    private static partial Regex DateToken();
    [GeneratedRegex(@"(?<!\d)[+-]?\d+(?:[., ]\d{3})*[.,]\d{1,2}(?!\d)|[€$£]",RegexOptions.CultureInvariant)]
    private static partial Regex MoneyToken();
    [GeneratedRegex(@"\b(?:SALD\w*|TRANSPORT\w*|TOTAL\w*|EXTRATO|MOEDA|DEBITO|CREDITO)\b",RegexOptions.CultureInvariant)]
    private static partial Regex ProtectedLabel();

    public static bool IsNonMovementFragmentText(string raw)
        =>!string.IsNullOrWhiteSpace(raw)&&!DateToken().IsMatch(raw)&&!MoneyToken().IsMatch(raw)&&!ProtectedLabel().IsMatch(Fold(raw));


    private static DateOnly? FullDate(string text)
        =>DateOnly.TryParseExact(text.Replace('.','/').Replace('-','/'),"yyyy/M/d",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date)?date:null;

    public static DateOnly? ResolveBookingDate(string text,DateOnly start,DateOnly end)
    {
        var dates=Dates(text,start.Year,end.Year).Where(d=>d>=start&&d<=end).ToArray();
        return dates.Length==1?dates[0]:null;
    }
    public static DateOnly? ResolveValueDate(string text,DateOnly booking)
    {
        var candidates=Dates(text,booking.Year-1,booking.Year+1).OrderBy(d=>Math.Abs(d.DayNumber-booking.DayNumber)).ToArray();
        if(candidates.Length==0)return null;
        int distance=Math.Abs(candidates[0].DayNumber-booking.DayNumber);
        if(distance>183||candidates.Length>1&&distance==Math.Abs(candidates[1].DayNumber-booking.DayNumber))return null;
        return candidates[0];
    }
    private static IEnumerable<DateOnly> Dates(string s,int first,int last)
    {
        var match=ShortDate().Match(s.Trim());
        if(!match.Success)yield break;
        int month=int.Parse(match.Groups[1].Value,CultureInfo.InvariantCulture),day=int.Parse(match.Groups[2].Value,CultureInfo.InvariantCulture);
        if(month is <1 or >12||day<1)yield break;
        for(int year=Math.Max(1,first);year<=Math.Min(9999,last);year++)
            if(day<=DateTime.DaysInMonth(year,month))yield return new DateOnly(year,month,day);
    }

    private static Header[] Headers(double width,Line[] lines)
    {
        var result=new List<Header>();
        for(int i=0;i<lines.Length;i++)
        {
            var words=lines[i].Words;
            PdfWord? Find(string key)=>words.FirstOrDefault(w=>Token(w.Text)==key);
            var desc=Find("DESCRITIVO");var debit=Find("DEBITO");var credit=Find("CREDITO");var balance=Find("SALDO");
            if(desc is null||debit is null||credit is null||balance is null)continue;
            var booking=Find("LANC")??Find("LANCAMENTO");var value=Find("VALOR");
            if((booking is null||value is null)&&i>0)
            {
                var dates=lines[i-1].Words.Where(w=>Token(w.Text)=="DATA"&&w.X<desc.X).OrderBy(w=>w.X).ToArray();
                if(dates.Length==2){booking=dates[0];value=dates[1];}
            }
            if(booking is null||value is null)continue;
            double gap=value.X-booking.X,mgap=Center(credit)-Center(debit);
            double b0=Math.Max(0,booking.X-gap*0.45),b1=value.X-gap*0.08,b2=desc.X-gap*0.08,
                b3=debit.X-mgap*0.28,b4=(Center(debit)+Center(credit))/2,b5=(Center(credit)+Center(balance))/2;
            if(gap<8||mgap<20||!(b0<b1&&b1<b2&&b2<Center(desc)&&Center(desc)<b3&&b3<b4&&b4<b5&&b5<width))continue;
            result.Add(new Header(lines[i].Number,[new("bookingDate",b0,b1),new("valueDate",b1,b2),
                new("description",b2,b3),new("debit",b3,b4),new("credit",b4,b5),new("balance",b5,width+1)]));
        }
        return result.ToArray();
    }
    private static PreviewRow Row(int page,Line line,string status,string description="",DateOnly? booking=null,DateOnly? value=null,
        decimal? amount=null,decimal? balance=null,params string[] issues)
        =>new(page,line.Number,status,line.Text,booking,value,description,amount,balance,issues,[new(page,line.Number)]);

    public NovoBancoDocumentPreview ParseDocument(IReadOnlyList<SourcePage> source,CancellationToken ct=default,IReadOnlyList<SourceLineRef>? excludedLines=null)
    {
        if(source is null||source.Count is <1 or >PdfInspector.MaxPages||source.Any(p=>p is null||p.Words is null||
            p.Number<1||!double.IsFinite(p.Width)||!double.IsFinite(p.Height)||p.Width<=0||p.Height<=0)||
            source.Select(p=>p.Number).Distinct().Count()!=source.Count||source.Sum(p=>(long)p.Words.Count)>60_000||
            source.SelectMany(p=>p.Words).Any(w=>w is null||w.Text is null||w.Text.Length>10_000||
                !double.IsFinite(w.X)||!double.IsFinite(w.Y)||!double.IsFinite(w.Width)||!double.IsFinite(w.Height)||w.Width<0||w.Height<0))
            throw new InspectionException("Invalid or oversized ActivoBank extraction.");
        var exclusions=(excludedLines??[]).ToHashSet();
        if(exclusions.Count>10_000||exclusions.Count!=(excludedLines?.Count??0)||exclusions.Any(e=>e is null||e.Page<=0||e.Line<=0))
            throw new InspectionException("Invalid ActivoBank fragment exclusions.");
        var usedExclusions=new HashSet<SourceLineRef>();
        var pages=source.OrderBy(p=>p.Number).Select(p=>{
            ct.ThrowIfCancellationRequested();
            var lines=LayoutLines.Group(p.Words).Select((w,i)=>new Line(p.LineOffset+i+1,w,LayoutLines.Join(w))).ToArray();
            return new Page(p,lines,Headers(p.Width,lines));
        }).ToArray();
        var headerPages=pages.Where(p=>p.Headers.Length>0).ToArray();
        var beforeHeaders=headerPages.SelectMany(p=>p.Lines.Where(l=>l.Number<p.Headers[0].End)).ToArray();
        var periods=beforeHeaders.SelectMany(l=>Period().Matches(Fold(l.Text)).Cast<Match>()).Select(m=>(Start:FullDate(m.Groups[1].Value),End:FullDate(m.Groups[2].Value))).Distinct().ToArray();
        DateOnly? start=periods.Length==1?periods[0].Start:null,end=periods.Length==1?periods[0].End:null;
        bool incomplete=false,mismatch=false;
        var warnings=new List<string>{"ActivoBank combined statement: the movement dates use month.day (MM.dd); value-date year is resolved nearest the booking date and must be reviewed.",
            "No printed debit/credit statement totals in this layout. Outflow/inflow totals are calculated from extracted movements, not independently printed. Every running balance, page carry pair and final balance must match; verify every source row.",
            "This automatic parser supports one account table across repeated-header pages. It refuses ambiguous or incomplete table evidence."};
        if(start is null||end is null||start>end||start.Value.Year<1900||end.Value.Year>2100||end.Value.DayNumber-start.Value.DayNumber>370)
        {start=null;end=null;incomplete=true;warnings.Add("A unique valid printed EXTRATO DE period is required.");}
        var currencies=beforeHeaders.SelectMany(l=>Currency().Matches(Fold(l.Text)).Cast<Match>()).Select(m=>m.Groups[1].Value).Distinct().ToArray();
        if(currencies.Length==0||currencies.Any(c=>c is not ("EUR" or "EURO")))
        {incomplete=true;warnings.Add("A verified EUR account currency label is required.");}
        if(headerPages.Length==0){incomplete=true;warnings.Add("No recognised ActivoBank movement header. Try another local extraction method or manual mapping.");}
        if(pages.Where((p,i)=>p.Source.Number!=i+1).Any()){incomplete=true;warnings.Add("The supplied pages are not consecutive from page one.");}
        decimal? opening=null,closing=null,observed=null;
        DateOnly? priorDate=null;
        bool begun=false,pending=false;
        var rows=new List<PreviewRow>();var layouts=new List<NovoBancoPage>();
        foreach(var pg in pages)
        {
            ct.ThrowIfCancellationRequested();int page=pg.Source.Number;
            if(pg.Headers.Length!=1)
            {
                bool bad=pg.Headers.Length>1||begun&&closing is null||pg.Lines.Any(l=>DocumentHints.IsCandidateMovement(l.Text));
                if(bad){incomplete=true;warnings.Add($"Page {page}: missing or multiple movement headers in the statement.");}
                layouts.Add(new(page,bad?"Header needs review":"Non-movement page",[]));
                foreach(var line in pg.Lines)rows.Add(Row(page,line,bad&&DocumentHints.IsCandidateMovement(line.Text)?"Review":"Ignored"));
                continue;
            }
            var h=pg.Headers[0];layouts.Add(new(page,"Movement header found",h.Columns));
            bool afterPreviousClose=closing.HasValue;
            if(afterPreviousClose||begun&&!pending){incomplete=true;warnings.Add($"Page {page}: unexpected account table or missing A TRANSPORTAR checkpoint.");}
            bool expectedTransport=begun&&pending;
            begun=true;
            bool ended=false;
            foreach(var line in pg.Lines)
            {
                ct.ThrowIfCancellationRequested();
                if(line.Number<=h.End){rows.Add(Row(page,line,"Ignored"));continue;}
                string Cell(string field)
                {
                    var c=h.Columns.First(c=>c.Field==field);
                    return string.Join(" ",line.Words.Where(w=>Center(w)>=c.From&&Center(w)<c.To).Select(w=>w.Text)).Trim();
                }
                var date=Cell("bookingDate");var val=Cell("valueDate");var desc=Cell("description");
                var debitText=Cell("debit");var creditText=Cell("credit");var balanceText=Cell("balance");
                var label=Fold(desc);
                if(date.Length==0&&val.Length==0&&desc.Length==0&&debitText.Length==0&&creditText.Length==0&&balanceText.Length==0)
                {rows.Add(Row(page,line,"Ignored"));continue;}
                bool balanceOk=Money(balanceText,out var balance),debitOk=Optional(debitText,out var debit),creditOk=Optional(creditText,out var credit);
                bool cleanCheckpoint=date.Length==0&&val.Length==0&&debitText.Length==0&&creditText.Length==0&&balanceOk;
                bool movementLike=DateLike().IsMatch(date)||DateLike().IsMatch(val)||DocumentHints.IsCandidateMovement(line.Text);
                if(label is "SALDO INICIAL" or "A TRANSPORTAR" or "TRANSPORTE" or "SALDO FINAL")
                {
                    var issues=new List<string>();
                    if(!cleanCheckpoint)issues.Add("Balance checkpoint is malformed or contains movement data.");
                    if(afterPreviousClose||ended)issues.Add("Unexpected checkpoint after table end.");
                    string status="Checkpoint";
                    if(label=="SALDO INICIAL")
                    {
                        status="Opening";
                        if(opening.HasValue||expectedTransport||pending||observed.HasValue)issues.Add("Unexpected repeated opening balance.");
                        if(issues.Count==0){opening=balance;observed=balance;}
                    }
                    else
                    {
                        if(opening is null||observed is null)issues.Add("Missing initial accounting balance.");
                        if(balanceOk&&observed.HasValue&&balance!=observed){issues.Add("Checkpoint does not match the previous observed balance.");mismatch=true;}
                        if(label=="TRANSPORTE")
                        {
                            if(!expectedTransport||!pending)issues.Add("TRANSPORTE has no preceding A TRANSPORTAR.");
                            expectedTransport=false;pending=false;
                        }
                        else if(label=="A TRANSPORTAR")
                        {
                            if(expectedTransport||pending)issues.Add("Missing incoming TRANSPORTE checkpoint.");
                            pending=true;ended=true;
                        }
                        else
                        {
                            status="Closing";
                            if(expectedTransport||pending||closing.HasValue)issues.Add("Unexpected final balance or missing incoming TRANSPORTE.");
                            if(issues.Count==0)closing=balance;
                            ended=true;
                        }
                    }
                    if(issues.Count>0)incomplete=true;
                    rows.Add(Row(page,line,issues.Count==0?status:"Review",desc,balance:balanceOk?balance:null,issues:issues.ToArray()));continue;
                }
                if(label=="SALDO DISPONIVEL")
                {
                    bool valid=closing.HasValue&&ended&&date.Length==0&&val.Length==0&&debitText.Length==0&&creditText.Length==0;
                    rows.Add(Row(page,line,valid?"Ignored":"Review",desc,balance:balanceOk?balance:null,issues:valid?["Informational available balance; not a movement."]:["Unexpected available-balance row."]));continue;
                }
                if(ended||afterPreviousClose)
                {
                    if(movementLike){incomplete=true;rows.Add(Row(page,line,"Review",desc,issues:["Movement-like row after table end."]));}
                    else rows.Add(Row(page,line,"Ignored"));
                    continue;
                }
                // A displaced description/identifier line can be reviewed as a
                // non-movement only when it carries no date or monetary evidence
                // anywhere, AND all three financial columns are completely blank.
                // No automatic exclusion or guessed description attachment.
                bool safeFragment=opening.HasValue&&!expectedTransport&&!pending&&
                    debitText.Length==0&&creditText.Length==0&&balanceText.Length==0&&IsNonMovementFragmentText(line.Text);
                if(safeFragment)
                {
                    var src=new SourceLineRef(page,line.Number);
                    bool excluded=exclusions.Contains(src);
                    if(excluded)usedExclusions.Add(src);
                    rows.Add(Row(page,line,excluded?"Excluded":"Review",desc,
                        issues:excluded?["Manually confirmed as a non-movement fragment; original text retained."]:
                            ["Possible non-movement text fragment. Check the original PDF; mark as not a movement only if verified."]) with{CanExclude=true});
                    continue;
                }
                var booking=start.HasValue&&end.HasValue?ResolveBookingDate(date,start.Value,end.Value):null;
                var value=booking.HasValue?ResolveValueDate(val,booking.Value):null;
                var issuesMove=new List<string>();
                if(opening is null||expectedTransport||pending)issuesMove.Add("Movement occurs before opening/incoming page checkpoint.");
                if(booking is null)issuesMove.Add("Booking date must be MM.dd and resolve uniquely in the printed period.");
                if(value is null)issuesMove.Add("Value date cannot be resolved relative to the booking date.");
                if(booking.HasValue&&priorDate.HasValue&&booking<priorDate)issuesMove.Add("Booking dates are not chronological.");
                if(desc.Length==0)issuesMove.Add("Description missing.");
                if(!debitOk||!creditOk||debit<0||credit<0||(debit==0)==(credit==0))issuesMove.Add("Expected exactly one positive debit or credit amount.");
                if(!balanceOk)issuesMove.Add("Printed running balance missing or invalid.");
                if(issuesMove.Count>0){rows.Add(Row(page,line,"Review",desc,booking,value,balance:balanceOk?balance:null,issues:issuesMove.ToArray()));continue;}
                var amount=credit-debit;
                rows.Add(Row(page,line,"Parsed",desc,booking,value,amount,balance));
                priorDate=booking;observed=balance;
            }
            if(!ended){incomplete=true;warnings.Add($"Page {page}: expected A TRANSPORTAR or SALDO FINAL before the page ends.");}
        }
        if(pending||closing is null||opening is null){incomplete=true;warnings.Add("Statement is missing a complete opening, page carry chain or final accounting balance.");}
        if(usedExclusions.Count!=exclusions.Count)
            throw new InspectionException("Only confirmed text-only non-movement fragments with blank financial columns may be excluded. Dates, amounts, balances, checkpoints and unknown lines cannot be excluded.");
        var preview=PreviewReconciliation.Summarize("ActivoBank","EUR","ascending",rows,opening,closing,pages.Count(p=>p.Source.Words.Count==0),usedExclusions.Count,warnings,mismatch,incomplete);
        var result=new NovoBancoPreview(preview,start,end,end?.Year,opening.HasValue?"SALDO INICIAL":"Not found",closing.HasValue?"SALDO FINAL":"Not found",
            new(null,null,NoPrintedTotals),layouts,observed);
        return new([new NovoBancoAccount(1,"Current account",result)],[]);
    }
}
