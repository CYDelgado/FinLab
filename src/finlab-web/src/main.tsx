import { StrictMode, useEffect, useRef, useState } from 'react';
import { createRoot } from 'react-dom/client';
import type { ChangeEvent, DragEvent } from 'react';
import './style.css';
import StatementReview from './StatementReview';
import LedgerView from './Ledger';
import Transfers from './Transfers';
import Finance from './Finance';
import Planning from './Planning';
import Invoices,{InvoiceReview} from './Invoices';

type Word = { text:string; x:number; y:number; width:number; height:number };
type Line = { number:number; y:number; text:string; candidateMovement:boolean; wordCount:number };
type Page = { number:number; width:number; height:number; textStatus:string; extractionMethod:string; extractionNote?:string; ocrConfidence?:number|null; characterCount:number; words:Word[]; lines:Line[] };
export type Report = { version:string; sha256:string; byteCount:number; bankHint:string; documentHint:string; pageCount:number; pagesWithoutText:number; candidateRows:number; pages:Page[]; warnings:string[]; layout:unknown };
type History = { sha256:string; bankHint:string; documentHint:string; pageCount:number; pagesWithoutText:number; candidateRows:number; byteCount:number; inspectedAt:string };
type InspectResponse = { report: Report; previouslyInspected:boolean };

async function request<T>(path:string, init?:RequestInit):Promise<T> {
  const res = await fetch(path, { ...init, cache:'no-store' });
  if (!res.ok) {
    const body = await res.json().catch(() => null);
    throw new Error(body?.error || (res.status===413?'This file exceeds the 25 MiB limit.': 'The local server could not complete the request.'));
  }
  return (res.status===204? undefined : await res.json()) as T;
}
function download(data:unknown, filename:string) {
  const url = URL.createObjectURL(new Blob([JSON.stringify(data,null,2)],{type:'application/json'}));
  const link = document.createElement('a'); link.href=url; link.download=filename;
  link.click(); setTimeout(()=>URL.revokeObjectURL(url),2000);
}
const readableStatus=(status:string)=>status==='text'?'Text available':status==='sparse-text'?'Sparse text':status==='unusable-text'?'Unusable text':'No text';
const methodLabel=(m:string)=>m==='ocr'?'Local OCR':m==='poppler'?'Poppler':'Native PDF';
const sizeLabel=(bytes:number)=>bytes<1024*1024?`${(bytes/1024).toFixed(1)} KB`:`${(bytes/1024/1024).toFixed(1)} MB`;
const dateLabel=(utc:string)=>new Date(utc).toLocaleString(undefined,{dateStyle:'medium',timeStyle:'short'});

// Simple original utility UI; no remotely loaded code, fonts, images or data.
function Icon({name}:{name:string}) {
  const paths:Record<string,string> = {
    inspect:'M8 3H16L21 8V21H3V3Z M15 3V9H21 M7 13H16 M7 17H13',
    transfers:'M3 7H21 M16 2L21 7L16 12 M21 17H3 M8 12L3 17L8 22',
    dashboard:'M3 3H10V10H3Z M14 3H21V10H14Z M3 14H10V21H3Z M14 14H21V21H14Z',
    categories:'M3 4H12L21 13L13 21L3 11Z M7 8H7.1',
    invoices:'M5 3H19V21L16 18L12 21L8 18L5 21Z M9 7H15 M9 11H15 M9 15H13',
    ledger:'M4 3H20V21H4Z M8 7H16 M8 11H16 M8 15H12',
    history:'M3 11A9 9 0 1 1 6 19 M3 5V11H9 M12 7V12L16 14',
    shield:'M12 2L21 6V12C21 17 16 21 12 23C8 21 3 17 3 12V6Z M8 12L11 15L16 9',
    upload:'M12 16V4 M7 9L12 4L17 9 M4 15V20H20V15',
    file:'M6 3H14L19 8V21H6Z M14 3V9H19 M9 13H16 M9 17H16',
    check:'M5 12L10 17L19 7',
    alert:'M12 3L22 20H2Z M12 9V14 M12 17V18',
    download:'M12 3V15 M7 10L12 15L17 10 M4 16V21H20V16',
    close:'M6 6L18 18 M6 18L18 6',
    search:'M10 3A7 7 0 1 0 10 17A7 7 0 1 0 10 3 M15 15L21 21',
    arrow:'M9 5L16 12L9 19',
    layout:'M3 3H21V21H3Z M8 3V21 M8 9H21 M8 15H21'
  };
  return <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d={paths[name]||paths.file}/></svg>;
}

