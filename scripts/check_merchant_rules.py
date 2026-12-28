"""Exercise schema and merchant rule SQL directly on a synthetic SQLite database."""
from pathlib import Path
import sqlite3,re
root=Path(__file__).resolve().parents[1]
ledger=(root/'src/FinLab.Api/LedgerStore.cs').read_text();merchant=(root/'src/FinLab.Api/MerchantCategorizer.cs').read_text()
schema=re.search(r'public const string Schema="""(.*?)""";',ledger,re.S).group(1)
remember=re.search(r'"""(\s*INSERT INTO ledger_merchant_rules.*?)"""',merchant,re.S).group(1)
apply=re.search(r'"""(\s*INSERT INTO ledger_category_assignments.*?)"""',merchant,re.S).group(1)
db=sqlite3.connect(':memory:');db.execute('PRAGMA foreign_keys=ON')
# Simulate v0.2.3 schema with existing movement + category, then upgrade in place.
old=re.sub(r'CREATE TABLE IF NOT EXISTS ledger_merchant_rules\(.*?(?=CREATE TABLE IF NOT EXISTS ledger_invoices)', '',schema,flags=re.S)
db.executescript(old)
db.execute('INSERT INTO ledger_accounts VALUES(?,?,?,?,?)',('a','Demo','DEMO','Novo Banco','EUR'))
db.execute('INSERT INTO ledger_imports VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?)',('i','a','a'*64,1,'sig','2025-05-01','2025-05-31',1000,700,300,0,2,'2025-05-01','old'))
db.execute('INSERT INTO ledger_movements VALUES(?,?,?,?,?,?,?,?,?)',('i',1,'2025-05-01','2025-05-01','Fictional A',-100,900,1,1))
db.execute('INSERT INTO ledger_movements VALUES(?,?,?,?,?,?,?,?,?)',('i',2,'2025-05-02','2025-05-02','Fictional B',-200,700,1,2))
db.execute('INSERT INTO ledger_category_assignments VALUES(?,?,?)',('i',1,'shopping'));db.commit()
db.executescript(schema);db.executescript(schema)
assert db.execute('SELECT category_id FROM ledger_category_assignments').fetchall()==[('shopping',)]
rule=dict(key='a'*64,kind='debit',label='Fictional merchant',category='groceries');db.execute(remember,rule)
assert db.execute(apply,dict(id='i',seq=2,category='groceries',kind='debit')).rowcount==1
assert db.execute(apply,dict(id='i',seq=1,category='groceries',kind='debit')).rowcount==0
assert db.execute(apply,dict(id='i',seq=2,category='salary',kind='debit')).rowcount==0
try:db.execute(remember,dict(rule,category='salary'))
except sqlite3.IntegrityError:pass
else:raise AssertionError('wrong-direction update accepted')
try:db.execute(remember,dict(rule,key='b'*64,category='salary'))
except sqlite3.IntegrityError:pass
else:raise AssertionError('wrong-direction insert accepted')
db.execute(remember,dict(rule,category='fuel'));assert db.execute('SELECT category_id FROM ledger_merchant_rules').fetchone()==('fuel',)
db.execute('DELETE FROM ledger_merchant_rules WHERE merchant_key=? AND kind=?',(rule['key'],rule['kind']))
assert db.execute('SELECT category_id FROM ledger_category_assignments ORDER BY sequence').fetchall()==[('shopping',),('groceries',)]
assert not db.execute('PRAGMA foreign_key_check').fetchall()
print('Merchant rule SQL: additive migration, saved categories preserved, exact assignment, direction, update, no overwrite and forget passed.')
