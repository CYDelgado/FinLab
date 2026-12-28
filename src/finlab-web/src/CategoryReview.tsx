import type {FinanceMovement,Category} from './Finance';

export type Draft={categoryId:string;selected:boolean;remember:boolean;source:'merchant-rule'|'remembered'|'ai'|'manual'|''};
export const rowKey=(m:FinanceMovement)=>m.importId+':'+m.sequence;
export const initialDraft=(m:FinanceMovement):Draft=>({categoryId:m.suggestedCategoryId||'',selected:!!m.suggestedCategoryId&&!m.categoryId&&!m.transferId,
  remember:false,source:m.suggestionSource||''});
export function selectedAssignments(movements:FinanceMovement[],drafts:Record<string,Draft>){
  return movements.filter(m=>!m.categoryId&&!m.transferId).flatMap(m=>{
    const d=drafts[rowKey(m)]||initialDraft(m);
    return d.selected&&d.categoryId?[{movement:{importId:m.importId,sequence:m.sequence},categoryId:d.categoryId,remember:d.remember&&m.canRemember===true}]:[];
  });
}
export function CategoryOptions({categories,kind}:{categories:Category[];kind:'debit'|'credit'}){
  const groups=new Map<string,Category[]>();
  for(const category of categories.filter(c=>c.kind===kind)){
    const group=category.groupLabel||'General';const groupCategories=groups.get(group)||[];groupCategories.push(category);groups.set(group,groupCategories);
  }
  return <>{[...groups.entries()].sort(([a],[b])=>a.localeCompare(b)).map(([label,items])=><optgroup key={label} label={label}>{items.sort((a,b)=>a.label.localeCompare(b.label)).map(c=><option key={c.id} value={c.id}>{c.label}</option>)}</optgroup>)}</>;
}
export function DraftCategory({movement:m,draft:d,categories,busy,onChange}:{movement:FinanceMovement;draft:Draft;categories:Category[];busy:boolean;onChange:(draft:Draft)=>void}){
  const source=d.source==='merchant-rule'?'Merchant match':d.source==='remembered'?'Remembered merchant':d.source==='ai'?'Local AI':d.source==='manual'?'Manual selection':'';
  return <div className="category-draft">
    <select aria-label={'Proposed category for '+m.bookingDate+' '+m.description} disabled={busy} value={d.categoryId} onChange={e=>onChange({categoryId:e.target.value,selected:!!e.target.value,remember:false,source:'manual'})}>
      <option value="">Choose category</option><CategoryOptions categories={categories} kind={m.amountMinor<0?'debit':'credit'}/>
    </select>
    {d.categoryId&&source&&<small className="draft-source">{source} · not saved</small>}
    {m.canRemember&&d.categoryId&&<label className="checkbox remember-category"><input type="checkbox" disabled={busy} checked={d.remember} onChange={e=>onChange({...d,remember:e.target.checked})}/> Remember {m.merchantLabel||'merchant'} for future imports</label>}
  </div>;
}
