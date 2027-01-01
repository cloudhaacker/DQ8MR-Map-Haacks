# Map Haacks: field blocks with the textures of their shared file (world01res). Idea: cloudhaacker; code: Claude (AI).
import sys,UnityPy,pickle,glob,numpy as np,math
sys.path.insert(0,'.'); import ex
o=UnityPy.load
R='/mnt/user-data/uploads/f01/world01res.unity3d'
ex.UnityPy=type('U',(),{'load':staticmethod(lambda f:(lambda e:type('E',(),{'objects':[x for a in e.assets if 'CAB-' not in a.name for x in a.objects.values()],'k':e})())(o(f,R)))})
F=[];G={}
for k in('d_22','d_21','e_22','e_21','d_23','e_23'):
    d=ex.load(f'/mnt/user-data/uploads/f01/{k}_f.unity3d'); 
    for p in d:
        for i,m in enumerate(p['mats']):
            if m[1] is not None and m[0] not in G:
                x=m[1].convert('RGBA'); x.thumbnail((256,256)); G[m[0]]=x
            p['mats'][i]=(m[0],G.get(m[0]))
    F+=d; print(k,len(d),sum(m[1] is not None for p in d for m in p['mats']),sum(len(p['mats']) for p in d))
pickle.dump(F,open('pk/fulltex.pkl','wb'))
