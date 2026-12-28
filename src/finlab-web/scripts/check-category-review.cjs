// Exercise the real draft component and batch payload without a browser.
const assert=require('node:assert/strict');
const fs=require('node:fs');const path=require('node:path');
const {execFileSync}=require('node:child_process');
const React=require('react');const {renderToStaticMarkup}=require('react-dom/server');
const root=path.resolve(__dirname,'..');const tmp=fs.mkdtempSync(path.join(root,'.category-test-'));
try {
  execFileSync(process.execPath,[path.join(root,'node_modules/typescript/bin/tsc'),'--ignoreConfig','--module','commonjs','--jsx','react-jsx','--target','ES2022','--skipLibCheck','--outDir',tmp,path.join(root,'src/CategoryReview.tsx')],{cwd:root,stdio:'inherit'});
  const mod=path.join(tmp,'review.cjs');fs.renameSync(path.join(tmp,'CategoryReview.js'),mod);
  const {DraftCategory,initialDraft,selectedAssignments,rowKey}=require(mod);
  const row={importId:'fake',sequence:1,bookingDate:'2000-01-01',description:'Fictional merchant',amountMinor:-123,categoryId:null,transferId:null,canRemember:true,merchantLabel:'Fictional merchant',suggestedCategoryId:'groceries',suggestionSource:'merchant-rule'};
  const categories=[{id:'groceries',label:'Groceries',kind:'debit'},{id:'fuel',label:'Fuel',kind:'debit'},{id:'salary',label:'Salary',kind:'credit'}];
  const draft=initialDraft(row);assert.deepEqual(draft,{categoryId:'groceries',selected:true,remember:false,source:'merchant-rule'});
  let changed;
  const props={movement:row,draft,categories,busy:false,onChange:d=>changed=d};
  const html=renderToStaticMarkup(React.createElement(DraftCategory,props));
  assert.match(html,/Groceries/);assert.match(html,/Merchant match · not saved/);assert.match(html,/Remember Fictional merchant/);assert.doesNotMatch(html,/Salary/);
  const rendered=DraftCategory(props);const [select,,remember]=rendered.props.children;
  select.props.onChange({target:{value:'fuel'}});assert.deepEqual(changed,{categoryId:'fuel',selected:true,remember:false,source:'manual'});
  remember.props.children[0].props.onChange({target:{checked:true}});assert.equal(changed.remember,true);
  const unknown={...row,sequence:2,suggestedCategoryId:null,suggestionSource:null,canRemember:false};
  const transfer={...row,sequence:3,transferId:'linked'};const saved={...row,sequence:4,categoryId:'fuel'};
  assert.equal(initialDraft(unknown).selected,false);
  assert.deepEqual(selectedAssignments([row,unknown,transfer,saved],{}),[{movement:{importId:'fake',sequence:1},categoryId:'groceries',remember:false}]);
  assert.deepEqual(selectedAssignments([row,unknown,transfer,saved],{[rowKey(row)]:{...draft,selected:false},[rowKey(unknown)]:{categoryId:'fuel',source:'manual',selected:true,remember:true}}),[{movement:{importId:'fake',sequence:2},categoryId:'fuel',remember:false}]);
  assert.deepEqual(selectedAssignments([row],{[rowKey(row)]:{...draft,remember:true}})[0].remember,true);
  const screen=fs.readFileSync(path.join(root,'src/Finance.tsx'),'utf8');
  assert.match(screen,/selectedAssignments\(reviewable,drafts\)/);assert.match(screen,/assignments:selected,confirmed:true/);assert.match(screen,/Approve selected/);assert.match(screen,/merchant-rules/);
  console.log('Category review passed: suggestions, rendered dropdown, correction, remember callback, opt-in payload, transfer/saved exclusions, and bulk wiring.');
} finally {fs.rmSync(tmp,{recursive:true,force:true});}
