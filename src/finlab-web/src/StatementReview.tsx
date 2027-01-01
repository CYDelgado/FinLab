import { useState, useRef } from 'react';
import type { Report } from './main';
import {LedgerImportPanel} from './Ledger';
import {canResolveRow, RowReviewAction} from './RowReviewAction';

type Field = 'bookingDate'|'valueDate'|'description'|'amount'|'debit'|'credit'|'balance'|'ignore';
type Column = {field:Field;from:number;to:number};
type Layout = {bank:string;currency:string;decimalSeparator:string;dateFormat:string;valueDateFormat:string;
  year:number|null;order:string;columns:Column[];openingBalance:string;closingBalance:string;mergeContinuation:boolean};
type Row = {page:number;line:number;status:string;rawText:string;bookingDate:string|null;valueDate:string|null;
  description:string;amount:number|null;balanceAfter:number|null;issues:string[];sourceLines:{page:number;line:number}[];runningCheck:string;canExclude?:boolean};
type Preview = {bank:string;currency:string;parsedCount:number;reviewCount:number;ignoredCount:number;continuationCount:number;excludedCount:number;
  pagesWithoutText:number;credits:number;debits:number;net:number;balance:{opening:number|null;closing:number|null;
  calculatedClosing:number|null;difference:number|null;status:string;runningChecks:number;runningMismatches:number};rows:Row[];warnings:string[]};

type NovoPreview={preview:Preview;periodStart:string|null;periodEnd:string|null;statementYear:number|null;openingSource:string;closingSource:string;
  totals:{printedDebits:number|null;printedCredits:number|null;status:string};pageLayouts:{page:number;status:string;columns:Column[]}[];lastMovementBalance:number|null;canCorrectRows?:boolean};
type NovoDocument={accounts:{index:number;label:string;result:NovoPreview}[];warnings:string[];reviewToken?:string|null};
type NovoSettings={statementYear:number|null;openingBalance:string;closingBalance:string};

const fields:Record<Field,string>={bookingDate:'Booking date',valueDate:'Value date',description:'Description',amount:'Signed amount',debit:'Debit / money out',credit:'Credit / money in',balance:'Running balance',ignore:'Ignore'};
const formats=[['dmy','DD/MM/YYYY (also - or .)'],['dm','DD/MM (year required)'],['dmy2','DD.MM.YY (end year required)'],['iso','YYYY-MM-DD'],['month-en','DD Mon YYYY (English)'],['month-pt','DD Mon YYYY (Portuguese)'],['month-en-no-year','DD Mon (English, year required)'],['month-pt-no-year','DD Mon (Portuguese, year required)']];
const col=(field:Field,from:number,to:number):Column=>({field,from,to});
function layoutFor(bank:string):Layout {
  const base:Layout={bank:'Other',currency:'EUR',decimalSeparator:',',dateFormat:'dmy',valueDateFormat:'dm',year:null,
    order:'ascending',columns:[col('bookingDate',35,130),col('description',130,370),col('amount',370,490),col('balance',490,580)],
    openingBalance:'',closingBalance:'',mergeContinuation:false};
  if(bank==='Revolut')return {...base,bank,decimalSeparator:'.',dateFormat:'month-en',columns:[
    col('bookingDate',35,130),col('description',130,300),col('debit',300,391),col('credit',391,470),col('balance',470,580)]};
  if(bank==='ActivoBank')return {...base,bank,columns:[col('bookingDate',35,105),col('valueDate',105,168),col('description',168,345),col('debit',345,420),col('credit',420,480),col('balance',480,580)]};
  if(bank==='Novo Banco')return {...base,bank,dateFormat:'iso',columns:[col('bookingDate',35,130),col('description',130,350),col('amount',350,465),col('balance',465,580)]};
  return base;
}
function download(data:unknown, filename:string){
  const u=URL.createObjectURL(new Blob([JSON.stringify(data,null,2)],{type:'application/json'}));const a=document.createElement('a');a.href=u;a.download=filename;a.click();setTimeout(()=>URL.revokeObjectURL(u),2000);
}

