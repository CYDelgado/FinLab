"""Independently designed synthetic fixture for parser tests.
Only generic structural features of the observed table are modeled.
No real document image, bank branding, identifiers, transactions, dates, or figures are used."""
from pathlib import Path
from reportlab.pdfgen import canvas
from reportlab.lib.pagesizes import A4

out=Path(__file__).resolve().parents[1]/"samples"
W,H=A4
c=canvas.Canvas(str(out/"novo-banco-format-demo.pdf"),pagesize=A4,invariant=1)
def title(subtitle):
    c.setFont("Helvetica-Bold",15)
    c.drawString(35,H-45,"NOVO BANCO FORMAT - SYNTHETIC TEST")
    c.setFont("Helvetica",9)
    c.drawString(35,H-61,"Fictional data for FinLab parser testing. Not a bank document.")
    c.setFont("Helvetica-Bold",11)
    c.drawString(35,H-90,subtitle)
    c.setFont("Helvetica",9)
def table_header():
    title("MOVIMENTOS DE CONTA")
    c.drawString(35,H-112,"Periodo de 01.02.2025 a 28.02.2025")
    c.setFont("Helvetica-Bold",8)
    y=H-140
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
def row(y,date="",value="",desc="",debit="",credit="",bal=""):
    c.drawString(34,y,date)
    c.drawString(77,y,value)
    c.drawString(122,y,desc)
    c.drawRightString(437,y,debit)
    c.drawRightString(507,y,credit)
    c.drawRightString(574,y,bal)

title("INFORMAÇÃO DA CONTA - DEMONSTRAÇÃO")
c.drawString(35,H-124,"Resumo ficticio: esta pagina nao contem uma tabela de movimentos.")
# Deliberate date-and-amount line: parser must ignore account summary before table.
c.drawString(35,H-151,"01.02.2025   Exemplo de resumo     700,00")
c.showPage()
y=table_header()
row(y,"01.02.25","","SALDO ANTERIOR","","","320,00")
row(y-24,"03.02.25","03.02.25","Compra loja fictícia A","12,40","","307,60")
row(y-35,desc="Descrição complementar inventada")
row(y-58,"04.02.25","03.02.25","Compra exemplo B","4,65","","302,95")
c.showPage()
y=table_header()
row(y,"07.02.25","07.02.25","Crédito exemplo","","90,00","392,95")
row(y-24,"10.02.25","10.02.25","Pagamento fictício C","36,20","","356,75")
c.setFont("Helvetica-Bold",8)
row(y-50,desc="TOTAL",debit="53,25",credit="90,00")
row(y-70,"28.02.25",desc="SALDO CONTABILÍSTICO",bal="356,75")
# These informational balances deliberately differ from the accounting balance.
row(y-83,desc="SALDO DISPONÍVEL",bal="350,00")
row(y-96,desc="SALDO AUTORIZADO",bal="450,00")
c.showPage();c.save()

# Integrated, fictional statement: each account has its own table. The first table
# finishes partway down a movement page, and the next starts on that SAME page.
c=canvas.Canvas(str(out/"novo-banco-integrated-demo.pdf"),pagesize=A4,invariant=1)
title("INFORMAÇÃO DA CONTA - DEMONSTRAÇÃO")
c.drawString(35,H-124,"Resumo ficticio: duas contas de teste; nao existem identificadores reais.")
c.showPage()
def account_header(y, heading_text):
    c.setFont("Helvetica-Bold",9)
    c.drawString(35,y,heading_text+" de 01.03.2025 a 31.03.2025")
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

title("MOVIMENTOS DE CONTA")
y=account_header(H-112,"CONTA DEMO DO A")
row(y,"01.03.25","","SALDO ANTERIOR","","","240,00")
row(y-24,"03.03.25","03.03.25","Pagamento exemplo D","15,00","","225,00")
row(y-48,"04.03.25","04.03.25","Crédito exemplo E","","75,00","300,00")
c.setFont("Helvetica-Bold",8)
row(y-72,desc="TOTAL",debit="15,00",credit="75,00")
row(y-92,"31.03.25",desc="SALDO CONTABILÍSTICO",bal="300,00")
row(y-105,desc="SALDO DISPONÍVEL",bal="290,00")
row(y-118,desc="SALDO AUTORIZADO",bal="350,00")
# Distinct account table begins lower on the SAME page.
z=account_header(y-156,"CONTA DEMO POUPANÇA B")
row(z,"01.03.25","","SALDO ANTERIOR","","","50,00")
row(z-24,"05.03.25","05.03.25","Movimento de exemplo F","8,00","","42,00")
row(z-48,"06.03.25","06.03.25","Crédito de exemplo G","","20,00","62,00")
c.showPage()
title("MOVIMENTOS DE CONTA")
z=account_header(H-112,"CONTA DEMO POUPANÇA B")
row(z,"07.03.25","07.03.25","Crédito fictício H","","5,25","67,25")
row(z-11,desc="Texto complementar de exemplo")
c.setFont("Helvetica-Bold",8)
row(z-40,desc="TOTAL",debit="8,00",credit="25,25")
row(z-60,"31.03.25",desc="SALDO CONTABILÍSTICO",bal="67,25")
row(z-73,desc="SALDO DISPONÍVEL",bal="65,00")
row(z-86,desc="SALDO AUTORIZADO",bal="80,00")
c.showPage();c.save()
