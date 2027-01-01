using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FinLab.Core;

public sealed record NovoBancoRequest(IReadOnlyList<SourcePage> Pages, int? StatementYear = null,
    string? OpeningBalance = null, string? ClosingBalance = null, IReadOnlyList<SourceLineRef>? ExcludedLines = null, string? SourceHash = null);
public sealed record NovoBancoAccount(int Index, string Label, NovoBancoPreview Result);
public sealed record NovoBancoDocumentPreview(IReadOnlyList<NovoBancoAccount> Accounts, IReadOnlyList<string> Warnings, string? ReviewToken = null);
public sealed record NovoBancoTotals(decimal? PrintedDebits, decimal? PrintedCredits, string Status);
public sealed record NovoBancoPage(int Page, string Status, IReadOnlyList<ColumnMapping> Columns);
public sealed record NovoBancoPreview(StatementPreview Preview, DateOnly? PeriodStart, DateOnly? PeriodEnd,
    int? StatementYear, string OpeningSource, string ClosingSource, NovoBancoTotals Totals,
    IReadOnlyList<NovoBancoPage> PageLayouts, decimal? LastMovementBalance, bool CanCorrectRows = false);

/// <summary>Local parser for the observed Portuguese Novo Banco account-movement layout.
/// Header geometry is inferred independently on every movement page. This is not a verified
/// integration with the bank: the parser deliberately surfaces unresolved lines.</summary>
public sealed partial class NovoBancoStatementParser
{
    private sealed record Line(int Number, double Y, IReadOnlyList<PdfWord> Words, string Text);
    private sealed record Header(int Start, int End, IReadOnlyList<ColumnMapping> Columns);
    private sealed record Token(PdfWord Word, Line Line, string Text)
    {
        public double X => Word.X + Word.Width / 2;
    }
    private sealed record PageInfo(SourcePage Page, IReadOnlyList<Line> Lines, Header? Header);

    private sealed class AccountSection(string? identity, string kind)
    {
        public string? Identity { get; set; } = identity;
        public string Kind { get; set; } = kind;
        public List<SourcePage> Slices { get; } = [];
        public bool Ended { get; set; }
    }

