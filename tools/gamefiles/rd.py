# Map Haacks: reading and drawing the game's own map files outside the game. Idea: cloudhaacker; code: Claude (AI).
import ctypes,numpy as np,pickle
L=ctypes.CDLL('./r.so')
class S:
    def __init__(s): s.P=[];s.T=[];s.sh=[];s.tx=[];s.id=[];s.cache={}
    def tex(s,im,key,tint):
        k=(key,tint)
        if k not in s.cache:
            if im is None: a=np.full((2,2,4),150,np.uint8)
            else:
                im=im.convert('RGBA'); 
                if im.size[0]>512: im=im.resize((512,int(512*im.size[1]/im.size[0])))
                a=np.array(im)
            a=a.copy(); a[...,3]=np.where(a[...,3]>0,a[...,3],0)
            if tint: a[...,:3]=(a[...,:3]*.45+np.array(tint)*.55).astype(np.uint8)
            s.cache[k]=len(s.tx); s.tx.append(a)
        return s.cache[k]
    def add(s,p,X=np.eye(4),tint=None,only=None,i=0):
        M=X if p['static'] else X@p['M']
        for n,(t,(mn,im)) in enumerate(zip(p['T'],p['mats'])):
            if not len(t) or only is not None and n not in only: continue
            W=p['V']@M[:3,:3].T+M[:3,3]; tri=W[t]; nn=np.cross(tri[:,1]-tri[:,0],tri[:,2]-tri[:,0]); l=np.linalg.norm(nn,axis=1)+1e-9
            s.P.append(np.concatenate([tri,p['U'][t]],2)); s.T.append(np.full(len(t),s.tex(im,mn,tint))); s.sh.append(.55+.45*np.abs(nn@np.array([.35,.85,.4]))/l); s.id.append(np.full(len(t),i*100+n))
    def view(s,eye,at,fov=50,W=1400,H=900,bg=(20,20,30),cull=0):
        P=np.concatenate(s.P).astype(np.float64);T=np.concatenate(s.T).astype(np.int32);sh=np.concatenate(s.sh).astype(np.float32);ids=np.concatenate(s.id).astype(np.int32)
        e=np.array(eye,float);f=np.array(at,float)-e;f/=np.linalg.norm(f);r=np.cross([0,1,0] if abs(f[1])<.999 else [0,0,1],f);r/=np.linalg.norm(r);u=np.cross(f,r);k=H/2/np.tan(np.radians(fov/2))
        d=P[...,:3]-e;w=d@f;ww=np.where(w>.3,w,.3);q=np.stack([W/2+d@r/ww*k,H/2-d@u/ww*k,np.where(w>.3,w,0),P[...,3],P[...,4]],2).astype(np.float32).reshape(-1)
        off=np.cumsum([0]+[a.size for a in s.tx])[:-1].astype(np.int32);tx=np.concatenate([a.ravel() for a in s.tx]);tw=np.array([a.shape[1] for a in s.tx],np.int32);th=np.array([a.shape[0] for a in s.tx],np.int32)
        z=np.full(W*H,1e9,np.float32);o=np.tile(np.array(bg,np.uint8),W*H);id=np.full(W*H,-1,np.int32);c=lambda a:a.ctypes.data_as(ctypes.c_void_p)
        L.draw(len(T),c(q),c(T),c(tx),c(off),c(tw),c(th),c(sh),W,H,c(z),c(o),c(id),c(ids),cull);return o.reshape(H,W,3),id.reshape(H,W)