function App(){
 const [nav,setNav]=useState<'inspect'|'history'|'ledger'|'transfers'|'dashboard'|'categories'|'invoices'|'planning'>('dashboard');
 const [ledgerAccountId,setLedgerAccountId]=useState<string|null>(null);
 function openLedger(id:string){setLedgerAccountId(id);setNav('ledger');}
 const [health,setHealth]=useState('Connecting');
 const [report,setReport]=useState<Report|null>(null);
 const [selectedFile,setSelectedFile]=useState<File|null>(null);
 const [duplicate,setDuplicate]=useState(false);
 const [mode,setMode]=useState('auto');
 const [busy,setBusy]=useState(false);const [error,setError]=useState('');
 const [drag,setDrag]=useState(false);const input=useRef<HTMLInputElement>(null);
 const [pageNo,setPageNo]=useState(1);
 const [tab,setTab]=useState<'lines'|'layout'>('lines');
 const [search,setSearch]=useState('');const [onlyCandidates,setOnlyCandidates]=useState(false);
 const [showWords,setShowWords]=useState(false);
 const [history,setHistory]=useState<History[]>([]);
 const [historyLoading,setHistoryLoading]=useState(false);
 const [historyError,setHistoryError]=useState('');
 const [deleteId,setDeleteId]=useState<string|null>(null);
 useEffect(()=>{request('/api/health').then(()=>setHealth('Local server ready')).catch(()=>setHealth('Local server unavailable'))},[]);
 async function refreshHistory(){
   setHistoryLoading(true);setHistoryError('');
   try{setHistory(await request<History[]>('/api/history'))}catch(e){setHistoryError((e as Error).message)}finally{setHistoryLoading(false)}
 }
 useEffect(()=>{if(nav==='history')void refreshHistory()},[nav]);
 function selectFile(file?:File){
   if(!file || busy)return;
   setError('');
   if(!file.name.toLowerCase().endsWith('.pdf')){setError('Select a PDF document.');return}
   if(file.size===0||file.size>25*1024*1024){setError('Choose a non-empty PDF under 25 MiB.');return}
   setSelectedFile(file);setReport(null);setDuplicate(false);
 }
 function onDrop(e:DragEvent<HTMLElement>){e.preventDefault();setDrag(false);selectFile(e.dataTransfer.files[0])}
 async function inspect(){
   if(!selectedFile||busy)return;
   setError('');setBusy(true);setReport(null);
   try{
     const result=await request<InspectResponse>('/api/inspect?mode='+mode,{method:'POST',headers:{'Content-Type':'application/pdf'},body:selectedFile});
     setReport(result.report);setDuplicate(result.previouslyInspected);
     setPageNo(1);setTab('lines');setSearch('');setOnlyCandidates(false);setShowWords(false);
   }catch(e){setError((e as Error).message)}finally{setBusy(false)}
 }
 function clear(){if(busy)return;void request<void>('/api/review',{method:'DELETE'}).catch(()=>{});setReport(null);setSelectedFile(null);setError('');setDuplicate(false);if(input.current)input.current.value=''}
 async function removeHistory(hash:string){
   try{await request<void>('/api/history/'+hash,{method:'DELETE'});setDeleteId(null);await refreshHistory()}
   catch(e){setHistoryError((e as Error).message);setDeleteId(null)}
 }
 const page=report?.pages.find(p=>p.number===pageNo);
 const blocked=!!report?.pages.some(p=>p.textStatus==='unusable-text'||p.textStatus==='no-text');
 const rows=page?.lines.filter(l=>(!onlyCandidates||l.candidateMovement)&&l.text.toLocaleLowerCase().includes(search.toLocaleLowerCase()))||[];
 return <div className="shell">
  <aside className="sidebar">
   <div className="brand"><div className="brand-mark"><span></span><span></span><span></span></div><div>FinLab<span className="brand-sub">FINANCE WORKBENCH</span></div></div>
   <div className="nav-heading">WORKSPACE</div>
   <button className={'nav '+(nav==='dashboard'?'active':'')} onClick={()=>setNav('dashboard')}><Icon name="dashboard"/>Overview</button>
   <button className={'nav '+(nav==='planning'?'active':'')} onClick={()=>setNav('planning')}><Icon name="dashboard"/>Reports &amp; budgets</button>
   <button className={'nav '+(nav==='categories'?'active':'')} onClick={()=>setNav('categories')}><Icon name="categories"/>Categories</button>
   <button className={'nav '+(nav==='invoices'?'active':'')} onClick={()=>setNav('invoices')}><Icon name="invoices"/>Invoices</button>
   <button className={'nav '+(nav==='inspect'?'active':'')} onClick={()=>setNav('inspect')}><Icon name="inspect"/>PDF Inspector</button>
   <button className={'nav '+(nav==='ledger'?'active':'')} onClick={()=>setNav('ledger')}><Icon name="ledger"/>Local ledger</button>
   <button className={'nav '+(nav==='transfers'?'active':'')} onClick={()=>setNav('transfers')}><Icon name="transfers"/>Internal transfers</button>
   <button className={'nav '+(nav==='history'?'active':'')} onClick={()=>setNav('history')}><Icon name="history"/>Inspection history</button>
   <div className="sidebar-bottom">
    <div className="private-note"><Icon name="shield"/><div><strong>Local-only workspace</strong><small>PDF contents stay on this machine.</small></div></div>
    <div className="version">FinLab <span>v1.0.0-rc.1</span></div>
   </div>
  </aside>
  <main>
   <div className="top-bar"><div className="breadcrumb">Workspace <Icon name="arrow"/> <strong>{nav==='inspect'?'PDF Inspector':nav==='ledger'?'Local ledger':nav==='transfers'?'Internal transfers':nav==='dashboard'?'Overview':nav==='planning'?'Reports & budgets':nav==='categories'?'Categories':nav==='invoices'?'Invoices':'Inspection history'}</strong></div><div className="status"><i className={health==='Local server ready'?'online':''}/>{health}</div></div>
   <div className="content">
    {nav==='inspect'?<>
      <header className="page-header"><div><h1>PDF Inspector</h1><p>Understand bank statements and invoices before importing any transactions.</p></div>{report&&<button className="button secondary" onClick={clear}><Icon name="close"/>Clear document</button>}</header>
      <section className="panel upload-panel">
       <div className="section-title"><h2>Choose a PDF</h2><p>Revolut, ActivoBank, Novo Banco, invoices or other PDFs · 25 MiB, 100 pages</p></div>
       <div className={'drop-zone '+(drag?'drag':'')} onDragOver={e=>{e.preventDefault();setDrag(true)}} onDragLeave={()=>setDrag(false)} onDrop={onDrop}>
        <input ref={input} type="file" accept=".pdf,application/pdf" onChange={(e:ChangeEvent<HTMLInputElement>)=>{selectFile(e.target.files?.[0]);e.target.value=''}} hidden />
        <div className="upload-icon"><Icon name={selectedFile?'file':'upload'}/></div>
        <div className="drop-copy"><strong>{selectedFile?selectedFile.name:'Drag and drop your document'}</strong><span>{selectedFile?sizeLabel(selectedFile.size):'PDF files only. Nothing is sent to a cloud service.'}</span></div>
        <button className="button secondary" onClick={()=>input.current?.click()} disabled={busy}>{selectedFile?'Change file':'Browse files'}</button>
       </div>
       <div className="extraction-options">
         <label htmlFor="extraction-mode">Text extraction</label>
         <select id="extraction-mode" value={mode} disabled={busy} onChange={e=>setMode(e.target.value)}>
          <option value="auto">Automatic (recover unreadable pages)</option>
          <option value="native">Native PDF only</option>
          <option value="poppler">Alternative PDF extraction (Poppler)</option>
          <option value="ocr">Force local OCR</option>
         </select>
         <small>Garbled but readable-looking text? Select Force local OCR and inspect again. Optional local tools are required for recovery.</small>
       </div>
       <div className="upload-footer"><span><Icon name="shield"/> Only inspection metadata is saved until you explicitly import reviewed movements.</span><button className="button primary" disabled={!selectedFile||busy} onClick={inspect}>{busy?'Inspecting PDF…':'Inspect PDF'}<Icon name="arrow"/></button></div>
       {error&&<div role="alert" className="notice error"><Icon name="alert"/>{error}</div>}
      </section>
      {!report&&!busy&&<section className="empty panel"><div className="empty-icon"><Icon name="layout"/></div><h2>Ready to inspect</h2><p>Select a local PDF to check whether its text is accessible, view extracted rows and coordinates, and determine whether OCR may be needed.</p><div className="feature-grid"><div><strong>Text detection</strong><span>Find pages that may need OCR</span></div><div><strong>Layout review</strong><span>Inspect words and table positions</span></div><div><strong>Bank hints</strong><span>Identify possible document formats</span></div></div></section>}
      {busy&&<div className="panel busy" role="status"><div className="spinner"/>Extracting words and document layout. Local OCR may take several minutes.</div>}
      {report&&<>
       <section className="report-head"><div className="title-row"><h2>Inspection results</h2><span className={"pill "+(blocked?"neutral":"")}><Icon name={blocked?"alert":"check"}/>{blocked?"Recovery needed":"Inspected"}</span>{duplicate&&<span className="pill neutral">Previously inspected</span>}</div><div className="actions">{!blocked&&<a className="button primary" href="#statement-preview">Extract movements</a>}<button className="button secondary" onClick={()=>download(report.layout,'finlab-layout.json')}><Icon name="download"/>Layout JSON</button><button className="button secondary" onClick={()=>{if(window.confirm('This report contains extracted financial text and a file hash. Keep it private on your machine. Download?'))download(report,'finlab-private-inspection.json')}}><Icon name="download"/>Private JSON</button></div></section>
       <div className="metrics"><div className="metric"><label>Bank hint</label><strong>{report.bankHint}</strong><small>{report.documentHint==='Unknown'?'Document type unknown':report.documentHint+' (suggested)'}</small></div><div className="metric"><label>Pages</label><strong>{report.pageCount}</strong><small>{report.pages.filter(p=>p.textStatus==="no-text"||p.textStatus==="unusable-text").length} unreadable</small></div><div className="metric"><label>Extracted words</label><strong>{report.pages.reduce((n,p)=>n+p.words.length,0).toLocaleString()}</strong><small>Across {report.pageCount} page(s)</small></div><div className="metric"><label>Candidate rows</label><strong>{report.candidateRows}</strong><small>Not imported transactions</small></div></div>
       <div className="notice warning"><Icon name="alert"/><div><strong>Review before building a parser</strong><ul>{report.warnings.map(w=><li key={w}>{w}</li>)}</ul></div></div>
       <section className="panel viewer">
        <div className="viewer-head"><div><h2>Document layout</h2><p>Reconstructed text in approximate visual reading order.</p></div><div className="page-select"><label htmlFor="page">Page</label><select id="page" value={pageNo} onChange={e=>{setPageNo(Number(e.target.value));setSearch('')}}>{report.pages.map(p=><option key={p.number} value={p.number}>Page {p.number} · {readableStatus(p.textStatus)}</option>)}</select></div></div>
        <div className="tabs"><button className={tab==='lines'?'selected':''} onClick={()=>setTab('lines')}>Extracted lines</button><button className={tab==='layout'?'selected':''} onClick={()=>setTab('layout')}>Word coordinates</button><span className={'text-status '+(page?.textStatus==='text'?'good':'')}>{readableStatus(page?.textStatus||'no-text')}</span></div>
        {page&&<div className="extraction-detail"><strong>{methodLabel(page.extractionMethod)}</strong>{page.ocrConfidence!=null&&<span> · Average OCR confidence {page.ocrConfidence}% (not accuracy)</span>}{page.extractionNote&&<p>{page.extractionNote}</p>}</div>}
        {tab==='lines'?<><div className="filter-bar"><div className="search"><Icon name="search"/><input type="search" placeholder="Search extracted text" value={search} onChange={e=>setSearch(e.target.value)}/></div><label className="checkbox"><input type="checkbox" checked={onlyCandidates} onChange={e=>setOnlyCandidates(e.target.checked)}/>Movement candidates only</label></div>
         <div className="table-scroll"><table><thead><tr><th>Line</th><th>Y (pt)</th><th>Extracted text</th><th>Hint</th></tr></thead><tbody>{rows.map(l=><tr key={l.number}><td>{l.number}</td><td>{l.y.toFixed(1)}</td><td><code>{l.text}</code></td><td>{l.candidateMovement?<span className="tiny-pill">Candidate</span>:<span className="muted">—</span>}</td></tr>)}</tbody></table>{rows.length===0&&<div className="table-empty">{page?.words.length?'No lines match the selected filters.':'No usable text on this page. Try alternative extraction or local OCR.'}</div>}</div><div className="table-footer">{rows.length} lines shown · {page?.characterCount||0} characters on page</div>
        </>:<div className="layout-wrap"><div className="layout-info"><span>{page?.width} × {page?.height} pt · PDF origin at bottom left</span><label className="checkbox"><input type="checkbox" checked={showWords} onChange={e=>setShowWords(e.target.checked)}/>Show words</label></div>
          {page&&<><div className="paper" style={{aspectRatio:`${page.width} / ${page.height}`}}>{page.words.map((w,i)=><div key={i} className={'wordbox '+(showWords?'with-text':'')} title={showWords?w.text:`X ${w.x}, Y ${w.y}`} style={{left:`${100*w.x/page.width}%`,top:`${100*(page.height-w.y-w.height)/page.height}%`,width:`${100*w.width/page.width}%`,height:`${100*w.height/page.height}%`}}>{showWords?w.text:''}</div>)}</div><div className="layout-foot">{page.words.length} detected word boxes. This is a geometry view, not a rendered PDF.</div><div className="table-scroll coordinate-table"><table><thead><tr><th>Word</th><th>X</th><th>Y</th><th>Width</th><th>Height</th></tr></thead><tbody>{page.words.map((w,i)=><tr key={i}><td><code>{showWords?w.text:'Word '+(i+1)}</code></td><td>{w.x}</td><td>{w.y}</td><td>{w.width}</td><td>{w.height}</td></tr>)}</tbody></table></div></>}
        </div>}
       </section>
       {blocked?<section className="panel recovery-block"><h2>Movement extraction paused</h2><p>At least one page has no usable text. Recover the unreadable pages before reviewing movements so a partial statement cannot be mistaken for a complete one. For intentionally blank or graphics-only pages, inspect a local copy containing only movement pages.</p></section>:<><InvoiceReview key={report.sha256+'invoice'} report={report} onOpen={()=>setNav('invoices')}/><StatementReview key={report.sha256} report={report} onOpenLedger={openLedger} onOpenCategories={()=>setNav('categories')}/></>}
       <p className="privacy-foot">Layout JSON omits text, original filenames and hashes, but geometry may still reveal document structure. Review before sharing. Private JSON contains the extracted text. No original PDF is retained by FinLab.</p>
      </>}
    </>:nav==='ledger'?<LedgerView initialAccountId={ledgerAccountId}/>:nav==='transfers'?<Transfers/>:nav==='dashboard'?<Finance key="dashboard" onOpenCategories={()=>setNav('categories')}/>:nav==='planning'?<Planning/>:nav==='categories'?<Finance key="categories" categoriesOnly/>:nav==='invoices'?<Invoices onInspect={()=>setNav('inspect')}/>:<>
     <header className="page-header"><div><h1>Inspection history</h1><p>Exact-file fingerprints and inspection metadata, stored in the local database.</p></div><button className="button secondary" onClick={refreshHistory} disabled={historyLoading}>Refresh</button></header>
     <section className="panel viewer"><div className="viewer-head"><div><h2>Previously inspected PDFs</h2><p>Most recent 200 unique documents. Re-select the original PDF to view its contents.</p></div><span className="pill neutral">{history.length} documents</span></div>
     {historyError&&<div role="alert" className="notice error">{historyError}</div>}
     <div className="table-scroll"><table><thead><tr><th>Bank / Type</th><th>Pages</th><th>No text</th><th>Size</th><th>Inspected</th><th>Fingerprint</th><th></th></tr></thead><tbody>{history.map(h=><tr key={h.sha256}><td><strong>{h.bankHint}</strong><br/><small>{h.documentHint}</small></td><td>{h.pageCount}</td><td>{h.pagesWithoutText}</td><td>{sizeLabel(h.byteCount)}</td><td>{dateLabel(h.inspectedAt)}</td><td><code title={h.sha256}>{h.sha256.slice(0,12)}…</code></td><td>{deleteId===h.sha256?<div className="delete-actions"><button className="button danger" onClick={()=>removeHistory(h.sha256)}>Confirm</button><button className="button secondary" onClick={()=>setDeleteId(null)}>Cancel</button></div>:<button className="button secondary" onClick={()=>setDeleteId(h.sha256)}>Remove</button>}</td></tr>)}</tbody></table>{history.length===0&&<div className="table-empty">{historyLoading?'Loading local history…':'No inspected documents yet.'}</div>}</div>
     </section>
    </>}
    </div>
  </main>
 </div>
}

createRoot(document.getElementById('root')!).render(<StrictMode><App/></StrictMode>);
