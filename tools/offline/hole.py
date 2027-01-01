import pickle,numpy as np,collections,re
from PIL import Image
S=pickle.load(open('S.pkl','rb')); v=np.load('gap.npz'); X0,Z0,st=-235,-130,.5
HT=np.maximum(v['LA'],v['T0']); HF=v['HF']; free=(HT<-1e8)
rng=np.random.default_rng(0)
tot=0
for i,(a,b,c,t) in enumerate(S):
    if a!='B': continue
    for k,q in enumerate(t):
        q=q+[0,3.9,0]
        n=np.cross(q[1]-q[0],q[2]-q[0]); ar=np.linalg.norm(n)/2
        if ar<.05 : continue
        u=rng.random((300,2)); f=u.sum(1)>1; u[f]=1-u[f]; P=q[0]+u[:,:1]*(q[1]-q[0])+u[:,1:]*(q[2]-q[0])
        x=((P[:,0]-X0)/st).round().astype(int); z=((P[:,2]-Z0)/st).round().astype(int); m=(x>=0)&(z>=0)&(x<free.shape[1])&(z<free.shape[0])
        if not m.any(): continue
        fr=free[z[m],x[m]].mean(); ff=(free&(HF<-1e8))[z[m],x[m]].mean()
        if fr>.25 and m.mean()>.5: print(b,c,k,'area',round(ar,1),'ny',round(n[1]/2/ar,2),'no town',round(fr,2),'nor field',round(ff,2),q.round(1).tolist())
