"""市镇·名家页的素材(2026-12-31)：陈列厅两层(窗外的城 view、墙与地 hall，窗洞是空的，建筑夹在当中)、十五样作品、画架与书案、四枚行当图标。
用法：python Tools/IconForge/gallery_forge.py  → GameResources/ui/shell/gallery/*.png 与 GameResources/ui/shell/{palette,bust,dome,lyre}.png
作品按 work_<行当>_<样式> 取名，次序同 ArtMaster 的行当与语言文件里的 renaissance_work_*；游戏里怎么摆见 Scripts/UI/Shell/Pages/TownsPage.Art.cs"""
import os, pathlib, sys
import math
import numpy as np
from PIL import Image,ImageDraw
HERE=pathlib.Path(__file__).resolve().parent
os.chdir(HERE); sys.path.insert(0,str(HERE))
import imperial_forge as jf
OUT=HERE.parent.parent/'GameResources/ui/shell'
SSQ=6
def hexc(h,k=1.0): return tuple(max(0,min(255,int(int(h[i:i+2],16)*k))) for i in (1,3,5))+(255,)
class Art:
    def __init__(s,w,h): s.w,s.h=w,h; s.im=Image.new('RGBA',(w*SSQ,h*SSQ),(0,0,0,0)); s.d=ImageDraw.Draw(s.im)
    def p(s,pts): return [(x*SSQ,y*SSQ) for x,y in pts]
    def poly(s,pts,c,k=1): s.d.polygon(s.p(pts),fill=hexc(c,k))
    def rect(s,x0,y0,x1,y1,c,k=1): s.d.rectangle([x0*SSQ,y0*SSQ,x1*SSQ-1,y1*SSQ-1],fill=hexc(c,k))
    def ell(s,cx,cy,rx,ry,c,k=1): s.d.ellipse([(cx-rx)*SSQ,(cy-ry)*SSQ,(cx+rx)*SSQ,(cy+ry)*SSQ],fill=hexc(c,k))
    def pie(s,cx,cy,rx,ry,a,b,c,k=1): s.d.pieslice([(cx-rx)*SSQ,(cy-ry)*SSQ,(cx+rx)*SSQ,(cy+ry)*SSQ],a,b,fill=hexc(c,k))
    def line(s,pts,c,w=1,k=1): s.d.line(s.p(pts),fill=hexc(c,k),width=max(1,int(w*SSQ)),joint='curve')
    def out(s,colors=28,edge=True,light=0):
        a=np.asarray(s.im,np.float32).copy()
        if light:   # 左上来光：按横向明暗
            g=np.linspace(1+light,1-light,a.shape[1])[None,:,None]; a[...,:3]=np.clip(a[...,:3]*g,0,255)
        im=Image.fromarray(a.astype(np.uint8)).resize((s.w,s.h),Image.BOX); a=np.asarray(im).copy(); on=a[...,3]>120
        q=np.asarray(Image.fromarray(a[...,:3]).quantize(colors,method=Image.Quantize.MEDIANCUT).convert('RGB'))
        o=np.zeros((s.h+2,s.w+2,4),np.uint8); o[1:-1,1:-1,:3]=q; o[1:-1,1:-1,3]=np.where(on,255,0)
        if edge:
            f=o[...,3]>0; n=np.zeros_like(f); n[1:]|=f[:-1]; n[:-1]|=f[1:]; n[:,1:]|=f[:,:-1]; n[:,:-1]|=f[:,1:]; o[n&~f]=(14,11,8,255)
        return Image.fromarray(o)
GILT=('#7a5520','#c4933c','#f0d083'); MARB=('#8f8a7c','#c9c4b4','#f1ede0'); BRZ=('#2f3a30','#5b6a4a','#94a06a'); FLESH='#d9a67c'
def frame(a,w,h,b=3,great=True):
    c=GILT if great else ('#2e1c10','#5a3a20','#8a6238')
    a.rect(0,0,w,h,c[0]); a.poly([(0,0),(w,0),(w-1,1),(1,h-1),(0,h)],c[2]); a.rect(1,1,w-1,h-1,c[1]); a.rect(b-1,b-1,w-b+1,h-b+1,c[0]); a.rect(b,b,w-b,h-b,'#1a130e')
    if great:
        for x in range(2,w-1,4): a.rect(x,1,x+1.4,2,c[2]); a.rect(x,h-2,x+1.4,h-1,c[2])
        for y in range(2,h-1,4): a.rect(1,y,2,y+1.4,c[2]); a.rect(w-2,y,w-1,y+1.4,c[2])
