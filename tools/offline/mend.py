# Patches for the holes along m02's fence: heights from the ground round each hole, laid a little under it. Writes mend.pkl.
import ex,pickle,numpy as np,re
from scipy import ndimage as nd
from scipy.spatial import Delaunay
S=pickle.load(open('S.pkl','rb')); d=ex.load('data/m02/m02.unity3d'); st=.2; X0,Z0,X1,Z1=-54,-34,44,46; nx,nz=int((X1-X0)/st)+1,int((Z1-Z0)/st)+1
def W(p): return p['V'] if p['static'] else (p['M'][:3,:3]@p['V'].T).T+p['M'][:3,3]
def raster(tris,H):
    for q in tris:
        x=(q[:,0]-X0)/st;z=(q[:,2]-Z0)/st
        if x.max()<0 or z.max()<0 or x.min()>nx-1 or z.min()>nz-1: continue
        D=(z[1]-z[2])*(x[0]-x[2])+(x[2]-x[1])*(z[0]-z[2])
        if abs(D)<1e-6: continue
        a0,a1=max(0,int(x.min())),min(nx-1,int(np.ceil(x.max())));b0,b1=max(0,int(z.min())),min(nz-1,int(np.ceil(z.max())))
        gx,gz=np.meshgrid(np.arange(a0,a1+1),np.arange(b0,b1+1)); l=((z[1]-z[2])*(gx-x[2])+(x[2]-x[1])*(gz-z[2]))/D; m=((z[2]-z[0])*(gx-x[2])+(x[0]-x[2])*(gz-z[2]))/D
        ok=(l>=-1e-6)&(m>=-1e-6)&(l+m<=1+1e-6); y=l*q[0,1]+m*q[1,1]+(1-l-m)*q[2,1]; h=H[b0:b1+1,a0:a1+1]; u=ok&(y>h); h[u]=y[u]
    return H
N=lambda: np.full((nz,nx),-1e9)
ground=[];flat=[];other=[]
for p in d:
    q=p['path']; n=q.split('/')[-1]
    if not p['active'] or re.search('null29|/f_11/|p01_m02g03',q): continue
    V=W(p)
    for (m,_),t in zip(p['mats'],p['T']):
        if not len(t): continue
        u=p['U'][t]; dull=(np.ptp(u.reshape(len(t),-1)[:,0::2],1)<1e-3)&(np.ptp(u.reshape(len(t),-1)[:,1::2],1)<1e-3)
        if n=='obj28' and m=='f01g01_21____n1__s1' and dull.any(): flat.append(V[t[dull]]); t=t[~dull]
        g=re.match(r'^(m02g01|m02g13|m02g07|m02g03|f01g01_21|f01g01_29|f01g01_13)_',m) and not re.search('tree|kusa|h0',q.split('/')[-2]+n)
        (ground if g else other).append(V[t])
flat=np.concatenate(flat); print('dull triangles',len(flat),flat.reshape(-1,3).min(0).round(1),flat.reshape(-1,3).max(0).round(1))
G=raster(np.concatenate(ground),N()); FL=raster(flat,N()); OT=raster(np.concatenate([s[3] for s in S if s[0]=='F' and re.match('f01g01_(01|21|29|30|38|23)_',s[2]) and not re.search('tree|iwa|rock|ki',s[1])]),N())

trees=[]
for p in d:
    q=p['path']
    if not p['active'] or re.search('null29|/f_11/|p01_m02g03|tree|kusa|sky|kumo|kage|lightr|kemuri',q): continue
    V=W(p)
    for t in p['T']:
        if len(t): trees.append(V[t])
ALL=raster(np.concatenate(trees),N())
base=FL>-1e8
xx_,zz_=np.meshgrid(X0+np.arange(nx)*st,Z0+np.arange(nz)*st)
box=np.zeros((nz,nx),bool)
for a,b,c,e in((6.4,40,-6.5,27),(-26.5,-3,-24,-7.5)): box|=(xx_>a)&(xx_<b)&(zz_>c)&(zz_<e)
hole=box&(OT<-1e8)&((G<-1e8)|(base&(G<FL+.1)))
hole&=(xx_>0)|(ALL<-1e8)
l,n=nd.label(hole,np.ones((3,3))); keep=np.zeros_like(hole)
for i in range(1,n+1):
    m=l==i; z,x=np.where(m); cx,cz=X0+x.mean()*st,Z0+z.mean()*st
    if len(z)*st*st<.25 or cz<-32 or cx<-52: continue
    print('spot',round(len(z)*st*st,1),round(cx,1),round(cz,1),'x',X0+x.min()*st,X0+x.max()*st,'z',Z0+z.min()*st,Z0+z.max()*st); keep|=m
def smooth(mask,H):
    """heights over mask from the ground round it"""
    known=~mask&(H>-1e8); idx=nd.distance_transform_edt(~known,return_distances=False,return_indices=True); F=H[tuple(idx)]
    F=np.where(known,H,F)
    for _ in range(1500):
        A=(np.roll(F,1,0)+np.roll(F,-1,0)+np.roll(F,1,1)+np.roll(F,-1,1))/4; F=np.where(mask,A,F)
    return F
top=base&keep
F=smooth(keep&~top,np.where(top,FL+.15,np.where(G>-1e8,G,-1e9)))
idx=nd.distance_transform_edt(~keep,return_distances=False,return_indices=True); Fn=F[tuple(idx)]
wide=nd.binary_dilation(keep,iterations=2)           # 0.6 m under the ground round it
dist=nd.distance_transform_edt(keep)*st
pts=[];hs=[]
def add(z,x,h): pts.append((X0+x*st,Z0+z*st)); hs.append(h)
def ring(mask,step,drop):
    e=mask&~nd.binary_erosion(mask); zz,xx=np.where(e); left=list(zip(zz,xx)); got=[]
    for z,x in left:
        if all((z-a)**2+(x-b)**2>=(step/st)**2 for a,b in got): got.append((z,x)); add(z,x,F[z,x]-(0 if top[z,x] else drop) if drop<.1 else min(Fn[z,x]-.04,G[z,x]+.05 if G[z,x]>-1e8 else 1e9))
ring(keep,.8,.03); ring(wide,.9,.25)
zz,xx=np.where(keep&(dist>1.)); got=[]
for z,x in zip(zz,xx):
    if all((z-a)**2+(x-b)**2>=(1.8/st)**2 for a,b in got): got.append((z,x)); add(z,x,F[z,x])
P=np.array(pts);h=np.array(hs); T=Delaunay(P).simplices; c=P[T].mean(1); iz=((c[:,1]-Z0)/st).round().astype(int);ix=((c[:,0]-X0)/st).round().astype(int)
T=T[wide[iz,ix]]; V=np.c_[P[:,0],h,P[:,1]]
n=np.cross(V[T][:,1]-V[T][:,0],V[T][:,2]-V[T][:,0]); T[n[:,1]<0]=T[n[:,1]<0][:,::-1]
used=np.unique(T); re_=np.full(len(V),-1); re_[used]=range(len(used)); V=V[used]; T=re_[T]
M=raster(V[T],N()); print(len(V),'corners',len(T),'triangles; still open',((M<-1e8)&keep).sum()*st*st,'m2; above the ground',((M>G+.01)&(G>-1e8)&~keep).sum()*st*st,'m2, at most',np.max(np.where((G>-1e8)&~keep&(M>-1e8),M-G,0)).round(2))
pickle.dump((V,T),open('mend.pkl','wb'))
