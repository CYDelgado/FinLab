"""Execute production matching SQL and invariant triggers using only fictional rows."""
from pathlib import Path
import re
import sqlite3

root=Path(__file__).resolve().parents[1]
def sql(file,name):
    return re.search(r'public const string '+name+r'="""(.*?)""";',(root/file).read_text(),re.S).group(1)
schema=sql("src/FinLab.Api/LedgerStore.cs","Schema")
suggestions=sql("src/FinLab.Api/TransferStore.cs","SuggestionsSql")
confirmed=sql("src/FinLab.Api/TransferStore.cs","ConfirmedSql")
db=sqlite3.connect(":memory:")
db.execute("PRAGMA foreign_keys=ON")
# Simulate v0.1.5 database before additive migration.
db.executescript(schema.split("CREATE INDEX IF NOT EXISTS ix_ledger_movements_amount_date")[0])
for i in ("a","b","c"):
    db.execute("INSERT INTO ledger_accounts VALUES (?,?,?,?,?)",(i,i,i.upper(),"Novo Banco","EUR"))
    db.execute("INSERT INTO ledger_imports VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?)",(i,i,i*64,1,i,"2025-04-01","2025-04-30",10000,10000,0,0,3,"2025-05-01","test"))
def movement(i,seq,day,amount):
    date=f"2025-04-{day:02d}"
    db.execute("INSERT INTO ledger_movements VALUES (?,?,?,?,?,?,?,?,?)",(i,seq,date,date,"Fictional example",amount,10000,1,seq))
movement("a",1,3,-4000)
movement("a",2,4,4000) # same account: never a candidate
movement("a",3,10,-2500)
movement("b",1,4,4000)
movement("b",2,11,2500)
movement("b",3,3,3999) # different amount
movement("c",1,5,4000) # ambiguous alternative
movement("c",2,22,2500) # outside window
db.commit()
db.executescript(schema)
db.executescript(schema)
assert db.execute("SELECT COUNT(*) FROM ledger_movements").fetchone()[0]==8
def candidates(days=3,limit=51,offset=0):
    return db.execute(suggestions,dict(days=days,limit=limit,offset=offset)).fetchall()
r=candidates()
assert len(r)==3 and not candidates(0)
assert {(x[0],x[1],x[11],x[12]) for x in r}=={("a",1,"b",1),("a",1,"c",1),("a",3,"b",2)}
assert all(x[23]==2 for x in r if x[1]==1)
assert candidates(limit=1,offset=1)[0][23]==2
def link(id,d,ds,c,cs,days):
    db.execute("INSERT INTO ledger_transfer_pairs VALUES (?,?,?,?,?,?,?)",(id,d,ds,c,cs,days,"2025-05-01"))
def reject(*args):
    try:link(*args)
    except sqlite3.IntegrityError:return
    raise AssertionError("Invalid pair accepted")
reject("same","a",1,"a",2,3)
reject("wrong","a",1,"b",3,3)
reject("far","a",3,"c",2,7)
reject("date","a",1,"b",1,0)
reject("reversed","b",1,"a",1,3)
link("p1","a",1,"b",1,3)
reject("reuse","a",1,"c",1,3)
assert len(candidates())==1
assert len(db.execute(confirmed,dict(limit=51,offset=0)).fetchall())==1
assert db.execute("SELECT SUM(-m.amount_minor) FROM ledger_transfer_pairs p JOIN ledger_movements m ON m.import_id=p.debit_import_id AND m.sequence=p.debit_sequence").fetchone()[0]==4000
db.execute("DELETE FROM ledger_transfer_pairs WHERE id='p1'")
assert len(candidates())==3
link("p2","a",1,"b",1,3)
db.execute("DELETE FROM ledger_imports WHERE id='b'")
assert not db.execute(confirmed,dict(limit=51,offset=0)).fetchall()
assert db.execute("SELECT amount_minor FROM ledger_movements WHERE import_id='a' AND sequence=1").fetchone()[0]==-4000
assert db.execute("PRAGMA foreign_key_check").fetchall()==[]
print("Transfer production SQL: migration, date windows, exact cents, ambiguity before pagination, confirmation invariants, one-to-one pairing, undo and cascade passed.")
