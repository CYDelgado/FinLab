"""Portable Poppler geometry/fixture check; not a substitute for executing the C# parser."""
from pathlib import Path
from decimal import Decimal
import subprocess
import xml.etree.ElementTree as ET
root=Path(__file__).resolve().parents[1]
pdf=root/"samples"/"activobank-combined-demo.pdf"
data=subprocess.check_output(["pdftotext","-bbox",str(pdf),"-"])
doc=ET.fromstring(data)
pages=[node for node in doc.iter() if node.tag.rsplit("}",1)[-1]=="page"]
observed=None
movement_count=0
debits=credits=Decimal("0")
for p in pages:
    words=[(float(w.attrib["xMin"]),float(w.attrib["xMax"]),float(w.attrib["yMin"]),float(w.attrib["yMax"]),w.text or "") for w in p.iter() if w.tag.rsplit("}",1)[-1]=="word"]
    lines=[]
    for w in sorted(words,key=lambda w:((w[2]+w[3])/2,w[0])):
        center=(w[2]+w[3])/2
        if lines and abs(center-(lines[-1][0][2]+lines[-1][0][3])/2)<=2:lines[-1].append(w)
        else:lines.append([w])
    lines=[sorted(l,key=lambda w:w[0]) for l in lines]
    i,head=next((i,l) for i,l in enumerate(lines) if {"LANC.","VALOR","DESCRITIVO","DEBITO","CREDITO","SALDO"}<=set(w[4] for w in l))
    h={w[4]:w for w in head}
    a,b,d,dr,cr,bal=(h[k] for k in ("LANC.","VALOR","DESCRITIVO","DEBITO","CREDITO","SALDO"))
    mid=lambda w:(w[0]+w[1])/2
    gap=b[0]-a[0];mgap=mid(cr)-mid(dr)
    edges=[max(0,a[0]-gap*.45),b[0]-gap*.08,d[0]-gap*.08,dr[0]-mgap*.28,(mid(dr)+mid(cr))/2,(mid(cr)+mid(bal))/2,float(p.attrib["width"])+1]
    for line in lines[i+1:]:
        cells=[" ".join(w[4] for w in line if lo<=mid(w)<hi) for lo,hi in zip(edges,edges[1:])]
        booking,value,desc,debit,credit,balance=cells
        if desc=="SALDO INICIAL":
            assert observed is None
            observed=Decimal(balance.replace(" ",""))
        elif desc in ("A TRANSPORTAR","TRANSPORTE","SALDO FINAL"):
            assert observed==Decimal(balance.replace(" ",""))
        elif booking[:2]=="07" and "." in booking:
            amount=lambda s:Decimal(s.replace(" ","")) if s else Decimal(0)
            out,inc=amount(debit),amount(credit)
            assert bool(out)!=bool(inc)
            observed=observed-out+inc
            assert observed==amount(balance)
            debits+=out;credits+=inc;movement_count+=1
assert movement_count==6 and observed==Decimal("2706.02") and debits==Decimal("161.80") and credits==Decimal("1447.45")
print("ActivoBank fictional Poppler geometry: page-specific header boundaries, six movements, checkpoints and cents agree.")
