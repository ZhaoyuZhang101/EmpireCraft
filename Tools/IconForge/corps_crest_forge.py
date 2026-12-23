"""军队标识：印外面那圈饰件(参考稿 2026-12-23 用户认可)，按军队的身份分七种，编进兵牌大图(见 corps_seal_forge.py)。
  huaxia  华夏中央军：国旗底稿 dragon_banner.svg 那条龙，左右各一条护印
  west    西方中央军：国旗底稿 eagle_double.svg 的双头鹰
  other   其他文化中央军：火焰日轮
  crusade 十字军：白边红十字      order 骑士团：黑十字与双剑
  papal   教廷军：三重冠与钥匙    islam 伊斯兰圣战军：新月与星
每种 12 帧。先在 112 细格(印占 56 格，双龙左右各多 10 格)上画，再缩到地图上一比一的大小"""
import math

import numpy as np
from PIL import Image, ImageDraw
from scipy.ndimage import distance_transform_edt as edt, gaussian_filter as blur

import flag_formal as fl
from corps_seal_forge import INK, PAINT, canvas, edged

N=112;K=5;M=N*K;X=55.5;TAU=2*math.pi
RAMP={'jade':[(8,20,16),(14,36,28),(22,56,42),(32,80,60),(46,106,80),(84,144,110),(140,184,150)],
 'gold':[(22,15,12),(50,33,20),(86,59,29),(130,93,43),(176,134,62),(216,180,98),(248,226,160)],
 'iron':[(12,12,16),(25,26,33),(41,43,53),(63,67,79),(94,100,114),(138,146,159),(202,208,214)],
 'dark':[(10,10,13),(17,17,22),(26,26,33),(37,38,47),(52,54,65),(74,77,90),(104,109,122)],
 'blood':[(26,7,9),(54,12,14),(88,18,18),(122,27,24),(154,40,31),(186,64,46),(222,112,80)],
 'bone':[(44,38,35),(84,75,66),(124,113,97),(162,151,130),(194,184,160),(220,211,189),(246,241,224)],
 'ember':[(120,16,10),(170,30,14),(214,54,20),(246,96,34),(255,150,64),(255,206,120),(255,244,206)]}
YY,XX=np.mgrid[0:M,0:M].astype(np.float32); LX=(XX+.5)/K-.5; LY=(YY+.5)/K-.5
def curve(p,n=4):
    p=[tuple(map(float,q)) for q in p]
    for _ in range(n):
        r=[p[0]]
        for a,b in zip(p,p[1:]): r+=[(a[0]*.75+b[0]*.25,a[1]*.75+b[1]*.25),(a[0]*.25+b[0]*.75,a[1]*.25+b[1]*.75)]
        p=r+[p[-1]]
    return p
def dense(p,st=.35):
    r=[]
    for a,b in zip(p,p[1:]):
        n=max(1,int(math.dist(a,b)/st)); r+=[(a[0]+(b[0]-a[0])*i/n,a[1]+(b[1]-a[1])*i/n) for i in range(n)]
    return r+[p[-1]]
