namespace FinLab.Core;

internal static class PreviewReconciliation
{
    internal static StatementPreview Summarize(string bank, string currency, string order,
        List<PreviewRow> rows, decimal? opening, decimal? closing, int noTextPages, int excludedCount,
        IEnumerable<string>? additionalWarnings = null, bool forceMismatch = false, bool forceIncomplete = false)
    {
        var parsedIndices = rows.Select((r,i)=>(r,i)).Where(x=>x.r.Status=="Parsed").Select(x=>x.i).ToList();
        if (order == "descending") parsedIndices.Reverse();
        var creditTotal = parsedIndices.Sum(i => Math.Max(rows[i].Amount!.Value, 0));
        var debitTotal = parsedIndices.Sum(i => Math.Max(-rows[i].Amount!.Value, 0));
        var net = creditTotal - debitTotal;
        decimal? computedClosing = opening.HasValue ? opening.Value + net : null;
        decimal? difference = computedClosing.HasValue && closing.HasValue ? computedClosing.Value - closing.Value : null;
        decimal? running = opening;
        int checkedBalances = 0, mismatches = 0;
        foreach (var i in parsedIndices)
        {
            var row = rows[i];
            if (running.HasValue) running += row.Amount!.Value;
            if (row.BalanceAfter.HasValue)
            {
                if (running.HasValue)
                {
                    checkedBalances++;
                    var match = running.Value == row.BalanceAfter.Value;
                    if (!match) mismatches++;
                    rows[i] = row with { RunningCheck = match ? "Matches" : "Mismatch" };
                }
                // Compare subsequent balances to the observed balance, so one mismatch does not cascade.
                running = row.BalanceAfter;
            }
        }
        var unresolved = rows.Count(r => r.Status == "Review");
        var noText = noTextPages;
        var balanceStatus = difference.HasValue && difference != 0 || mismatches > 0 ? "Mismatch"
            : unresolved > 0 || noText > 0 || parsedIndices.Count == 0 ? "Incomplete"
            : difference.HasValue ? "Matches" : checkedBalances > 0 ? "Partial" : "Not checked";
        if (forceMismatch) balanceStatus = "Mismatch";
        else if (forceIncomplete && balanceStatus != "Mismatch") balanceStatus = "Incomplete";
        var warnings = new List<string> {
            "Preview only: independent of your ledger. Compare all rows, including ignored lines, with the original statement.",
            "One two-decimal currency per document. Transfer and expense categories are not yet inferred."
        };
        if (unresolved > 0) warnings.Add($"{unresolved} line(s) require review; totals include only parsed rows.");
        if (excludedCount > 0) warnings.Add($"{excludedCount} source line(s) explicitly excluded by the user; verify that they are not movements.");
        if (noText > 0) warnings.Add($"{noText} page(s) contain no extractable text. Recover the unreadable pages with local OCR or alternate extraction.");
        if (rows.Any(r=>r.Status=="Continuation")) warnings.Add("Merged continuation rows are heuristic; verify the combined descriptions.");
        if (!opening.HasValue || !closing.HasValue) warnings.Add("Both opening and closing balances from the original statement are needed for an end-to-end arithmetic check.");
        if (balanceStatus == "Matches") warnings.Add("The supplied balances reconcile arithmetically; this does not prove that extraction is complete or that the balances were entered correctly.");
        if (mismatches > 0) warnings.Add("Running balance mismatch(s) detected. Check row order, signs, missing rows and column boundaries.");
        if (additionalWarnings is not null) warnings.AddRange(additionalWarnings);
        if (parsedIndices.Count==0) warnings.Add("No valid movements extracted. Review the date, amount and column settings.");
        return new StatementPreview(bank, currency, parsedIndices.Count, unresolved,
            rows.Count(r=>r.Status=="Ignored"), rows.Count(r=>r.Status=="Continuation"), excludedCount, noText,
            creditTotal, debitTotal, net, new BalancePreview(opening, closing, computedClosing, difference,
                balanceStatus, checkedBalances, mismatches), rows, warnings);
    }

}