export default function StatementReview({report,onOpenLedger,onOpenCategories}:{report:Report;onOpenLedger:(id:string)=>void;onOpenCategories?:()=>void}){
  const [layout,setLayout]=useState<Layout>(()=>layoutFor(report.bankHint));
  const [preset,setPreset]=useState(['Revolut','ActivoBank','Novo Banco'].includes(report.bankHint)?report.bankHint:'Other');
  const [preview,setPreview]=useState<Preview|null>(null);
  const [mode,setMode]=useState<'novo'|'activo'|'generic'>(report.bankHint==='Novo Banco'?'novo':report.bankHint==='ActivoBank'?'activo':'generic');
  const [mapped,setMapped]=useState({periodStart:'',periodEnd:'',printedDebits:'',printedCredits:''});
  const [novo,setNovo]=useState<NovoSettings>({statementYear:null,openingBalance:'',closingBalance:''});
  const [novoPreview,setNovoPreview]=useState<NovoPreview|null>(null);
  const [novoDocument,setNovoDocument]=useState<NovoDocument|null>(null);
  const [accountIndex,setAccountIndex]=useState(0);
  const [error,setError]=useState('');const [busy,setBusy]=useState(false);
  const [filter,setFilter]=useState('Movements');const [pageIndex,setPageIndex]=useState(0);
  const [verified,setVerified]=useState(false);
  const [correction,setCorrection]=useState<{row:Row;bookingDate:string;valueDate:string;description:string;amount:string;balance:string;confirmed:boolean}|null>(null);
  const [statementConfirmed,setStatementConfirmed]=useState(report.documentHint==="Statement");
  const [excluded,setExcluded]=useState<{page:number;line:number}[]>([]);
  const [examplePage,setExamplePage]=useState(0);
  const [exampleLine,setExampleLine]=useState<number|null>(null);
  const profileInput=useRef<HTMLInputElement>(null);
  function changeMode(value:'novo'|'activo'|'generic'){setCorrection(null);setMode(value);setPreview(null);setNovoPreview(null);setNovoDocument(null);setAccountIndex(0);setVerified(false);setExcluded([]);setError('');}
  function updateNovo(patch:Partial<NovoSettings>){setNovo(old=>({...old,...patch}));setPreview(null);setNovoPreview(null);setNovoDocument(null);setVerified(false);setError('');}
  function update(patch:Partial<Layout>){setLayout(old=>({...old,...patch}));setPreview(null);setVerified(false);setError('');}
  function selectPreset(bank:string){setPreset(bank);setLayout(layoutFor(bank));setPreview(null);setVerified(false);setError('');}
  function changeColumn(i:number,patch:Partial<Column>){update({columns:layout.columns.map((c,j)=>i===j?{...c,...patch}:c)});}
  function addColumn(){const last=Math.max(0,...layout.columns.map(c=>c.to));update({columns:[...layout.columns,col('ignore',last,last+30)]})}
  async function run(excludedLines=excluded, keepPreview=false){
    if(busy)return;
    setBusy(true);setError('');setVerified(false);setCorrection(null);
    if(!keepPreview){setPreview(null);setNovoPreview(null);setNovoDocument(null);}
    try{
      const pages=report.pages.map(({number,width,height,words})=>({number,width,height,words}));
      const mappedReady=mode==='generic'&&layout.currency==='EUR'&&!!mapped.periodStart&&!!mapped.periodEnd&&!!mapped.printedDebits.trim()&&!!mapped.printedCredits.trim();
      const payload=mode==='activo'?{sourceHash:report.sha256,excludedLines}:mode==='novo'?{...novo,excludedLines,sourceHash:report.sha256,pages:[]}:mappedReady?{...mapped,layout,excludedLines,sourceHash:report.sha256}:{layout,excludedLines,pages};
      const response=await fetch(mode==='activo'?'/api/activobank-preview':mode==='novo'?'/api/novo-banco-preview':mappedReady?'/api/mapped-review':'/api/statement-preview',{method:'POST',headers:{'Content-Type':'application/json'},cache:'no-store',body:JSON.stringify(payload)});
      const result=await response.json().catch(()=>null);
      if(!response.ok)throw new Error(result?.error||'Could not preview the statement.');
      if(mode==='novo'||mode==='activo'||mappedReady){
        const doc=result as NovoDocument;
        if(!Array.isArray(doc.accounts)||doc.accounts.length===0)throw new Error('No account preview was returned.');
        const index=Math.min(accountIndex,doc.accounts.length-1);
        setNovoDocument(doc);setAccountIndex(index);setNovoPreview(doc.accounts[index].result);setPreview(doc.accounts[index].result.preview);
      }else setPreview(result as Preview);setExcluded(excludedLines);setFilter(mode==='activo'&&excludedLines.length?'Needs review':'Movements');setPageIndex(0);
    }catch(e){setError((e as Error).message)}finally{setBusy(false)}
  }
  function switchAccount(index:number){
    if(!novoDocument||!novoDocument.accounts[index])return;
    setCorrection(null);setAccountIndex(index);setNovoPreview(novoDocument.accounts[index].result);
    setPreview(novoDocument.accounts[index].result.preview);setVerified(false);setFilter('Movements');setPageIndex(0);
  }
  function beginCorrection(row:Row){setVerified(false);setCorrection({row,bookingDate:row.bookingDate||'',valueDate:row.valueDate||'',description:row.description,amount:row.amount===null?'':String(row.amount),balance:row.balanceAfter===null?'':String(row.balanceAfter),confirmed:false});}
  async function submitCorrection(){
    if(!correction?.confirmed||!novoDocument?.reviewToken||!novoDocument.accounts[accountIndex]||busy)return;
    setBusy(true);setVerified(false);setError('');
    try{const response=await fetch('/api/review/correct',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({reviewToken:novoDocument.reviewToken,accountIndex:novoDocument.accounts[accountIndex].index,page:correction.row.page,line:correction.row.line,bookingDate:correction.bookingDate,valueDate:correction.valueDate||null,description:correction.description,amount:correction.amount,balance:correction.balance,confirmed:true})});const doc=await response.json();if(!response.ok)throw new Error(doc.error||'Correction was rejected.');setNovoDocument(doc);setNovoPreview(doc.accounts[accountIndex].result);setPreview(doc.accounts[accountIndex].result.preview);setCorrection(null);setFilter('Needs review');setPageIndex(0);}
    catch(e){setError((e as Error).message);}finally{setBusy(false);}
  }
  async function loadProfile(file:File|undefined){
    if(!file)return;
    if(file.size>30000){setError('Layout file is too large.');return}
    try{
      const p=JSON.parse(await file.text());
      if(p.kind!=='finlab-layout-profile'||p.version!==1||!Array.isArray(p.layout?.columns))throw new Error('Invalid FinLab layout profile.');
      const x=p.layout;
      if(!['Revolut','ActivoBank','Novo Banco','Other'].includes(x.bank)||!['EUR','USD','GBP','CHF'].includes(x.currency)||
         ![',','.'].includes(x.decimalSeparator)||!formats.some(f=>f[0]===x.dateFormat)||!formats.some(f=>f[0]===x.valueDateFormat)||
         !['ascending','descending'].includes(x.order)||typeof x.mergeContinuation!=='boolean'||x.columns.length<3||x.columns.length>12||
         x.columns.some((c:Column)=>!Object.hasOwn(fields,c.field)||typeof c.from!=='number'||typeof c.to!=='number'||!Number.isFinite(c.from)||!Number.isFinite(c.to)))throw new Error('Invalid layout mapping.');
      setPreset(x.bank);setLayout({bank:x.bank,currency:x.currency,decimalSeparator:x.decimalSeparator,dateFormat:x.dateFormat,
        valueDateFormat:x.valueDateFormat,order:x.order,mergeContinuation:x.mergeContinuation,columns:x.columns.map((c:Column)=>({field:c.field,from:c.from,to:c.to})),
        year:null,openingBalance:'',closingBalance:''});
      setPreview(null);setVerified(false);setError('');
    }catch(e){setError((e as Error).message)}
  }
  function toggleExclusion(row:Row){
    const wasExcluded=row.status==='Excluded';
    if(busy||!canResolveRow(mode,row))return;
    if(!wasExcluded&&!window.confirm(mode==='activo'?'Confirm against the original PDF that this is a stray text fragment, not a transaction or accounting checkpoint. The raw line remains in the review and is not attached to any movement automatically. Continue?':'Only exclude a line if you have checked that it is not a movement. It will be removed from parsed totals. Continue?'))return;
    const updated=wasExcluded?excluded.filter(x=>x.page!==row.page||x.line!==row.line):[...excluded,{page:row.page,line:row.line}];
    void run(updated,true);
  }
  function saveDiagnostics(){
    if(!preview)return;
    const summarize=(p:Preview,n?:NovoPreview)=>({
      parsedCount:p.parsedCount,reviewCount:p.reviewCount,ignoredCount:p.ignoredCount,
      continuationCount:p.continuationCount,excludedCount:p.excludedCount,pagesWithoutText:p.pagesWithoutText,
      balanceStatus:p.balance.status,runningChecks:p.balance.runningChecks,runningMismatches:p.balance.runningMismatches,
      printedTotalsStatus:n?.totals.status,openingSource:n?.openingSource,closingSource:n?.closingSource,
      periodDetected:n?!!n.periodStart&&!!n.periodEnd:undefined,
      pageLayouts:n?.pageLayouts.map(p=>({page:p.page,status:p.status,columns:p.columns}))
    });
    download({kind:'finlab-format-diagnostics',version:2,parser:mode,bank:preview.bank,totalPages:report.pageCount,
      accounts:novoDocument?.accounts.map(a=>({index:a.index,label:a.label,...summarize(a.result.preview,a.result)})),
      result:novoDocument?undefined:summarize(preview)
    },'finlab-format-diagnostics.json');
  }
  function saveProfile(){
    const {openingBalance,closingBalance,year,...profile}=layout;
    download({kind:'finlab-layout-profile',version:1,layout:profile},'finlab-layout-profile.json');
  }
  const sample=report.pages[examplePage];
  const sampleLine=sample?.lines.find(l=>l.number===exampleLine)||sample?.lines.find(l=>l.candidateMovement)||sample?.lines[0];
  const sampleWords=sampleLine?sample.words.filter(w=>Math.abs(w.y+w.height/2-sampleLine.y)<=5).sort((a,b)=>a.x-b.x):[];
  const selectedAccount=novoDocument?.accounts[accountIndex];
  const accountExclusions=preview?.rows.filter(r=>r.status==="Excluded").map(r=>({page:r.page,line:r.line}))||[];
  const eligible=!!(!busy&&!error&&preview?.balance.status==='Matches'&&preview.reviewCount===0&&preview.pagesWithoutText===0&&preview.parsedCount>0&&(!novoPreview||novoPreview.totals.status==='Matches'||mode==='activo'&&novoPreview.totals.status==='Not printed'));
  const ledgerEligible=eligible&&!correction&&statementConfirmed&&!!novoDocument?.reviewToken&&!!novoPreview?.periodStart&&!!novoPreview?.periodEnd&&
    (mode==='novo'?novoPreview?.openingSource==='SALDO ANTERIOR'&&['SALDO CONTABILÍSTICO','SALDO FINAL'].includes(novoPreview?.closingSource||''):mode==='activo'?novoPreview?.openingSource==='SALDO INICIAL'&&novoPreview?.closingSource==='SALDO FINAL'&&novoPreview?.totals.status==='Not printed':novoPreview?.openingSource==='USER VERIFIED')&&
    preview?.balance.runningChecks===preview?.parsedCount&&preview?.balance.runningMismatches===0;
  const money=(n:number|null)=>n===null?'—':new Intl.NumberFormat('en-IE',{style:'currency',currency:preview?.currency||(mode==='novo'?'EUR':layout.currency)}).format(n);
  const filtered=preview?.rows.filter(r=>filter==='All lines'||filter==='Needs review'&&(r.status==='Review'||r.runningCheck==='Mismatch')||filter==='Ignored'&&(r.status==='Ignored'||r.status==='Excluded')||filter==='Movements'&&r.status!=='Ignored')||[];
  const pageSize=50;const visible=filtered.slice(pageIndex*pageSize,(pageIndex+1)*pageSize);
  return <section className="statement-area" id="statement-preview">
    <div className="report-head"><div className="title-row"><h2>Statement extraction</h2><span className="pill neutral">Draft only</span></div></div>
    <div className="panel parser-panel">
      <div className="section-title"><h2>1. Choose statement parser</h2><p>Extract and review movements locally before saving a reconciled EUR account.</p></div>
      <div className="mode-selector"><label htmlFor="parser-mode">Parser</label><select id="parser-mode" disabled={busy} value={mode} onChange={e=>changeMode(e.target.value as 'novo'|'activo'|'generic')}><option value="novo">Novo Banco — automatic header detection</option><option value="activo">ActivoBank — combined monthly statement</option><option value="generic">Configurable — manual mapping</option></select></div>
      {report.documentHint!=='Statement'&&<div className="notice warning"><div><strong>This PDF was not recognised as a bank statement.</strong><p>Use the invoice review panel for invoices. Only continue here if the original document really is a bank statement.</p><label className="checkbox merge-check"><input type="checkbox" checked={statementConfirmed} onChange={e=>{setStatementConfirmed(e.target.checked);setPreview(null);setVerified(false)}}/>I confirm this document is a bank statement</label></div></div>}
      <fieldset disabled={busy} className="parser-fields">
      {mode==='novo'?<>
      <div className="novo-intro"><h3>Novo Banco movements (Portuguese EUR statement)</h3><p>Detects each account table and its repeated headers, skips account-information pages, joins wrapped descriptions, checks debit/credit TOTAL and reconciles each account separately using SALDO ANTERIOR and SALDO CONTABILÍSTICO. Available and authorised balances are ignored.</p></div>
      <div className="config-grid novo-options">
        <label>Statement end year (optional)<input type="number" min="1900" max="2100" value={novo.statementYear??''} placeholder="Auto from period" onChange={e=>updateNovo({statementYear:e.target.value?Number(e.target.value):null})}/></label>
        <label>Opening balance (single account only)<input type="text" value={novo.openingBalance} placeholder="Auto from SALDO ANTERIOR" onChange={e=>updateNovo({openingBalance:e.target.value})}/></label>
        <label>Closing accounting balance (single account only)<input type="text" value={novo.closingBalance} placeholder="Auto from SALDO CONTABILÍSTICO" onChange={e=>updateNovo({closingBalance:e.target.value})}/></label>
      </div>
      <div className="notice warning"><div><strong>Verify the detected format</strong><p>Based on the observed statement structure, tested against invented documents only. Leave opening and closing empty for integrated statements with multiple accounts. If the year cannot be extracted, enter the statement end year. Different PDF variants can use manual mapping.</p></div></div>
      </>:mode==='activo'?<>
      <div className="novo-intro"><h3>ActivoBank combined statement (EUR)</h3><p>Reads the printed EXTRATO DE period, month.day booking and value dates, SALDO INICIAL, repeated page headers, A TRANSPORTAR / TRANSPORTE checkpoints and SALDO FINAL. Available balance is informational. This format does not print separate debit/credit totals; calculated totals are labelled accordingly.</p></div>
      <p className="privacy-foot">No manual balance overrides. Only text fragments with no date or financial evidence and blank monetary columns can be marked as non-movements after checking the original. Other unresolved lines require corrected extraction.</p>
      </>:<>
      <div className="notice warning"><div><strong>Fixture-based starter mappings</strong><p>These presets match fictional demonstration PDFs only. Adjust the column ranges for your own PDF.</p></div></div>
      <div className="config-grid">
       <label>Starter mapping<select value={preset} onChange={e=>selectPreset(e.target.value)}>{['Revolut','ActivoBank','Novo Banco','Other'].map(b=><option key={b} value={b}>{b==='Other'?'Custom':b+' (demo)'}</option>)}</select></label>
       <label>Bank label<select value={layout.bank} onChange={e=>update({bank:e.target.value})}>{['Revolut','ActivoBank','Novo Banco','Other'].map(b=><option key={b}>{b}</option>)}</select></label>
       <label>Currency<select value={layout.currency} onChange={e=>update({currency:e.target.value})}>{['EUR','GBP','USD','CHF'].map(c=><option key={c}>{c}</option>)}</select></label>
       <label>Decimal separator<select value={layout.decimalSeparator} onChange={e=>update({decimalSeparator:e.target.value})}><option value=",">Comma: 1.234,56</option><option value=".">Period: 1,234.56</option></select></label>
       <label>Booking date format<select value={layout.dateFormat} onChange={e=>update({dateFormat:e.target.value})}>{formats.map(([v,l])=><option key={v} value={v}>{l}</option>)}</select></label>
       <label>Value date format<select value={layout.valueDateFormat} onChange={e=>update({valueDateFormat:e.target.value})}>{formats.map(([v,l])=><option key={v} value={v}>{l}</option>)}</select></label>
       <label>Year (for dates without year)<input type="number" min="1900" max="2100" value={layout.year??''} placeholder="e.g. 2026" onChange={e=>update({year:e.target.value?Number(e.target.value):null})}/></label>
       <label>Row order<select value={layout.order} onChange={e=>update({order:e.target.value})}><option value="ascending">Oldest first</option><option value="descending">Newest first</option></select></label>
      </div>
      <div className="section-title subheading"><h3>Column mapping (PDF points)</h3><p>Use non-overlapping X ranges. Assign both debit and credit, or one signed amount column; map a balance only when it appears on each movement.</p></div>
      <div className="mapping-toolbar"><button className="button secondary" onClick={saveProfile}>Save layout profile</button><button className="button secondary" onClick={()=>profileInput.current?.click()}>Load layout profile</button><input ref={profileInput} hidden type="file" accept=".json,application/json" onChange={e=>{void loadProfile(e.target.files?.[0]);e.target.value=''}}/><span className="muted small">Profiles omit balances, year and all document text.</span></div>
      <div className="table-scroll mapping-table">
       <table><thead><tr><th>Field</th><th>X from (pt)</th><th>X to (pt)</th><th></th></tr></thead>
       <tbody>{layout.columns.map((c,i)=><tr key={i}><td><select aria-label={'Field '+(i+1)} value={c.field} onChange={e=>changeColumn(i,{field:e.target.value as Field})}>{Object.entries(fields).map(([v,l])=><option key={v} value={v}>{l}</option>)}</select></td>
       <td><input aria-label={'X from '+(i+1)} type="number" min="0" step="0.5" value={c.from} onChange={e=>changeColumn(i,{from:Number(e.target.value)})}/></td>
       <td><input aria-label={'X to '+(i+1)} type="number" min="0" step="0.5" value={c.to} onChange={e=>changeColumn(i,{to:Number(e.target.value)})}/></td>
       <td><button className="button secondary" disabled={layout.columns.length<=3} onClick={()=>update({columns:layout.columns.filter((_,k)=>k!==i)})}>Remove</button></td></tr>)}</tbody></table>
      </div>
      <button className="button secondary add-field" disabled={layout.columns.length>=12} onClick={addColumn}>+ Add column</button>
      <details className="sample-details"><summary>Check mapping against an extracted line</summary>
        <div className="config-grid"><label>Page<select value={examplePage} onChange={e=>{setExamplePage(Number(e.target.value));setExampleLine(null)}}>{report.pages.map((p,i)=><option key={p.number} value={i}>Page {p.number} ({p.width} pt wide)</option>)}</select></label>
        <label>Source line<select value={sampleLine?.number??''} onChange={e=>setExampleLine(Number(e.target.value))}>{sample.lines.map(l=><option key={l.number} value={l.number}>Line {l.number} · {l.text.slice(0,55)}</option>)}</select></label></div>
        <p>Words use their midpoint X. Compare the assigned column before previewing.</p>
        <div className="table-scroll"><table><thead><tr><th>Word</th><th>X midpoint</th><th>Assigned field</th></tr></thead><tbody>{sampleWords.map((w,i)=>{const x=w.x+w.width/2;const assigned=layout.columns.find(c=>x>=c.from&&x<c.to);return <tr key={i}><td>{w.text}</td><td>{x.toFixed(1)}</td><td>{assigned?fields[assigned.field]:'Outside mapping'}</td></tr>})}</tbody></table></div>
      </details>
      <div className="section-title subheading"><h3>Statement balances</h3><p>Enter the actual opening and closing balances from the PDF with the selected decimal separator. Never assume a zero opening balance.</p></div>
      <div className="config-grid"><label>Opening balance<input type="text" value={layout.openingBalance} placeholder={layout.decimalSeparator===','?'1.000,00':'1,000.00'} onChange={e=>update({openingBalance:e.target.value})}/></label><label>Closing balance<input type="text" value={layout.closingBalance} placeholder={layout.decimalSeparator===','?'1.045,25':'1,045.25'} onChange={e=>update({closingBalance:e.target.value})}/></label></div>
      <div className="section-title subheading"><h3>Reviewed import evidence</h3><p>For EUR ledger import, provide the statement's actual period and independently verified debit and credit totals, not the parser's totals. All movement running balances must match. Leave these fields blank for a draft-only preview.</p></div>
      <div className="config-grid">
        {([['periodStart','Period start'],['periodEnd','Period end'],['printedDebits','Verified debits'],['printedCredits','Verified credits']] as const).map(([field,label])=><label key={field}>{label}<input type={field.startsWith('period')?'date':'text'} value={mapped[field]} onChange={e=>{setMapped(old=>({...old,[field]:e.target.value}));setPreview(null);setNovoPreview(null);setNovoDocument(null);setVerified(false);}}/></label>)}
      </div>
      <label className="checkbox merge-check"><input type="checkbox" checked={layout.mergeContinuation} onChange={e=>update({mergeContinuation:e.target.checked})}/>Merge nearby description-only lines (heuristic; verify manually)</label>
      </>}
      </fieldset>
      <div className="upload-footer"><span>Preview data stays in browser and server memory.</span><button className="button primary" disabled={busy||!statementConfirmed||report.pagesWithoutText===report.pageCount} onClick={()=>void run()}>{busy?'Extracting…':'Preview movements'}</button></div>
      {report.pagesWithoutText===report.pageCount&&<p className="privacy-foot">No extractable text. Try the local OCR or alternate extraction mode.</p>}
      {error&&<div className="notice error" role="alert">{error}</div>}
    </div>
    {preview&&<>
     {novoDocument&&<div className="panel account-selector"><div className="viewer-head"><div><h2>Detected accounts</h2><p>{novoDocument.accounts.length} separate account table(s). Review each independently; no combined spending total is calculated.</p></div></div>
      <div className="account-tabs">{novoDocument.accounts.map((a,i)=><button key={a.index} className={'account-tab '+(accountIndex===i?'selected':'')} onClick={()=>switchAccount(i)}>
      <strong>{a.label}</strong><span>{a.result.preview.parsedCount} movements · {a.result.preview.reviewCount} review</span><span className={'pill '+(a.result.preview.balance.status==='Matches'?'':'neutral')}>{a.result.preview.balance.status}</span></button>)}</div>
      {novoDocument.warnings.map(w=><p className="account-warning" key={w}>{w}</p>)}
     </div>}
     <div className="report-head"><h2>2. Review extraction{selectedAccount?' · '+selectedAccount.label:''}</h2><div className="actions"><button className="button secondary" title="Counts, statuses and column geometry only; no extracted text, amounts, dates or document hash" onClick={saveDiagnostics}>Layout diagnostics</button><button className="button secondary" onClick={()=>{if(window.confirm('Private report: includes extracted financial text, amounts and balances. Keep it local.'))download({kind:'finlab-unreviewed-draft',documentHash:report.sha256,parser:mode,layout:mode==='generic'?layout:undefined,settings:mode==='novo'?novo:undefined,novoMetadata:novoPreview?{...novoPreview,preview:undefined}:undefined,accountIndex:selectedAccount?.index,accountLabel:selectedAccount?.label,excludedLines:accountExclusions,preview},'finlab-private-statement-preview.json')}}>Download private draft</button></div></div>
     <div className="metrics"><div className="metric"><label>Parsed movements</label><strong>{preview.parsedCount}</strong><small>{preview.reviewCount} unresolved lines</small></div><div className="metric"><label>Credits (parsed)</label><strong className="positive">{money(preview.credits)}</strong><small>Not necessarily income</small></div><div className="metric"><label>Debits (parsed)</label><strong>{money(preview.debits)}</strong><small>Not necessarily expenses</small></div><div className="metric"><label>Net movement</label><strong>{money(preview.net)}</strong><small>Parsed rows only</small></div></div>
     <div className={'panel balance-panel '+(preview.balance.status==='Mismatch'?'balance-error':'')}>
       <div className="report-head"><h3>Balance reconciliation</h3><span className={'pill '+(preview.balance.status==='Matches'?'':'neutral')}>{preview.balance.status}</span></div>
       <div className="balance-grid"><div><small>Opening{novoPreview?' · '+novoPreview.openingSource:''}</small><strong>{money(preview.balance.opening)}</strong></div><div><small>Calculated closing</small><strong>{money(preview.balance.calculatedClosing)}</strong></div><div><small>{novoPreview?'Closing · '+novoPreview.closingSource:'Entered closing'}</small><strong>{money(preview.balance.closing)}</strong></div><div><small>Difference</small><strong>{money(preview.balance.difference)}</strong></div></div>
       <p>Running balance checks: {preview.balance.runningChecks} · mismatches: {preview.balance.runningMismatches}. A matching balance is not proof of accurate or complete extraction.</p>
     </div>
     {novoPreview&&<div className="panel balance-panel">
       <div className="report-head"><h3>{mode==='activo'?'Statement movement totals':'Printed statement totals'}</h3><span className={'pill '+(novoPreview.totals.status==='Matches'?'':'neutral')}>{novoPreview.totals.status}</span></div>
       <div className="balance-grid"><div><small>{mode==='activo'?'Printed debits (not supplied)':'Printed debits'}</small><strong>{money(novoPreview.totals.printedDebits)}</strong></div><div><small>Calculated debits</small><strong>{money(preview.debits)}</strong></div><div><small>{mode==='activo'?'Printed credits (not supplied)':'Printed credits'}</small><strong>{money(novoPreview.totals.printedCredits)}</strong></div><div><small>Calculated credits</small><strong>{money(preview.credits)}</strong></div></div>
       <p>Statement period: {novoPreview.periodStart||'Unknown'} – {novoPreview.periodEnd||'Unknown'} · End year: {novoPreview.statementYear||'Unresolved'}</p>
       <details className="sample-details"><summary>Detected page layouts</summary><div className="table-scroll"><table><thead><tr><th>Page</th><th>Status</th><th>Detected X ranges (pt)</th></tr></thead><tbody>{novoPreview.pageLayouts.map(pg=><tr key={pg.page}><td>{pg.page}</td><td>{pg.status}</td><td>{pg.columns.map(c=>fields[c.field]+': '+c.from.toFixed(1)+'–'+c.to.toFixed(1)).join(' · ')||'—'}</td></tr>)}</tbody></table></div></details>
     </div>}
     <div className="notice warning"><ul>{preview.warnings.map(w=><li key={w}>{w}</li>)}</ul></div>
     <div className="panel viewer"><div className="viewer-head"><div><h2>Extracted rows</h2><p>Review all source lines, including ignored ones. Check the detected layout or use manual mapping to resolve errors.</p></div><select aria-label="Filter preview rows" value={filter} onChange={e=>{setFilter(e.target.value);setPageIndex(0)}}>{['Movements','Needs review','Ignored','All lines'].map(f=><option key={f}>{f}</option>)}</select></div>
     {correction&&novoPreview?.canCorrectRows&&<section className="panel parser-panel"><div className="section-title"><h2>Correct P{correction.row.page} · L{correction.row.line}</h2><p>Compare the original PDF; enter exact signed amount and printed running balance. The source line remains unchanged.</p></div><code>{correction.row.rawText}</code><div className="config-grid">{(['bookingDate','valueDate','description','amount','balance'] as const).map(field=><label key={field}>{({bookingDate:'Booking date',valueDate:'Value date',description:'Description',amount:'Signed EUR amount',balance:'Printed balance'})[field]}<input type={field.endsWith('Date')?'date':'text'} value={correction[field]} disabled={busy} onChange={e=>setCorrection(c=>c?{...c,[field]:e.target.value,confirmed:false}:null)}/></label>)}</div><label className="checkbox"><input type="checkbox" checked={correction.confirmed} disabled={busy} onChange={e=>setCorrection(c=>c?{...c,confirmed:e.target.checked}:null)}/>I verified these values against the original PDF.</label><div className="actions"><button className="button primary" disabled={busy||!correction.confirmed||!correction.bookingDate||!correction.description.trim()||!correction.amount||!correction.balance} onClick={()=>void submitCorrection()}>Apply correction and recalculate</button><button className="button secondary" disabled={busy} onClick={()=>setCorrection(null)}>Cancel</button></div></section>}
     <div className="table-scroll parsed-table"><table><thead><tr><th>Source</th><th>Booking / value date</th><th>Description / raw line</th><th>Signed amount</th><th>Running balance</th><th>Review status</th><th>Action</th></tr></thead><tbody>{visible.map(r=><tr key={r.page+':'+r.line}><td>P{r.page} · L{r.line}{r.sourceLines.length>1&&<small> + {r.sourceLines.length-1} line(s)</small>}</td><td>{r.bookingDate||'—'}{r.valueDate&&<><br/><small>{r.valueDate}</small></>}</td><td><strong>{r.description}</strong><br/><code>{r.rawText}</code></td><td className={r.amount!==null&&r.amount>0?'positive':''}>{money(r.amount)}</td><td>{money(r.balanceAfter)}{r.runningCheck!=='Not checked'&&<small className={r.runningCheck==='Mismatch'?'negative':'positive'}> {r.runningCheck}</small>}</td><td><span className={'tiny-pill '+(r.status==='Review'||r.runningCheck==='Mismatch'?'review-pill':'')}>{r.status}</span>{r.issues.map(i=><small className="row-issue" key={i}>{i}</small>)}</td><td><RowReviewAction mode={mode} row={r} busy={busy} onResolve={toggleExclusion}/>{novoPreview?.canCorrectRows&&novoDocument?.reviewToken&&(r.status==='Review'&&(r.bookingDate||r.valueDate||r.amount!==null||r.balanceAfter!==null)||r.status==='Parsed'&&(r.runningCheck==='Mismatch'||r.issues.some(i=>i.startsWith('Manually corrected against'))))&&<button className="button secondary" disabled={busy} onClick={()=>beginCorrection(r)}>Correct row</button>}</td></tr>)}</tbody></table>{visible.length===0&&<div className="table-empty">No rows match this filter.</div>}</div>
     <div className="page-controls"><span>{filtered.length} lines · {preview.ignoredCount} ignored · {preview.continuationCount} linked · {preview.excludedCount} excluded</span><button className="button secondary" disabled={pageIndex===0} onClick={()=>setPageIndex(i=>i-1)}>Previous</button><span>{pageIndex+1} / {Math.max(1,Math.ceil(filtered.length/pageSize))}</span><button className="button secondary" disabled={(pageIndex+1)*pageSize>=filtered.length} onClick={()=>setPageIndex(i=>i+1)}>Next</button></div>
     </div>
     <div className="panel parser-panel"><h3>3. Mark reviewed (optional)</h3><p>Only available when candidate rows parse, all pages contain text and balance checks match. {mode==='activo'?'ActivoBank requires the entire opening/running/page carry/final balance chain to reconcile; printed debit/credit totals are not available.':'Ledger import also requires independently verified debit and credit totals.'} Review every source line against the original PDF first. Marking reviewed does not import movements; use step 4 to save an account.</p><label className="checkbox merge-check"><input type="checkbox" disabled={!eligible} checked={verified} onChange={e=>setVerified(e.target.checked)}/>I checked the movements, signs, balance and ignored lines against the original.</label><button className="button primary" disabled={!eligible||!verified} onClick={()=>{if(window.confirm('Export a private reviewed draft? This contains financial data.'))download({kind:'finlab-reviewed-movement-draft',version:1,sourceHash:report.sha256,bank:preview.bank,currency:preview.currency,reviewedByUser:true,parser:mode,accountIndex:selectedAccount?.index,accountLabel:selectedAccount?.label,balance:preview.balance,printedTotals:novoPreview?.totals,excludedSourceLines:accountExclusions,movements:preview.rows.filter(r=>r.status==='Parsed').map(r=>({bookingDate:r.bookingDate,valueDate:r.valueDate,description:r.description,signedAmount:r.amount,currency:preview.currency,balanceAfter:r.balanceAfter,sourceLines:r.sourceLines}))},selectedAccount?'finlab-private-reviewed-account-'+selectedAccount.index+'.json':'finlab-private-reviewed-movements.json')}}>Export reviewed movement draft</button></div>
     {selectedAccount&&<LedgerImportPanel key={(novoDocument?.reviewToken||'none')+':'+selectedAccount.index} token={novoDocument?.reviewToken} accountIndex={selectedAccount.index} accountLabel={selectedAccount.label} eligible={ledgerEligible} balanceOnly={mode==='activo'} verified={verified} onOpenLedger={onOpenLedger} onOpenCategories={onOpenCategories}/>}
    </>}
  </section>;
}