class Part:
    def __init__(s,mat,ink=True): s.mat=mat; s.ink=ink; s.h=np.full((M,M),-1e3,np.float32); s.add=np.zeros((M,M),np.float32); s.glow=0; s.s=np.zeros((M,M),np.float32); s.v=np.zeros((M,M),np.float32); s.dm=np.full((M,M),1e3,np.float32)
    def tube(s,p,r0,r1,k=1.0,fn=None,base=0,ridge=False):
        p=dense(curve(p) if len(p)>2 else p); L=0; n=len(p)
        for i,(x,y) in enumerate(p):
            q=i/max(1,n-1); r=fn(q) if fn else r0+(r1-r0)*q; r=max(r,.3)
            if i: L+=math.dist(p[i],p[i-1])
            a,b=p[max(0,i-1)],p[min(n-1,i+1)]; ux,uy=b[0]-a[0],b[1]-a[1]; m=math.hypot(ux,uy) or 1; ux/=m;uy/=m
            x0,x1,y0,y1=[int(max(0,min(M,v))) for v in((x-r)*K,(x+r+1.4)*K,(y-r)*K,(y+r+1.4)*K)]
            if x1<=x0 or y1<=y0: continue
            w=np.s_[y0:y1,x0:x1]; dx,dy=LX[w]-x,LY[w]-y; d=np.hypot(dx,dy); inn=d<=r
            hh=base+k*((r-d) if ridge else np.sqrt(np.maximum(0,r*r-d*d))); s.h[w]=np.where(inn,np.maximum(s.h[w],hh),s.h[w])
            near=inn&(d<s.dm[w]); s.dm[w]=np.where(near,d,s.dm[w]); s.s[w]=np.where(near,L+dx*ux+dy*uy,s.s[w]); s.v[w]=np.where(near,(-dx*uy+dy*ux)/r,s.v[w])
        return s
    def plate(s,poly,bev=2.0,k=1.0,base=0,smooth=False):
        im=Image.new('L',(M,M)); ImageDraw.Draw(im).polygon([((x+.5)*K,(y+.5)*K) for x,y in (curve(poly+[poly[0]],3) if smooth else poly)],fill=1); m=np.asarray(im)>0
        d=edt(m)/K; s.h=np.where(m,np.maximum(s.h,base+k*np.minimum(d,bev)),s.h); return s
def stage(parts,f=None):
    tone=np.zeros((M,M),np.float32); mat=np.full((M,M),-1,np.int8); names=list(RAMP); ink=np.zeros((M,M),bool)
    for p in parts:
        m=p.h>-500; h=np.where(m,p.h+p.add,0); h=blur(h,K*.22)
        gy,gx=np.gradient(h,1/K); nz=1/np.sqrt(gx*gx+gy*gy+1); l=(-gx*-.55+-gy*-.68+.5)*nz
        t=.42+.55*(l-.5)+.10*np.maximum(0,l-.86)*4+p.glow+{'gold':.13,'bone':.10,'jade':.12,'blood':.06}.get(p.mat,0)
        if f is not None: g=np.abs((LX+LY)/2-(f*150-20)); t=t+np.maximum(0,1-g/3.2)*.22*(p.mat in('gold','iron','bone'))
        sh=blur(np.roll(m.astype(np.float32),(int(1.3*K),int(1.0*K)),(0,1)),K*.7); tone=tone-np.where(m,0,sh*.34)
        if p.ink: e=(edt(~m)/K<.95)&~m; tone[e]=-1; mat[e]=1
        tone=np.where(m,t,tone); mat[m]=names.index(p.mat)
    T=np.zeros((N,N,4),np.uint8); tb=tone.reshape(N,K,N,K).transpose(0,2,1,3).reshape(N,N,-1); mb=mat.reshape(N,K,N,K).transpose(0,2,1,3).reshape(N,N,-1)
    for y in range(N):
        for x in range(N):
            c=mb[y,x]; ok=c>=0
            if ok.mean()<.5: continue
            b=np.bincount(c[ok],minlength=7).argmax(); t=tb[y,x][c==b].mean(); r=RAMP[names[b]]; T[y,x]=r[(0,1,1,3,3,5,5)[int(np.clip(t*7,0,6))]]+(255,)
    return Image.fromarray(T)
