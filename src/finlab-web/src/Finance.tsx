import {useEffect,useState} from 'react';
import {CategoryOptions,DraftCategory,initialDraft,rowKey,selectedAssignments} from './CategoryReview';
import type {Draft} from './CategoryReview';
import {CategoryManager} from './CategoryManager';
import type {NewCategory} from './CategoryManager';

export type FinanceMovement={importId:string;sequence:number;accountName:string;bank:string;bookingDate:string;description:string;amountMinor:number;categoryId:string|null;transferId:string|null;invoiceId:string|null;merchantLabel?:string|null;canRemember?:boolean;suggestedCategoryId?:string|null;suggestionSource?:'merchant-rule'|'remembered'|null;aiEligible?:boolean};
export type Category={id:string;label:string;kind:'debit'|'credit';groupId?:string;groupLabel?:string;custom?:boolean};
export type CategoryGroup={id:string;label:string;kind:'debit'|'credit'};
type CategoryTotal={id:string|null;label:string;kind:string;minor:string;count:number};
type Monthly={month:string;outflowMinor:string;inflowMinor:string;netMinor:string;transferOutMinor:string;transferInMinor:string;uncategorisedOutMinor:string;uncategorisedInMinor:string;movementCount:number;uncategorisedCount:number;transferMovementCount:number;matchedInvoiceCount:number;categories:CategoryTotal[];movements:FinanceMovement[];offset:number;more:boolean};
type MerchantRule={key:string;kind:string;merchant:string;categoryId:string};
type AiState={enabled:boolean;model:string|null};
export async function financeApi<T>(url:string,init?:RequestInit):Promise<T>{
  const r=await fetch(url,{...init,cache:'no-store'});
  if(!r.ok){const e=await r.json().catch(()=>null);throw new Error(e?.error||'The local request failed.');}
  return (r.status===204?undefined:await r.json()) as T;
}
export function jsonPost(value:unknown):RequestInit{return {method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(value)};}
export function euro(minor:string|number){
  const s=String(minor),negative=s.startsWith('-'),n=(negative?s.slice(1):s).padStart(3,'0');
  return (negative?'−':'')+'€'+n.slice(0,-2).replace(/\B(?=(\d{3})+(?!\d))/g,',')+'.'+n.slice(-2);
}
export const movementKey=(m:FinanceMovement)=>({importId:m.importId,sequence:m.sequence});
const key=rowKey;
function CategoryBars({rows,total,title}:{rows:CategoryTotal[];total:string;title:string}){
  return <section className="panel parser-panel category-breakdown"><div className="section-title"><h2>{title}</h2><p>{euro(total)} in imported movements</p></div>
    {rows.length===0?<p className="table-empty">No movements in this direction.</p>:rows.map(c=>{
      const pct=Number(total)>0?Number(c.minor)/Number(total)*100:0;
      return <div className="category-bar-row" key={c.id||'unassigned'}><div><strong>{c.label}</strong><span>{euro(c.minor)} <small> · {pct.toFixed(1)}%</small></span></div><div className="bar-track"><div style={{width:Math.min(100,pct)+'%'}} className={c.id?'bar-fill':'bar-fill uncategorised'}/></div></div>;
    })}
  </section>;
}
export default function Finance({categoriesOnly=false,onOpenCategories}:{categoriesOnly?:boolean;onOpenCategories?:()=>void}){
  const [months,setMonths]=useState<string[]>([]),[month,setMonth]=useState('');
  const [categories,setCategories]=useState<Category[]>([]),[ai,setAi]=useState<AiState>({enabled:false,model:null});
  const [groups,setGroups]=useState<CategoryGroup[]>([]),[showManage,setShowManage]=useState(false);
  const [data,setData]=useState<Monthly|null>(null),[offset,setOffset]=useState(0),[filter,setFilter]=useState(categoriesOnly),[refresh,setRefresh]=useState(0);
  const [loading,setLoading]=useState(true),[busy,setBusy]=useState(false),[error,setError]=useState(''),[notice,setNotice]=useState('');
  const [drafts,setDrafts]=useState<Record<string,Draft>>({});
  const [rules,setRules]=useState<MerchantRule[]>([]),[showRules,setShowRules]=useState(false);
  const [aiProgress,setAiProgress]=useState('');
  const [suggestion,setSuggestion]=useState<{key:string;categoryId:string;model:string}|null>(null);
  useEffect(()=>{
    let active=true;
    Promise.all([financeApi<string[]>('/api/finance/months'),financeApi<Category[]>('/api/finance/categories'),financeApi<AiState>('/api/finance/ai'),financeApi<CategoryGroup[]>('/api/finance/category-groups')]).then(([m,c,a,g])=>{
      if(!active)return;setMonths(m);setMonth(m[0]||'');setCategories(c);setAi(a);setGroups(g);if(!m.length)setLoading(false);
    }).catch(e=>{if(active){setLoading(false);setError((e as Error).message);}});
    return()=>{active=false;};
  },[]);
  useEffect(()=>{
    if(!categoriesOnly)return;
    let active=true;
    financeApi<MerchantRule[]>('/api/finance/merchant-rules').then(r=>{if(active)setRules(r);}).catch(e=>{if(active)setError((e as Error).message);});
    return()=>{active=false;};
  },[categoriesOnly,refresh]);
  useEffect(()=>{
    if(!month)return;
    let active=true;setData(null);setDrafts({});setSuggestion(null);setLoading(true);setError('');
    financeApi<Monthly>('/api/finance/month?month='+encodeURIComponent(month)+'&offset='+offset+'&unassigned='+filter)
      .then(d=>{if(active)setData(d);}).catch(e=>{if(active)setError((e as Error).message);}).finally(()=>{if(active)setLoading(false);});
    return()=>{active=false;};
  },[month,offset,filter,refresh]);
  async function assign(m:FinanceMovement,categoryId:string|null,remember=false){
    if(busy)return;
    setBusy(true);setError('');setNotice('');
    try{await financeApi<void>('/api/finance/category',jsonPost({movement:movementKey(m),categoryId,remember}));setSuggestion(null);setNotice(remember?'Category saved and merchant remembered for future imports.':categoryId?'Category saved.':'Category cleared.');setRefresh(n=>n+1);if(filter)setOffset(0);}
    catch(e){setError((e as Error).message);}finally{setBusy(false);}
  }
  async function ask(m:FinanceMovement){
    if(busy||!ai.enabled||m.aiEligible===false||!window.confirm('Ask the configured local Ollama model to suggest a category from a shortened, identifier-reduced description and debit/credit direction? No amount, date, invoice or account alias is sent. The result will not be saved automatically.'))return;
    setBusy(true);setError('');setNotice('');setSuggestion(null);
    try{const r=await financeApi<{categoryId:string;model:string}>('/api/finance/ai',jsonPost({movement:movementKey(m),confirmed:true}));if(categoriesOnly&&!m.categoryId)setDrafts(old=>({...old,[key(m)]:{categoryId:r.categoryId,selected:true,remember:false,source:'ai'}}));else setSuggestion({key:key(m),...r});}
    catch(e){setError((e as Error).message);}finally{setBusy(false);}
  }
  const reviewable=data?.movements.filter(m=>!m.categoryId&&!m.transferId)||[];
  const selected=selectedAssignments(reviewable,drafts);
  const proposed=reviewable.filter(m=>(drafts[key(m)]||initialDraft(m)).categoryId);
  const aiUnknown=reviewable.filter(m=>m.aiEligible===true&&!(drafts[key(m)]||initialDraft(m)).categoryId).slice(0,5);
  function updateDraft(m:FinanceMovement,d:Draft){setDrafts(old=>({...old,[key(m)]:d}));}
  function selectProposed(checked:boolean){setDrafts(old=>{const next={...old};for(const m of proposed)next[key(m)]={...(old[key(m)]||initialDraft(m)),selected:checked};return next;});}
  async function approve(){
    if(busy||!selected.length)return;
    const rememberCount=selected.filter(x=>x.remember).length;
    if(!window.confirm('Save '+selected.length+' selected categories?'+(rememberCount?' Remember the '+rememberCount+' selected merchant classifications and automatically apply matching rules to future imports.':'')+' No statement amounts or descriptions will change.'))return;
    setBusy(true);setError('');setNotice('');
    try{const receipt=await financeApi<{saved:number;remembered:number}>('/api/finance/categories/bulk',jsonPost({assignments:selected,confirmed:true}));
      setNotice(receipt.saved+' categories saved'+(receipt.remembered?' · '+receipt.remembered+' merchant rules remembered':'')+'.');setOffset(0);setRefresh(n=>n+1);}
    catch(e){setError((e as Error).message);}finally{setBusy(false);}
  }
  async function askUnknown(){
    if(busy||!ai.enabled||!aiUnknown.length||!window.confirm('Ask the local Ollama model about the next '+aiUnknown.length+' uncategorised descriptions on this page? Only shortened, identifier-reduced descriptions and direction are sent to the local model. Suggestions are not saved.'))return;
    setBusy(true);setError('');setNotice('');let done=0;
    try{for(const m of aiUnknown){setAiProgress('Local AI · '+(done+1)+' of '+aiUnknown.length);const r=await financeApi<{categoryId:string;model:string}>('/api/finance/ai',jsonPost({movement:movementKey(m),confirmed:true}));
      setDrafts(old=>({...old,[key(m)]:{categoryId:r.categoryId,selected:true,remember:false,source:'ai'}}));done++;}
      setNotice(done+' local AI suggestions ready for review.');}
    catch(e){setError((e as Error).message+' '+done+' earlier suggestions remain available.');}finally{setAiProgress('');setBusy(false);}
  }
  async function forget(rule:MerchantRule){
    if(busy||!window.confirm('Forget the remembered rule for '+rule.merchant+'? Previously saved categories are not changed.'))return;
    setBusy(true);setError('');setNotice('');
    try{await financeApi<void>('/api/finance/merchant-rules/'+encodeURIComponent(rule.kind)+'/'+encodeURIComponent(rule.key),{method:'DELETE'});setNotice('Merchant rule forgotten.');setRefresh(n=>n+1);}
    catch(e){setError((e as Error).message);}finally{setBusy(false);}
  }
  async function createCategory(request:NewCategory){
    if(busy)return false;setBusy(true);setError('');setNotice('');
    try{const item=await financeApi<Category>('/api/finance/categories',jsonPost(request));setCategories(old=>[...old,item]);setNotice('Category added: '+item.label+'. Available immediately in the movement category list.');return true;}
    catch(e){setError((e as Error).message);return false;}finally{setBusy(false);}
  }
  async function renameCategory(id:string,label:string){
    if(busy)return false;setBusy(true);setError('');setNotice('');
    try{const item=await financeApi<Category>('/api/finance/categories/'+encodeURIComponent(id),{...jsonPost({label}),method:'PUT'});setCategories(old=>old.map(c=>c.id===id?item:c));setNotice('Category renamed to '+item.label+'. Existing classifications are preserved.');return true;}
    catch(e){setError((e as Error).message);return false;}finally{setBusy(false);}
  }
  async function removeCategory(id:string){
    if(busy||!window.confirm('Remove this custom category? Only unused categories can be removed.'))return false;
    setBusy(true);setError('');setNotice('');
    try{await financeApi<void>('/api/finance/categories/'+encodeURIComponent(id),{method:'DELETE'});setCategories(old=>old.filter(c=>c.id!==id));
      setDrafts(old=>Object.fromEntries(Object.entries(old).filter(([,d])=>d.categoryId!==id)));setSuggestion(old=>old?.categoryId===id?null:old);setNotice('Unused category removed.');return true;}
    catch(e){setError((e as Error).message);return false;}finally{setBusy(false);}
  }
  return <div className="ledger-view">
    <header className="page-header"><div><h1>{categoriesOnly?'Categorise movements':'Monthly overview'}</h1><p>{categoriesOnly?'Classify imported bank movements. Transfers stay separate.':'Understand where money went across the imported EUR accounts.'}</p></div>
      <label className="month-picker">Month<select disabled={busy||!months.length} value={month} onChange={e=>{setMonth(e.target.value);setOffset(0);setSuggestion(null);}}>{!months.length&&<option value="">No imported months</option>}{months.map(m=><option key={m} value={m}>{new Date(m+'-01T12:00:00').toLocaleDateString('en-GB',{month:'long',year:'numeric'})}</option>)}</select></label>
    </header>
    {error&&<div className="notice error" role="alert">{error}</div>}
    {notice&&<div className="notice ledger-success" role="status">{notice}</div>}
    {categoriesOnly&&<div className="category-manager-links"><button className="button secondary" disabled={busy||!groups.length} onClick={()=>setShowManage(v=>!v)}>{showManage?'Hide category manager':'Manage categories'}</button><small>{categories.length} categories available · add your own when needed</small></div>}
    {categoriesOnly&&showManage&&<CategoryManager categories={categories} groups={groups} busy={busy} onCreate={createCategory} onRename={renameCategory} onRemove={removeCategory}/>}
    {loading&&<div className="panel busy" role="status">Loading local finance data…</div>}
    {!loading&&!month&&<div className="notice warning">Import reviewed EUR statements before viewing or categorising movements.</div>}
    {data&&<>
      <div className="metrics finance-metrics">
        <div className="metric"><label>Money out · excl. linked transfers</label><strong>{euro(data.outflowMinor)}</strong><small>{euro(data.uncategorisedOutMinor)} uncategorised</small></div>
        <div className="metric"><label>Money in · excl. linked transfers</label><strong className="positive">{euro(data.inflowMinor)}</strong><small>{euro(data.uncategorisedInMinor)} uncategorised</small></div>
        <div className="metric"><label>Net external movement</label><strong>{euro(data.netMinor)}</strong><small>Based on imported movements</small></div>
        <div className="metric"><label>Uncategorised</label><strong>{data.uncategorisedCount}</strong><small>{data.matchedInvoiceCount} payments with linked invoices</small></div>
      </div>
      {!categoriesOnly&&onOpenCategories&&data.uncategorisedCount>0&&<div className="notice category-callout"><div><strong>{data.uncategorisedCount} movements need a category</strong><p>Review merchant suggestions in one place to complete your spending breakdown.</p></div><button className="button primary" onClick={onOpenCategories}>Review categories</button></div>}
      {!categoriesOnly&&<div className="finance-breakdowns">
        <CategoryBars title="Where money went" rows={data.categories.filter(c=>c.kind==='debit')} total={data.outflowMinor}/>
        <CategoryBars title="Where money came from" rows={data.categories.filter(c=>c.kind==='credit')} total={data.inflowMinor}/>
      </div>}
      <div className="panel parser-panel transfer-summary"><div className="section-title"><h2>Confirmed internal transfers excluded</h2><p>{data.transferMovementCount} transfer movements in this booking month. A pair can span two months.</p></div><div className="transfer-controls"><div className="transfer-stat"><small>Transfer money out</small><strong>{euro(data.transferOutMinor)}</strong></div><div className="transfer-stat"><small>Transfer money in</small><strong>{euro(data.transferInMinor)}</strong></div></div></div>
      <section className="panel viewer"><div className="viewer-head"><div><h2>{categoriesOnly?'Review categories':'Monthly movements'}</h2><p>{data.movementCount} imported movements in this month. {ai.enabled?'Local AI available: '+ai.model:'Local AI disabled; merchant rules and manual categories are available.'}</p></div>
        <label className="checkbox"><input type="checkbox" checked={filter} disabled={busy} onChange={e=>{setFilter(e.target.checked);setOffset(0);setSuggestion(null);}}/> Uncategorised only</label></div>
        {categoriesOnly&&<div className="category-review-toolbar"><div><strong>{proposed.length} suggestions on this page</strong><small>{selected.length} selected · nothing is saved until you approve</small></div><div className="actions"><button className="button secondary" disabled={busy||!proposed.length} onClick={()=>selectProposed(selected.length!==proposed.length)}>{proposed.length>0&&selected.length===proposed.length?'Clear selection':'Select suggestions'}</button>{ai.enabled&&<button className="button secondary" disabled={busy||!aiUnknown.length} onClick={()=>void askUnknown()}>{aiProgress||'Suggest with local AI ('+aiUnknown.length+')'}</button>}<button className="button primary" disabled={busy||!selected.length} onClick={()=>void approve()}>Approve selected ({selected.length})</button></div></div>}
        <div className="table-scroll ledger-table finance-table"><table><thead><tr>{categoriesOnly&&<th>Approve</th>}<th>Date / account</th><th>Description</th><th>Amount</th><th>Category</th><th>Local AI</th></tr></thead><tbody>
          {data.movements.map(m=>{const d=drafts[key(m)]||initialDraft(m);const review=categoriesOnly&&!m.categoryId&&!m.transferId;return <tr key={key(m)}>
            {categoriesOnly&&<td>{review&&<input type="checkbox" aria-label={'Approve category for '+m.description} checked={d.selected&&!!d.categoryId} disabled={busy||!d.categoryId} onChange={e=>updateDraft(m,{...d,selected:e.target.checked})}/>}</td>}
            <td>{m.bookingDate}<br/><small>{m.accountName} · {m.bank}</small></td><td>{m.description}{m.invoiceId&&<div className="transfer-match-status"><span className="pill neutral">Invoice linked</span></div>}</td><td className={m.amountMinor<0?'negative':'positive'}>{euro(m.amountMinor)}</td>
            <td>{m.transferId?<span className="pill good">Internal transfer</span>:review?<DraftCategory movement={m} draft={d} categories={categories} busy={busy} onChange={draft=>updateDraft(m,draft)}/>:<div className="category-draft"><select aria-label={'Category for '+m.bookingDate+' '+m.description} disabled={busy} value={m.categoryId||''} onChange={e=>void assign(m,e.target.value||null)}><option value="">Uncategorised</option><CategoryOptions categories={categories} kind={m.amountMinor<0?'debit':'credit'}/></select>{categoriesOnly&&m.categoryId&&m.canRemember&&<button className="button secondary" disabled={busy} onClick={()=>{if(window.confirm('Remember '+m.merchantLabel+' as '+categories.find(c=>c.id===m.categoryId)?.label+' for matching future imports?'))void assign(m,m.categoryId,true);}}>Remember merchant</button>}</div>}</td>
            <td>{!m.transferId&&m.aiEligible!==false&&ai.enabled&&<>{suggestion?.key===key(m)?<div className="ai-suggestion"><small>Suggested: {categories.find(c=>c.id===suggestion.categoryId)?.label}</small><button className="button primary" disabled={busy} onClick={()=>void assign(m,suggestion.categoryId)}>Accept</button><button className="button secondary" onClick={()=>setSuggestion(null)}>Dismiss</button></div>:<button className="button secondary" disabled={busy} onClick={()=>void ask(m)}>{busy?'Working…':'Suggest'}</button>}</>}{!m.transferId&&m.aiEligible===false&&<small>Manual review</small>}</td></tr>;})}
        </tbody></table>{!data.movements.length&&<div className="table-empty">No movements match this filter.</div>}</div>
        <div className="page-controls"><span>{data.movements.length?data.offset+1:0}–{data.offset+data.movements.length}</span><button className="button secondary" disabled={busy||offset===0} onClick={()=>setOffset(o=>Math.max(0,o-50))}>Previous</button><button className="button secondary" disabled={busy||!data.more} onClick={()=>setOffset(o=>o+50)}>Next</button></div>
      </section>
      {categoriesOnly&&<section className="panel parser-panel"><div className="section-title category-rule-title"><div><h2>Remembered merchants ({rules.length})</h2><p>Rules you explicitly approved apply automatically to matching future imports. Removing a rule does not change saved categories.</p></div><button className="button secondary" disabled={busy} onClick={()=>setShowRules(v=>!v)}>{showRules?'Hide rules':'Show rules'}</button></div>{showRules&&<div className="table-scroll"><table><thead><tr><th>Merchant</th><th>Category</th><th>Action</th></tr></thead><tbody>{rules.map(r=><tr key={r.kind+':'+r.key}><td>{r.merchant}</td><td>{categories.find(c=>c.id===r.categoryId)?.label||r.categoryId}</td><td><button className="button secondary" disabled={busy} onClick={()=>void forget(r)}>Forget</button></td></tr>)}</tbody></table>{!rules.length&&<div className="table-empty">No remembered merchants yet.</div>}</div>}</section>}
      <div className="notice warning">Amounts reflect imported data only, not complete account coverage. Unconfirmed transfers may still appear as money in or out. Invoices are supporting records and never added to these cash-flow totals.</div>
    </>}
  </div>;
}
