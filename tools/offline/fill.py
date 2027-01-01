import os
src=open('v8.py').read(); exec(src[:src.index("v=[")].replace("s=S()","s=S()"))
D='/mnt/user-data/uploads/DualScreenBridge/fieldpic/'
dr=np.fromfile(D+'drape.raw',np.float32).reshape(271,361)
def drape(x,z):
    u=np.clip((-100-x)/6.666667,0,359.99);v=np.clip((z+1900)/6.666667,0,269.99);i=u.astype(int);j=v.astype(int);a=u-i;b=v-j
    return (dr[j,i]*(1-a)+dr[j,i+1]*a)*(1-b)+(dr[j+1,i]*(1-a)+dr[j+1,i+1]*a)*b
n0=0
def fills():
    o=[]
    for l in open(D+'fieldfill.txt'):
        q=l.split()
        if not q or q[0] not in('under','patch','cover') or not os.path.exists(D+q[1]): continue
        x0,z0,x1,z1=map(float,q[2:6]); N=32 if q[0]=='patch' else 1; a,b=np.meshgrid(np.linspace(0,1,N+1),np.linspace(0,1,N+1)); a=a.ravel();b=b.ravel()
        x=x0+(x1-x0)*a; z=z0+(z1-z0)*b; y=drape(x,z) if N>1 else np.full(x.shape,1. if q[0]=='under' else 20.8)
        g=8/512; V=np.stack([x,y,z],1); U=np.stack([g+(1-2*g)*a,1-g-(1-2*g)*b],1)
        t=[]
        for j in range(N):
            for i in range(N):
                k=j*(N+1)+i; t+=[[k,k+1,k+N+2],[k,k+N+2,k+N+1]]
        o.append(dict(path=q[1],V=V,U=U,T=[np.array(t)],mats=[(q[1],Image.open(D+q[1]))],static=True,M=np.eye(4)))
    return o
