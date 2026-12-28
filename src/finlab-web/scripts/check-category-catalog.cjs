const assert=require('node:assert/strict');const fs=require('node:fs');const path=require('node:path');
const React=require('react');const {renderToStaticMarkup}=require('react-dom/server');const {execFileSync}=require('node:child_process');
const root=path.resolve(__dirname,'..');const tmp=fs.mkdtempSync(path.join(root,'.catalog-test-'));
try {
  execFileSync(process.execPath,[path.join(root,'node_modules/typescript/bin/tsc'),'--ignoreConfig','--module','commonjs','--jsx','react-jsx','--target','ES2022','--skipLibCheck','--outDir',tmp,path.join(root,'src/CategoryReview.tsx'),path.join(root,'src/CategoryManager.tsx')],{cwd:root,stdio:'inherit'});
  fs.writeFileSync(path.join(tmp,'package.json'),'{"type":"commonjs"}');
  const {CategoryOptions}=require(path.join(tmp,'CategoryReview.js'));const {CategoryManager}=require(path.join(tmp,'CategoryManager.js'));
  const groups=[{id:'travel',label:'Travel & accommodation',kind:'debit'},{id:'transport',label:'Transport & vehicles',kind:'debit'},{id:'income',label:'Income & reimbursements',kind:'credit'}];
  const categories=[{id:'accommodation',label:'Hotels & accommodation',kind:'debit',groupId:'travel',groupLabel:'Travel & accommodation',custom:false},{id:'public-transport',label:'Public transport & passes',kind:'debit',groupId:'transport',groupLabel:'Transport & vehicles',custom:false},{id:'custom-x',label:'Fictional travel',kind:'debit',groupId:'travel',groupLabel:'Travel & accommodation',custom:true},{id:'salary',label:'Salary',kind:'credit',groupId:'income',groupLabel:'Income & reimbursements',custom:false}];
  const render=(Component,props)=>renderToStaticMarkup(React.createElement(Component,props));
  const debit=render(CategoryOptions,{categories,kind:'debit'});
  assert.match(debit,/optgroup label="Transport &amp; vehicles"/);assert.match(debit,/Public transport &amp; passes/);
  assert.match(debit,/optgroup label="Travel &amp; accommodation"/);assert.match(debit,/Hotels &amp; accommodation/);assert.match(debit,/Fictional travel/);assert.doesNotMatch(debit,/Salary/);
  const credit=render(CategoryOptions,{categories,kind:'credit'});assert.match(credit,/Salary/);assert.doesNotMatch(credit,/Hotels/);
  const manager=render(CategoryManager,{categories,groups,busy:false,onCreate:async()=>true,onRename:async()=>true,onRemove:async()=>true});
  assert.match(manager,/Category name/);assert.match(manager,/Choose a group/);assert.match(manager,/Add category/);assert.match(manager,/Your categories/);assert.match(manager,/Fictional travel/);assert.match(manager,/Rename/);assert.match(manager,/Remove/);assert.match(manager,/Browse all categories by group/);
  const defaultsOnly=render(CategoryManager,{categories:categories.filter(c=>!c.custom),groups,busy:false,onCreate:async()=>true,onRename:async()=>true,onRemove:async()=>true});
  assert.doesNotMatch(defaultsOnly,/Your categories|>Rename<|>Remove</);
  const finance=fs.readFileSync(path.join(root,'src/Finance.tsx'),'utf8');assert.match(finance,/onCreate=\{createCategory\} onRename=\{renameCategory\} onRemove=\{removeCategory\}/);
  assert.match(finance,/financeApi<Category>\('\/api\/finance\/categories',jsonPost\(request\)\)/);assert.match(finance,/method:'PUT'/);assert.match(finance,/method:'DELETE'/);
  console.log('Category catalogue UI passed: direction-filtered groups, custom options, creation form, custom-only controls, and API wiring.');
} finally{fs.rmSync(tmp,{recursive:true,force:true});}
