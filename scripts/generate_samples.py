"""Generate fictional PDF fixtures; requires reportlab and Pillow.
No samples reproduce actual bank templates or use real financial or personal data."""
from pathlib import Path
from io import BytesIO
from reportlab.pdfgen import canvas
from reportlab.lib.pagesizes import A4
from reportlab.lib.utils import ImageReader
from PIL import Image, ImageDraw

out = Path(__file__).resolve().parents[1] / "samples"
out.mkdir(exist_ok=True)
W,H = A4

def heading(c, title):
    c.setFont("Helvetica-Bold", 18)
    c.drawString(40,H-46,title)
    c.setFont("Helvetica-Bold",10)
    c.drawString(40,H-69,"SYNTHETIC TEST FIXTURE - NOT A REAL FINANCIAL DOCUMENT")
    c.setFont("Helvetica",10)
    c.drawString(40,H-90,"No real people, accounts, or transactions are represented.")

def statement(name,title,headings,rows,xs):
    c=canvas.Canvas(str(out/name),pagesize=A4,invariant=1)
    heading(c,title)
    c.drawString(40,H-120,"Periodo: 01/11/2026 - 30/11/2026")
    c.drawString(40,H-140,"Saldo inicial: 1.000,00 EUR")
    c.setFont("Helvetica-Bold",10)
    for x,s in zip(xs,headings):c.drawString(x,H-185,s)
    c.line(40,H-193,W-40,H-193)
    c.setFont("Helvetica",10)
    for i,row in enumerate(rows):
        for x,s in zip(xs,row):c.drawString(x,H-217-i*28,s)
    c.drawString(40,H-360,"Saldo final: 1.045,25 EUR")
    c.showPage();c.save()

statement("revolut-demo.pdf","Revolut - Account statement (DEMO)",
 ["Date","Description","Money out","Money in","Balance"],
 [["01 Nov 2026","Cafe Demo","5.00","","995.00"],["02 Nov 2026","Grocer Demo","49.75","","945.25"],["03 Nov 2026","Example credit","","100.00","1045.25"]],
 [40,134,320,405,487])
statement("activobank-demo.pdf","ActivoBank - Extrato de movimentos (DEMO)",
 ["Data","Data valor","Descricao","Debito","Credito","Saldo"],
 [["01/11/2026","01/11","COMPRA CAFE DEMO","5,00","","995,00"],["02/11/2026","02/11","COMPRA LOJA DEMO","49,75","","945,25"],["03/11/2026","03/11","CREDITO DEMO","","100,00","1.045,25"]],
 [40,111,178,365,430,490])
statement("novo-banco-demo.pdf","Novo Banco - Extrato (DEMO)",
 ["Data","Descricao","Movimento","Saldo"],
 [["2026-11-01","PAGAMENTO CAFE DEMO","-5,00","995,00"],["2026-11-02","PAGAMENTO LOJA DEMO","-49,75","945,25"],["2026-11-03","CREDITO DEMO","+100,00","1.045,25"]],
 [40,135,380,480])
c=canvas.Canvas(str(out/"invoice-demo.pdf"),pagesize=A4,invariant=1)
heading(c,"Fatura - Loja Exemplo (DEMO)")
c.drawString(40,H-120,"Data: 02/11/2026")
c.drawString(40,H-145,"Artigo                                  Quantidade              Total")
c.drawString(40,H-170,"Alimentos                                  1                      35,00")
c.drawString(40,H-195,"Limpeza                                    1                      14,75")
c.drawString(40,H-230,"Total: 49,75 EUR")
c.showPage();c.save()

image = Image.new("RGB",(850,1100),"white")
d=ImageDraw.Draw(image)
d.text((80,80),"SYNTHETIC SCANNED RECEIPT",fill="black")
d.text((80,150),"NO EMBEDDED PDF TEXT",fill="black")
d.text((80,220),"DEMO TOTAL 9.99 EUR",fill="black")
buffer=BytesIO();image.save(buffer,format="PNG");buffer.seek(0)
c=canvas.Canvas(str(out/"scan-demo.pdf"),pagesize=A4,invariant=1)
c.drawImage(ImageReader(buffer),40,40,width=W-80,height=H-80,preserveAspectRatio=True)
c.showPage();c.save()

buffer.seek(0)
c=canvas.Canvas(str(out/"mixed-demo.pdf"),pagesize=A4,invariant=1)
heading(c,"Mixed text and image - demo")
c.drawString(40,H-120,"This page contains selectable text.")
c.showPage()
c.drawImage(ImageReader(buffer),40,40,width=W-80,height=H-80,preserveAspectRatio=True)
c.showPage();c.save()