S2=(-1,1)
SV=None
def heraldic(t=.2,f=None):                          # 国旗底稿里的双头鹰：翼、双首、爪、尾从印后露出
    global SV
    w=math.sin(t*TAU); W_=98
    if SV is None:
        sil,ln=fl.source_emblem('eagle_double.svg','lineart'); h=int(W_*sil.height/sil.width); big=[]
        for im in(sil,ln): b=Image.new('L',(M,M)); b.paste(im.resize((W_*K,h*K),Image.LANCZOS),(int((X+.5-W_/2)*K),int(2.5*K))); big.append(np.asarray(b)>120)
        SV=(big[0],big[1],h)
    sil,ln,h=SV; v=(LY-2.5)/h; u=(LX-X)/W_; code=np.zeros((N,N,4),np.uint8); cell=lambda m,c=.5:m.reshape(N,K,N,K).mean((1,3))>=c; S_,Ln=cell(sil),cell(ln,.56); yy,xx=np.mgrid[0:N,0:N]; U=(xx-X)/W_; V=(yy-2.5)/h
    ir=RAMP['iron']; go=RAMP['gold']; put=lambda m,c:code.__setitem__(m,c+(255,)); put(S_,ir[3]); put(S_&(U>0),ir[2]); up=S_&~np.roll(S_,1,0); body=S_&~Ln
    top=body&(np.roll(Ln,1,0)|np.roll(~S_,1,0)); put(top,ir[4]); put(top&(U<0),ir[5])
    leg=S_&(V>.615)&(V<.86)&(np.abs(U)>.135); put(leg,go[4]); put(leg&(U>0),go[3]); beak=S_&(V<.235)&(np.abs(U)>.115)&(np.abs(U)<.235)&(V>.075); put(beak,go[4]); tail=S_&(V>.93); put(tail,go[4]); put(Ln,INK_:=(11,10,14))
    z=np.pad(S_,1); put((z[:-2,1:-1]|z[2:,1:-1]|z[1:-1,:-2]|z[1:-1,2:])&~S_,INK_); back=Image.fromarray(code)
    cr=Part('gold').plate([(X-7,12),(X-9,2.4),(X-4,6.6),(X,.8),(X+4,6.6),(X+9,2.4),(X+7,12)],1.6,1); cr.tube([(X-6.6,11),(X+6.6,11)],1.5,1.5,1,base=1); j=Part('blood',False)
    for x in(-4,0,4): j.tube([(X+x,11),(X+x+.2,11)],.8,.8)
    e=Part('ember',False); e.glow=.15+.12*w
    for sd in S2: e.tube([(X+sd*.098*W_,2.5+.107*h),(X+sd*.112*W_,2.5+.111*h)],.9,.7)
    back.alpha_composite(stage([cr,j,e],None)); return back,None
C=27.5; L=24
HI=(255,246,190);G=PAINT['G'];g=PAINT['g'];d_=PAINT['d'];R=(206,54,38);r_=PAINT['r'];OR=(246,150,52)
def pt(a,r): return C+math.sin(a)*r, C-math.cos(a)*r   # a=0 顶，顺时针
def tassel(img,f):
    s=round(math.sin(f/L*2*math.pi)); t={}
    for y in range(43,49):
        for x in range(25,31): t[(x,y)]=HI if (x,y)==(25,43) else G if y==43 or x==25 else d_ if y==48 or x==30 else R
    t[(27,45)]=t[(28,45)]=t[(27,46)]=t[(28,46)]=G
    for k in range(5):
        for x in (26,29): t[(x+(s if k>1 else 0),49+k)]=R if k%2==0 else r_
    img.alpha_composite(edged(t))
def flame(f):
    img=canvas(); t=f/L; N=16; cells={}
    for a10 in range(0,720):
        a=a10/720*2*math.pi; u=(a/(2*math.pi)*N)%1; i=int(a/(2*math.pi)*N)
        h=5.2+1.5*math.sin(t*2*math.pi*2+i*2.4)+(1.6 if i%2==0 else 0)
        lean=.62; top=h*(1-abs(u-lean)/(lean if u<lean else 1-lean))**1.15
        e=0
        while e<=top:
            x,y=pt(a,14+e); v=e/h; cells[(round(x),round(y))]=HI if v<.22 else G if v<.45 else OR if v<.7 else R; e+=.4
    for a10 in range(360):
        x,y=pt(a10/180*math.pi,14.2); cells[(round(x),round(y))]=HI if abs(a10/360-t)<.06 else g if a10%30<15 else d_
    img.alpha_composite(edged(cells)); tassel(img,f); return img
