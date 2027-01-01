import UnityPy
from mats import M as RM
def fn(b):
    e=UnityPy.load('data/f01/%s_f.unity3d'%b); out=[]
    for o in e.objects:
        if o.type.name!='MeshRenderer': continue
        r=o.read(); g=r.m_GameObject.read(); cs=[c.component if hasattr(c,'component') else c[1] for c in g.m_Component]
        mf=[c.read() for c in cs if c.type.name=='MeshFilter']
        if not mf or not mf[0].m_Mesh: continue
        out.append([RM.get(x.m_PathID,('?',0))[0] for x in r.m_Materials])
    return out
