from ground import *
import scipy.sparse as sp, scipy.sparse.linalg as sl, sys
GRASS='f01g01_01____n1__s1'; tex=np.array(TEX[GRASS].convert('RGB'),float).reshape(-1,3).mean(0)/255; G=1.43
def solve(A,hole,ok_=None):
    """the hole's values run on smoothly from round it"""
    h,w=hole.shape; idx=-np.ones((h,w),int); idx[hole]=np.arange(hole.sum()); r=[];c=[];v=[];B=np.zeros((hole.sum(),)+A.shape[2:])
    ys,xs=np.where(hole); n=np.zeros(len(ys))
    for dy,dx in((0,1),(1,0),(0,-1),(-1,0)):
        y,x=ys+dy,xs+dx; ok=(y>=0)&(y<h)&(x>=0)&(x<w)
        if ok_ is not None: ok[ok]=hole[y[ok],x[ok]]|ok_[y[ok],x[ok]]
        n+=ok
        k=np.where(ok)[0]; j=idx[y[k],x[k]]; i=j>=0
        r+=list(k[i]);c+=list(j[i]);v+=[-1]*i.sum(); np.add.at(B,k[~i],A[y[k][~i],x[k][~i]])
    M=sp.csr_matrix((v+list(n+1e-9),(r+list(range(len(ys))),c+list(range(len(ys))))),shape=(len(ys),)*2); o=A.copy(); S=sl.splu(M.tocsc()); o[hole]=S.solve(B); return o
def side(Y,good,f,y,x,r=2):
    a=(slice(max(0,y-r),y+r+1),slice(max(0,x-r),x+r+1)); g=good[a]
    return (Y[a][g].min()-.015) if g.any() else f
def mend(s,box,where,dull,step=.25,deep=-2.6,over=.12,force=None):
    x0,x1,z0,z1=box; im,I,Y,k=sample(s,x0,x1,z0,z1,step)
    nm=np.array([n[0][0]=='B' for n in s.names]+[True]); dl=np.array([bool(dull(*n)) for n in s.names]+[False])
    H,Wd=Y.shape; X=x0+(np.arange(Wd)+.5)*step/k; Zz=z1-(np.arange(H)+.5)*step/k; XX,ZZ=np.meshgrid(X,Zz)
    flat=dl[I]
    bad=nm[I]|(Y<deep)|flat; hole=(bad if force is None else bad|force(XX,ZZ))&where(XX,ZZ); hole=nd.binary_opening(hole,iterations=1); good=~bad
    if force is not None: flat=flat|force(XX,ZZ)
    lab,n=nd.label(hole); sz=nd.sum(hole,lab,range(1,n+1)); hole=np.isin(lab,1+np.where(sz>200)[0])
    # work on the finer picture, then thin to the net
    use=nd.binary_dilation(hole,iterations=int(3*k/1)); edge=nd.binary_dilation(hole,iterations=2)
    Yg=np.where(flat,Y+over,Y)
    # real ground near the hole, its edge pixels left out (they mix)
    gd=~bad&~edge; fillY=solve(np.where(edge,0,Y),edge,gd)
    for _ in range(40):                                  # above the bare filler everywhere, and smooth again
        low=edge&flat&(fillY<Y+over)
        if not low.any(): break
        pin=edge&~nd.binary_dilation(low,iterations=1); f=fillY.copy(); f[low]=Y[low]+over*1.5; fix=low
        fillY=solve(np.where(edge&~fix,0,f),edge&~fix,gd|fix)
        break
    w=(good&~edge).astype(float); c=im/255.; b=np.stack([nd.gaussian_filter(c[...,i]*w,12) for i in range(3)],2)/np.maximum(nd.gaussian_filter(w,12),1e-6)[...,None]
    tone=solve(np.where(edge[...,None],0,b),edge,gd); tone=np.clip(tone/(tex*G),0,1)
    # the net: corners each step, where a cell touches the hole
    ny,nx=H//k,Wd//k; cell=nd.maximum_filter(hole,size=1)[:ny*k,:nx*k].reshape(ny,k,nx,k).any((1,3)); 
    cy=np.minimum((np.arange(ny+1)*k),H-1);cx=np.minimum(np.arange(nx+1)*k,Wd-1)
    vid=-np.ones((ny+1,nx+1),int); V=[];C=[];T=[]
    near_=nd.distance_transform_edt(~edge,return_distances=False,return_indices=True); solid=nd.uniform_filter(w,13)>1e-3
    def at(y,x): return (near_[0][y,x],near_[1][y,x])
    for j,i in zip(*np.where(cell)):
        q=[]
        for a,b_ in((j,i),(j,i+1),(j+1,i+1),(j+1,i)):
            if vid[a,b_]<0:
                vid[a,b_]=len(V); y,x=cy[a],cx[b_]; on=edge[max(0,y-1):y+1,max(0,x-1):x+1].all()
                h=fillY[y,x] if edge[y,x] else side(Y,good&~edge,fillY[at(y,x)],y,x)
                if flat[max(0,y-k):y+k,max(0,x-k):x+k].any(): h=max(h,(Y[max(0,y-k):y+k,max(0,x-k):x+k][flat[max(0,y-k):y+k,max(0,x-k):x+k]]).max()+over)
                V.append([x0+b_*step,h,z1-a*step]); C.append(tone[y,x] if edge[y,x] or solid[y,x] else tone[at(y,x)])
            q.append(vid[a,b_])
        T+=[[q[0],q[1],q[2]],[q[0],q[2],q[3]]]
    return np.array(V),np.array(C),np.array(T),dict(im=im,hole=hole,Y=Y,flat=flat)