def saint(a,cx,top,s,robe,cloak,halo=True):
    if halo: a.ell(cx,top+3*s,3.7*s,3.7*s,'#f6de94'); a.ell(cx,top+3*s,3*s,3*s,'#e2b75a')
    a.poly([(cx-2.6*s,top+6*s),(cx+2.6*s,top+6*s),(cx+5*s,top+20*s),(cx-5*s,top+20*s)],cloak)
    a.poly([(cx-1.2*s,top+6*s),(cx+1.2*s,top+6*s),(cx+2*s,top+20*s),(cx-2*s,top+20*s)],robe)
    a.poly([(cx-2.6*s,top+6*s),(cx-1.4*s,top+6*s),(cx-3.4*s,top+20*s),(cx-5*s,top+20*s)],cloak,1.3)
    a.ell(cx,top+3.4*s,2*s,2.5*s,FLESH); a.pie(cx,top+2.7*s,2.3*s,2.4*s,180,360,cloak,.8)
    a.line([(cx-2.2*s,top+11*s),(cx,top+9.5*s),(cx+2.2*s,top+11*s)],FLESH,1*s)
def altar(w=56,h=52):
    a=Art(w,h)
    def panel(x0,x1,y0,arch):
        m=(x0+x1)/2; a.poly([(x0,arch),(m,y0),(x1,arch),(x1,h-7),(x0,h-7)],GILT[1]); a.line([(x0,arch),(m,y0),(x1,arch)],GILT[2],1.2)
        a.poly([(x0+2,arch+1),(m,y0+3.5),(x1-2,arch+1),(x1-2,h-9),(x0+2,h-9)],'#c99b3e'); a.rect(x0+2,h-14,x1-2,h-9,'#5a4a2c')
    panel(0,16,12,20); panel(w-16,w,12,20); panel(15,w-15,0,13)
    saint(a,8,19,1.05,'#c9bfa6','#8e2f26'); saint(a,w-8,19,1.05,'#d8cda9','#3f6b45'); saint(a,w/2,11,1.55,'#a5342a','#2e4f8c')
    a.ell(w/2+2.6,27,1.7,1.9,FLESH); a.poly([(w/2+.6,28.6),(w/2+4.6,28.6),(w/2+4,34),(w/2+.8,34)],'#e8dfc6')
    a.rect(0,h-7,w,h-3,GILT[0]); a.rect(1,h-6.4,w-1,h-5,GILT[2]); a.rect(-1,h-3,w,h,'#4a2f18')
    for x in range(4,w-3,6): a.ell(x,h-4.6,1,1,'#8e2f26')
    return a.out(34)
def portrait(w=30,h=38,great=False,robe='#7a2118',cap='#8e2a20'):
    a=Art(w,h); frame(a,w,h,3,great); a.rect(3,3,w-3,h-3,'#2c2a22'); a.poly([(3,3),(w-3,3),(w-3,10),(3,20)],'#4a4534')
    m=w/2; a.poly([(m-9,h-3),(m-8,h-11),(m-3,h-14.5),(m+3,h-14.5),(m+8,h-11),(m+9,h-3)],robe); a.poly([(m-9,h-3),(m-8,h-11),(m-4,h-13.6),(m-5.4,h-3)],robe,1.5)
    a.poly([(m-3,h-14.5),(m+3,h-14.5),(m,h-9)],'#e6dcc2'); a.rect(m-1.9,h-17,m+1.9,h-13.4,FLESH,.82)
    a.ell(m,h-20.5,4.4,5.6,FLESH); a.poly([(m+1.2,h-26),(m+4.6,h-22),(m+3.8,h-16.4),(m+1.6,h-15)],FLESH,.78)
    a.pie(m,h-23,5.6,5.4,180,360,cap); a.rect(m-5.8,h-24,m+5.8,h-22.2,cap,1.35); a.poly([(m-5.4,h-23),(m-3.8,h-23),(m-3.6,h-17.6),(m-5,h-16.4)],'#4a2c18'); a.poly([(m+5.4,h-23),(m+3.8,h-23),(m+3.8,h-17.6),(m+5,h-16.4)],'#3a2212')
    a.rect(m-2.7,h-21,m-1.2,h-20,'#241610'); a.rect(m+1.2,h-21,m+2.7,h-20,'#241610'); a.rect(m-.4,h-20,m+.6,h-18,FLESH,.72); a.rect(m-1.4,h-17,m+1.5,h-16.3,'#9a4a3c')
    return a.out(26)
