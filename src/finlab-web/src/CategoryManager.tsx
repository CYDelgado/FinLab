import {useState} from 'react';
import type {Category,CategoryGroup} from './Finance';

export type NewCategory={label:string;kind:'debit'|'credit';groupId:string};
export function CategoryManager({categories,groups,busy,onCreate,onRename,onRemove}:{categories:Category[];groups:CategoryGroup[];busy:boolean;
  onCreate:(request:NewCategory)=>Promise<boolean>;onRename:(id:string,label:string)=>Promise<boolean>;onRemove:(id:string)=>Promise<boolean>}){
  const [label,setLabel]=useState(''),[kind,setKind]=useState<'debit'|'credit'>('debit'),[groupId,setGroupId]=useState('');
  const [editing,setEditing]=useState(''),[nextLabel,setNextLabel]=useState('');
  const custom=categories.filter(c=>c.custom);
  async function create(){if(busy||!label.trim()||!groups.some(g=>g.id===groupId&&g.kind===kind))return;if(await onCreate({label:label.trim(),kind,groupId}))setLabel('');}
  async function rename(){if(busy||!editing||!nextLabel.trim())return;if(await onRename(editing,nextLabel.trim())){setEditing('');setNextLabel('');}}
  return <section className="panel parser-panel category-manager" id="manage-categories">
    <div className="section-title"><h2>Manage categories</h2><p>{categories.length} categories · {custom.length} custom. Create your own for anything missing from the starter list.</p></div>
    <form className="category-create-form" onSubmit={e=>{e.preventDefault();void create();}}>
      <label>Category name<input placeholder="e.g. Weekend trips" value={label} maxLength={60} disabled={busy} onChange={e=>setLabel(e.target.value)}/></label>
      <label>Direction<select value={kind} disabled={busy} onChange={e=>{setKind(e.target.value as 'debit'|'credit');setGroupId('');}}><option value="debit">Money out</option><option value="credit">Money in</option></select></label>
      <label>Group<select value={groupId} disabled={busy} onChange={e=>setGroupId(e.target.value)}><option value="">Choose a group</option>{groups.filter(g=>g.kind===kind).map(g=><option key={g.id} value={g.id}>{g.label}</option>)}</select></label>
      <button className="button primary" type="submit" disabled={busy||!label.trim()||!groupId}>Add category</button>
    </form>
    {custom.length>0&&<div className="custom-categories"><h3>Your categories</h3><div className="table-scroll"><table><thead><tr><th>Category</th><th>Group</th><th>Action</th></tr></thead><tbody>
      {custom.map(c=><tr key={c.id}><td>{editing===c.id?<input aria-label="New category name" value={nextLabel} maxLength={60} disabled={busy} onChange={e=>setNextLabel(e.target.value)}/>:c.label}</td><td>{c.groupLabel} · {c.kind==='debit'?'Money out':'Money in'}</td><td><div className="actions">{editing===c.id?<><button className="button primary" disabled={busy||!nextLabel.trim()} onClick={()=>void rename()}>Save name</button><button className="button secondary" disabled={busy} onClick={()=>setEditing('')}>Cancel</button></>:<><button className="button secondary" disabled={busy} onClick={()=>{setEditing(c.id);setNextLabel(c.label);}}>Rename</button><button className="button secondary" disabled={busy} onClick={()=>void onRemove(c.id)}>Remove</button></>}</div></td></tr>)}
    </tbody></table></div><p className="privacy-foot">Renaming preserves existing classifications. Categories used by movements or remembered rules cannot be removed.</p></div>}
    <details className="catalogue-details"><summary>Browse all categories by group</summary><div className="category-catalogue-grid">{groups.map(g=><div className="category-catalogue-group" key={g.id}><h3>{g.label}</h3><ul>{categories.filter(c=>c.groupId===g.id&&c.kind===g.kind).sort((a,b)=>a.label.localeCompare(b.label)).map(c=><li key={c.id}>{c.label}{c.custom&&<small> · Custom</small>}</li>)}</ul></div>)}</div></details>
  </section>;
}
