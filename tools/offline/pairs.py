import ex,pickle,re,numpy as np,collections,UnityPy,os
from mats import M as RM
O=np.array([-2071.832,31.501,-840.466])
T=pickle.load(open('pk/m02.pkl','rb')); S=[]   # (src,name,mat,tris)
def W(p): return p['V'] if p['static'] else (p['M'][:3,:3]@p['V'].T).T+p['M'][:3,3]
for p in T:
    q=p['path']
    if not p['active'] or re.search('null29|/f_11/|p01_m02g03',q): continue
    V=W(p)
    for m,t in zip(p['mats'],p['T']):
        if len(t): S.append(('T','/'.join(q.split('/')[-2:]),m[0],V[t]))
def fieldnames(b):
    e=UnityPy.load('/mnt/user-data/uploads/f01/%s_f.unity3d'%b); out=[]
    for o in e.objects:
        if o.type.name!='MeshRenderer': continue
        r=o.read(); g=r.m_GameObject.read(); cs=[c.component if hasattr(c,'component') else c[1] for c in g.m_Component]
        mf=[c.read() for c in cs if c.type.name=='MeshFilter']
        if not mf or not mf[0].m_Mesh: continue
        L=[]
        for x in r.m_Materials:
            pid=x.m_PathID if hasattr(x,'m_PathID') else x.path_id
            try: L.append(x.read().m_Name)
            except Exception: L.append(RM.get(pid,('?%d'%pid,0))[0])
        out.append(L)
    return out
far=re.compile(r'^tree\w*_[1-9]\d*(-m\d*)?$',re.I)
for b in 'f_22 f_23 f_24 f_25 g_22 g_23 g_24 g_25 h_25'.split():
    P=ex.load('/mnt/user-data/uploads/f01/%s_f.unity3d'%b); N=fieldnames(b); assert len(P)==len(N)
    for p,ns in zip(P,N):
        q=p['path']; n=q.split('/')[-1]
        if not p['active'] or 'p01_f01m02' in q: continue
        back=n in('g24_01-m1','sakug24','g25_01-m1'); V=W(p)-O; V=V-np.array([0,4 if back else .1,0])
        for m,t in zip(ns,p['T']):
            if len(t): S.append(('B' if back else 'F',b+'/'+n,m,V[t]))
pickle.dump(S,open('S.pkl','wb'))
lim=np.array([-120,-40,-130]),np.array([260,40,110])
def nr(a):
    n=np.cross(a[:,1]-a[:,0],a[:,2]-a[:,0]); l=np.linalg.norm(n,axis=1); return n/np.maximum(l,1e-9)[:,None],l/2
S=[(a,b,c,t[((t.max(1)>lim[0])&(t.min(1)<lim[1])).all(1)]) for a,b,c,t in S]; S=[s for s in S if len(s[3])]
tri=np.concatenate([s[3] for s in S]); own=np.concatenate([np.full(len(s[3]),i) for i,s in enumerate(S)]); n,ar=nr(tri)
src=np.array([s[0] for s in S])[own]
rng=np.random.default_rng(1); C=collections.defaultdict(float); BX={}; G=collections.defaultdict(list)
lo=tri.min(1);hi=tri.max(1)
for i in range(len(tri)):
    if ar[i]<.3: continue
    c=np.where((src!=src[i])&(src>src[i])&((lo-.26<=hi[i])&(hi+.26>=lo[i])).all(1)&(abs(n@n[i])>.985)&(ar>.2))[0]
    if not len(c): continue
    k=min(400,max(3,int(ar[i]*2))); u=rng.random((k,2)); f=u.sum(1)>1; u[f]=1-u[f]; P=tri[i,0]+u[:,:1]*(tri[i,1]-tri[i,0])+u[:,1:]*(tri[i,2]-tri[i,0])
    for j in c:
        v=P-tri[j,0]; d=v@n[j]; e1=tri[j,1]-tri[j,0];e2=tri[j,2]-tri[j,0]; a,b_,cc=e1@e1,e1@e2,e2@e2; D=a*cc-b_*b_
        if D<1e-9: continue
        x=v@e1;y=v@e2;uu=(cc*x-b_*y)/D;ww=(a*y-b_*x)/D; m=(abs(d)<.25)&(uu>=0)&(ww>=0)&(uu+ww<=1)
        if m.any():
            key=(own[i],own[j]); C[key]+=ar[i]*m.mean(); q=P[m]; G[key]+=list(abs(d[m])); z=BX.get(key); l,h=q.min(0),q.max(0); BX[key]=(l,h) if z is None else (np.minimum(l,z[0]),np.maximum(h,z[1]))
for k,v in sorted(C.items(),key=lambda x:-x[1])[:40]: print(round(v,1),S[k[0]][:3],S[k[1]][:3],BX[k][0].round(0),BX[k][1].round(0),'gap',np.median(G[k]).round(3))
