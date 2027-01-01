const assert=require('node:assert/strict');const fs=require('node:fs');const path=require('node:path');
const React=require('react');const {renderToStaticMarkup}=require('react-dom/server');const {execFileSync}=require('node:child_process');
const root=path.resolve(__dirname,'..');const tmp=fs.mkdtempSync(path.join(root,'.catalog-test-'));
try {
  execFileSync(process.execPath,[path.join(root,'node_modules/typescript/bin/tsc'),'--ignoreConfig','--module','commonjs','--jsx','react-jsx','--target','ES2022','--skipLibCheck','--outDir',tmp,path.join(root,'src/Planning.tsx')],{cwd:root,stdio:'inherit'});
  fs.writeFileSync(path.join(tmp,'package.json'),'{"type":"commonjs"}');
  const {default:Planning,cents}=require(path.join(tmp,'Planning.js'));
  for(const [input,expected] of [['1.01','101'],['12,3','1230'],['0,01','1'],['0001','100'],[' 12.34 ','1234'],['999999999999.99','99999999999999'],['0',null],['-1',null],['1.001',null],['1e2',null],['1,000.00',null],['',null]])assert.equal(cents(input),expected,input);
  const view=renderToStaticMarkup(React.createElement(Planning));assert.match(view,/Reports &amp; budgets/);assert.match(view,/Monthly category budgets/);assert.match(view,/Categorised|categorised/);assert.match(view,/Save \/ update budget/);
  const invoice=fs.readFileSync(path.join(root,'src/Invoices.tsx'),'utf8');assert.match(invoice,/\/api\/invoices\/allocate/);assert.match(invoice,/availableMinor/);assert.match(invoice,/Confirm allocation/);
  console.log('Planning UI passed: exact-cent inputs, budget form and allocation wiring.');
} finally{fs.rmSync(tmp,{recursive:true,force:true});}
