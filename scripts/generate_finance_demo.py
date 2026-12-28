"""Generate fictional cross-bank movements and an invoice for the integrated release."""
from pathlib import Path
from reportlab.pdfgen import canvas
from reportlab.lib.pagesizes import A4
out=Path(__file__).resolve().parents[1]/"samples"
W,H=A4
def statement(name,title,headings,rows,xs,opening,closing,debits,credits):
    c=canvas.Canvas(str(out/name),pagesize=A4,invariant=1)
    c.setFont("Helvetica-Bold",16);c.drawString(40,H-45,title)
    c.setFont("Helvetica",9);c.drawString(40,H-64,"SYNTHETIC TEST FIXTURE - not a real bank document.")
    c.drawString(40,H-100,"Period: 01/04/2025 to 30/04/2025")
    c.drawString(40,H-118,"Opening: "+opening+" EUR")
    c.setFont("Helvetica-Bold",9)
    for x,s in zip(xs,headings):c.drawString(x,H-158,s)
    c.line(40,H-166,W-40,H-166)
    c.setFont("Helvetica",9)
    for i,row in enumerate(rows):
        for x,s in zip(xs,row):c.drawString(x,H-188-i*26,s)
    c.drawString(40,H-285,"Closing: "+closing+" EUR")
    c.drawString(40,H-303,"Verified total debits: "+debits+" EUR")
    c.drawString(40,H-321,"Verified total credits: "+credits+" EUR")
    c.showPage();c.save()
statement("finlab-revolut-demo.pdf","Revolut - fictional account statement",
    ["Date","Description","Money out","Money in","Balance"],
    [["07 Apr 2025","Grocer example","18.00","","12.00"],
     ["13 Apr 2025","Transfer received","","12.00","24.00"],
     ["20 Apr 2025","Pay example","","80.00","104.00"]],
    [40,134,320,405,487],"30.00","104.00","18.00","92.00")
statement("finlab-activobank-demo.pdf","ActivoBank - fictional extrato de movimentos",
    ["Data","Data valor","Descricao","Debito","Credito","Saldo"],
    [["12/04/2025","12/04","Transfer example","12,00","","88,00"],
     ["17/04/2025","17/04","Shop example","9,00","","79,00"],
     ["25/04/2025","25/04","Refund example","","6,00","85,00"]],
    [40,111,178,365,430,490],"100,00","85,00","21,00","6,00")
c=canvas.Canvas(str(out/"finlab-invoice-demo.pdf"),pagesize=A4,invariant=1)
c.setFont("Helvetica-Bold",16);c.drawString(40,H-45,"Fatura - Fictional Shop")
c.setFont("Helvetica",10)
for i,line in enumerate(["SYNTHETIC TEST FIXTURE - no real financial data.","Referencia: DEMO-009","Data: 17/04/2025","Item: Fictional product","Total: 9,00 EUR"]):
    c.drawString(40,H-82-i*22,line)
c.showPage();c.save()
