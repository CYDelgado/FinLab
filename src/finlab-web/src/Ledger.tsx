import {useEffect,useState} from 'react';

type Account={id:string;name:string;bank:string;currency:string;statementCount:number;movementCount:number};
type Statement={id:string;periodStart:string;periodEnd:string;openingMinor:number;closingMinor:number;debitMinor:number;creditMinor:number;movementCount:number;importedAt:string};
type Movement={importId:string;sequence:number;bookingDate:string;valueDate:string;description:string;amountMinor:number;balanceMinor:number;sourcePage:number;sourceLine:number;transferPairId?:string|null;categoryLabel?:string|null;invoiceId?:string|null};
type Detail={account:Account;statements:Statement[];movements:Movement[];offset:number;pageSize:number};
type Receipt={accountId:string;importId:string;movementCount:number;alreadyImported:boolean;autoCategorisedCount?:number};
const money=(minor:number)=>new Intl.NumberFormat('en-IE',{style:'currency',currency:'EUR'}).format(minor/100);

async function api<T>(url:string,init?:RequestInit):Promise<T>{
  const r=await fetch(url,{...init,cache:'no-store'});
  if(!r.ok){const err=await r.json().catch(()=>null);throw new Error(err?.error||'The local ledger request failed.');}
  return (r.status===204?undefined:await r.json()) as T;
}

export function LedgerImportPanel({token,accountIndex,accountLabel,eligible,balanceOnly=false,verified,onOpenLedger,onOpenCategories}:{
  token:string|null|undefined;accountIndex:number;accountLabel:string;eligible:boolean;balanceOnly?:boolean;verified:boolean;onOpenLedger:(id:string)=>void;onOpenCategories?:()=>void
}){
  const [accounts,setAccounts]=useState<Account[]>([]);
  const [choice,setChoice]=useState('');
  const [alias,setAlias]=useState('');
  const [loading,setLoading]=useState(true);
  const [busy,setBusy]=useState(false);
  const [error,setError]=useState('');
  const [receipt,setReceipt]=useState<Receipt|null>(null);
  useEffect(()=>{
    let active=true;
    api<Account[]>('/api/ledger/accounts').then(a=>{if(active)setAccounts(a);})
      .catch(e=>{if(active)setError((e as Error).message);}).finally(()=>{if(active)setLoading(false);});
    return()=>{active=false;};
  },[]);
  const aliasExists=choice==='new'&&accounts.some(a=>a.name.normalize('NFKC').toUpperCase()===alias.trim().normalize('NFKC').toUpperCase());
  const name=choice==='new'?(aliasExists?'':alias.trim()):accounts.find(a=>a.id===choice)?.name||'';
  async function save(){
    if(!token||!eligible||!verified||!name||busy||loading)return;
    if(!window.confirm('Save this reviewed account to the local unencrypted SQLite ledger as "'+name+'"? Use the same alias for future statements of this account.'))return;
    setBusy(true);setError('');setReceipt(null);
    try{
      const data=await api<Receipt>('/api/ledger/import',{method:'POST',headers:{'Content-Type':'application/json'},
        body:JSON.stringify({reviewToken:token,accountIndex,accountName:name,confirmed:true})});
      setReceipt(data);
    }catch(e){setError((e as Error).message);}finally{setBusy(false);}
  }
  return <section className="panel parser-panel ledger-import">
    <div className="section-title"><h3>4. Save to local ledger</h3><p>Import {accountLabel} only. Use a stable alias for the same real account in future statements, not its account number.</p></div>
    {!eligible&&<div className="notice warning">{balanceOnly?'Import is blocked until the printed period, opening, page carry, running and final accounting balances reconcile.':'Import is blocked until the printed statement period, opening and accounting closing balances, debit and credit totals, and each movement balance reconcile.'}</div>}
    {!token&&<div className="notice warning">The current server inspection is required. Inspect the PDF and preview the movements again.</div>}
    <div className="config-grid ledger-alias-grid">
      <label>Ledger account<select value={choice} disabled={loading||busy} onChange={e=>{setChoice(e.target.value);setReceipt(null);setError('');}}>
        <option value="">{loading?'Loading accounts…':'Select an account'}</option>
        {accounts.map(a=><option key={a.id} value={a.id}>{a.name}</option>)}
        <option value="new">Create a new account alias</option>
      </select></label>
      {choice==='new'&&<label>New alias<input type="text" maxLength={60} value={alias} disabled={busy} placeholder="e.g. Main current account" onChange={e=>{setAlias(e.target.value);setReceipt(null);}}/></label>}
    </div>
    {aliasExists&&<div className="notice warning">This alias already exists. Select that account from the list instead.</div>}
    <p className="privacy-foot">Reviewed dates, descriptions, amounts and balances will be saved in Data/ledger.db on this computer. The database is not encrypted. The original PDF and raw extracted lines are not stored in it.</p>
    <div className="actions">
      <button className="button primary" disabled={!eligible||!verified||!token||!name||busy||loading||!!receipt} onClick={()=>void save()}>{busy?'Saving…':'Import reviewed account'}</button>
      {receipt&&<button className="button secondary" onClick={()=>onOpenLedger(receipt.accountId)}>Open ledger</button>}{receipt&&onOpenCategories&&<button className="button primary" onClick={onOpenCategories}>Categorise movements</button>}
    </div>
    {!verified&&<p className="privacy-foot">Mark the movements visually reviewed in step 3 before importing.</p>}
    {error&&<div className="notice error" role="alert">{error}</div>}
    {receipt&&<div className="notice ledger-success" role="status">{receipt.alreadyImported?'This exact statement account is already imported; nothing was duplicated.':receipt.movementCount+' reviewed movements saved to the local ledger.'+(receipt.autoCategorisedCount?' '+receipt.autoCategorisedCount+' categorised using remembered merchants.':'')}</div>}
  </section>;
}