def spring(w=46,h=32,great=False):
    a=Art(w,h); frame(a,w,h,3,great); x0,y0,x1,y1=3,3,w-3,h-3
    for i in range(6): a.rect(x0,y0+i*2.2,x1,y0+i*2.2+2.4,'#7fa6b8',1.0+.07*i)
    a.poly([(x0,14),(x0+10,10),(x0+20,14),(x0+31,9.5),(x1,13),(x1,y1),(x0,y1)],'#5f7f7a'); a.rect(x0,17,x1,y1,'#4e6b35'); a.rect(x0,22,x1,y1,'#3e5a2b')
    for x in (6,12.5,33,39.5): a.rect(x-.6,10,x+.7,21,'#3c2614'); a.ell(x,9,4.4,4.2,'#2f4a22'); a.ell(x-1,8,2.6,2.4,'#547436'); [a.ell(x+dx,9+dy,.7,.7,'#e0963c') for dx,dy in ((-2,1),(1.6,-1),(2.2,2))]
    for x,c in ((18,'#efe6d2'),(23,'#c9564a'),(28,'#e8d6a0')): a.ell(x,14.6,1.1,1.3,FLESH); a.poly([(x-1.1,15.8),(x+1.1,15.8),(x+2.3,24),(x-2.3,24)],c); a.poly([(x-1.1,15.8),(x-.1,15.8),(x-.8,24),(x-2.3,24)],c,1.15); a.pie(x,14.2,1.4,1.4,180,360,'#8a5a28')
    a.line([(18.8,17),(20.5,15.6),(22.2,17)],FLESH,.8); a.line([(23.8,17),(25.5,15.6),(27.2,17)],FLESH,.8)
    r=np.random.default_rng(3)
    for _ in range(18): a.ell(r.uniform(x0+1,x1-1),r.uniform(23,y1-1),.5,.5,('#e8d6a0','#d87a6a','#f0ead8')[r.integers(3)])
    return a.out(34)
def plinth(a,cx,y,w,h):
    a.rect(cx-w/2,y,cx+w/2,y+h,MARB[1],.82); a.rect(cx-w/2,y,cx-w/2+2,y+h,MARB[2]); a.rect(cx+w/2-3,y,cx+w/2,y+h,MARB[0]); a.rect(cx-w/2-1.6,y-1,cx+w/2+1.6,y+2,MARB[2]); a.rect(cx-w/2-1.6,y+h-3,cx+w/2+1.6,y+h,MARB[1]); a.rect(cx-w/2+4,y+5,cx+w/2-4,y+h-6,MARB[0],.95)
def giant(w=30,h=72):
    a=Art(w,h); m=w/2; b=h-19; plinth(a,m,b,18,19); L,M,D=MARB[2],MARB[1],MARB[0]
    a.poly([(m-3.2,b-21),(m+.4,b-21),(m-.4,b-10),(m-1,b-1),(m-3.6,b-1),(m-3.4,b-11)],L); a.poly([(m+.2,b-21),(m+4,b-21),(m+4.4,b-11),(m+6,b-1),(m+3.4,b-1),(m+1.6,b-10)],M)       # 腿：一承重一微屈
    a.rect(m-4.4,b-2,m-.6,b,L); a.rect(m+3.4,b-2,m+7.2,b,M); a.poly([(m+5.6,b-14),(m+8,b-14),(m+8.6,b),(m+6,b)],D)                                                        # 脚与背后树桩
    a.poly([(m-5.6,b-37),(m+5.4,b-37.6),(m+4.2,b-28),(m+4.2,b-20),(m-3.8,b-20),(m-3.6,b-28)],L); a.poly([(m+1.2,b-37.4),(m+5.4,b-37.6),(m+4.2,b-28),(m+4.2,b-20),(m+1.6,b-20)],M)
    a.line([(m-3.4,b-32.6),(m,b-31.8),(m+3.6,b-32.8)],D,.7); a.line([(m,b-31.8),(m,b-24)],D,.6)
    a.line([(m-5.2,b-36),(m-7,b-29),(m-6.4,b-21.4)],L,2.5); a.ell(m-6.3,b-20.6,1.5,1.7,L)                                                                                # 垂手
    a.line([(m+5,b-36.4),(m+8,b-31),(m+5.4,b-37.8)],M,2.3); a.line([(m+6.2,b-39),(m-1,b-36.8),(m-6,b-35)],D,1.1)                                                              # 搭肩一手与投石带
    a.poly([(m-3.9,b-22.5),(m+4.3,b-23.5),(m+4.4,b-18.6),(m+1,b-15.6),(m-3.7,b-18.8)],M,1.03); a.line([(m-3,b-21),(m+2,b-17)],D,.6); a.line([(m,b-22),(m+3.4,b-19)],D,.6)     # 腰布
    a.rect(m-1.5,b-40,m+1.6,b-37,M); a.ell(m-.2,b-43.2,3,3.7,L); a.poly([(m+.6,b-46.6),(m+2.9,b-43.6),(m+2.2,b-40.4),(m+.4,b-39.6)],M); a.pie(m,b-44,3.6,3.6,170,370,M,.92); [a.ell(m+x,b-46.2+abs(x)*.35,1.2,1.1,L,.96) for x in (-2.4,-.8,.8,2.2)]
    a.rect(m-2,b-43.6,m-.9,b-42.8,D,.7); a.rect(m+.5,b-43.6,m+1.6,b-42.8,D,.7)
    return a.out(20)
