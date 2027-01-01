import UnityPy
R=UnityPy.load('/mnt/user-data/uploads/f01/world01res.unity3d'); M={}
for o in R.objects:
    if o.type.name=='Material':
        m=o.read(); M[o.path_id]=(m.m_Name,m.m_CustomRenderQueue)
def names(block,piece):
    e=UnityPy.load('/mnt/user-data/uploads/f01/%s_f.unity3d'%block)
    for o in e.objects:
        if o.type.name!='MeshRenderer': continue
        r=o.read(); g=r.m_GameObject.read()
        if g.m_Name==piece:
            return [M.get(x.m_PathID if hasattr(x,'m_PathID') else x.path_id,('?',0)) for x in r.m_Materials]
if __name__=='__main__':
    import numpy as np,ex
    Tx,Ty,Tz=-2071.832,31.501,-840.466
    for b,n in(('f_22','f22_01-m1'),('f_24','f24_01-m1'),('g_24','g24_01-m1'),('g_23','g23_01-m1')):
        ns=names(b,n); p=[p for p in ex.load('/mnt/user-data/uploads/f01/%s_f.unity3d'%b) if p['path'].endswith('/'+n)][0]
        for nm,t in zip(ns,p['T']):
            if not len(t): continue
            a=p['V'][t]-[Tx,Ty,Tz]; s=a.reshape(-1,3); c=a.mean(1); near=(abs(c[:,0]-95)<90)&(abs(c[:,2]+50)<60)
            print(b,nm,len(t),'all',s.min(0).round(1),s.max(0).round(1),'near left',near.sum(), a[near].reshape(-1,3)[:,1].min().round(2) if near.any() else '', a[near].reshape(-1,3)[:,1].max().round(2) if near.any() else '')
