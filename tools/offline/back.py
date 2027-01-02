# The big house's back: the village only ever shows its front, so there is none. The house is built evenly, so its front is set against the back.
from world import *
def back_of(T,mid=-134.,far=-60.3):
    P=[p for p in T if 'm02h05_01-m' in p['path']][0]; V=W(P); out=[]
    have=set()
    for t in P['T']:
        for q in V[t]: have.add(tuple(sorted(tuple(np.round(a,0)) for a in q)))
    for (m,im),t in zip(P['mats'],P['T']):
        if 'm02g07' in m or not len(t): continue
        q=V[t]; mi=q.copy(); mi[...,2]=mid-mi[...,2]
        k=(q[...,2].max(1)<far)&(q[...,2].min(1)>-66.7)&(np.abs(q[...,0].mean(1)+30.5)<10.4)
        k&=np.array([tuple(sorted(tuple(np.round(a,0)) for a in x)) not in have for x in mi])
        n=np.cross(q[:,1]-q[:,0],q[:,2]-q[:,0]); k&=n[:,2]>.05*np.linalg.norm(n,axis=1)
        if not k.any(): continue
        t=t[k]; u,i=np.unique(t,return_inverse=True); v=V[u].copy(); v[:,2]=mid-v[:,2]; i=i.reshape(-1,3)[:,::-1]
        out.append((m,v,P['U'][u],P['C'][u][:,:3],i)); print(m,len(v),len(i))
    return out
if __name__=='__main__':
    T,F=pickle.load(open('pk/scene.pkl','rb')); b=back_of(T)
    P=pickle.load(open('p2.pkl','rb'))+[(m,v+O+[0,.1,0],u,c,i) for m,v,u,c,i in b]; pickle.dump(P,open('p3.pkl','wb'))
    q=build(T,F,P,False)
    Image.fromarray(np.vstack([np.hstack([q.view(e,t,fov=f)[0] for e,t,f in r]) for r in ([((-60,30,-120),(-32,5,-66),40),((0,22,-110),(-31,10,-66),40)],[((-31,14,-110),(-31,12,-66),35),((-10,25,-30),(-31,10,-66),40)])])).save('t8.png')
