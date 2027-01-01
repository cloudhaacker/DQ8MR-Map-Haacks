import pickle,numpy as np,collections,re
S=pickle.load(open('S.pkl','rb')); V=np.load('vis.npz')
def run(a,b,tol=.3):
    S2=[s for s in S if (s[0]==a or s[0]==b) and not re.search('tree|grass',s[1])]
    lim=np.array([20,-40,-130]),np.array([260,40,110])
    S2=[(x,y,z,t[((t.max(1)>lim[0])&(t.min(1)<lim[1])).all(1)]) for x,y,z,t in S2]; S2=[s for s in S2 if len(s[3])]
    tri=np.concatenate([s[3] for s in S2]); own=np.concatenate([np.full(len(s[3]),i) for i,s in enumerate(S2)])
    n=np.cross(tri[:,1]-tri[:,0],tri[:,2]-tri[:,0]); l=np.linalg.norm(n,axis=1); n/=np.maximum(l,1e-9)[:,None]; ar=l/2
    lo=tri.min(1);hi=tri.max(1); rng=np.random.default_rng(1); C=collections.defaultdict(float);G=collections.defaultdict(list);BX={}
    for i in range(len(tri)):
        if ar[i]<.3: continue
        c=np.where((np.arange(len(tri))>i)&((lo-.3<=hi[i])&(hi+.3>=lo[i])).all(1)&(abs(n@n[i])>.97)&(ar>.2))[0]
        c=[j for j in c if {S2[own[i]][0],S2[own[j]][0]}=={a,b}]
        if not len(c): continue
        k=min(300,max(4,int(ar[i]))); u=rng.random((k,2)); f=u.sum(1)>1; u[f]=1-u[f]; P=tri[i,0]+u[:,:1]*(tri[i,1]-tri[i,0])+u[:,1:]*(tri[i,2]-tri[i,0])
        for j in c:
            v=P-tri[j,0]; d=v@n[j]; e1=tri[j,1]-tri[j,0];e2=tri[j,2]-tri[j,0]; A,B,CC=e1@e1,e1@e2,e2@e2; D=A*CC-B*B
            if D<1e-9: continue
            x=v@e1;y=v@e2;uu=(CC*x-B*y)/D;ww=(A*y-B*x)/D; m=(abs(d)<tol)&(uu>.01)&(ww>.01)&(uu+ww<.99)
            if m.any():
                key=(own[i],own[j]); C[key]+=ar[i]*m.mean(); G[key]+=list(abs(d[m])); q=P[m]; z=BX.get(key); L,H=q.min(0),q.max(0); BX[key]=(L,H) if z is None else (np.minimum(L,z[0]),np.maximum(H,z[1]))
    print('==',a,b)
    for k,v in sorted(C.items(),key=lambda x:-x[1])[:16]: print(round(v),S2[k[0]][1:3],'|',S2[k[1]][1:3],BX[k][0].round(),BX[k][1].round(),'gap',np.percentile(G[k],[5,50,95]).round(3))
run('T','T'); run('B','F'); run('F','F')
