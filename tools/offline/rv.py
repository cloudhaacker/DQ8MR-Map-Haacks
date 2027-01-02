# the real thing as near as possible: textures, vertex colours, shade layers. Solid or layer by the material's name.
import ctypes,numpy as np,re
L=ctypes.CDLL('./rc.so')
class R:
    def __init__(s): s.P=[];s.X=[];s.K=[];s.I=[];s.tex=[];s.key={};s.names=[]
    def t(s,m,im):
        if m not in s.key:
            a=np.full((2,2,4),150,np.uint8) if im is None else np.array(im.convert('RGBA').resize((min(256,im.size[0]),min(256,im.size[1]))))
            s.key[m]=len(s.tex); s.tex.append(a)
        return s.key[m]
    def add(s,V,U,C,T,m,im,name=''):
        if not len(T): return
        C=np.ones((len(V),4)) if C is None else np.asarray(C,float)
        if C.ndim==1: C=np.repeat(C[:,None],3,1)
        if C.shape[1]==3: C=np.c_[C,np.ones(len(C))]
        s.P.append(np.concatenate([V[T],U[T],C[T]],2)); s.X.append(np.full(len(T),s.t(m,im))); s.K.append(np.full(len(T),int(bool(re.search('z0|zp1.*a01|a01.*zp1',m))))); s.I.append(np.full(len(T),len(s.names))); s.names.append((name,m))
    def view(s,eye,at,fov=50,W=1000,H=700,cull=1,bg=(0,1,1),gain=1.43,ortho=None):
        P=np.concatenate(s.P);X=np.concatenate(s.X).astype(np.int32);K=np.concatenate(s.K).astype(np.int32);I=np.concatenate(s.I).astype(np.int32)
        e=np.array(eye,float);f=np.array(at,float)-e;f/=np.linalg.norm(f);r=np.cross([0,1,0] if abs(f[1])<.9999 else [0,0,1],f);r/=np.linalg.norm(r);u=np.cross(f,r)
        d=P[...,:3]-e;w=d@f
        if ortho: k=H/ortho; x=W/2+d@r*k;y=H/2-d@u*k
        else: k=H/2/np.tan(np.radians(fov/2)); ww=np.where(w>.3,w,.3); x=W/2+d@r/ww*k;y=H/2-d@u/ww*k
        q=np.concatenate([np.stack([x,y,np.where(w>.3,w,0)],2),P[...,3:]],2); keep=((x.max(1)>=0)&(x.min(1)<W)&(y.max(1)>=0)&(y.min(1)<H)&(q[...,2].min(1)>0))
        q=q[keep].astype(np.float32).reshape(-1);X=X[keep];K=K[keep];I=I[keep]
        off=np.cumsum([0]+[a.size for a in s.tex])[:-1].astype(np.int32);tx=np.concatenate([a.ravel() for a in s.tex]);tw=np.array([a.shape[1] for a in s.tex],np.int32);th=np.array([a.shape[0] for a in s.tex],np.int32)
        Z=np.full(W*H,1e9,np.float32);C=np.tile(np.array(bg,np.float32),W*H);Id=np.full(W*H,-1,np.int32);c=lambda a:a.ctypes.data_as(ctypes.c_void_p)
        L.draw(len(X),c(q),c(X),c(tx),c(off),c(tw),c(th),c(K),c(I),W,H,c(Z),c(C),c(Id),cull,ctypes.c_float(gain))
        return (np.clip(C.reshape(H,W,3),0,1)*255).astype(np.uint8),Id.reshape(H,W),Z.reshape(H,W)