def horse(w=52,h=66):
    a=Art(w,h); b=h-18; m=w/2; plinth(a,m,b,38,18); D,M,L=BRZ
    a.poly([(38,b-20),(42,b-18),(45,b-9),(43,b-2),(41.4,b-8),(38.6,b-14)],D)                                                                # 尾
    for pts,c in (([(33.4,b-13),(37.6,b-13),(36.4,b-6),(38,b-1),(35.4,b-1),(33.6,b-6)],D),([(18,b-12),(21.4,b-12),(21.4,b-6),(21.6,b-1),(19,b-1),(18.8,b-6)],D)): a.poly(pts,c)
    a.poly([(35.4,b-15),(40.6,b-17),(40.6,b-10),(38.6,b-6.4),(41,b-1),(38,b-1),(36,b-6.6)],M); a.poly([(13.4,b-14),(18,b-12),(16,b-8.6),(12.4,b-7),(13.4,b-3),(11,b-3),(9.6,b-8.6)],M)     # 后腿着地，前蹄抬起
    a.ell(27,b-17,13.4,6.6,M); a.ell(36.6,b-17.4,5.2,6,M); a.ell(18.2,b-17.6,5.4,6.4,M); a.pie(27,b-18,12.6,5,190,330,L)
    a.poly([(12.6,b-17),(23,b-21),(20,b-31),(15.6,b-36),(11.6,b-33)],M); a.poly([(20,b-22),(23.4,b-20.6),(21,b-31),(16.6,b-37),(15,b-36)],D); a.poly([(13.4,b-19),(15.6,b-21),(13.8,b-31),(11.8,b-31)],L)
    a.poly([(16.4,b-36),(12.4,b-36),(6.6,b-28.6),(6,b-25),(8.6,b-23.6),(11.6,b-25.4),(16.6,b-28.6)],M); a.poly([(13.4,b-35.6),(12.2,b-35.8),(6.8,b-28.6),(8.4,b-28)],L); a.poly([(14,b-39),(16,b-35.4),(13.4,b-35.4)],L); a.rect(11.4,b-32.6,12.6,b-31.4,'#12130f'); a.line([(9.6,b-30.6),(11.6,b-26)],D,.8); a.line([(10.4,b-27.4),(20.4,b-28.4)],'#1c2219',.8)
    a.poly([(23.6,b-24),(29.6,b-24),(28.6,b-12),(27.4,b-7),(24.6,b-7),(25.4,b-13)],D,1.3); a.rect(22.6,b-8,27.6,b-6.2,D,1.3)                 # 腿
    a.poly([(23.4,b-37),(30.4,b-37),(31,b-23),(23,b-23)],M,1.05); a.poly([(23.4,b-37),(25.6,b-37),(25,b-23),(23,b-23)],L); a.poly([(29.6,b-37.4),(32.6,b-34),(38.4,b-20),(31,b-22)],D,1.15)   # 甲与披风
    a.line([(24.6,b-35),(22.4,b-29.6),(19.4,b-28.6)],L,2)                               # 举杖
    a.ell(26.8,b-41,2.9,3.4,L); a.poly([(27.4,b-44.4),(29.7,b-41),(28.8,b-37.8),(27,b-37.6)],M); a.pie(26.9,b-42,3.4,3.2,180,360,M,.9); a.rect(24.8,b-41.6,25.8,b-40.8,D,.7)
    return a.out(22)
def doors(w=34,h=46):
    a=Art(w,h); a.pie(w/2,14,w/2,14,180,360,MARB[1]); a.rect(0,14,w,h,MARB[1]); a.pie(w/2,14,w/2-3,11,180,360,'#6a4a1e'); a.rect(3,14,w-3,h,'#6a4a1e')
    for i in range(2):
        for j in range(4):
            x,y=4.4+i*13.2,12+j*8.4; a.rect(x,y,x+12,y+7.4,'#c4933c'); a.rect(x+1,y+1,x+11,y+6.4,'#8a6428'); a.ell(x+4,y+3.4,1.2,1.4,'#f0d083'); a.rect(x+3,y+4,x+5,y+6.2,'#d8ac52'); a.ell(x+8,y+3.8,1,1.2,'#e0b860'); a.rect(x+7.2,y+4.4,x+8.8,y+6.2,'#c4933c')
    a.rect(w/2-.5,6,w/2+.5,h,'#2a1a0a'); return a.out(24)
