// Render the actual action component and exercise its callback without a browser.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {execFileSync} = require('node:child_process');
const React = require('react');
const {renderToStaticMarkup} = require('react-dom/server');
const root = path.resolve(__dirname, '..');
const tmp = fs.mkdtempSync(path.join(root, '.review-test-'));
try {
  execFileSync(process.execPath,[path.join(root,'node_modules/typescript/bin/tsc'),'--ignoreConfig','--module','commonjs','--jsx','react-jsx','--target','ES2022','--skipLibCheck','--outDir',tmp,path.join(root,'src/RowReviewAction.tsx')],{cwd:root,stdio:'inherit'});
  const modulePath = path.join(tmp,'actions.cjs');
  fs.renameSync(path.join(tmp,'RowReviewAction.js'),modulePath);
  const {RowReviewAction,canResolveRow} = require(modulePath);
  const fragment = {status:'Review',bookingDate:null,valueDate:null,amount:null,balanceAfter:null,
    issues:['Possible non-movement text fragment. Check the original PDF; mark as not a movement only if verified.'],page:99,line:17};
  const excluded = {...fragment,status:'Excluded',issues:['Manually confirmed as a non-movement fragment; original text retained.']};
  const render = (row,mode='activo',busy=false) => renderToStaticMarkup(React.createElement(RowReviewAction,{mode,row,busy,onResolve:()=>{}}));
  for(const row of [fragment,{...fragment,canExclude:true},{...fragment,canExclude:false}]) {
    assert.equal(canResolveRow('activo',row),true);
    assert.match(render(row),/<button[^>]*>Not a movement fragment<\/button>/);
    let received;
    RowReviewAction({mode:'activo',row,busy:false,onResolve:r=>received=r}).props.onClick();
    assert.equal(received,row);
  }
  assert.match(render(excluded),/<button[^>]*>Restore<\/button>/);
  let restored;
  RowReviewAction({mode:'activo',row:excluded,busy:false,onResolve:r=>restored=r}).props.onClick();
  assert.equal(restored,excluded);
  assert.match(render(fragment,'activo',true),/disabled=""/);
  for(const row of [{...fragment,issues:['Missing date']},{...fragment,amount:-10},{...fragment,balanceAfter:100},{...fragment,bookingDate:'2000-01-02'},{...fragment,valueDate:'2000-01-02'},{...fragment,status:'Parsed',canExclude:true},{...fragment,status:'Checkpoint',canExclude:true}]) {
    assert.equal(canResolveRow('activo',row),false);
    assert.doesNotMatch(render(row),/<button/);
  }
  assert.match(render({...fragment,issues:['Missing date']}),/Correct extraction/);
  assert.match(render({...fragment,status:'Parsed',amount:-10},'novo'),/>Not a movement<\/button>/);
  assert.match(render({...fragment,status:'Excluded'},'generic'),/>Restore<\/button>/);
  // Ensure the table and action handler use exactly the tested shared gate.
  const review = fs.readFileSync(path.join(root,'src/StatementReview.tsx'),'utf8');
  assert.ok(review.includes('<RowReviewAction mode={mode} row={r} busy={busy} onResolve={toggleExclusion}/>'));
  assert.ok(review.includes('if(busy||!canResolveRow(mode,row))return;'));
  assert.ok(review.includes('void run(updated,true);'));
  assert.ok(review.includes('setExcluded(excludedLines);setFilter'));
  console.log('Review actions passed: fragment button, missing/false flag, callback, restore, busy, protected rows and table wiring.');
} finally {fs.rmSync(tmp,{recursive:true,force:true});}