    /// <summary>Partition an integrated statement into account tables before per-account arithmetic.
    /// The account heading is compared only in memory to link continuation pages; no identifier is returned.</summary>
    public NovoBancoDocumentPreview ParseDocument(NovoBancoRequest request, CancellationToken ct=default)
    {
        Validate(request);
        var sections=new List<AccountSection>();
        var beforeFirst=new List<SourcePage>();
        AccountSection? active=null;
        foreach(var page in request.Pages.OrderBy(p=>p.Number))
        {
            ct.ThrowIfCancellationRequested();
            var lines=LayoutLines.Group(page.Words).Select((w,i)=>new Line(page.LineOffset+i+1,w.Average(x=>x.Y+x.Height/2),w,LayoutLines.Join(w))).ToArray();
            var headers=FindHeaders(page.Width,lines).ToArray();
            if(headers.Length==0)
            {
                if(active is null)beforeFirst.Add(page);else Append(active,page);
                continue;
            }

            var markers=new Line?[headers.Length];
            var starts=new int[headers.Length];
            for(int i=0;i<headers.Length;i++)
            {
                var min=i==0?page.LineOffset+1:headers[i-1].End+1;
                // The account description (and period) is just above each new table.
                markers[i]=lines.LastOrDefault(l=>l.Number>=min&&l.Number<headers[i].Start&&headers[i].Start-l.Number<=12&&Fold(l.Text).StartsWith("CONTA ",StringComparison.Ordinal));
                starts[i]=i==0?page.LineOffset+1:markers[i]?.Number??headers[i].Start;
            }
            for(int i=0;i<headers.Length;i++)
            {
                var start=starts[i];
                var end=i+1<headers.Length?starts[i+1]-1:page.LineOffset+lines.Length;
                var fragmentLines=lines.Where(l=>l.Number>=start&&l.Number<=end).ToArray();
                var identity=markers[i] is null?null:AccountIdentity(markers[i]!.Text);
                var kind=markers[i] is null?"Account":AccountKind(markers[i]!.Text);
                // Closed preceding table, or a different explicit account heading, starts a new
                // independent section. A repeated header alone on a later page is continuation.
                bool newSection=active is null||active.Ended||identity is not null&&active.Identity is not null&&!string.Equals(identity,active.Identity,StringComparison.Ordinal);
                if(newSection)
                {
                    active=new AccountSection(identity,kind);
                    sections.Add(active);
                    if(sections.Count==1){active.Slices.AddRange(beforeFirst);beforeFirst.Clear();}
                }
                else if(active!.Identity is null&&identity is not null){active.Identity=identity;active.Kind=kind;}
                var slice=new SourcePage(page.Number,page.Width,page.Height,fragmentLines.SelectMany(l=>l.Words).ToArray(),start-1);
                Append(active!,slice);
                active!.Ended=fragmentLines.Any(l=>Fold(l.Text).Contains("SALDO CONTABILISTICO",StringComparison.Ordinal)||Fold(l.Text).Contains("SALDO FINAL",StringComparison.Ordinal));
                // A TOTAL alone is not sufficient to close a section: footer/closing balance
                // may follow on another page. Account heading change still separates tables.
            }
        }
        if(sections.Count==0)
        {
            // Preserve useful failure diagnostics if no header is recognised.
            var result=Parse(request,ct);
            return new NovoBancoDocumentPreview([new NovoBancoAccount(1,"Unidentified account",result)],["No recognised account table; use the configurable parser if the layout differs."]);
        }
        if(sections.Count>1&&(!string.IsNullOrWhiteSpace(request.OpeningBalance)||!string.IsNullOrWhiteSpace(request.ClosingBalance)))
            throw new InspectionException("Multiple account tables detected. Leave optional manual opening and closing balances empty; each account requires its own extracted balances.");
        var excludes=(request.ExcludedLines??[]).ToHashSet();
        if(excludes.Count>10_000||excludes.Any(x=>x is null||x.Page<=0||x.Line<=0))
            throw new InspectionException("Invalid excluded source lines.");
        var assigned=new HashSet<SourceLineRef>();
        var accounts=new List<NovoBancoAccount>();
        for(int i=0;i<sections.Count;i++)
        {
            ct.ThrowIfCancellationRequested();
            var section=sections[i];
            var extents=section.Slices.Select(p=>(p.Number,Start:p.LineOffset+1,End:p.LineOffset+LayoutLines.Group(p.Words).Count)).ToArray();
            var own=excludes.Where(e=>extents.Any(p=>p.Number==e.Page&&e.Line>=p.Start&&e.Line<=p.End)).ToArray();
            foreach(var e in own)assigned.Add(e);
            var result=Parse(new NovoBancoRequest(section.Slices,request.StatementYear,
                sections.Count==1?request.OpeningBalance:null,sections.Count==1?request.ClosingBalance:null,own),ct);
            accounts.Add(new NovoBancoAccount(i+1,section.Kind+" "+(i+1),result));
        }
        if(assigned.Count!=excludes.Count)throw new InspectionException("An excluded line is not present in the detected account tables.");
        var warnings=new List<string>();
        if(accounts.Count>1)warnings.Add("Integrated statement: accounts are kept separate. Debits and credits across accounts are not combined or treated as expenses; internal transfers can be matched after reviewed import into the ledger.");
        return new NovoBancoDocumentPreview(accounts,warnings);
    }

    private static string AccountIdentity(string heading)
    {
        var normalized=Fold(heading);
        var period=PeriodPattern().Match(normalized);
        if(period.Success)normalized=normalized[..period.Index].Trim();
        if(normalized.EndsWith(" DE",StringComparison.Ordinal))normalized=normalized[..^3].Trim();
        return normalized;
    }
    private static string AccountKind(string heading)
    {
        var text=Fold(heading);
        return text.Contains("POUPANCA",StringComparison.Ordinal)?"Savings account":
            Regex.IsMatch(text,@"\b(DO|ORDEM)\b",RegexOptions.CultureInvariant)?"Current account":"Account";
    }
    private static void Append(AccountSection section,SourcePage slice)
    {
        // Consecutive fragments for the same account on the same source page are contiguous.
        // Preserve the original page and line offset when joining them.
        if(section.Slices.Count>0&&section.Slices[^1].Number==slice.Number)
        {
            var previous=section.Slices[^1];
            section.Slices[^1]=previous with{Words=previous.Words.Concat(slice.Words).ToArray()};
        }
        else section.Slices.Add(slice);
    }