def book(w=24,h=14,cover='#7a2118',great=False):
    a=Art(w,h); m=w/2; a.poly([(0,5),(m,7),(w,5),(w-1,h),(m,h),(1,h)],cover); P='#e9dcb8'
    a.poly([(1.4,3),(m-2,2.4),(m,5),(m,h-1.6),(2.2,h-2)],P); a.poly([(w-1.4,3),(m+2,2.4),(m,5),(m,h-1.6),(w-2.2,h-2)],P,.9); a.line([(m,4.6),(m,h-1.4)],'#8a7448',.8)
    for i in range(3): a.line([(3.6,5+i*2),(m-2,5.4+i*2)],'#8a7a5c',.6); a.line([(m+2,5.4+i*2),(w-3.6,5+i*2)],'#7a6b50',.6)
    if great: a.rect(3,4,5.6,6.6,'#b8472f'); a.poly([(m-1,h-3),(m+1,h-3),(m+1.4,h),(m-1.4,h)],GILT[1])
    return a.out(16)
def closed(w=22,h=12,cover='#2e4f7c'):
    a=Art(w,h); a.poly([(2,2),(w,2),(w,h-1),(2,h-1)],'#d9caa0'); a.rect(1,0,w,3,cover,1.25); a.rect(1,h-3,w,h,cover,.8); a.rect(0,0,3,h,cover); a.rect(0,3,3,4.4,GILT[2]); a.rect(0,h-5,3,h-3.6,GILT[2]); a.rect(w-7,0,w-4.6,h,GILT[1]); return a.out(14)
def dome(w=66,h=64):
    a=Art(w,h); m=w/2; W,WD='#d9cba4','#a8966c'; T,TL,TD='#a5482c','#cf7046','#6e2c1c'
    a.rect(4,46,w-4,h,W,.86); a.rect(4,46,w-4,48,W,1.08); a.rect(14,38,w-14,h,W); a.poly([(2,47),(13,40),(13,47)],T); a.poly([(w-2,47),(w-13,40),(w-13,47)],TD)
    for x in (8,w-8): a.pie(x,54,2,2,180,360,'#4a4030'); a.rect(x-2,54,x+2,61,'#4a4030')
    a.poly([(m-17,40),(m-17,31),(m+17,31),(m+17,40)],W); a.poly([(m+5,40),(m+5,31),(m+17,31),(m+17,40)],WD); a.rect(m-18,29.6,m+18,32,W,1.1); a.rect(m-18,39,m+18,41,WD)
    for x in (-12,-4,4,12): a.ell(m+x,35.6,2,2,'#4a4030'); a.ell(m+x,35.6,1,1,'#7a93a0')
    N=22
    def rib(t): return [(m+17*t*math.sin(math.acos(max(-1,min(1,i/N)))) if 0 else m+17*t*(1-(i/N)**2.3)**.62,30-24*i/N) for i in range(N+1)]
    cols=[(-1,-.62,T),(-.62,-.12,TL),(-.12,.42,T),(.42,1,TD)]
    for a0,b0,c in cols: a.poly(rib(a0)+rib(b0)[::-1],c)
    for t in (-.99,-.62,-.12,.42,.98): a.line(rib(t),'#efe3c2',.9)
    a.rect(m-2.6,3,m+2.6,8,'#efe3c2'); a.rect(m+.6,3,m+2.6,8,WD); a.poly([(m-3,3.4),(m,-1.4),(m+3,3.4)],'#efe3c2'); a.ell(m,-.2,1,1,GILT[2])
    a.pie(m,54,4,4,180,360,'#3c3022'); a.rect(m-4,54,m+4,h,'#3c3022'); a.ell(m,46,2.6,2.6,'#4a4030'); a.ell(m,46,1.4,1.4,'#8e3a2c')
    return a.out(30)
def loggia(w=52,h=30):
    a=Art(w,h); W='#d9cba4'; a.poly([(0,7),(3,1),(w-3,1),(w,7)],'#a5482c'); a.poly([(0,7),(3,1),(10,1),(8,7)],'#cf7046'); a.rect(1,7,w-1,h,W,.92); a.rect(0,6.4,w,8.6,W,1.12)
    for i in range(5): x=6+i*10; a.pie(x,16,3.8,4.2,180,360,'#33291c'); a.rect(x-3.8,16,x+3.8,h-3,'#33291c'); a.rect(x+4,14,x+6,h-3,'#f1ead2')
    a.rect(0,h-3,w,h,'#8f8468'); return a.out(18)
def palace(w=40,h=42):
    a=Art(w,h); W='#b89c6c'; a.rect(2,8,w-2,h,W); a.rect(w-10,8,w-2,h,W,.8); a.rect(0,6,w,9,W,1.2); [a.rect(x,3,x+2.6,6,W,1.05) for x in range(1,w-2,5)]
    for j,y in enumerate((13,24)):
        for x in range(7,w-4,8): a.pie(x,y+2,2,2,180,360,'#33291c'); a.rect(x-2,y+2,x+2,y+6.6,'#33291c'); a.rect(x-.3,y,x+.3,y+6.6,W)
        a.rect(2,y+9,w-2,y+10,W,1.2)
    a.pie(w/2-1,37,3.4,3.4,180,360,'#2a1a0e'); a.rect(w/2-4.4,37,w/2+2.4,h,'#2a1a0e'); return a.out(20)
