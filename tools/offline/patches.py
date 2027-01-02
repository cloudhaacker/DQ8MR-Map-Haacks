# Writes DualScreenBridge/patches.bin: our own pieces of ground, in the field's metres. See Patches in KeptLand.cs.
import pickle,numpy as np,struct,sys
O=np.array([-2071.832,31.501,-840.466]); out=[]
GRASS='f01g01_01____n1__s1'; ROCK='f01g01_21____n1'
# 1: the grass on the cliff left of the village (0.34.0): measured corners
V,T=pickle.load(open('patch.pkl','rb')); V=np.array(V,float)
out.append((GRASS,V,-(V[:,[0,2]]-[-1940,-900])/10,np.full(len(V),.7),T))
# 2: along the fence (mend.py), heights as the village has them: the land lies 0.1 lower in its view
V,T=pickle.load(open('mend.pkl','rb')); V=V+O+[0,.1,0]
out.append((GRASS,V,-(V[:,[0,2]]-[-1940,-900])/10,np.full(len(V),.7),T))
# 3: a rock face under the edge where the village's land runs out over the river
edge=[(147.3,1.1,21.3),(132.0,-1.0,13.5),(123.0,-4.8,7.5),(116.4,4.5,-25.7),(67.2,5.8,-51.0),(42.0,-2.2,-50.4),(32.0,1.0,-53.1),(11.7,-1.5,-55.7),(2.3,-.7,-72.2),(-6.0,3.8,-73.6),(-12,7,-68),(-16,7,-72),(-20,7,-76),(-28.6,7,-76.2),(-41,7,-76.3),(-47,6.6,-75.7),(-46.5,4.2,-79.7),(-64.2,6.2,-77),(-68.1,2,-77.9)]
P=[np.array(edge[0])]
for a,b in zip(edge,edge[1:]):
    a,b=np.array(a),np.array(b); n=max(1,int(np.ceil(np.linalg.norm(b-a)/5)))
    P+=[a+(b-a)*(i+1)/n for i in range(n)]
P=np.array(P); d=np.gradient(P[:,[0,2]],axis=0); d/=np.linalg.norm(d,axis=1)[:,None]; side=np.c_[-d[:,1],d[:,0]]
side=np.array([s if s[1]<0 else -s for s in side]); k=np.ones(5)/5
side=np.stack([np.convolve(np.pad(side[:,i],2,'edge'),k,'valid') for i in(0,1)],1); side/=np.linalg.norm(side,axis=1)[:,None]
rng=np.random.default_rng(8); rows=[(0,0,0),(.06,.9,.3),(.3,1.6,.9),(.58,2.6,1.0),(.82,3.6,.9),(1,4.6,.6)]; V=[];U=[];C=[]
run=np.r_[0,np.cumsum(np.linalg.norm(np.diff(P,axis=0),axis=1))]
for f,o,j in rows:
    for i,p in enumerate(P):
        w=rng.uniform(-1,1)*j; y=p[1]-.04+(-31.6-p[1])*f; e=side[i]*(o+w)*min(1,run[i]/14,(run[-1]-run[i])/10)
        V.append([p[0]+e[0],y,p[2]+e[1]]); U.append([run[i]/42,.985-.9*f]); C.append(.62 if f==0 else .55+.07*rng.uniform(-1,1))
n=len(P); T=[]
for r in range(len(rows)-1):
    for i in range(n-1):
        a,b=r*n+i,r*n+i+1; T+=[[a,b,b+n],[a,b+n,a+n]]
V=np.array(V);T=np.array(T); t=V[T]; nn=np.cross(t[:,1]-t[:,0],t[:,2]-t[:,0]); mid=t.mean(1)
o2=side[np.minimum(T.min(1)%n,n-1)]
bad=(nn[:,[0,2]]*o2).sum(1)<0; T[bad]=T[bad][:,::-1]
V=V+O+[0,.1,0]; out.append((ROCK,V,np.array(U),np.array(C),T))
pickle.dump(out,open('patches.pkl','wb'))
b=struct.pack('<i',len(out))
for m,V,U,C,T in out:
    m=m.encode(); b+=struct.pack('<B',len(m))+m+struct.pack('<ii',len(V),len(T)*3)+np.c_[V,U,C].astype('<f4').tobytes()+np.array(T).astype('<u2').tobytes()
    print(m,len(V),len(T))
open(sys.argv[1],'wb').write(b); print(len(b),'bytes')
