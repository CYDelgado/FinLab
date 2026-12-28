import {useEffect,useState} from 'react';

type Movement={importId:string;sequence:number;accountId:string;accountName:string;currency:string;bookingDate:string;valueDate:string;description:string;amountMinor:number;sourcePage:number;sourceLine:number};
type Pair={debit:Movement;credit:Movement;gapDays:number};
type Candidate=Pair&{debitOptions:number;creditOptions:number};
type Confirmed=Pair&{id:string;windowDays:number;confirmedAt:string};
type Overview={windowDays:number;pageSize:number;suggestionOffset:number;confirmedOffset:number;moreSuggestions:boolean;moreConfirmed:boolean;confirmedCount:number;confirmedMinor:string;suggestions:Candidate[];confirmed:Confirmed[]};
const money=(minor:number)=>new Intl.NumberFormat('en-IE',{style:'currency',currency:'EUR'}).format(minor/100);
const totalMoney=(minor:string)=>'€'+minor.padStart(3,'0').slice(0,-2).replace(/\B(?=(\d{3})+(?!\d))/g,',')+'.'+minor.padStart(3,'0').slice(-2);
const key=(m:Movement)=>({importId:m.importId,sequence:m.sequence});
async function api<T>(url:string,init?:RequestInit):Promise<T>{
  const r=await fetch(url,{...init,cache:'no-store'});
  if(!r.ok){const err=await r.json().catch(()=>null);throw new Error(err?.error||'The local transfer request failed.');}
  return (r.status===204?undefined:await r.json()) as T;
}
function MovementCell({m}:{m:Movement}){
  return <div className="transfer-movement"><strong>{m.accountName}</strong><span className={m.amountMinor<0?'negative':'positive'}>{money(m.amountMinor)}</span><div>{m.description}</div><small>{m.bookingDate} · P{m.sourcePage} L{m.sourceLine}</small></div>;
}
function Gap({days}:{days:number}){return <span>{days===0?'Same day':days===1?'1 day':days+' days'}</span>;}
export default function Transfers(){
  const [days,setDays]=useState(3);
  const [suggestionOffset,setSuggestionOffset]=useState(0);
  const [confirmedOffset,setConfirmedOffset]=useState(0);
  const [refresh,setRefresh]=useState(0);
  const [data,setData]=useState<Overview|null>(null);
  const [loading,setLoading]=useState(true);
  const [busy,setBusy]=useState(false);
  const [error,setError]=useState('');
  const [notice,setNotice]=useState('');
  useEffect(()=>{
    let active=true;setLoading(true);setData(null);setError('');
    api<Overview>('/api/transfers?windowDays='+days+'&suggestionOffset='+suggestionOffset+'&confirmedOffset='+confirmedOffset)
      .then(d=>{if(active)setData(d);}).catch(e=>{if(active)setError((e as Error).message);}).finally(()=>{if(active)setLoading(false);});
    return()=>{active=false;};
  },[days,suggestionOffset,confirmedOffset,refresh]);
  function reload(){setData(null);setLoading(true);setSuggestionOffset(0);setConfirmedOffset(0);setRefresh(r=>r+1);}
  async function confirm(p:Candidate){
    if(busy||loading||!data||data.windowDays!==days)return;
    const ambiguous=p.debitOptions>1||p.creditOptions>1;
    if(!window.confirm((ambiguous?'There are multiple possible matches. Verify that these are the correct counterparts.\n\n':'')+'Confirm '+money(p.credit.amountMinor)+' from "'+p.debit.accountName+'" to "'+p.credit.accountName+'" as a transfer between your own accounts? Both original movements will remain unchanged.'))return;
    setBusy(true);setError('');setNotice('');
    try{
      const receipt=await api<{id:string;alreadyConfirmed:boolean}>('/api/transfers/confirm',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({debit:key(p.debit),credit:key(p.credit),windowDays:days,confirmed:true})});
      setNotice(receipt.alreadyConfirmed?'This transfer was already linked.':'Transfer confirmed. Both ledger movements are now linked.');reload();
    }catch(e){setError((e as Error).message);}finally{setBusy(false);}
  }
  async function undo(p:Confirmed){
    if(busy||loading||!window.confirm('Undo this transfer match? Both bank movements will remain in the local ledger.'))return;
    setBusy(true);setError('');setNotice('');
    try{await api<void>('/api/transfers/'+encodeURIComponent(p.id),{method:'DELETE'});setNotice('Transfer link removed. Both original movements remain.');reload();}
    catch(e){setError((e as Error).message);}finally{setBusy(false);}
  }
  const disabled=busy||loading;
  function page(change:()=>void){setData(null);setLoading(true);change();}
  return <div className="ledger-view">
    <header className="page-header"><div><h1>Internal transfers</h1><p>Identify movements between your own accounts without counting the same money twice.</p></div><button className="button secondary" disabled={disabled} onClick={reload}>Refresh</button></header>
    {error&&<div className="notice error" role="alert">{error}</div>}
    {notice&&<div className="notice ledger-success" role="status">{notice}</div>}
    <section className="panel parser-panel">
      <div className="section-title"><h2>Matching rules</h2><p>Exact opposite amounts in the same currency, on different accounts, within your selected booking-date window.</p></div>
      <div className="transfer-controls">
        <label>Maximum date difference<select disabled={disabled} value={days} onChange={e=>{setData(null);setLoading(true);setDays(Number(e.target.value));setSuggestionOffset(0);}}>
          {Array.from({length:8},(_,n)=><option key={n} value={n}>{n===0?'Same day only':n===1?'1 calendar day':n+' calendar days'}</option>)}
        </select></label>
        <div className="transfer-stat"><small>Confirmed pairs</small><strong>{data?data.confirmedCount:'—'}</strong></div>
        <div className="transfer-stat"><small>Confirmed value · counted once</small><strong>{data?totalMoney(data.confirmedMinor):'—'}</strong></div>
      </div>
      <p className="privacy-foot">Suggestions are not proof of an internal transfer. Compare both descriptions and confirm only genuine transfers between accounts you own. Fees, currency conversions and missing counterparts are not matched automatically.</p>
    </section>
    {loading&&<div className="panel busy" role="status">Finding transfer matches…</div>}
    {data&&<>
      <section className="panel viewer">
        <div className="viewer-head"><div><h2>Suggested matches</h2><p>Unlinked movements only. Multiple candidates for either movement are flagged for extra review.</p></div></div>
        <div className="table-scroll ledger-table transfer-table"><table><thead><tr><th>Money out</th><th>Money in</th><th>Date gap / review</th><th>Action</th></tr></thead><tbody>
          {data.suggestions.map(p=><tr key={p.debit.importId+':'+p.debit.sequence+'/'+p.credit.importId+':'+p.credit.sequence}>
            <td><MovementCell m={p.debit}/></td><td><MovementCell m={p.credit}/></td>
            <td><Gap days={p.gapDays}/><div className="transfer-match-status">{p.debitOptions>1||p.creditOptions>1?<><span className="transfer-ambiguous">Multiple possibilities</span><small>{p.debitOptions} for debit · {p.creditOptions} for credit</small></>:<span className="pill neutral">One candidate each</span>}</div></td>
            <td><button className="button primary" disabled={disabled} onClick={()=>void confirm(p)}>Confirm pair</button></td>
          </tr>)}
        </tbody></table>{data.suggestions.length===0&&<div className="table-empty">No unmatched pairs on this page. Import statements for both accounts or adjust the date window.</div>}</div>
        <div className="page-controls"><span>{data.suggestions.length?data.suggestionOffset+1:0}–{data.suggestionOffset+data.suggestions.length} suggestions{data.moreSuggestions?' · more available':''}</span><button className="button secondary" disabled={disabled||suggestionOffset===0} onClick={()=>page(()=>setSuggestionOffset(o=>Math.max(0,o-data.pageSize)))}>Previous</button><button className="button secondary" disabled={disabled||!data.moreSuggestions} onClick={()=>page(()=>setSuggestionOffset(o=>o+data.pageSize))}>Next</button></div>
      </section>
      <section className="panel viewer">
        <div className="viewer-head"><div><h2>Confirmed transfers</h2><p>Each linked pair is counted once. Changing the matching window does not change confirmed links.</p></div><span className="pill neutral">{data.confirmedCount} linked</span></div>
        <div className="table-scroll ledger-table transfer-table"><table><thead><tr><th>Money out</th><th>Money in</th><th>Date gap</th><th>Action</th></tr></thead><tbody>
          {data.confirmed.map(p=><tr key={p.id}><td><MovementCell m={p.debit}/></td><td><MovementCell m={p.credit}/></td><td><Gap days={p.gapDays}/><div className="transfer-match-status"><span className="pill good">Confirmed</span></div></td><td><button className="button secondary" disabled={disabled} onClick={()=>void undo(p)}>Undo link</button></td></tr>)}
        </tbody></table>{data.confirmed.length===0&&<div className="table-empty">No confirmed transfers on this page.</div>}</div>
        <div className="page-controls"><span>{data.confirmed.length?data.confirmedOffset+1:0}–{data.confirmedOffset+data.confirmed.length} of {data.confirmedCount}</span><button className="button secondary" disabled={disabled||confirmedOffset===0} onClick={()=>page(()=>setConfirmedOffset(o=>Math.max(0,o-data.pageSize)))}>Previous</button><button className="button secondary" disabled={disabled||!data.moreConfirmed} onClick={()=>page(()=>setConfirmedOffset(o=>o+data.pageSize))}>Next</button></div>
      </section>
    </>}
    <p className="privacy-foot">Matching is local and deterministic. No AI or external service is involved. Confirming or undoing a pair never alters original statement amounts or balances. Confirmed links are excluded from the monthly external cash-flow summary.</p>
  </div>;
}