    public NovoBancoPreview Parse(NovoBancoRequest request, CancellationToken ct = default)
    {
        Validate(request);
        var pages = request.Pages.OrderBy(p=>p.Number).Select(p=>
        {
            ct.ThrowIfCancellationRequested();
            var lines=LayoutLines.Group(p.Words).Select((w,i)=>new Line(p.LineOffset+i+1,w.Average(x=>x.Y+x.Height/2),w,LayoutLines.Join(w))).ToArray();
            return new PageInfo(p,lines,FindHeader(p.Width,lines));
        }).ToArray();
        var headerPages=pages.Where(p=>p.Header is not null).ToArray();
        var periodPairs = headerPages.SelectMany(p=>p.Lines.Where(l=>l.Number<p.Header!.End)
            .SelectMany(l=>FindPeriods(l.Text))).Distinct().ToArray();
        var ambiguousPeriod=periodPairs.Length>1;
        DateOnly? periodStart=periodPairs.Length==1?periodPairs[0].Start:null;
        DateOnly? periodEnd=periodPairs.Length==1?periodPairs[0].End:null;
        var year=periodEnd?.Year??request.StatementYear;
        if(periodEnd.HasValue && request.StatementYear.HasValue && request.StatementYear.Value!=periodEnd.Value.Year)
            throw new InspectionException("The year entered does not match the statement period end year.");
        var enteredOpening=OptionalMoney(request.OpeningBalance,"Opening balance");
        var enteredClosing=OptionalMoney(request.ClosingBalance,"Closing accounting balance");
        decimal? opening=null,closing=null,lastObserved=null,printedDebits=null,printedCredits=null;
        string openingSource="Not found",closingSource="Not found";
        var warnings=new List<string>();
        var rows=new List<PreviewRow>();
        var layouts=new List<NovoBancoPage>();
        var excludes=(request.ExcludedLines??[]).ToHashSet();
        var seenExcludes=new HashSet<SourceLineRef>();
        if(excludes.Count>10_000||excludes.Any(x=>x is null||x.Page<=0||x.Line<=0))
            throw new InspectionException("Invalid excluded source lines.");
        bool tableSeen=false,forceIncomplete=ambiguousPeriod,forceMismatch=false,afterTotal=false;
        int totalRows=0;
        DateOnly? lastBooking=null;
        int firstHeader=headerPages.FirstOrDefault()?.Page.Number??int.MaxValue;
        if(ambiguousPeriod) warnings.Add("Different statement periods were found; this may contain multiple statements. Split them locally.");
        if(year is null) warnings.Add("No four-digit statement period found. Enter the statement end year to resolve two-digit dates.");
        if(headerPages.Length==0){forceIncomplete=true;warnings.Add("No recognised six-column Novo Banco movements header. Try the configurable parser or inspect the PDF text locally.");}
        foreach(var p in pages)
        {
            ct.ThrowIfCancellationRequested();
            if(p.Header is null)
            {
                bool suspicious=p.Page.Number>=firstHeader && p.Lines.Any(l=>DocumentHints.IsCandidateMovement(l.Text));
                layouts.Add(new NovoBancoPage(p.Page.Number,p.Page.Number<firstHeader?"Before movements / skipped":p.Page.Words.Count==0?"No text":suspicious?"Header missing / review":"Non-movement page / skipped",[]));
                if(suspicious){forceIncomplete=true;warnings.Add($"Page {p.Page.Number} has possible movement lines but no recognised header. No transactions were inferred from that page.");}
                foreach(var line in p.Lines)
                {
                    var src=new SourceLineRef(p.Page.Number,line.Number);
                    string status=suspicious&&DocumentHints.IsCandidateMovement(line.Text)?"Review":"Ignored";
                    if(excludes.Contains(src)){seenExcludes.Add(src);status="Excluded";}
                    rows.Add(NewRow(p.Page.Number,line,status,issues:status=="Review"?["Movement-like line on page with no recognised table header."]:status=="Excluded"?["Manually excluded."]:[]));
                }
                continue;
            }

            tableSeen=true;
            var mapping=p.Header.Columns;
            layouts.Add(new NovoBancoPage(p.Page.Number,"Movements header found",mapping));
            int? previousParsed=null;
            double priorY=0;
            foreach(var line in p.Lines)
            {
                ct.ThrowIfCancellationRequested();
                var src=new SourceLineRef(p.Page.Number,line.Number);
                if(excludes.Contains(src))
                {
                    seenExcludes.Add(src);
                    rows.Add(NewRow(p.Page.Number,line,"Excluded",issues:["Manually marked as a non-movement; verify against the statement."]));
                    previousParsed=null;
                    continue;
                }
                if(line.Number<=p.Header.End){rows.Add(NewRow(p.Page.Number,line,"Ignored"));previousParsed=null;continue;}

                var buckets=mapping.ToDictionary(c=>c.Field,_=>new List<PdfWord>());
                int outside=0;
                foreach(var word in line.Words)
                {
                    double x=word.X+word.Width/2;
                    var col=mapping.FirstOrDefault(c=>x>=c.From&&x<c.To);
                    if(col is null) outside++;else buckets[col.Field].Add(word);
                }
                string Cell(string field)=>string.Join(" ",buckets[field].Select(w=>w.Text)).Trim();
                var dateText=Cell("bookingDate");
                var valueText=Cell("valueDate");
                var description=Cell("description");
                var debitText=Cell("debit");
                var creditText=Cell("credit");
                var balanceText=Cell("balance");
                var label=Fold(description);
                var allLeft=Fold(string.Join(" ",new[]{dateText,valueText,description}.Where(x=>x.Length>0)));
                bool dateOk=Date(dateText,year,out var booking);
                // A wrapped text fragment can share the booking-date baseline and
                // land inside the first column. Allow one complete date at
                // the end of that cell, preceded by alphabetic words or a single
                // leading dash glyph. Do not search other columns.
                bool bookingRecovered=false;
                if(!dateOk && TryBookingDateWithPrefix(dateText,year,out booking))
                {
                    dateOk=true;
                    bookingRecovered=true;
                }
                bool hasDate=dateOk||DateShape().IsMatch(dateText);
                bool debitOk=OptionalAmount(debitText,out var debit);
                bool creditOk=OptionalAmount(creditText,out var credit);
                bool balanceOk=Money(balanceText,out var balance);
                bool blankMovementAmounts=debitOk&&creditOk&&debit==0&&credit==0;

                // Only the accounting (book/ledger) balance reconciles the account. Available and
                // authorised balances may differ and are never interpreted as movements.
                if (StartsLabel(label,allLeft,"SALDO DISPONIVEL")||StartsLabel(label,allLeft,"SALDO AUTORIZADO"))
                {
                    rows.Add(NewRow(p.Page.Number,line,blankMovementAmounts?"Ignored":"Review",description:description,issues:blankMovementAmounts?["Informational balance; not a banking movement."]:["Informational balance label overlaps a populated movement amount. Verify this row."]));
                    previousParsed=null;continue;
                }
                if(StartsLabel(label,allLeft,"SALDO ANTERIOR")||StartsLabel(label,allLeft,"SALDO TRANSPORTADO"))
                {
                    var issues=new List<string>();
                    if(!balanceOk||!blankMovementAmounts)issues.Add("Opening or carry-forward balance row is malformed.");
                    bool initial=opening is null&&lastObserved is null;
                    if(!initial&&balanceOk&&lastObserved.HasValue&&balance!=lastObserved.Value)
                    {issues.Add("Carry-forward balance differs from the preceding observed balance.");forceMismatch=true;}
                    if(initial)
                    {
                        if(balanceOk&&blankMovementAmounts){opening=balance;openingSource="SALDO ANTERIOR";lastObserved=balance;}
                    }
                    rows.Add(NewRow(p.Page.Number,line,issues.Count==0?(initial?"Opening":"Checkpoint"):"Review",
                        dateOk?booking:null,description:description,balance:balanceOk?balance:null,issues:issues));
                    previousParsed=null;continue;
                }
                if(StartsLabel(label,allLeft,"SALDO CONTABILISTICO")||StartsLabel(label,allLeft,"SALDO FINAL"))
                {
                    var issues=new List<string>();
                    if(!balanceOk||!blankMovementAmounts)issues.Add("Closing accounting balance is missing or malformed.");
                    if(closing.HasValue){issues.Add("More than one closing accounting balance. Check for multiple statements.");forceIncomplete=true;}
                    if(balanceOk&&blankMovementAmounts&&!closing.HasValue){closing=balance;closingSource=StartsLabel(label,allLeft,"SALDO CONTABILISTICO")?"SALDO CONTABILÍSTICO":"SALDO FINAL";}
                    rows.Add(NewRow(p.Page.Number,line,issues.Count==0?"Closing":"Review",dateOk?booking:null,description:description,balance:balanceOk?balance:null,issues:issues));
                    previousParsed=null;continue;
                }
                if(!hasDate&&IsTotal(label,allLeft))
                {
                    totalRows++;afterTotal=true;
                    var issues=new List<string>();
                    if(totalRows>1){issues.Add("Multiple TOTAL rows found; totals may be per page rather than per statement.");forceIncomplete=true;}
                    if(!debitOk||!creditOk||credit<0)issues.Add("Printed debit or credit total is invalid.");
                    if(debitText.Length==0||creditText.Length==0)issues.Add("Printed TOTAL row lacks a debit or credit total.");
                    if(balanceText.Length>0&&!balanceOk)issues.Add("Printed total-line balance is not valid.");
                    if(totalRows==1&&debitOk&&creditOk&&credit>=0)
                    {
                        printedDebits=debitText.Length>0?Math.Abs(debit):null;
                        printedCredits=creditText.Length>0?credit:null;
                        if(balanceOk&&!closing.HasValue){closing=balance;closingSource="TOTAL row";}
                    }
                    rows.Add(NewRow(p.Page.Number,line,issues.Count==0?"Totals":"Review",description:description,balance:balanceOk?balance:null,issues:issues));
                    previousParsed=null;continue;
                }

                bool candidate=dateOk||hasDate||DocumentHints.IsCandidateMovement(line.Text)
                    ||!afterTotal&&(debitText.Length>0&&Money(debitText,out _)||creditText.Length>0&&Money(creditText,out _));
                bool onlyDescription=description.Length>0&&buckets.Where(k=>k.Key!="description").All(k=>k.Value.Count==0)&&outside==0;
                var maxGap=Math.Clamp(line.Words.Average(w=>w.Height)*2.1,10,19);
                if(!candidate&&previousParsed.HasValue&&onlyDescription&&priorY-line.Y>0&&priorY-line.Y<=maxGap&&!afterTotal)
                {
                    var idx=previousParsed.Value;
                    var prior=rows[idx];
                    rows[idx]=prior with{Description=prior.Description+" "+description,SourceLines=prior.SourceLines.Append(src).ToArray()};
                    rows.Add(NewRow(p.Page.Number,line,"Continuation",description:description,issues:["Linked to immediately preceding movement; verify the wrapped text."]));
                    priorY=line.Y;continue;
                }
                if(!candidate)
                {
                    rows.Add(NewRow(p.Page.Number,line,"Ignored"));
                    previousParsed=null;continue;
                }

                var rowIssues=new List<string>();
                if(afterTotal){rowIssues.Add("Movement-like row occurs after TOTAL. Check for multiple statements or subtotals.");forceIncomplete=true;}
                if(!dateOk)rowIssues.Add("Booking date could not be resolved. Check the statement year and the detected header.");
                if(dateOk&&periodStart.HasValue&&periodEnd.HasValue&&(booking<periodStart||booking>periodEnd))
                    rowIssues.Add("Booking date is outside the printed statement period.");
                if(dateOk&&lastBooking.HasValue&&booking<lastBooking.Value)rowIssues.Add("Booking dates are not in expected ascending order.");
                if(description.Length==0)rowIssues.Add("Description missing.");
                DateOnly? valueDate=null;
                if(valueText.Length>0)
                {
                    if(Date(valueText,year,out var v))valueDate=v;
                    else rowIssues.Add("Value date cannot be resolved.");
                }
                else rowIssues.Add("Value date missing.");
                decimal? amount=null;
                if(!debitOk||!creditOk||credit<0||(debit!=0&&credit!=0)||(debit==0&&credit==0))
                    rowIssues.Add("Expected exactly one non-zero debit or credit amount.");
                else amount=credit-Math.Abs(debit);
                if(!balanceOk)rowIssues.Add("Running accounting balance missing or invalid.");
                var status=rowIssues.Count==0?"Parsed":"Review";
                if(bookingRecovered)
                {
                    // This is an informational review note, not a bypass of
                    // period, order, amount, balance or value-date validation.
                    rowIssues.Add("Booking date recovered from a single date after a prefix in its column. Verify the raw line and adjacent descriptions.");
                    const string recoveryWarning="A booking date was recovered from a date cell containing an extra prefix. Check the original row and adjacent descriptions.";
                    if(!warnings.Contains(recoveryWarning))warnings.Add(recoveryWarning);
                }
                rows.Add(NewRow(p.Page.Number,line,status,dateOk?booking:null,valueDate,description,amount,balanceOk?balance:null,rowIssues));
                previousParsed=status=="Parsed"?rows.Count-1:null;
                priorY=line.Y;
                if(status=="Parsed"){lastObserved=balance;lastBooking=booking;}
            }
        }
        if(seenExcludes.Count!=excludes.Count)throw new InspectionException("An excluded line is not present in the inspected document.");
        if(enteredOpening.HasValue)
        {
            if(opening.HasValue&&opening.Value!=enteredOpening.Value){forceMismatch=true;warnings.Add("Manually entered opening disagrees with SALDO ANTERIOR.");}
            else if(!opening.HasValue){opening=enteredOpening;openingSource="Manually entered";}
        }
        if(enteredClosing.HasValue)
        {
            if(closing.HasValue&&closing.Value!=enteredClosing.Value){forceMismatch=true;warnings.Add("Manually entered closing disagrees with the accounting balance printed in the statement.");}
            else if(!closing.HasValue){closing=enteredClosing;closingSource="Manually entered";}
        }
        var parsed=rows.Where(r=>r.Status=="Parsed").ToArray();
        var debits=parsed.Sum(r=>Math.Max(0,-r.Amount!.Value));
        var credits=parsed.Sum(r=>Math.Max(0,r.Amount!.Value));
        string totalsStatus=totalRows==0?"Not found":totalRows>1?"Ambiguous":!printedDebits.HasValue||!printedCredits.HasValue?"Incomplete":
            printedDebits.Value==debits&&printedCredits.Value==credits?"Matches":"Mismatch";
        bool canCorrect=!forceMismatch&&!forceIncomplete&&tableSeen&&year.HasValue&&totalRows==1&&printedDebits.HasValue&&printedCredits.HasValue&&openingSource=="SALDO ANTERIOR"&&(closingSource is "SALDO CONTABILÍSTICO" or "SALDO FINAL")&&pages.All(p=>p.Page.Words.Count>0);
        if(totalsStatus=="Mismatch"){forceMismatch=true;warnings.Add("Printed TOTAL debits or credits do not match parsed movements.");}
        if(totalsStatus is "Not found" or "Ambiguous" or "Incomplete"){forceIncomplete=true;warnings.Add("Expected one TOTAL row with separate debit and credit sums. Verify the final page or use the configurable parser for a variant.");}
        if(!tableSeen)forceIncomplete=true;
        if(closing is null)warnings.Add("Closing accounting balance not found. Enter it from SALDO CONTABILÍSTICO; do not use available or authorised balance.");
        if(opening is null)warnings.Add("Opening balance not found. Check SALDO ANTERIOR.");
        if(!year.HasValue)forceIncomplete=true;
        warnings.Add("Novo Banco header geometry and continuation linking are inferred locally; this format must be verified against your own statement.");
        // A successful sum is not proof of correct extraction: retain every source line in the browser.
        var preview=PreviewReconciliation.Summarize("Novo Banco","EUR","ascending",rows,opening,closing,
            pages.Count(p=>p.Page.Words.Count==0),excludes.Count,warnings,forceMismatch,forceIncomplete);
        return new NovoBancoPreview(preview,periodStart,periodEnd,year,openingSource,closingSource,
            new NovoBancoTotals(printedDebits,printedCredits,totalsStatus),layouts,parsed.LastOrDefault()?.BalanceAfter,canCorrect);
    }

