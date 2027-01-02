import sys; sys.path.insert(0,'/home/claude/work')
import os; os.chdir('/home/claude/work')
import ex,numpy as np
from m import fn
for p,n in zip(ex.load('data/f01/g_24_f.unity3d'),fn('g_24')):
    if not p['path'].endswith('/g24_01-m1'): continue
    t=p['T'][n.index('f01g01_01____n1__s1')][:28]; V=p['V'].round(2); pts=[]; idx=[]
    for q in t.ravel():
        k=tuple(V[q])
        m=[i for i,o in enumerate(pts) if np.linalg.norm(np.subtract(o,k))<.02]
        if m: idx.append(m[0])
        else: pts.append(k); idx.append(len(pts)-1)
    print(len(pts)); print(', '.join('%gf, %gf, %gf'%tuple(float(x) for x in k) for k in pts)); print(', '.join(map(str,idx)))
    import pickle; pickle.dump((np.array(pts),np.array(idx).reshape(-1,3)),open('patch.pkl','wb'))