if __name__=='__main__':
    T,F=pickle.load(open('pk/scene.pkl','rb')); s=ground(T,F); out=[]
    dull=lambda n,m:n[0]=='!'
    A=mend(s,(-18,46,-18,40),lambda x,z:(x<41)&~((x<31)&(z>12))&~((x<9)&(z>-6.5))&~((x<16)&(z>0))&~((x<24)&(z>5))&~((x<14)&(z>-3)),dull)
    from matplotlib.path import Path
    def inside(*p):
        q=Path(p); return lambda x,z:q.contains_points(np.c_[x.ravel(),z.ravel()]).reshape(x.shape)
    al=[A,mend(s,(-30,-14,-42,-14),inside((-29,-28),(-20,-15),(-16,-15),(-16,-23),(-20,-42),(-24,-42)),dull),
        mend(s,(-54,-40,-18,-2),lambda x,z:(x>-53)&(x<-41.5)&(z>-17)&(z<-3),dull),
        mend(s,(74,92,-42,-2),inside((77,-3),(86,-3),(88,-40),(84,-40)),dull),
        mend(s,(-50,-8,-80,-56),inside((-47.6,-62),(-48.4,-76),(-46.7,-76.2),(-41,-76.6),(-28.6,-76.5),(-20,-76.3),(-16,-72.3),(-12.2,-68.2),(-12.2,-62)),dull),
        mend(s,(-112,-94,-78,-60),lambda x,z:(x>-109)&(x<-96)&(z>-75)&(z<-65),dull,force=inside((-108,-70.7),(-101,-68),(-96.9,-68),(-96.5,-71),(-99,-72.5)))]
    for V,C,t,d in al:
        print(len(V),len(t),V.min(0),V.max(0),C.min(0),C.max(0)); out.append((V,C,t))
    pickle.dump(out,open('mend2.pkl','wb'))
    e=A[3]; v=e['im'].copy(); v[e['hole']]=(255,0,255); Image.fromarray(v).save('mh.png')
    # draw
    P=pickle.load(open('patches.pkl','rb')); P=[P[0],P[2]]+[(GRASS,V+O+[0,.1,0],-((V+O)[:,[0,2]]-[-1940,-900])/10,C,t) for V,C,t in out]
    from back import back_of
    P+=[(m,v+O+[0,.1,0],u,c,i) for m,v,u,c,i in back_of(T)]
    pickle.dump(P,open('p2.pkl','wb')); q=build(T,F,P,False)
    V=[((28,200,12),(28,0,12.01),40),((-30,160,-60),(-30,0,-59.9),35),((-60,30,-120),(-32,5,-66),40),((0,22,-110),(-31,10,-66),40),((84,80,-20),(84,0,-19.9),50),((-103,60,-100),(-100,8,-68),50)]
    v=[q.view(e,t,fov=f)[0] for e,t,f in V]; Image.fromarray(np.vstack([np.hstack(v[i:i+2]) for i in(0,2,4)])).save('t4.png')
