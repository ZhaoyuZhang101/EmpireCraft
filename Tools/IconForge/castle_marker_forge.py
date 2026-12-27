# -*- coding: utf-8 -*-
"""城堡图标(见 CityMarkers)：GameResources/ui/citymap/castles.png，和城标同一套沙盘画法(city_marker_forge.py)。
行 = 西欧、罗马、维京、阿拉伯；列 0~2 = 木堡、石堡、大堡(连旗杆)，列 3~5 = 同一格的旗面(白的，运行时染成守方的颜色)；
最下面一行左边 160 宽是围城的虚线圈(白的，被围染橙、被看住染灰)。改格子大小要同步 CityMarkers.KeepW/KeepH。
用法：python Tools/IconForge/castle_marker_forge.py [--preview 图]"""
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import city_marker_forge as f, numpy as np
from scipy import ndimage as nd
from PIL import Image, ImageDraw
from concurrent.futures import ProcessPoolExecutor
W, H = 80, 84
ROWS = ('western', 'roma', 'viking', 'arab')
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'GameResources', 'ui', 'citymap', 'castles.png')
c=f.N/2
def mound(sc,r,high,m,rough=2.2,power=1.0,flat=.5):
    n=nd.gaussian_filter(sc.rng.random((f.N,f.N)),2.2); n=(n-n.mean())/n.std()
    d=np.hypot(sc.x-c,sc.y-c)+n*rough*.7
    sc.pile(np.where(d<r,np.clip((r-d)/(r*(1-flat)),0,1)**power*high+1+np.clip(n,0,2)*rough*.4*(d>r*flat),0),0,m)
def lift(sc,z,m0,m1,wall,high,t=3.4):
    # 山头上的小城圈
    for a in ((m0,m1,m0,m0+t),(m0,m1,m1-t,m1),(m0,m0+t,m0,m1),(m1-t,m1,m0,m1)): sc.box(*a,z-5,z+high,wall)
    k=np.arange(f.N)%5<3; e=np.zeros((f.N,f.N),bool); a,b=int(m0),int(m1)
    for s in (slice(a,a+2),slice(b-2,b)): e[s,a:b]|=k[a:b][None]; e[a:b,s]|=k[a:b][:,None]
    sc.pile(np.where(e,2.6,0),int(z+high),wall)
def turret(sc,x,y,r,z0,z1,cap,rnd=True):
    if rnd:
        sc.tube(x,y,r,z0,z1,sc.wall); sc.tube(x,y,r+1,z1-3,z1,sc.wall)
        (sc.cone(x,y,r+1.6,z1,r*2.4,sc.hallr) if cap!='dome' else sc.dome(x,y,r,z1,'teal',1,False))
    else:
        sc.box(x-r,x+r,y-r,y+r,z0,z1,sc.wall); sc.box(x-r-1,x+r+1,y-r-1,y+r+1,z1-3,z1,sc.wall); sc.slope(x-r,x+r,y-r,y+r,z1,r*1.5,sc.hallr,True,1.2)
