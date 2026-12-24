# Draws the app icon: a blue glass ball with a white note.
import sys
from PIL import Image, ImageDraw, ImageFilter
S=1024
def grad(top,bottom,box):
    im=Image.new('RGBA',(S,S)); d=ImageDraw.Draw(im); y0,y1=box
    for y in range(S):
        t=min(1,max(0,(y-y0)/(y1-y0))); d.line([(0,y),(S,y)],fill=tuple(int(a+(b-a)*t) for a,b in zip(top,bottom)))
    return im
def ell(b):
    m=Image.new('L',(S,S)); ImageDraw.Draw(m).ellipse(b,fill=255); return m
out=Image.new('RGBA',(S,S))
out.paste(grad((225,232,240,255),(60,72,88,255),(20,1004)),mask=ell((20,20,1004,1004)))
out.paste(grad((20,26,36,255),(140,160,180,255),(50,974)),mask=ell((50,50,974,974)))
ball=ell((84,84,940,940))
body=grad((96,160,230,255),(20,70,160,255),(84,500)); low=grad((10,48,120,255),(20,96,190,255),(512,940))
body.paste(low.crop((0,512,S,S)),(0,512)); out.paste(body,mask=ball)
glow=Image.new('RGBA',(S,S)); ImageDraw.Draw(glow).ellipse((190,620,834,1180),fill=(110,230,255,230)); glow=glow.filter(ImageFilter.GaussianBlur(90))
clip=Image.new('RGBA',(S,S)); clip.paste(glow,mask=ball); out=Image.alpha_composite(out,clip)
def note(c,off=0):
    im=Image.new('RGBA',(S,S)); d=ImageDraw.Draw(im); o=off
    d.polygon([(400,300+o),(720,235+o),(720,345+o),(400,410+o)],fill=c)
    d.rectangle((400,330+o,446,700+o),fill=c); d.rectangle((674,280+o,720,640+o),fill=c)
    d.ellipse((290,640+o,446,770+o),fill=c); d.ellipse((564,580+o,720,710+o),fill=c); return im
out=Image.alpha_composite(out,note((0,20,60,150),14).filter(ImageFilter.GaussianBlur(14)))
out=Image.alpha_composite(out,note((255,255,255,255)))
shine=grad((255,255,255,200),(255,255,255,20),(100,470)); m=Image.new('L',(S,S)); ImageDraw.Draw(m).ellipse((180,100,844,480),fill=255)
s2=Image.new('RGBA',(S,S)); s2.paste(shine,mask=m); out=Image.alpha_composite(out,s2)
out.save(sys.argv[1],sizes=[(n,n) for n in (16,20,24,32,48,64,128,256)])
