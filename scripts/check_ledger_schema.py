"""Portable SQLite DDL smoke test against the actual C# schema. No financial data used."""
from pathlib import Path
import re
import sqlite3

source=(Path(__file__).resolve().parents[1]/"src/FinLab.Api/LedgerStore.cs").read_text()
schema=re.search(r'public const string Schema="""(.*?)""";',source,re.S).group(1)
db=sqlite3.connect(":memory:")
db.execute("PRAGMA foreign_keys=ON")
db.executescript(schema)
db.executescript(schema)  # safe on restart
db.executemany("INSERT INTO ledger_accounts VALUES (?,?,?,?,?)",[
    ("a","Fictional 1","FICTIONAL 1","Novo Banco","EUR"),
    ("b","Fictional 2","FICTIONAL 2","Novo Banco","EUR"),
])
columns="id, account_id, source_hash, source_account_index, content_signature, period_start, period_end, opening_minor, closing_minor, debit_minor, credit_minor, movement_count, imported_at, parser_version"
stmt=f"INSERT INTO ledger_imports({columns}) VALUES ({','.join('?'*14)})"
values=("i1","a","a"*64,1,"hash","2025-01-01","2025-01-31",10000,9500,500,0,1,"2025-02-01","test")
db.execute(stmt,values)
db.execute("INSERT INTO ledger_movements VALUES (?,?,?,?,?,?,?,?,?)",("i1",1,"2025-01-03","2025-01-03","Synthetic example",-500,9500,1,1))
for other in [("i2","b",*values[2:]), ("i3","a",values[2],2,*values[4:])]:
    try:db.execute(stmt,other)
    except sqlite3.IntegrityError:pass
    else:raise AssertionError("Expected duplicate constraint")
assert db.execute("SELECT COUNT(*) FROM ledger_imports").fetchone()[0]==1
assert db.execute("SELECT typeof(amount_minor),typeof(balance_minor) FROM ledger_movements").fetchone()==("integer","integer")
db.commit()
db.execute("DELETE FROM ledger_imports WHERE id='i1'")
assert db.execute("SELECT COUNT(*) FROM ledger_movements").fetchone()[0]==0
db.rollback()
assert db.execute("SELECT COUNT(*) FROM ledger_movements").fetchone()[0]==1
db.close()
print("Ledger production schema: schema reapply, uniqueness, integer storage, foreign key cascade and rollback passed.")