export default function LedgerView({initialAccountId}:{initialAccountId:string|null}){
  const [accounts,setAccounts]=useState<Account[]>([]);
  const [accountId,setAccountId]=useState(initialAccountId||'');
  const [detail,setDetail]=useState<Detail|null>(null);
  const [offset,setOffset]=useState(0);
  const [refresh,setRefresh]=useState(0);
  const [loading,setLoading]=useState(true);
  const [detailLoading,setDetailLoading]=useState(false);
  const [error,setError]=useState('');
  const [detailError,setDetailError]=useState('');
  const [removing,setRemoving]=useState<string|null>(null);
  const [notice,setNotice]=useState('');
  useEffect(()=>{
    let active=true;setLoading(true);setError('');
    api<Account[]>('/api/ledger/accounts').then(a=>{
      if(!active)return;setAccounts(a);setAccountId(old=>a.some(x=>x.id===old)?old:a[0]?.id||'');
    }).catch(e=>{if(active)setError((e as Error).message);}).finally(()=>{if(active)setLoading(false);});
    return()=>{active=false;};
  },[refresh]);
  useEffect(()=>{
    let active=true;setDetail(null);setDetailError('');
    if(!accountId){setDetailLoading(false);return;}
    setDetailLoading(true);
    api<Detail>('/api/ledger/accounts/'+encodeURIComponent(accountId)+'?offset='+offset)
      .then(d=>{if(active)setDetail(d);}).catch(e=>{if(active)setDetailError((e as Error).message);}).finally(()=>{if(active)setDetailLoading(false);});
    return()=>{active=false;};
  },[accountId,offset,refresh]);
  async function remove(s:Statement){
    if(removing||!window.confirm('Remove this statement and all '+s.movementCount+' associated movements from the local ledger? Associated transfer, category and invoice links will be removed; other accounts’ movements remain. The original PDF and inspection history will not be deleted.'))return;
    setRemoving(s.id);setDetailError('');setNotice('');
    try{await api<void>('/api/ledger/imports/'+encodeURIComponent(s.id),{method:'DELETE'});setOffset(0);setRefresh(r=>r+1);setNotice('Statement and its movements removed from the ledger.');}
    catch(e){setDetailError((e as Error).message);}finally{setRemoving(null);}
  }
  const labels=new Map(detail?.statements.map(s=>[s.id,s.periodStart+' – '+s.periodEnd])||[]);
  return <div className="ledger-view">
    <header className="page-header"><div><h1>Local ledger</h1><p>Reviewed EUR statement imports, kept separately by account.</p></div><button className="button secondary" disabled={loading||detailLoading||!!removing} onClick={()=>{setOffset(0);setRefresh(r=>r+1);}}>Refresh</button></header>
    {error&&<div className="notice error" role="alert">{error}</div>}
    {notice&&<div className="notice ledger-success" role="status">{notice}</div>}
    <section className="panel parser-panel"><div className="section-title"><h2>Accounts</h2><p>Choose an account to see its imported statements and movements. Confirmed internal transfers are marked. Amounts and balances remain those printed in the statements, not spending totals.</p></div>
      {loading&&accounts.length===0?<p>Loading local accounts…</p>:accounts.length===0?<div className="table-empty">No reviewed account imports yet. Use PDF Inspector to review and import a reconciled statement.</div>:<div className="account-tabs">{accounts.map(a=><button key={a.id} className={'account-tab '+(a.id===accountId?'selected':'')} onClick={()=>{setAccountId(a.id);setOffset(0);setNotice('');}}><strong>{a.name}</strong><span>{a.bank} · {a.currency}</span><span>{a.statementCount} statements · {a.movementCount} movements</span></button>)}</div>}
    </section>
    {detailError&&<div className="notice error" role="alert">{detailError}</div>}
    {detailLoading&&<div className="panel busy" role="status">Loading account ledger…</div>}
    {detail&&<>
      <section className="panel viewer"><div className="viewer-head"><div><h2>Imported statements · {detail.account.name}</h2><p>Latest {detail.statements.length} of {detail.account.statementCount} imported statements. Gaps are possible; these are not consolidated balances.</p></div></div>
        <div className="table-scroll ledger-table"><table><thead><tr><th>Period</th><th>Opening</th><th>Closing</th><th>Debits</th><th>Credits</th><th>Movements</th><th>Action</th></tr></thead><tbody>
          {detail.statements.map(s=><tr key={s.id}><td>{s.periodStart}<br/><small>to {s.periodEnd}</small></td><td>{money(s.openingMinor)}</td><td>{money(s.closingMinor)}</td><td>{money(s.debitMinor)}</td><td>{money(s.creditMinor)}</td><td>{s.movementCount}</td><td><button className="button secondary" disabled={!!removing} onClick={()=>void remove(s)}>{removing===s.id?'Removing…':'Remove import'}</button></td></tr>)}
        </tbody></table>{detail.statements.length===0&&<div className="table-empty">No statement imports for this account.</div>}</div>
      </section>
      <section className="panel viewer"><div className="viewer-head"><div><h2>Movements</h2><p>Newest booking dates first · running balances are the printed balances from their source statements.</p></div><span className="pill neutral">{detail.account.movementCount} stored</span></div>
        <div className="table-scroll ledger-table ledger-movements"><table><thead><tr><th>Booking / value date</th><th>Description</th><th>Amount</th><th>Balance</th><th>Source</th></tr></thead><tbody>{detail.movements.map(m=><tr key={m.importId+':'+m.sequence}><td>{m.bookingDate}<br/><small>{m.valueDate||"—"}</small></td><td>{m.description}{m.transferPairId?<div className="transfer-match-status"><span className="pill good">Internal transfer</span></div>:<>{m.categoryLabel&&<div className="transfer-match-status"><span className="pill neutral">{m.categoryLabel}</span></div>}{m.invoiceId&&<div className="transfer-match-status"><span className="pill neutral">Invoice linked</span></div>}</>}</td><td className={m.amountMinor<0?'negative':'positive'}>{money(m.amountMinor)}</td><td>{money(m.balanceMinor)}</td><td><small>{labels.get(m.importId)||'Older statement'}<br/>P{m.sourcePage} · L{m.sourceLine}</small></td></tr>)}</tbody></table>{detail.movements.length===0&&<div className="table-empty">No imported movements.</div>}</div>
        <div className="page-controls"><span>{detail.movements.length===0?0:detail.offset+1}–{detail.offset+detail.movements.length} of {detail.account.movementCount}</span><button className="button secondary" disabled={offset===0||!!removing} onClick={()=>setOffset(o=>Math.max(0,o-detail.pageSize))}>Previous</button><button className="button secondary" disabled={offset+detail.pageSize>=detail.account.movementCount||!!removing} onClick={()=>setOffset(o=>o+detail.pageSize)}>Next</button></div>
      </section>
    </>}
    <p className="privacy-foot">The local ledger database contains private financial descriptions and amounts. Keep it outside shared or cloud-synced folders and back it up securely while FinLab is stopped. Neither the original PDFs nor raw extracted lines are retained in the ledger.</p>
  </div>;
}
