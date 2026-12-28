export type ReviewMode = 'activo' | 'novo' | 'generic';
export type ReviewActionRow = {
  status: string;
  bookingDate: string | null;
  valueDate: string | null;
  amount: number | null;
  balanceAfter: number | null;
  issues: string[];
  canExclude?: boolean;
};

// The parser owns exclusion eligibility. Older/cached response contracts may not
// expose canExclude; its specific server-generated fragment message is a
// compatibility signal, never raw PDF text. The API independently validates the
// original source line on every exclusion and import.
const fragmentIssue = 'Possible non-movement text fragment. Check the original PDF; mark as not a movement only if verified.';
const excludedIssue = 'Manually confirmed as a non-movement fragment; original text retained.';

export function canResolveRow(mode: ReviewMode, row: ReviewActionRow): boolean {
  if (mode !== 'activo') return ['Parsed', 'Review', 'Excluded'].includes(row.status);
  if (row.status !== 'Review' && row.status !== 'Excluded') return false;
  if (row.bookingDate != null || row.valueDate != null || row.amount != null || row.balanceAfter != null) return false;
  const expectedIssue = row.status === 'Review' ? fragmentIssue : excludedIssue;
  return row.canExclude === true || row.issues.includes(expectedIssue);
}

export function RowReviewAction<T extends ReviewActionRow>({mode, row, busy, onResolve}: {
  mode: ReviewMode; row: T; busy: boolean; onResolve: (row: T) => void;
}) {
  if (!canResolveRow(mode, row)) {
    return row.status === 'Review' ? <small className="row-issue">Correct extraction</small> : null;
  }
  return <button type="button" className="button secondary" disabled={busy}
    onClick={() => onResolve(row)}>
    {row.status === 'Excluded' ? 'Restore' : mode === 'activo' ? 'Not a movement fragment' : 'Not a movement'}
  </button>;
}
