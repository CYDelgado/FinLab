"""Independently fictional two-account transfer matching demo; no real financial data."""
from pathlib import Path
from reportlab.pdfgen import canvas
from reportlab.lib.pagesizes import A4

out=Path(__file__).resolve().parents[1]/"samples"
W,H=A4
c=canvas.Canvas(str(out/"novo-banco-transfers-demo.pdf"),pagesize=A4,invariant=1)
def title(subtitle):
    c.setFont("Helvetica-Bold",15)
    c.drawString(35,H-45,"NOVO BANCO FORMAT - SYNTHETIC TEST")
    c.setFont("Helvetica",9)
    c.drawString(35,H-61,"Fictional data for FinLab parser testing. Not a bank document.")
    c.setFont("Helvetica-Bold",11)
    c.drawString(35,H-90,subtitle)
    c.setFont("Helvetica",9)
def row(y,date="",value="",desc="",debit="",credit="",bal=""):
    c.drawString(34,y,date)
    c.drawString(77,y,value)
    c.drawString(122,y,desc)
    c.drawRightString(437,y,debit)
    c.drawRightString(507,y,credit)
    c.drawRightString(574,y,bal)

def account_header(y, heading_text):
    c.setFont("Helvetica-Bold",9)
    c.drawString(35,y,heading_text+" de 01.04.2025 a 30.04.2025")
    c.setFont("Helvetica-Bold",8)
    y-=24
    c.drawCentredString(55,y,"Data")
    c.drawCentredString(97,y+5,"Data")
    c.drawCentredString(97,y-5,"Valor")
    c.drawCentredString(240,y,"Descritivo")
    c.drawCentredString(405,y,"Débito")
    c.drawCentredString(475,y,"Crédito")
    c.drawCentredString(545,y,"Saldo (Euros)")
    c.line(32,y-12,575,y-12)
    c.setFont("Helvetica",8)
    return y-30

title("INFORMAÇÃO DA CONTA - DEMONSTRAÇÃO")
c.drawString(35,H-124,"Resumo ficticio: duas contas de teste; nao existem identificadores reais.")
c.showPage()
title("MOVIMENTOS DE CONTA")
y=account_header(H-112,"CONTA DEMO DO X")
row(y,"01.04.25","","SALDO ANTERIOR","","","200,00")
row(y-24,"03.04.25","03.04.25","Transferencia ficticia para poupanca","40,00","","160,00")
row(y-48,"05.04.25","05.04.25","Compra exemplo","7,00","","153,00")
row(y-72,"10.04.25","10.04.25","Credito ficticio","","25,00","178,00")
c.setFont("Helvetica-Bold",8)
row(y-96,desc="TOTAL",debit="47,00",credit="25,00")
row(y-116,"30.04.25",desc="SALDO CONTABILÍSTICO",bal="178,00")
row(y-129,desc="SALDO DISPONÍVEL",bal="178,00")
row(y-142,desc="SALDO AUTORIZADO",bal="178,00")
c.showPage()
title("MOVIMENTOS DE CONTA")
y=account_header(H-112,"CONTA DEMO POUPANÇA Y")
row(y,"01.04.25","","SALDO ANTERIOR","","","50,00")
row(y-24,"04.04.25","04.04.25","Transferencia ficticia recebida","","40,00","90,00")
row(y-48,"09.04.25","09.04.25","Transferencia ficticia para corrente","25,00","","65,00")
row(y-72,"16.04.25","16.04.25","Credito exemplo","","3,00","68,00")
c.setFont("Helvetica-Bold",8)
row(y-96,desc="TOTAL",debit="25,00",credit="43,00")
row(y-116,"30.04.25",desc="SALDO CONTABILÍSTICO",bal="68,00")
row(y-129,desc="SALDO DISPONÍVEL",bal="68,00")
row(y-142,desc="SALDO AUTORIZADO",bal="68,00")
c.showPage()
c.save()
