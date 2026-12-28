"""Generate a fictitious image-only statement with deliberately bad invisible text."""
from pathlib import Path
from io import BytesIO
from PIL import Image, ImageDraw, ImageFont
from reportlab.pdfgen import canvas
from reportlab.lib.pagesizes import A4
from reportlab.lib.utils import ImageReader
out=Path(__file__).resolve().parents[1]/"samples"
im=Image.new("RGB",(1240,1754),"white")
d=ImageDraw.Draw(im)
font=ImageFont.truetype("DejaVuSans.ttf",28)
bold=ImageFont.truetype("DejaVuSans-Bold.ttf",34)
d.text((80,70),"SYNTHETIC OCR TEST",font=bold,fill="black")
d.text((80,150),"EXAMPLE STATEMENT - FICTIONAL",font=font,fill="black")
d.text((80,220),"Date",font=font,fill="black")
d.text((310,220),"Description",font=font,fill="black")
d.text((780,220),"Debit",font=font,fill="black")
d.text((1000,220),"Balance",font=font,fill="black")
d.line((80,260,1160,260),fill="black",width=3)
for y,values in [(310,["04/01/2025","DEMO BOOK","12.50","87.50"]),(370,["05/01/2025","DEMO SHOP","7.00","80.50"])]:
    for x,value in zip([80,310,780,1000],values): d.text((x,y),value,font=font,fill="black")
b=BytesIO();im.save(b,format="PNG");b.seek(0)
c=canvas.Canvas(str(out/"ocr-recovery-demo.pdf"),pagesize=A4,invariant=1)
w,h=A4
c.drawImage(ImageReader(b),0,0,width=w,height=h)
# Off-page and abnormally long text simulates an unusable extraction layer.
t=c.beginText(20,h+4000);t.setFont("Helvetica",9);t.setTextRenderMode(3);t.textLine("QZ"*180);c.drawText(t)
c.showPage();c.save()
