# The village's fence: it only has an inside (the village is never seen from out there), and a gap behind the big house.
from world import *
M='m02g02____n1__aof__a40'
def fence_of(T):
    p=[p for p in T if p['path'].split('/')[-1]=='m02g01_01-m'][0]; V=W(p)
    t=[t for (m,im),t in zip(p['mats'],p['T']) if m==M][0]; U=p['U']; C=p['C'][:,:3]
    key=lambda q:tuple(sorted(map(tuple,q.round(1))))
    nrm=lambda q:np.cross(q[1]-q[0],q[2]-q[0]); have={}
    for x in t: have.setdefault(key(V[x]),[]).append(nrm(V[x]))
    v=[];u=[];c=[];f=[]
    def add(q,uu,cc): f.append([len(v)+i for i in range(3)]); v.extend(q);u.extend(uu);c.extend(cc)
    both=0
    for x in t:
        q=V[x]; n=nrm(q); n=n/np.linalg.norm(n)
        if abs(n[1])>.5: continue
        if any(np.dot(o,n)<0 for o in have[key(q)]): both+=1; continue
        r=x[::-1]; add(V[r],U[r],C[r])
    print('tris',len(t),'two-sided already',both,'backs added',len(f))
    # the gap: three panels as the next ones, bent a little outwards like the cliff
    a=np.array([-28.56,-76.15]); b=np.array([-40.98,-75.13]); P=[a,a+(b-a)/3+[0,-.25],a+(b-a)*2/3+[0,-.25],b]
    lo=C[t][V[t][...,1]<7.3]; lo=np.median(lo,0); hi=np.median(C[t][V[t][...,1]>11.5],0); print('colours',lo,hi)
    for i in range(3):
        p0,p1=P[i],P[i+1]; Q=np.array([[p0[0],7,p0[1]],[p0[0],12,p0[1]],[p1[0],12,p1[1]],[p1[0],7,p1[1]]]); uq=np.array([[.004,.006],[.004,.998],[1,.998],[1,.006]]); cq=np.array([lo,hi,hi,lo])
        for k in([0,1,2],[0,2,3]):
            n=nrm(Q[k]); inside=np.dot(n,[0,0,1])>0
            a_,b_=(k,k[::-1]) if inside else (k[::-1],k)
            add(Q[a_],uq[a_],cq[a_]); add(Q[b_],uq[b_],cq[b_])
    return M,np.array(v),np.array(u),np.array(c),np.array(f)
if __name__=='__main__':
    T,F=pickle.load(open('pk/scene.pkl','rb')); m,v,u,c,i=fence_of(T)
    P=[x for x in pickle.load(open('p2.pkl','rb')) if x[0]!=M]+[(m,v+O+[0,.1,0],u,c,i)]; pickle.dump(P,open('p3.pkl','wb'))
    q=build(T,F,P); V=[((-25,26,-120),(-28,7,-66),45),((-75,25,-105),(-38,8,-68),45),((20,22,-95),(-14,7,-62),45),((70,35,20),(20,3,5),45)]
    w=[q.view(e,t_,f)[0] for e,t_,f in V]; Image.fromarray(np.vstack([np.hstack(w[:2]),np.hstack(w[2:])])).save('f3.png')