    private static Header? FindHeader(double width,IReadOnlyList<Line> lines) => FindHeaders(width,lines).FirstOrDefault();
    private static IReadOnlyList<Header> FindHeaders(double width,IReadOnlyList<Line> lines)
    {
        var headers=new List<Header>();
        foreach(var line in lines)
        {
            var descWord=line.Words.FirstOrDefault(w=>Fold(w.Text)=="DESCRITIVO");
            if(descWord is null)continue;
            double y=descWord.Y+descWord.Height/2;
            var tokens=lines.Where(l=>Math.Abs(l.Y-y)<=16).SelectMany(l=>l.Words.Select(w=>new Token(w,l,Fold(w.Text)))).OrderBy(t=>t.X).ToArray();
            var desc=tokens.FirstOrDefault(t=>t.Text=="DESCRITIVO");
            var debit=tokens.FirstOrDefault(t=>t.Text=="DEBITO"&&desc is not null&&t.X>desc.X&&Math.Abs(t.Line.Y-y)<=8);
            var credit=tokens.FirstOrDefault(t=>t.Text=="CREDITO"&&debit is not null&&t.X>debit.X&&Math.Abs(t.Line.Y-y)<=8);
            var saldo=tokens.FirstOrDefault(t=>t.Text.StartsWith("SALDO",StringComparison.Ordinal)&&credit is not null&&t.X>credit.X&&Math.Abs(t.Line.Y-y)<=8);
            if(desc is null||debit is null||credit is null||saldo is null)continue;
            var dates=tokens.Where(t=>t.X<desc.X&&(t.Text=="DATA"||t.Text=="VALOR"||t.Text=="DATA VALOR"||t.Text=="DATAVALOR")).ToArray();
            var first=dates.FirstOrDefault(t=>t.Text=="DATA");
            if(first is null)continue;
            var second=dates.FirstOrDefault(t=>t.X-first.X>12);
            if(second is null)continue;
            var dateGap=second.X-first.X;
            var moneyGap=credit.X-debit.X;
            double b1=(first.X+second.X)/2,b2=second.X+dateGap/2,b3=debit.X-moneyGap/2,
                b4=(debit.X+credit.X)/2,b5=(credit.X+saldo.X)/2;
            if(!(0<b1&&b1<b2&&b2<desc.X&&desc.X<b3&&b3<b4&&b4<b5&&b5<width&&moneyGap>20))continue;
            // "Data Valor" may wrap onto two baselines. All identified header labels must precede data.
            var labels=tokens.Where(t=>t.Text is "DATA" or "VALOR" or "DATA VALOR" or "DATAVALOR" or "DESCRITIVO" or "DEBITO" or "CREDITO"||t==saldo).ToArray();
            var start=labels.Min(t=>t.Line.Number);
            var end=labels.Max(t=>t.Line.Number);
            headers.Add(new Header(start,end,[new("bookingDate",0,b1),new("valueDate",b1,b2),new("description",b2,b3),
                new("debit",b3,b4),new("credit",b4,b5),new("balance",b5,width+1)]));
        }
        return headers.OrderBy(h=>h.Start).ToArray();
    }
    private static IEnumerable<(DateOnly Start,DateOnly End)> FindPeriods(string s)
    {
        foreach(Match m in PeriodPattern().Matches(Fold(s)))
        {
            if(ConfigurableStatementParser.TryDate(m.Groups[1].Value,"dmy",null,out var a)
                &&ConfigurableStatementParser.TryDate(m.Groups[2].Value,"dmy",null,out var b)
                &&a<=b&&b.DayNumber-a.DayNumber<=370)yield return (a,b);
        }
    }
    private static bool Date(string input,int? year,out DateOnly date)=>
        ConfigurableStatementParser.TryDate(input,"dmy",null,out date)||ConfigurableStatementParser.TryDate(input,"dmy2",year,out date);
    private static bool TryBookingDateWithPrefix(string cell,int? year,out DateOnly date)
    {
        date=default;
        if(cell.Length>100)return false;
        // A PDF text fragment may leave exactly one hyphen/dash before the date.
        // Strip only that glyph; the entire remainder must be a strict date.
        // This rejects repeated dashes, numbers, another date and arbitrary text.
        var trimmed=cell.Trim();
        if(trimmed.Length>1&&(trimmed[0] is '-' or '–' or '—' or '−'))
        {
            var suffix=trimmed[1..].TrimStart();
            return suffix.Length>0&&char.IsAsciiDigit(suffix[0])&&Date(suffix,year,out date);
        }
        var tokens=trimmed.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        if(tokens.Length is <2 or >5)return false;
        // Otherwise the entire prefix must be alphabetic, with no possible second date,
        // amount, account number or other numeric token. The last token must
        // itself satisfy the existing strict date parser.
        if(tokens.Take(tokens.Length-1).Any(t=>t.Length>30||!t.All(char.IsLetter)))return false;
        return Date(tokens[^1],year,out date);
    }
    private static bool Money(string? input,out decimal amount)=>ConfigurableStatementParser.TryMoney(input,",","EUR",out amount);
    private static bool OptionalAmount(string input,out decimal amount)
    {amount=0;return string.IsNullOrWhiteSpace(input)||input.Trim() is "-" or "–" or "—"||Money(input,out amount);}
    private static decimal? OptionalMoney(string? input,string name)
    {if(string.IsNullOrWhiteSpace(input))return null;if(Money(input,out var a))return a;throw new InspectionException($"{name} is invalid. Use the Portuguese decimal comma.");}
    private static bool StartsLabel(string desc,string left,string target)=>desc==target||left==target||desc.StartsWith(target+" ",StringComparison.Ordinal)||left.EndsWith(" "+target,StringComparison.Ordinal);
    private static bool IsTotal(string desc,string left)=>desc is "TOTAL" or "TOTAIS" or "TOTAL MOVIMENTOS" or "TOTAL DOS MOVIMENTOS" or "TOTAL DE MOVIMENTOS"||left is "TOTAL" or "TOTAIS" or "TOTAL MOVIMENTOS" or "TOTAL DOS MOVIMENTOS" or "TOTAL DE MOVIMENTOS";
    private static string Fold(string s)
    {
        var normalized=s.Normalize(NormalizationForm.FormD);
        var folded=string.Concat(normalized.Where(c=>CharUnicodeInfo.GetUnicodeCategory(c)!=UnicodeCategory.NonSpacingMark)).Normalize(NormalizationForm.FormC).ToUpperInvariant();
        return Regex.Replace(folded.Trim(),@"\s+"," ");
    }
    private static PreviewRow NewRow(int page,Line line,string status,DateOnly? date=null,DateOnly? value=null,string description="",decimal? amount=null,decimal? balance=null,IReadOnlyList<string>? issues=null)=>
        new(page,line.Number,status,line.Text,date,value,description,amount,balance,issues??[],[new(page,line.Number)]);
    private static void Validate(NovoBancoRequest request)
    {
        if(request.Pages is null||request.Pages.Count is <1 or >PdfInspector.MaxPages||request.StatementYear is <1900 or >2100)
            throw new InspectionException("Supply 1–100 extracted pages and an optional valid statement year.");
        if(request.Pages.Any(p=>p is null||p.Words is null||p.Number<=0||!double.IsFinite(p.Width)||!double.IsFinite(p.Height)||p.Width<=0||p.Height<=0)
            ||request.Pages.Select(p=>p.Number).Distinct().Count()!=request.Pages.Count||request.Pages.Sum(p=>(long)p.Words.Count)>60_000)
            throw new InspectionException("Invalid extracted pages or word count.");
        if(request.Pages.SelectMany(p=>p.Words).Any(w=>w is null||w.Text is null||w.Text.Length>10_000||!double.IsFinite(w.X)||!double.IsFinite(w.Y)||!double.IsFinite(w.Width)||!double.IsFinite(w.Height)||w.Width<0||w.Height<0)
            ||request.Pages.SelectMany(p=>p.Words).Sum(w=>(long)w.Text.Length)>500_000)
            throw new InspectionException("Invalid extracted word geometry or excessive text.");
    }
    [GeneratedRegex(@"\b(\d{1,2}[./-]\d{1,2}[./-]\d{4})\s+(?:A|ATE|-)\s+(\d{1,2}[./-]\d{1,2}[./-]\d{4})\b",RegexOptions.CultureInvariant)]
    private static partial Regex PeriodPattern();
    [GeneratedRegex(@"^\s*\d{1,2}[./-]\d{1,2}",RegexOptions.CultureInvariant)]
    private static partial Regex DateShape();
}
