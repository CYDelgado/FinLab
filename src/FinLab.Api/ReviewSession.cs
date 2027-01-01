using FinLab.Core;

namespace FinLab.Api;

// One local workstation, one current inspection and one current preview.
// No PDF bytes, extracted text, or preview tokens are written to disk by this class.
public sealed class ReviewSession
{
    private InspectionReport? _inspection;
    private NovoBancoDocumentPreview? _preview;
    private string? _token;
    private DateTimeOffset _issued;

    // All callers are serialized by the API gate.
    public void Clear(){_inspection=null;InvalidatePreview();}
    public void InvalidatePreview(){_preview=null;_token=null;}
    public void Remember(InspectionReport report){Clear();_inspection=report;}

    public IReadOnlyList<SourcePage> Source(string hash)
    {
        if(_inspection is null||!StringComparer.OrdinalIgnoreCase.Equals(hash,_inspection.Sha256))
            throw new InspectionException("This inspection is no longer active. Re-inspect the original PDF.");
        if(_inspection.Pages.Any(p=>p.TextStatus is "unusable-text" or "no-text"))
            throw new InspectionException("Recover unreadable pages before creating a ledger-ready preview.");
        return _inspection.Pages.Select(p=>new SourcePage(p.Number,p.Width,p.Height,p.Words)).ToArray();
    }
    public InspectionReport InvoiceSource(string hash)
    {
        _=Source(hash);
        return _inspection!;
    }
    public string Publish(string hash,NovoBancoDocumentPreview preview)
    {
        _=Source(hash);
        _preview=preview;
        _issued=DateTimeOffset.UtcNow;
        return _token=Guid.NewGuid().ToString("N");
    }
    public NovoBancoDocumentPreview Correct(CorrectMovementRequest input)
    {
        var (hash,account)=Get(input.ReviewToken,input.AccountIndex);
        var corrected=StatementCorrection.Apply(account,input);
        var document=_preview! with{Accounts=_preview.Accounts.Select(a=>a.Index==corrected.Index?corrected:a).ToArray()};
        return document with{ReviewToken=Publish(hash,document)};
    }
    public (string Hash,NovoBancoAccount Account) Get(string? token,int index)
    {
        if(_inspection is null||_preview is null||_token is null||token!=_token||DateTimeOffset.UtcNow-_issued>TimeSpan.FromHours(1))
            throw new InspectionException("Preview has expired or changed. Preview the statement again and review it before importing.");
        var account=_preview.Accounts.SingleOrDefault(a=>a.Index==index);
        if(account is null)throw new InspectionException("Select an account from the current preview.");
        return (_inspection.Sha256,account);
    }
}