def make(job):
    fam,kind=job; sc=f.Scene(fam,77+len(kind)); rnd=fam in('western','arab'); cap='dome' if fam=='arab' else ''
    if fam=='arab': sc.hallr='teal'
    if kind=='wood':       # 木堡：土丘上一圈木栅、一座木楼
        sc.wall,sc.hallr='wood','moss' if fam=='viking' else 'straw'
        sc.ground(26,74,rough=2.6); mound(sc,21,13,'green',1.2); lift(sc,13,37,63,'wood',6,2.4)
        sc.box(43,56,43,56,8,33,'wood'); sc.box(41.6,57.4,41.6,57.4,27,33,'wood'); sc.slope(42,57,42,57,33,9,sc.hallr,True,1.6)
        for i in range(12): sc.box(47.5,52.5,61+i,62+i,0,13-i,'road')
    if kind in('stone','great'):
        big=kind=='great'; sc.ground(18 if big else 24,82 if big else 76,rough=3); mound(sc,36 if big else 27,17,'rock',2.6,.8,.62)
        if big:
            lift(sc,14,24,76,sc.wall,8,4)
            for x,y in((25,25),(25,75),(75,25),(75,75)): turret(sc,x,y,4.6,4,30,cap,rnd)
            z=20; m0,m1=36,64; sc.box(m0,m1,m0,m1,8,30,sc.wall)
        else: z=17; m0,m1=34,66; lift(sc,17,m0,m1,sc.wall,8)
        for x,y in((m0+1,m0+1),(m0+1,m1-1),(m1-1,m0+1),(m1-1,m1-1)): turret(sc,x,y,3.8,6,(38 if big else 31),cap,rnd)
        q=8 if big else 7; top=54 if big else 48
        sc.box(c-q,c+q,c-q,c+q,8,top,sc.wall); sc.box(c-q-1.2,c+q+1.2,c-q-1.2,c+q+1.2,top-4,top,sc.wall)
        k=np.arange(f.N)%5<3
        if fam=='arab': sc.dome(c,c,q*.8,top,'teal',1,False)
        else: sc.slope(c-q+1,c+q-1,c-q+1,c+q-1,top,11,sc.hallr,True,1)
        g=m1-2; sc.box(47.4,52.6,g,g+3,z-4,z+5,'dark')
    if kind=='ruin':
        sc.ground(26,74,rough=3); mound(sc,26,15,'rock',2.6,.8,.62)
        h=nd.gaussian_filter(sc.rng.random((f.N,f.N)),1.6); h=(h-h.min())/(h.max()-h.min())
        w=(np.maximum(abs(sc.x-c),abs(sc.y-c))<16)&(np.maximum(abs(sc.x-c),abs(sc.y-c))>12.4); sc.pile(np.where(w,2+h**1.5*17,0),13,sc.wall)
        k=(np.maximum(abs(sc.x-c),abs(sc.y-c))<7)&(np.maximum(abs(sc.x-c),abs(sc.y-c))>3.6); sc.pile(np.where(k,5+np.clip(c+6-sc.x,0,12)*1.3+h*7,0),13,sc.wall)
    return f.marker_of(sc.v)
def marker_of(v,scale=f.SCALE):
    img=f.finish(*f.shoot(v,scale)); ys,xs=np.nonzero(img[...,3]>200); y1=ys.max()+1; cell=np.zeros((f.CELL_H,f.CELL_W,4),np.uint8); top=max(0,y1+1-f.CELL_H); p=img[top:y1+1]
    s=int(round((f.CELL_W-(xs.min()+xs.max()+1))/2)); cell[f.CELL_H-p.shape[0]:]=np.roll(p,s,1); return cell
f.marker_of=marker_of

def sheet():
    jobs = [(a, b) for a in ROWS for b in ('wood', 'stone', 'great')]
    with ProcessPoolExecutor(6) as pool: cells = list(pool.map(make, jobs))
    out = Image.new('RGBA', (W * 6, H * 5))
    for i, cell in enumerate(cells):
        r, k = divmod(i, 3); solid = cell[..., 3] > 200
        ty = int(np.nonzero(solid.any(1))[0][0]); tx = int(np.nonzero(solid[ty])[0].mean())
        top = H - f.CELL_H + ty + 2
        out.paste(Image.fromarray(cell, 'RGBA'), (k * W, r * H + H - f.CELL_H))
        x, y = k * W + tx, r * H + top
        d = ImageDraw.Draw(out); d.line([x, y - 12, x, y], fill=(40, 28, 18, 255)); d.rectangle([x, y - 12, x + 10, y - 5], fill=(24, 18, 12, 255))
        x += 3 * W; d.rectangle([x + 1, y - 11, x + 9, y - 6], fill=(255, 255, 255, 255)); d.line([x + 1, y - 6, x + 9, y - 6], fill=(214, 214, 214, 255))
    big = Image.new('RGBA', (W * 8, H * 4)); d = ImageDraw.Draw(big)
    for wide, col, a0, a1 in ((20, (30, 22, 14, 255), 0, 15), (11, (255, 255, 255, 255), 1, 14)):
        for a in range(0, 360, 24): d.arc([W * 4 - 184, H * 2 - 84, W * 4 + 184, H * 2 + 84], a + a0, a + a1, fill=col, width=wide)
    out.paste(big.resize((W * 2, H), Image.BOX), (0, H * 4))
    return out


if __name__ == '__main__':
    made = sheet()
    if '--preview' in sys.argv:
        back = Image.new('RGB', made.size, (84, 104, 78)); back.paste(made, (0, 0), made)
        back.resize((made.width * 2, made.height * 2), Image.NEAREST).save(sys.argv[sys.argv.index('--preview') + 1])
    else:
        made.save(OUT)
    for k in range(3):
        boxes = [made.crop((k * W, r * H, k * W + W, r * H + H)).getchannel('A').point(lambda a: a if a > 200 else 0).getbbox() for r in range(4)]
        print(k + 1, '宽', max(b[2] - b[0] for b in boxes), '高', max(H - b[1] for b in boxes))