def easel(w=26,h=38):
    a=Art(w,h); D='#6b4526'; a.line([(w/2,0),(3,h)],D,1.6); a.line([(w/2,0),(w-3,h)],D,1.6,.75); a.line([(w/2+1,4),(w/2+2,h-5)],D,1.2,.6); a.rect(4,4,w-4,25,'#4a2f18'); a.rect(5,5,w-5,24,'#dccfa8')
    a.ell(w/2,12,3,3.6,'#d9a67c'); a.poly([(w/2-6,24),(w/2-4,16),(w/2+4,16),(w/2+6,24)],'#5a6f8c'); a.pie(w/2,10.6,3.4,3.2,180,360,'#5a3a20'); a.line([(8,20),(11,22)],'#a08a60',.6)
    a.rect(2,25,w-2,27.4,D,1.2); return a.out(26)
# ── 陈列厅：木格天花、暗红锦壁、护墙板、当中三联拱窗、棋盘石地 ──
def room(w=330,h=217):
    """返回(窗外的城, 墙与地)"""
    im=Image.new('RGBA',(w,h),(30,24,20,255)); d=ImageDraw.Draw(im); wall,wain,floor=13,112,140; r=np.random.default_rng(5)
    base=hexc('#4c2420'); d.rectangle([0,wall,w,wain],fill=base)
    for y in range(wall,wain,12):
        for x in range((y//12%2)*8,w+8,16): d.polygon([(x,y),(x+4,y+6),(x,y+12),(x-4,y+6)],outline=hexc('#5a2d27')); d.point((x,y+6),fill=hexc('#7a4034'))
    # 天花
    d.rectangle([0,0,w,wall],fill=hexc('#3a2516'))
    for x in range(0,w,22): d.rectangle([x,0,x+3,wall-4],fill=hexc('#5e3d22')); d.line([(x,0),(x,wall-4)],fill=hexc('#80582f')); d.rectangle([x+8,3,x+16,6],fill=hexc('#22150c'))
    d.rectangle([0,wall-4,w,wall],fill=hexc('#6b4526')); d.line([(0,wall-4),(w,wall-4)],fill=hexc('#a5793f')); d.line([(0,wall+1),(w,wall+1)],fill=hexc('#241510'))
    # 护墙板
    d.rectangle([0,wain,w,floor],fill=hexc('#4a2f1b')); d.rectangle([0,wain,w,wain+3],fill=hexc('#6b4526')); d.line([(0,wain),(w,wain)],fill=hexc('#a5793f'))
    for x in range(4,w,27): d.rectangle([x,wain+7,x+21,floor-5],fill=hexc('#3b2514'),outline=hexc('#5e3d22')); d.line([(x,wain+7),(x,floor-5)],fill=hexc('#2a190d'))
    d.rectangle([0,floor-3,w,floor],fill=hexc('#2a190d'))
    # 地：近大远小的棋盘
    vx=w/2; vy=40; ys=[floor]
    st=5.0
    while ys[-1]<h: ys.append(ys[-1]+st); st*=1.28
    for j in range(len(ys)-1):
        y0,y1=ys[j],min(h,ys[j+1]); f0=(ys[j]-vy)/(h-vy); f1=(ys[j+1]-vy)/(h-vy)
        for i in range(-9,9):
            q=[(vx+i*30*f0,y0),(vx+(i+1)*30*f0,y0),(vx+(i+1)*30*f1,ys[j+1]),(vx+i*30*f1,ys[j+1])]; k=.72+.28*j/len(ys); d.polygon(q,fill=hexc('#7d725e' if (i+j)%2 else '#54493c',k))
    for y in range(floor,floor+4): d.line([(0,y),(w,y)],fill=(30,22,16,255) if y==floor else tuple(int(v*.8) for v in im.getpixel((5,y))[:3])+(255,))
    # 三联拱窗，窗外是城
    sky=Image.new('RGBA',(w,h)); s=ImageDraw.Draw(sky)
    for y in range(h): t=math.floor(min(1,y/104)*7)/7; s.line([(0,y),(w,y)],fill=tuple(int(p+(q-p)*t) for p,q in zip(hexc('#6f9bb5')[:3],hexc('#e6d2a4')[:3]))+(255,))
    for cx,cy,q in ((122,40,9),(196,34,11),(212,50,8)):
        for k in range(3): s.ellipse([cx-q+k*6-6,cy-2-k%2*2,cx+q+k*6-6,cy+4],fill=hexc('#eee6d0'))
    hill=[(x,86-6*math.sin(x/21)-3*math.sin(x/9)) for x in range(90,241,3)]; s.polygon([(90,120)]+hill+[(240,120)],fill=hexc('#6f8a72'))
    for x in range(96,240,7):
        q=int(r.integers(5,12)); y=110-q; s.rectangle([x,y,x+7,112],fill=hexc('#c9b288' if x%2 else '#b69d74')); s.polygon([(x-1,y),(x+3,y-3),(x+8,y)],fill=hexc('#a5482c' if x%3 else '#8c3c26')); s.point((x+3,y+3),fill=hexc('#4a3a28'))
    mk=Image.new('L',(w,h),0); m=ImageDraw.Draw(mk)
    arcs=((109,137,47,12),(143,187,35,20),(193,221,47,12))
    for a0,b0,y,q in arcs: m.rectangle([a0,y,b0,108],fill=255); m.pieslice([a0,y-(b0-a0)//2,b0,y+(b0-a0)//2],180,360,fill=255)
    fr=Image.new('L',(w,h),0); f=ImageDraw.Draw(fr)
    for a0,b0,y,q in arcs: f.rectangle([a0-3,y,b0+3,112],fill=255); f.pieslice([a0-3,y-(b0-a0)//2-3,b0+3,y+(b0-a0)//2+3],180,360,fill=255)
    im.paste(Image.new('RGBA',(w,h),hexc('#b3a88e')),(0,0),fr); d=ImageDraw.Draw(im)
    for a0,b0,y,q in arcs:
        rr=(b0-a0)//2; d.arc([a0-3,y-rr-3,b0+3,y+rr+3],180,360,fill=hexc('#ddd3b8')); d.arc([a0,y-rr,b0,y+rr],180,360,fill=hexc('#4e4636'))
        d.line([(a0-3,y),(a0-3,109)],fill=hexc('#ddd3b8')); d.line([(a0,y),(a0,108)],fill=hexc('#4e4636')); d.line([(b0+3,y),(b0+3,109)],fill=hexc('#6d6450'))
        for x in (a0-3,b0+1): d.rectangle([x-1,y-1,x+4,y+1],fill=hexc('#ddd3b8'))
    d.rectangle([102,108,228,112],fill=hexc('#ddd3b8')); d.line([(102,112),(228,112)],fill=hexc('#5c533f'))
    # 窗光斜落在地上
    lay=Image.new('RGBA',(w,h)); l=ImageDraw.Draw(lay)
    for a0,b0 in ((112,136),(146,186),(196,220)): l.polygon([(a0+16,floor+4),(b0+16,floor+4),(b0+44,h),(a0+36,h)],fill=(255,226,160,38))
    im.alpha_composite(lay)
    # 四角压暗
    yy,xx=np.mgrid[0:h,0:w]; v=1-.42*np.clip((np.hypot((xx-w/2)/(w/2),(yy-h*.52)/(h*.62))-.62)/.75,0,1); v=np.floor(v*16)/16; a=np.asarray(im).copy(); a[...,:3]=(a[...,:3]*v[...,None]).astype(np.uint8)
    hole=np.asarray(mk)>0; hole[108:]=False; keep=np.asarray(im)[...,:3]; plain=np.array(hexc('#b3a88e')[:3]); a[hole&(np.abs(keep.astype(int)-plain).sum(-1)==0)]=0   # 窗洞留空，窗框描的线留着
    return sky,Image.fromarray(a)
# ── 十五样作品：画(祭坛画、像、春日)、雕像(骑马铜像、巨像、青铜门)、建筑(圆顶、新宫、柱廊)、著述(论君道、史、论天体)、诗(英雄颂、十四行集、夜谭) ──
def stars(w=24,h=14):
    a=Art(w,h); m=w/2; a.poly([(0,5),(m,7),(w,5),(w-1,h),(m,h),(1,h)],'#2e4f7c'); P='#e9dcb8'
    a.poly([(1.4,3),(m-2,2.4),(m,5),(m,h-1.6),(2.2,h-2)],P); a.poly([(w-1.4,3),(m+2,2.4),(m,5),(m,h-1.6),(w-2.2,h-2)],P,.9); a.line([(m,4.6),(m,h-1.4)],'#8a7448',.8)
    a.ell(6.6,7.4,3.3,3.1,'#6b5a3a'); a.ell(6.6,7.4,2.4,2.2,P); a.ell(6.6,7.4,1,1,'#b8472f')
    for i in range(3): a.line([(m+2,5.4+i*2),(w-3.6,5+i*2)],'#7a6b50',.6)
    return a.out(18)
WORKS=((altar,portrait,spring),(horse,giant,doors),(dome,palace,loggia),(book,lambda:closed(),stars),
       (lambda:book(cover='#2f5a3c',great=True),lambda:closed(cover='#6d3a6a'),lambda:book(cover='#8a5a28')))
def desk(w=70,h=28):
    im=Image.new('RGBA',(w,h+14),(0,0,0,0)); d=ImageDraw.Draw(im); y=14; k=(14,11,8,255)
    for q in (3,w-8): d.rectangle([q,y+6,q+4,y+h-1],fill=hexc('#4a2f1b'),outline=k)
    d.rectangle([0,y,w-1,y+5],fill=hexc('#7a4e2a'),outline=k); d.line([(1,y+1),(w-2,y+1)],fill=hexc('#a5793f')); d.rectangle([11,y,w-9,y+14],fill=hexc('#2f4a3a'),outline=k); d.line([(12,y+1),(w-10,y+1)],fill=hexc('#4a6e56')); d.line([(12,y+12),(w-10,y+12)],fill=hexc('#c4933c'))
    d.rectangle([4,y-9,7,y],fill=hexc('#efe3c2'),outline=k); d.point([(5,y-11),(6,y-11),(5,y-12)],fill=hexc('#ffd36a')); d.rectangle([2,y-1,9,y+1],fill=hexc('#c4933c')); return im
# ── 行当图标 ──
o_,sh_,po_,el_,rr_=jf.over,jf.shade,jf.poly,jf.ellipse,jf.rrect
def obj_palette(i):
    m=jf.sub(el_([22,44,226,218]),el_([146,150,192,190])); o_(i,sh_(m,jf.WOOD,bevel=12,grain=.35))
    for x,y,c in ((56,104,jf.BLOOD),(92,68,jf.GOLD),(142,62,jf.JADE),(184,92,jf.PARCH),(70,154,jf.STEEL)): o_(i,sh_(el_([x,y,x+36,y+32]),c,bevel=8,gloss=.9))
    o_(i,sh_(jf.rotate(rr_([118,8,134,214],6),32,128,128),jf.BRASS,bevel=5))
def obj_bust(i):
    o_(i,sh_(rr_([76,204,180,238],4),jf.STEEL,bevel=8)); o_(i,sh_(po_([(108,176),(148,176),(160,206),(96,206)]),jf.PARCH,bevel=8)); o_(i,sh_(po_([(48,186),(60,140),(104,122),(152,122),(196,140),(208,186),(150,196),(106,196)]),jf.PARCH,bevel=14,grain=.1))
    o_(i,sh_(rr_([106,96,150,140],8),jf.PARCH,bevel=8)); o_(i,sh_(el_([84,28,172,124]),jf.PARCH,bevel=20)); o_(i,sh_(jf.sub(el_([76,14,180,104]),rr_([92,62,172,140],14)),jf.BRASS,bevel=10,grain=.3))
def obj_dome(i):
    o_(i,sh_(rr_([28,186,228,232],3),jf.PARCH,bevel=8)); o_(i,sh_(rr_([52,146,204,190],3),jf.PARCH,bevel=8)); o_(i,sh_(po_([(56,146),(60,104),(84,66),(114,46),(142,46),(172,66),(196,104),(200,146)]),jf.RED,bevel=16))
    o_(i,sh_(jf.lines([[(128,46),(128,146)],[(112,48),(88,146)],[(144,48),(168,146)]],7),jf.PARCH,bevel=3)); o_(i,sh_(rr_([114,18,142,50],3),jf.BRASS,bevel=6,gloss=.9)); o_(i,sh_(rr_([110,192,146,232],12),jf.IRON,bevel=4))
def obj_lyre(i):
    a=jf.union(jf.lines([[(74,34),(56,84),(62,150),(104,206)],[(182,34),(200,84),(194,150),(152,206)]],24),el_([54,18,92,54]),el_([164,18,202,54])); o_(i,sh_(a,jf.GOLD,bevel=10,gloss=.9)); o_(i,sh_(rr_([62,68,194,84],4),jf.BRASS,bevel=6)); o_(i,sh_(jf.lines([[(x,80),(x,206)] for x in (104,120,136,152)],5),jf.PARCH,bevel=2)); o_(i,sh_(rr_([88,196,168,232],14),jf.GOLD,bevel=10,gloss=.8))

def main():
    out=OUT/'gallery'; out.mkdir(parents=True,exist_ok=True)
    view,hall=room(); view.convert('RGB').save(out/'view.png',optimize=True); hall.save(out/'hall.png',optimize=True)
    for k,forms in enumerate(WORKS):
        for f,make in enumerate(forms): make().save(out/f'work_{k}_{f}.png',optimize=True)
    sh=Image.new('RGBA',(60,8),(0,0,0,0)); ImageDraw.Draw(sh).ellipse([0,0,59,7],fill=(0,0,0,120)); sh.save(out/'shadow.png')
    easel().save(out/'easel.png'); desk().save(out/'desk.png')
    for n,f in (('palette',obj_palette),('bust',obj_bust),('dome',obj_dome),('lyre',obj_lyre)): jf.make_tab(f).convert('RGBA').save(OUT/f'{n}.png')
    print({p.stem:Image.open(p).size for p in sorted(out.glob('*.png'))})

if __name__=='__main__': main()