WH=(244,240,226);GY=(176,180,184);DG=(104,110,120);GN=(52,150,92);GD=(28,92,58)
def cross(f,body,rim,flare=2.6,notch=0,reach=24,gleam=True):
    cells={}; t=f/L
    for k in range(4):
        ax=(0,1,0,-1)[k],(-1,0,1,0)[k]; sx=(-ax[1],ax[0])
        for e10 in range(26,reach*2+1):
            e=e10/2; v=(e-13)/(reach-13); half=3.2+flare*max(0,v)**1.3*1.6
            s_=-half
            while s_<=half:
                if not(notch and e>reach-notch*(1-abs(s_)/half)):
                    x,y=C+ax[0]*e+sx[0]*s_,C+ax[1]*e+sx[1]*s_
                    edge=half-abs(s_)<1.1 or e>reach-1.2 and not notch
                    lit=gleam and abs((x+y)/2-(t*70-8))<1.4
                    cells[(round(x),round(y))]=(255,255,255) if lit else rim if edge else body
                s_+=.4
    return edged(cells)
def crusade(f):
    img=canvas(); img.alpha_composite(cross(f,R,WH,3.0,reach=23)); return img
def bar(cells,a,r0,r1,col,wide=0,lit=None):
    r=r0
    while r<=r1:
        x,y=pt(a,r)
        for k in range(-wide,wide+1): cells[(round(x+math.cos(a)*k*.8),round(y+math.sin(a)*k*.8))]=lit if lit and k<0 else col
        r+=.4
def order(f):
    img=canvas(); t=f/L; sw={}
    for sg in(-1,1):
        up=sg*math.pi/4; bar(sw,up,13,25,GY,1,WH); bar(sw,up,26,26.6,WH)
        dn=math.pi-sg*math.pi/4 
        bar(sw,dn,13,20,d_)
        for k in range(-4,5):
            x,y=pt(dn,17.4); sw[(round(x+math.cos(dn)*k),round(y+math.sin(dn)*k))]=G
        x,y=pt(dn,21.4)
        for dx in(0,1):
            for dy in(0,1): sw[(int(x)+dx,int(y)+dy)]=HI
        for q in(0,.8):
            x,y=pt(up,13+((t*26+q)%26)*.55); 
            if t<.5: sw[(round(x),round(y))]=(255,255,255)
    img.alpha_composite(edged(sw)); img.alpha_composite(cross(f,(40,42,50),WH,3.4,notch=4,reach=23,gleam=False)); return img
def papal(f):
    img=canvas(); t=f/L
    for sg,c1,c2 in((1,GY,WH),(-1,g,HI)):
        k={}; up=sg*math.pi/4; dn=up+math.pi
        bar(k,up,13,22,c1,1,c2)
        for r in(18,21):                      # 匙齿
            for e in(2,3,4,5):
                x,y=pt(up,r); k[(round(x+math.cos(up)*e*sg),round(y+math.sin(up)*e*sg))]=c1 if e<4 else c2
        bar(k,dn,13,17,c1,1,c2)
        cx,cy=pt(dn,20.5)
        for a in range(0,360,8):
            for rr in(2.6,3.4): k[(round(cx+math.cos(a)*rr),round(cy+math.sin(a)*rr))]=c2 if rr>3 else c1
        img.alpha_composite(edged(k))
    ti=["....G....","...GGG...","....G....","...WWW...","..WWWWW..",".GRGBGRG.",".WWWWWWW.",".GBGRGBG.","WWWWWWWWW","GRGBGBGRG","GGGGGGGGG"]
    m={'G':G,'W':WH,'R':R,'B':(70,130,210)}; c={}
    for y,row in enumerate(ti):
        for x,ch in enumerate(row):
            if ch!='.': c[(24+x,3+y)]=(255,255,255) if abs(x+y-(t*30-5))<1 else m[ch]
    img.alpha_composite(edged(c)); return img
def crescent(f):
    img=canvas(); t=f/L; c={}
    for x in range(56):
        for y in range(56):
            o=math.hypot(x-C,y-C-.5); i=math.hypot(x-C,y-C+6.2)
            if o<=21.5 and i>=18.6:
                a=(math.atan2(x-C,y-C)/math.pi+1)/2
                c[(x,y)]=(255,255,240) if abs(a-t)<.03 else GN if 1.7<21.5-o and i-18.6>1.4 else G if y<30 or 21.5-o<=1.7 else g
    img.alpha_composite(edged(c)); s={}
    pulse=6.2+.5*math.sin(t*2*math.pi*2)
    for x in range(-7,8):
        for y in range(-7,8):
            r=math.hypot(x,y); a=math.atan2(x,-y); k=(a/(2*math.pi)*5)%1; lim=pulse*(.45+.55*abs(1-2*k)**1.4)
            if r<=lim: s[(28+x,7+y)]=HI if x<0 else G
    img.alpha_composite(edged(s)); return img
