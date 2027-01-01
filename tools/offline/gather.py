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
    e=UnityPy.load('data/f01/%s_f.unity3d'%b); out=[]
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
for b in 'f_22 f_23 f_24 f_25 f_26 g_22 g_23 g_24 g_25 g_26 h_24 h_25'.split():
    P=ex.load('data/f01/%s_f.unity3d'%b); N=fieldnames(b); assert len(P)==len(N)
    for p,ns in zip(P,N):
        q=p['path']; n=q.split('/')[-1]
        if not p['active'] or 'p01_f01m02' in q: continue
        back=n in('g24_01-m1','sakug24','g25_01-m1'); V=W(p)-O; V=V-np.array([0,4 if back else .1,0])
        for m,t in zip(ns,p['T']):
            if len(t): S.append(('B' if back else 'F',b+'/'+n,m,V[t]))
pickle.dump(S,open('S.pkl','wb'))
