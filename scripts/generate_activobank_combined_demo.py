"""Generate an independently fictional two-page combined-statement layout.
No actual screenshot, banking data, identifiers, merchant names or bank branding.
"""
from pathlib import Path
from reportlab.pdfgen import canvas
from reportlab.lib.pagesizes import A4
out=Path(__file__).resolve().parents[1]/"samples"/"activobank-combined-demo.pdf"
W,H=A4
c=canvas.Canvas(str(out),pagesize=A4,invariant=1)
def title(page):
    c.setFont("Helvetica-Bold",13);c.drawString(45,H-46,"ActivoBank - fictional combined statement")
    c.setFont("Helvetica",9);c.drawString(45,H-64,f"SYNTHETIC TEST FIXTURE - Page {page}; no real financial information.")
def header(y,shift):
    c.setFont("Courier",8)
    c.drawString(58+shift,y+10,"DATA");c.drawString(86+shift,y+10,"DATA")
    for x,label in [(58,"LANC."),(86,"VALOR"),(115,"DESCRITIVO"),(349,"DEBITO"),(419,"CREDITO"),(515,"SALDO")]:
        c.drawString(x+shift,y,label)
def row(y,shift,booking="",value="",desc="",debit="",credit="",balance=""):
    c.setFont("Courier",8)
    for x,text in [(58,booking),(86,value),(115,desc)]:c.drawString(x+shift,y,text)
    for x,text in [(382,debit),(454,credit),(547,balance)]:c.drawRightString(x+shift,y,text)
title(1)
c.setFont("Helvetica",10)
c.drawString(58,H-140,"EXTRATO COMBINADO - fictional")
c.drawString(58,H-220,"RESUMO DAS CONTAS - fictional information outside the movement table")
c.drawString(58,H-300,"CONTA EXEMPLO                  MOEDA: EUR")
c.setFont("Courier",9);c.drawString(58,H-325,"EXTRATO DE 2025/07/06 A 2025/07/31")
y=H-363;header(y,0)
row(y-14,0,desc="SALDO INICIAL",balance="1 420.37")
row(y-29,0,"07.06","07.05","Fictional purchase A","27.18","","1 393.19")
row(y-44,0,"07.09","07.09","Fictional purchase B","83.64","","1 309.55")
row(y-59,0,"07.12","07.12","Fictional credit C","","213.45","1 523.00")
row(y-74,0,desc="A TRANSPORTAR",balance="1 523.00")
c.showPage()
title(2)
# Page-two position shifts; repeated header must be used rather than previous-page coordinates.
y=H-148;header(y,5)
row(y-14,5,desc="TRANSPORTE",balance="1 523.00")
row(y-29,5,"07.15","07.14","Fictional purchase D","31.52","","1 491.48")
row(y-44,5,"07.21","07.21","Fictional credit E","","1 234.00","2 725.48")
row(y-59,5,"07.29","07.29","Fictional purchase F","19.46","","2 706.02")
row(y-74,5,desc="SALDO FINAL",balance="2 706.02")
row(y-89,5,desc="SALDO DISPONIVEL",balance="2 693.02")
c.setFont("Helvetica",9);c.drawString(58,H-330,"Fictional information after the table. Not a movement.")
c.showPage();c.save()
print(out.name)
