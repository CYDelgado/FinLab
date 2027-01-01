"""Run production SQL, including additive schema and account migration, on fictional data."""
from pathlib import Path
import re,sqlite3
root=Path(__file__).resolve().parents[1]
def sql(file,name):
    return re.search(r'(?:public|private|internal) const string '+name+r'="""(.*?)""";',(root/file).read_text(),re.S).group(1)
ledger="src/FinLab.Api/LedgerStore.cs"
schema=sql(ledger,"Schema")
migration=sql(ledger,"AccountMigration")
movements=sql("src/FinLab.Api/FinanceStore.cs","MovementQuery")
suggestions=sql("src/FinLab.Api/TransferStore.cs","SuggestionsSql")
db=sqlite3.connect(":memory:")
db.execute("PRAGMA foreign_keys=ON")
old=schema.split("CREATE TABLE IF NOT EXISTS ledger_categories")[0].replace("CHECK(bank IN ('Novo Banco','ActivoBank','Revolut','Other'))","CHECK(bank='Novo Banco')") # v0.1.6 DDL
db.executescript(old)
def account(i,bank):
    db.execute("INSERT INTO ledger_accounts VALUES(?,?,?,?,?)",(i,i,i.upper(),bank,"EUR"))
    db.execute("INSERT INTO ledger_imports VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?)",(i,i,(i*64)[:64],1,i,"2025-04-01","2025-04-30",10000,10000,0,0,3,"2025-05-01","test"))
def row(i,seq,day,amount):
    date=f"2025-04-{day:02}"
    db.execute("INSERT INTO ledger_movements VALUES(?,?,?,?,?,?,?,?,?)",(i,seq,date,date,"Fictional movement",amount,10000,1,seq))
account("a","Novo Banco"); account("b","Novo Banco")
row("a",1,3,-4000);row("a",2,4,-700);row("b",1,4,4000)
db.execute("INSERT INTO ledger_transfer_pairs VALUES(?,?,?,?,?,?,?)",("old-link","a",1,"b",1,3,"2025-05-01"))
db.commit()
db.execute("PRAGMA foreign_keys=OFF");db.execute("PRAGMA legacy_alter_table=ON")
db.executescript("BEGIN;"+migration+"COMMIT;")
assert db.execute("PRAGMA foreign_key_check").fetchall()==[]
db.execute("PRAGMA legacy_alter_table=OFF");db.execute("PRAGMA foreign_keys=ON")
db.executescript(schema);db.executescript(schema)
db.execute("INSERT INTO ledger_invoices VALUES(?,?,?,?,?,?,?,?)",("legacy-inv","e"*64,"Fictional legacy","L1","2025-04-04",700,"EUR","2025-05-01"))
db.execute("INSERT INTO ledger_invoice_links VALUES(?,?,?)",("legacy-inv","a",2))
db.commit()
db.executescript(sql("src/FinLab.Api/InvoiceAllocationSchema.cs","Migration"))
assert db.execute("SELECT invoice_id,import_id,sequence,allocated_minor FROM ledger_invoice_links").fetchall()==[("legacy-inv","a",2,700)]
db.execute("DELETE FROM ledger_invoices WHERE id='legacy-inv'")
assert db.execute("SELECT id FROM ledger_transfer_pairs").fetchall()==[("old-link",)]
account("c","ActivoBank");account("d","Revolut")
row("c",1,12,-1200);row("d",1,13,1200);row("c",2,17,-900);row("d",2,20,8000);row("d",3,7,-1800)
assert len(db.execute(suggestions,dict(days=3,limit=51,offset=0)).fetchall())==1
db.execute("INSERT INTO ledger_transfer_pairs VALUES(?,?,?,?,?,?,?)",("cross","c",1,"d",1,3,"2025-05-01"))
db.execute("INSERT INTO ledger_category_assignments VALUES(?,?,?)",("d",3,"groceries"))
db.execute("INSERT INTO ledger_category_assignments VALUES(?,?,?)",("d",2,"salary"))
db.execute("INSERT INTO ledger_invoices VALUES(?,?,?,?,?,?,?,?)",("inv","f"*64,"Fictional shop","D1","2025-04-17",900,"EUR","2025-05-01"))
# Use the actual candidate query's suffix from source, not a reconstruction.
invoice_source=(root/"src/FinLab.Api/InvoiceStore.cs").read_text()
suffix=re.search(r'FinanceStore.MovementQuery\+" "\+"""(.*?)"""',invoice_source,re.S).group(1)
assert [(r[0],r[1]) for r in db.execute(movements+" "+suffix,dict(id="inv"))]==[("c",2)]
db.execute("INSERT INTO ledger_invoice_links VALUES(?,?,?,?)",("inv","c",2,900))
assert not db.execute(movements+" "+suffix,dict(id="inv")).fetchall()
values=db.execute(movements+" WHERE m.booking_date >= $start AND m.booking_date < $end",dict(start="2025-04-01",end="2025-05-01")).fetchall()
assert sum(-r[6] for r in values if r[8] is None and r[6]<0)==3400
assert sum(r[6] for r in values if r[8] is None and r[6]>0)==8000
assert sum(-r[6] for r in values if r[8] is not None and r[6]<0)==5200
assert sum(1 for r in values if r[9] is not None)==1
# invoice debit must not be a transfer, even if exact credit is later imported
row("b",2,17,900)
assert not db.execute(suggestions,dict(days=3,limit=51,offset=0)).fetchall()
try: db.execute("INSERT INTO ledger_transfer_pairs VALUES(?,?,?,?,?,?,?)",("bad","c",2,"b",2,3,"2025-05-01"))
except sqlite3.IntegrityError: pass
else: raise AssertionError("Invoice/transfer conflict allowed")
db.execute("DELETE FROM ledger_imports WHERE id='c'")
assert db.execute("SELECT count(*) FROM ledger_invoices").fetchone()[0]==1
assert db.execute("SELECT count(*) FROM ledger_invoice_links").fetchone()[0]==0
assert db.execute("SELECT count(*) FROM ledger_transfer_pairs").fetchone()[0]==1
assert db.execute("PRAGMA foreign_key_check").fetchall()==[]
print("Finance production SQL: old schema/transfer migration, cross-bank links, category joins, exact invoice candidates, transfer exclusion and cascade passed.")
