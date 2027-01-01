# Map Haacks: reading and drawing the game's own map files outside the game. Idea: cloudhaacker; code: Claude (AI).
import UnityPy,sys,numpy as np,pickle
def q2m(q):
    x,y,z,w=q.x,q.y,q.z,q.w
    return np.array([[1-2*(y*y+z*z),2*(x*y-z*w),2*(x*z+y*w)],[2*(x*y+z*w),1-2*(x*x+z*z),2*(y*z-x*w)],[2*(x*z-y*w),2*(y*z+x*w),1-2*(x*x+y*y)]])
def loc(t):
    M=np.eye(4); s=t.m_LocalScale;p=t.m_LocalPosition
    M[:3,:3]=q2m(t.m_LocalRotation)*np.array([s.x,s.y,s.z]); M[:3,3]=[p.x,p.y,p.z]; return M
def load(f):
    from UnityPy.helpers.MeshHelper import MeshHandler as MeshHelper
    e=UnityPy.load(f); out=[];mc={}
    for o in e.objects:
        if o.type.name not in('MeshRenderer',): continue
        r=o.read(); g=r.m_GameObject.read(); comps=[c.component if hasattr(c,'component') else c[1] for c in g.m_Component]
        mf=[c.read() for c in comps if c.type.name=='MeshFilter']
        if not mf or not mf[0].m_Mesh: continue
        t=comps[0].read(); M=np.eye(4); n=[]; chain=[]; act=True
        while t is not None:
            go=t.m_GameObject.read(); act=act and bool(go.m_IsActive); n.append(go.m_Name); L=loc(t); chain.append((go.m_Name,L)); M=L@M; t=t.m_Father.read() if t.m_Father else None
        pid=mf[0].m_Mesh.path_id
        if pid not in mc:
            m=mf[0].m_Mesh.read(); h=MeshHelper(m); h.process()
            V=np.array(h.m_Vertices,float).reshape(-1,3); U=np.array(h.m_UV0,float); U=U.reshape(len(V),-1)[:,:2] if U.size else np.zeros((len(V),2))
            C=np.array(h.m_Colors,float).reshape(len(V),-1) if h.m_Colors is not None and len(h.m_Colors) else None
            mc[pid]=(V,U,C,[np.array(s,int).reshape(-1,3) for s in h.get_triangles()],m.m_Name)
        V,U,C,T,mn=mc[pid]; sb=r.m_StaticBatchInfo; st=sb.subMeshCount>0
        first=sb.firstSubMesh if st else 0; mats=[]
        for m in r.m_Materials:
            try:
                x=m.read(); tx=None
                for k,v in (x.m_SavedProperties.m_TexEnvs.items() if isinstance(x.m_SavedProperties.m_TexEnvs,dict) else x.m_SavedProperties.m_TexEnvs):
                    if k=='_MainTex' and v.m_Texture: tx=v.m_Texture
                try: im=tx.read().image if tx else None
                except Exception as ee: im=None
                mats.append((x.m_Name,im))
            except Exception as ee: mats.append((str(ee)[:30],None))
        out.append(dict(path='/'.join(reversed(n)),M=M,static=st,V=V,U=U,C=C,T=[T[first+i] for i in range(len(mats)) if first+i<len(T)],mats=mats,chain=chain,active=act,en=r.m_Enabled))
    return out
if __name__=='__main__':
    for f in sys.argv[2:]:
        k=f.split('/')[-1].split('.')[0]; d=load(f); pickle.dump(d,open(sys.argv[1]+'/'+k+'.pkl','wb')); print(k,len(d))
