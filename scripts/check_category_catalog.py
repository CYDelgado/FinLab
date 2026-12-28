"""Validate additive catalogue migration, group integrity and FK preservation using production SQL."""
from pathlib import Path
import re,sqlite3
root=Path(__file__).resolve().parents[1]
ledger=(root/'src/FinLab.Api/LedgerStore.cs').read_text();catalog=(root/'src/FinLab.Api/CategoryCatalog.cs').read_text()
schema=re.search(r'public const string Schema="""(.*?)""";',ledger,re.S).group(1)
query=re.search(r'public const string CatalogQuery="""(.*?)""";',catalog,re.S).group(1)
# Reconstruct the prior schema using its original stable category IDs, without category metadata.
previous_ids={'groceries','dining','housing','utilities','transport','health','education','shopping','leisure','insurance','tax','other-expense','fuel','sports','subscriptions','electricity','telecom','salary','refund','interest','other-income'}
seed=re.search(r'INSERT OR IGNORE INTO ledger_categories VALUES(.*?);',schema,re.S).group(1)
rows=re.findall(r"\('([^']+)','([^']+)','([^']+)'\)",seed)
old_seed='INSERT OR IGNORE INTO ledger_categories VALUES '+','.join("('%s','%s','%s')"%r for r in rows if r[0] in previous_ids)+';'
old=re.sub(r'INSERT OR IGNORE INTO ledger_categories VALUES.*?;',lambda _:old_seed,schema,count=1,flags=re.S)
old=re.sub(r'CREATE TABLE IF NOT EXISTS ledger_category_details\(.*?(?=CREATE TABLE IF NOT EXISTS ledger_category_assignments)', '',old,flags=re.S)
db=sqlite3.connect(':memory:');db.execute('PRAGMA foreign_keys=ON');db.executescript(old)
db.execute('INSERT INTO ledger_accounts VALUES(?,?,?,?,?)',('a','Demo','DEMO','Novo Banco','EUR'))
db.execute('INSERT INTO ledger_imports VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?)',('i','a','a'*64,1,'signature','2025-05-01','2025-05-31',1000,700,300,0,1,'2025-05-01','old'))
db.execute('INSERT INTO ledger_movements VALUES(?,?,?,?,?,?,?,?,?)',('i',1,'2025-05-01','2025-05-01','Fictional A',-300,700,1,1))
db.execute('INSERT INTO ledger_category_assignments VALUES(?,?,?)',('i',1,'transport'))
db.execute('INSERT INTO ledger_merchant_rules VALUES(?,?,?,?)',('a'*64,'debit','Fictional merchant','transport'));db.commit()
assert db.execute('SELECT count(*) FROM ledger_categories').fetchone()==(len(previous_ids),)
db.executescript(schema);db.executescript(schema)
items={row[0]:row for row in db.execute(query)}
assert len(items)==59 and previous_ids<=items.keys()
assert items['accommodation'][3]=='travel' and items['public-transport'][3]=='transport'
assert items['salary'][3]=='income' and all(v[4]==0 for v in items.values())
assert db.execute('SELECT category_id FROM ledger_category_assignments').fetchall()==[('transport',)]
assert db.execute('SELECT category_id FROM ledger_merchant_rules').fetchall()==[('transport',)]
# Exercise exact custom catalogue SQL and protections (server additionally validates names/limits).
create='INSERT INTO ledger_categories(id,label,kind) VALUES($id,$label,$kind)'
metadata='INSERT INTO ledger_category_details(category_id,group_id,is_custom) VALUES($id,$group,1)'
assert create in catalog and metadata in catalog
db.execute(create,dict(id='custom-test',label='Fictional custom',kind='debit'))
try:db.execute(metadata,dict(id='custom-test',group='income'))
except sqlite3.IntegrityError:pass
else:raise AssertionError('wrong-direction group allowed')
db.execute(metadata,dict(id='custom-test',group='travel'))
assert db.execute(query+' WHERE c.id=?',('custom-test',)).fetchone()==('custom-test','Fictional custom','debit','travel',1)
db.execute('UPDATE ledger_categories SET label=? WHERE id=?',('Renamed','custom-test'))
db.execute('UPDATE ledger_category_assignments SET category_id=? WHERE import_id=? AND sequence=?',('custom-test','i',1))
try:db.execute('DELETE FROM ledger_categories WHERE id=?',('custom-test',))
except sqlite3.IntegrityError:pass
else:raise AssertionError('used category deleted')
db.execute('DELETE FROM ledger_category_assignments WHERE import_id=? AND sequence=?',('i',1))
db.execute('DELETE FROM ledger_categories WHERE id=?',('custom-test',))
assert not db.execute('SELECT 1 FROM ledger_category_details WHERE category_id=?',('custom-test',)).fetchall()
assert not db.execute('PRAGMA foreign_key_check').fetchall()
print('Category catalogue SQL passed: 59 starters, old assignments/rules preserved, custom groups, direction, rename, delete and FK cascade.')
