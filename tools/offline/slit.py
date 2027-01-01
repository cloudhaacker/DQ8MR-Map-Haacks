import pickle,numpy as np,collections,re
S=pickle.load(open('S.pkl','rb')); T=[s for s in S if s[0]=='T' and not re.search('tree|ki|grass|saku|flame',s[1]) or s[0]=='T' and 'jikasa' in s[1]]
names={'jikasa24':'g24_01_m/g24_jikasa','jikasa25':'g25_01_m/g25_jikasa','michi24':'obj28/michig24','michi2_4':'g25_ji/michi2_4','michi2_6':'g25_ji/michi2_6','kage24':'g24_01_m/g24kage','kage25':'g25_jikasa/g25_ji'}
lay={k:np.concatenate([s[3] for s in S if s[0]=='T' and s[1]==v]) for k,v in names.items()}
L=set(names.values())
base=np.concatenate([s[3] for s in S if s[0]=='T' and s[1] not in L and not re.search('tree|grass|saku|flame|kusa',s[1])])
lay['base']=base
def at(tri,P):
    """height of tri nearest to P's own height at each P's xz; nan where none"""
    out=np.full(len(P),np.nan)
    a=tri[:,0];e1=tri[:,1]-a;e2=tri[:,2]-a; D=e1[:,0]*e2[:,2]-e1[:,2]*e2[:,0]; ok=abs(D)>1e-6; a,e1,e2,D=a[ok],e1[ok],e2[ok],D[ok]
    for i in range(0,len(P),400):
        q=P[i:i+400,None,:]-a[None]; u=(q[...,0]*e2[:,2]-q[...,2]*e2[:,0])/D; v=(e1[:,0]*q[...,2]-e1[:,2]*q[...,0])/D
        m=(u>=-1e-4)&(v>=-1e-4)&(u+v<=1.0001); y=a[:,1]+u*e1[:,1]+v*e2[:,1]; d=np.where(m,abs(y-P[i:i+400,1,None]),np.inf); j=d.argmin(1); g=np.isfinite(d[np.arange(len(j)),j]); out[i:i+400]=np.where(g,y[np.arange(len(j)),j],np.nan)
    return out
rng=np.random.default_rng(0)
def sample(tri,n):
    ar=np.linalg.norm(np.cross(tri[:,1]-tri[:,0],tri[:,2]-tri[:,0]),axis=1); i=rng.choice(len(tri),n,p=ar/ar.sum()); u=rng.random((n,2)); f=u.sum(1)>1;u[f]=1-u[f]; t=tri[i]; return t[:,0]+u[:,:1]*(t[:,1]-t[:,0])+u[:,1:]*(t[:,2]-t[:,0])
print('gaps: layer minus other, where both within 30 cm (share of layer, percentiles 1,10,50,90,99 in cm)')
for k in names:
    P=sample(lay[k],4000)
    for o in lay:
        if o==k: continue
        d=P[:,1]-at(lay[o],P); d=d[np.isfinite(d)&(abs(d)<.3)]
        if len(d)>20: print(k,'over',o,round(len(d)/4000,3),(np.percentile(d,[1,10,50,90,99])*100).round(1),'exactly level',round((abs(d)<.001).mean(),2))
print('open edges whose neighbour is not lifted alike, m')
for k in names:
    E=collections.Counter(); W={}
    for t in lay[k]:
        for a,b in((0,1),(1,2),(2,0)):
            key=tuple(sorted((tuple(t[a].round(2)),tuple(t[b].round(2))))); E[key]+=1; W[key]=(t[a],t[b],t.mean(0))
    P=[];l=[]
    for key,n in E.items():
        if n!=1: continue
        a,b,c=W[key]; ln=np.linalg.norm(a-b); m=max(1,int(ln)); 
        for i in range(m):
            p=a+(b-a)*(i+.5)/m; P.append((p,p+(c-p)/max(np.linalg.norm(c-p),1e-6)*.08,p-(c-p)/max(np.linalg.norm(c-p),1e-6)*.08)); l.append(ln/m)
    P=np.array(P);l=np.array(l); inn=at(base,P[:,1]); out=at(base,P[:,2]); ui=np.isfinite(inn)&(abs(inn-P[:,1,1])<.3); uo=np.isfinite(out)&(abs(out-P[:,2,1])<.3)
    print(k,'edge',l.sum().round(),'ground under its rim',l[ui].sum().round(),'only beside it (a slit when lifted)',l[~ui&uo].sum().round(),'neither',l[~ui&~uo].sum().round())