PADX=10                                              # 双龙左右各多出 24 细格
DR=None
def pair(f):                                         # 国旗底稿那条龙：金纹、墨身，左右相对；一道亮光扫过
    global DR
    if DR is None:
        sil,ln=fl.source_emblem('dragon_banner.svg','fill'); h=90; w=round(h*sil.width/sil.height); K=8
        c=lambda i:np.asarray(i.convert('L').resize((w,h),Image.LANCZOS)); DR=(c(sil)>110,c(ln)>118,w,h)
    S_,Ln,w,h=DR; W_=112+2*PADX; a=np.zeros((112,W_,4),np.uint8); y0=4; bob=0
    Y_,X_=np.mgrid[0:h,0:w]; put=lambda m,c:sub.__setitem__(m,c+(255,)); sub=np.zeros((h+4,w+4,4),np.uint8); P=lambda m:np.pad(m,2)
    o=P(S_)
    for _ in range(1): q=np.pad(o,1); o=q[1:-1,1:-1]|q[:-2,1:-1]|q[2:,1:-1]|q[1:-1,:-2]|q[1:-1,2:]
    put(o,INK); put(P(S_),(64,22,22)); gold=P(S_&~Ln); put(gold,(236,190,88)); put(gold&(np.pad(Y_,2,mode='edge')>h*.62),(208,156,62))
    gl=np.abs(np.pad(X_+Y_,2,mode='edge')-(f/L*(w+h)*1.6-20))<3; put(gold&gl,(255,248,214)); im=Image.new('RGBA',(W_,112)); d=Image.fromarray(sub)
    im.alpha_composite(d,(0,y0)); im.alpha_composite(d.transpose(Image.Transpose.FLIP_LEFT_RIGHT),(W_-d.width,y0)); return im
def dim(i,k):                                        # 压暗、略去饱和：配饰退到后面
    a=np.asarray(i.convert('RGBA')).astype(float).copy(); g=a[...,:3].mean(-1,keepdims=True); a[...,:3]=(a[...,:3]*.86+g*.14)*k; return Image.fromarray(a.astype(np.uint8))

FRAMES, BOX, SIDE = 12, 132, 101
KINDS = {"huaxia": pair, "west": lambda f: heraldic((f // 4) / 6)[0], "other": flame, "crusade": crusade, "order": order, "papal": papal, "islam": crescent}


def crest(kind, f):
    """一帧：配饰压暗一档，让国徽和主力兵种先被看到；132 细格的方框，缩成 101 像素"""
    art = KINDS[kind](f * L // FRAMES)
    if art.width == 56:
        art = art.resize((112, 112), Image.NEAREST)
    art = dim(art, .92 if kind == "west" else .80)
    box = Image.new("RGBA", (BOX, BOX))
    box.alpha_composite(art, ((BOX - art.width) // 2, (BOX - art.height) // 2))
    # 先乘上不透明度再缩，边上不渗黑
    a = np.asarray(box).astype(np.float32)
    a[..., :3] *= a[..., 3:] / 255
    small = np.stack([np.asarray(Image.fromarray(a[..., i]).resize((SIDE, SIDE), Image.BOX)) for i in range(4)], -1)
    small[..., :3] = np.where(small[..., 3:] > 0, small[..., :3] * 255 / np.maximum(small[..., 3:], 1), 0)
    small[small[..., 3] < 40] = 0
    return Image.fromarray(np.clip(small + .5, 0, 255).astype(np.uint8))


def strips():
    return {"crest_" + kind: [crest(kind, f) for f in range(FRAMES)] for kind in KINDS}
