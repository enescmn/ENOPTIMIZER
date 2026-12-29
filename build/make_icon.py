"""Draws the ENOPTIMIZER mark (an 'e' that is also a gauge) at every icon size."""
from PIL import Image, ImageDraw
import math, sys, os
def mark(size, tile=True):
    S=8; n=size*S; im=Image.new("RGBA",(n,n),(0,0,0,0)); d=ImageDraw.Draw(im); k=n/64
    if tile:
        d.rounded_rectangle((0,0,n-1,n-1),radius=14.5*k,fill=(23,25,28,255)); d.rounded_rectangle((0.6*k,0.6*k,n-1-0.6*k,n-1-0.6*k),radius=14*k,outline=(58,63,70,255),width=max(1,int(0.8*k)))
    r=17.5 if tile else 22; w=(6.4 if size>=32 else 7.4) if tile else 6.5; c=32
    def dot(x,y,col): d.ellipse(((x-w/2)*k,(y-w/2)*k,(x+w/2)*k,(y+w/2)*k),fill=col)
    silver=(238,241,244,255); ice=(124,196,242,255)
    for i in range(0,3101): a=math.radians(-i/10); dot(c+r*math.cos(a),c+r*math.sin(a),silver)   # counter-clockwise from the bar end
    x=c-r+w*0.9
    while x<=c+r: dot(x,c,ice); x+=0.1
    return im.resize((size,size),Image.LANCZOS)
out=sys.argv[1]; os.makedirs(out,exist_ok=True); sizes=[16,20,24,32,40,48,64,128,256]; ims=[mark(s) for s in sizes]
ims[-1].save(os.path.join(out,"enoptimizer.ico"),sizes=[(s,s) for s in sizes],append_images=ims[:-1]); mark(512).save(os.path.join(out,"enoptimizer.png"))
