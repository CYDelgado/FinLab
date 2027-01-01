import {useEffect,useState} from 'react';
import {financeApi,jsonPost,euro,movementKey} from './Finance';
import type {FinanceMovement} from './Finance';
import type {Report} from './main';
import {cents} from './Planning';

type Draft={supplier:string|null;invoiceDate:string|null;total:string|null;totalCandidates:string[]};
type InvoiceRecord={id:string;supplier:string;reference:string;invoiceDate:string;totalMinor:number;importId:string|null;sequence:number|null;accountName:string|null;bookingDate:string|null;description:string|null;paidMinor:number;allocations:{importId:string;sequence:number;accountName:string;bookingDate:string;description:string;allocatedMinor:number}[]};
type InvoicePage={invoices:InvoiceRecord[];offset:number;more:boolean};
type Candidates={invoiceId:string;remainingMinor:number;payments:{movement:FinanceMovement;availableMinor:number}[];more:boolean};

export function InvoiceReview({report,onOpen}:{report:Report;onOpen:()=>void}){
  const [open,setOpen]=useState(report.documentHint==='Invoice');
  const [supplier,setSupplier]=useState(''),[reference,setReference]=useState(''),[date,setDate]=useState(''),[total,setTotal]=useState('');
  const [draft,setDraft]=useState<Draft|null>(null),[checked,setChecked]=useState(false),[busy,setBusy]=useState(false),[saved,setSaved]=useState(false),[error,setError]=useState('');
  async function suggest(){
    setBusy(true);setError('');setChecked(false);
    try{const d=await financeApi<Draft>('/api/invoice-draft?hash='+encodeURIComponent(report.sha256));setDraft(d);if(d.invoiceDate)setDate(d.invoiceDate);if(d.total)setTotal(d.total);}
    catch(e){setError((e as Error).message);}finally{setBusy(false);}
  }
  async function save(){
    if(!checked||busy||saved)return;
    if(!window.confirm('Save these reviewed EUR invoice details locally? The PDF and full extracted text will not be saved in the ledger.'))return;
    setBusy(true);setError('');
    try{await financeApi<{id:string}>('/api/invoices',jsonPost({sourceHash:report.sha256,supplier,reference,invoiceDate:date,total,confirmed:true}));setSaved(true);}
    catch(e){setError((e as Error).message);}finally{setBusy(false);}
  }
  return <section className="panel parser-panel invoice-review">
    <div className="report-head"><div><h2>Invoice review</h2><p>Save verified invoice details and find the corresponding bank payment.</p></div><button className="button secondary" onClick={()=>setOpen(o=>!o)}>{open?'Collapse':'Review as invoice'}</button></div>
    {open&&<>
      <div className="actions"><button className="button secondary" disabled={busy||saved} onClick={()=>void suggest()}>{busy?'Working…':'Suggest invoice date and total'}</button></div>
      {draft&&<div className="notice warning">Check suggested fields against the original. {draft.totalCandidates.length>1?'Several total labels were found; enter the correct invoice total manually.':draft.total?'A labelled total was detected.':'No reliable total was detected; enter it manually.'} Supplier and reference must be verified manually.</div>}
      <div className="config-grid invoice-fields">
        <label>Supplier<input value={supplier} maxLength={160} disabled={busy||saved} onChange={e=>{setSupplier(e.target.value);setChecked(false);}}/></label>
        <label>Invoice reference (optional)<input value={reference} maxLength={120} disabled={busy||saved} onChange={e=>{setReference(e.target.value);setChecked(false);}}/></label>
        <label>Invoice date<input type="date" value={date} disabled={busy||saved} onChange={e=>{setDate(e.target.value);setChecked(false);}}/></label>
        <label>Total including tax · EUR<input type="text" inputMode="decimal" placeholder="49,75" value={total} disabled={busy||saved} onChange={e=>{setTotal(e.target.value);setChecked(false);}}/></label>
      </div>
      <label className="checkbox merge-check"><input type="checkbox" checked={checked} disabled={busy||saved} onChange={e=>setChecked(e.target.checked)}/>I checked the original PDF, supplier, reference, date, EUR currency and total.</label>
      <div className="actions"><button className="button primary" disabled={busy||saved||!checked||!supplier.trim()||!date||!/^\d+([.,]\d{1,2})?$/.test(total)||Number(total.replace(',','.'))<=0} onClick={()=>void save()}>Save invoice</button>{saved&&<button className="button secondary" onClick={onOpen}>Open invoices</button>}</div>
      {error&&<div role="alert" className="notice error">{error}</div>}{saved&&<div role="status" className="notice ledger-success">Invoice saved. It will not be counted separately as a bank expense.</div>}
    </>}
  </section>;
}
export default function Invoices({onInspect}:{onInspect:()=>void}){
  const [data,setData]=useState<InvoicePage|null>(null),[offset,setOffset]=useState(0),[refresh,setRefresh]=useState(0),[busy,setBusy]=useState(false),[loading,setLoading]=useState(true),[error,setError]=useState(''),[notice,setNotice]=useState('');
  const [candidates,setCandidates]=useState<Candidates|null>(null),[candidateOffset,setCandidateOffset]=useState(0),[amounts,setAmounts]=useState<Record<string,string>>({});
  useEffect(()=>{
    let active=true;setData(null);setLoading(true);setError('');
    financeApi<InvoicePage>('/api/invoices?offset='+offset).then(d=>{if(active)setData(d);}).catch(e=>{if(active)setError((e as Error).message);}).finally(()=>{if(active)setLoading(false);});
    return()=>{active=false;};
  },[offset,refresh]);
  async function find(v:InvoiceRecord,page=0){
    setBusy(true);setError('');setCandidates(null);setAmounts({});
    try{setCandidates(await financeApi<Candidates>('/api/invoices/'+v.id+'/allocations?offset='+page));setCandidateOffset(page);}
    catch(e){setError((e as Error).message);}finally{setBusy(false);}
  }
  async function link(v:InvoiceRecord,m:FinanceMovement,available:number,value:string){
    const amount=cents(value);if(!amount||Number(amount)>available||Number(amount)>v.totalMinor-v.paidMinor||busy)return;
    if(!window.confirm('Allocate '+euro(amount)+' of this payment to '+v.supplier+'? This does not create an expense.'))return;
    setBusy(true);setError('');setNotice('');
    try{await financeApi<void>('/api/invoices/allocate',jsonPost({invoiceId:v.id,movement:movementKey(m),amountMinor:amount,confirmed:true}));setCandidates(null);setRefresh(r=>r+1);setNotice('Payment allocation saved.');}
    catch(e){setError((e as Error).message);}finally{setBusy(false);}
  }
  async function remove(v:InvoiceRecord,onlyLink:boolean){
    if(!window.confirm(onlyLink?'Undo all allocations for this invoice? The bank movements and invoice remain.':'Delete this stored invoice and all its payment allocations? The bank movement and original PDF remain.'))return;
    setBusy(true);setError('');setNotice('');
    try{await financeApi<void>('/api/invoices/'+v.id+'?onlyLink='+onlyLink,{method:'DELETE'});setCandidates(null);setOffset(0);setRefresh(r=>r+1);setNotice(onlyLink?'Payment link removed.':'Invoice record removed.');}
    catch(e){setError((e as Error).message);}finally{setBusy(false);}
  }
  return <div className="ledger-view">
    <header className="page-header"><div><h1>Invoices</h1><p>Review supporting documents and reconcile them with existing bank movements.</p></div><button className="button primary" onClick={onInspect}>Inspect invoice PDF</button></header>
    {error&&<div className="notice error" role="alert">{error}</div>}{notice&&<div className="notice ledger-success" role="status">{notice}</div>}
    <div className="notice warning">Choose PDFs from a local folder (including downloaded email or Drive invoices). Allocate outgoing EUR payments within 30 days of an invoice. One payment can cover multiple invoices and one invoice can have multiple payments. Refunds and currency conversions are not supported.</div>
    {loading&&<div className="panel busy" role="status">Loading invoices…</div>}
    {data&&<section className="panel viewer"><div className="viewer-head"><div><h2>Reviewed invoices</h2><p>Invoice records do not increase spending totals.</p></div></div>
      <div className="table-scroll ledger-table invoice-table"><table><thead><tr><th>Invoice date / supplier</th><th>Reference</th><th>Total</th><th>Payment</th><th>Action</th></tr></thead><tbody>
        {data.invoices.map(v=><tr key={v.id}><td><strong>{v.supplier}</strong><br/><small>{v.invoiceDate}</small></td><td>{v.reference||'—'}</td><td>{euro(v.totalMinor)}</td><td><span className={'pill '+(v.paidMinor===v.totalMinor?'good':'neutral')}>{v.paidMinor===v.totalMinor?'Paid':v.paidMinor>0?'Partial':'Unmatched'}</span><div>{euro(v.paidMinor)} allocated · {euro(v.totalMinor-v.paidMinor)} outstanding</div>{v.allocations.map(a=><div key={a.importId+':'+a.sequence}><small>{a.accountName} · {a.bookingDate} · {euro(a.allocatedMinor)} · {a.description}</small></div>)}</td><td><div className="invoice-actions">{v.paidMinor<v.totalMinor&&<button className="button primary" disabled={busy} onClick={()=>void find(v)}>Find payment</button>}{v.paidMinor>0&&<button className="button secondary" disabled={busy} onClick={()=>void remove(v,true)}>Undo allocations</button>}<button className="button secondary" disabled={busy} onClick={()=>void remove(v,false)}>Remove</button></div></td></tr>)}
      </tbody></table>{data.invoices.length===0&&<div className="table-empty">No saved invoices. Inspect a PDF and review its invoice details first.</div>}</div>
      <div className="page-controls"><span>{data.invoices.length?data.offset+1:0}–{data.offset+data.invoices.length}</span><button className="button secondary" disabled={busy||offset===0} onClick={()=>{setOffset(o=>Math.max(0,o-50));setCandidates(null);}}>Previous</button><button className="button secondary" disabled={busy||!data.more} onClick={()=>{setOffset(o=>o+50);setCandidates(null);}}>Next</button></div>
    </section>}
    {candidates&&data&&(()=>{const v=data.invoices.find(x=>x.id===candidates.invoiceId);if(!v)return null;return <section className="panel viewer"><div className="viewer-head"><div><h2>Possible payments · {v.supplier}</h2><p>{euro(candidates.remainingMinor)} outstanding. Verify the actual payment and allocation amount.</p></div><button className="button secondary" onClick={()=>setCandidates(null)}>Close</button></div><div className="table-scroll ledger-table"><table><thead><tr><th>Date / account</th><th>Description</th><th>Payment</th><th>Unallocated</th><th>Allocate EUR</th><th></th></tr></thead><tbody>{candidates.payments.map(({movement:m,availableMinor})=>{const key=m.importId+':'+m.sequence;const maximum=Math.min(availableMinor,candidates.remainingMinor);const value=amounts[key]??(maximum/100).toFixed(2);const amount=cents(value);return <tr key={key}><td>{m.bookingDate}<br/>{m.accountName}</td><td>{m.description}</td><td>{euro(-m.amountMinor)}</td><td>{euro(availableMinor)}</td><td><input aria-label="Allocation EUR" inputMode="decimal" value={value} onChange={e=>setAmounts(a=>({...a,[key]:e.target.value}))}/></td><td><button className="button primary" disabled={busy||!amount||Number(amount)>maximum} onClick={()=>void link(v,m,availableMinor,value)}>Confirm allocation</button></td></tr>;})}</tbody></table>{candidates.payments.length===0&&<div className="table-empty">No eligible payment found. Import the relevant statement or check the invoice details.</div>}</div><div className="page-controls"><button className="button secondary" disabled={busy||candidateOffset===0} onClick={()=>void find(v,Math.max(0,candidateOffset-50))}>Previous</button><button className="button secondary" disabled={busy||!candidates.more} onClick={()=>void find(v,candidateOffset+50)}>Next</button></div></section>;})()}
    <p className="privacy-foot">Only reviewed invoice metadata and links are retained locally. No original PDF, raw item list or cloud connection is stored.</p>
  </div>;
}
