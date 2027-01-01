import pickle,numpy as np,collections,sys
S=pickle.load(open('S.pkl','rb'))
X0,X1,Z0,Z1,st=-120,200,-120,110,.5
nx,nz=int((X1-X0)/st),int((Z1-Z0)/st)
def height(sel,dy=0,keep=None):
    H=np.full((nz,nx),-1e9); I=np.full((nz,nx),-1)
    for k,(a,b,c,t) in enumerate(S):
        if not sel(a,b,c) : continue
        for q in t:
            if q[:,0].max()<X0 or q[:,0].min()>X1 or q[:,2].max()<Z0 or q[:,2].min()>Z1: continue
            x=(q[:,0]-X0)/st;z=(q[:,2]-Z0)/st; n=np.cross(q[1]-q[0],q[2]-q[0])
            if n[1]==0: continue
            a0,a1=max(0,int(x.min())),min(nx-1,int(np.ceil(x.max()))); b0,b1=max(0,int(z.min())),min(nz-1,int(np.ceil(z.max())))
            if a1<a0 or b1<b0: continue
            D=(z[1]-z[2])*(x[0]-x[2])+(x[2]-x[1])*(z[0]-z[2])
            if abs(D)<1e-9: continue
            gx,gz=np.meshgrid(np.arange(a0,a1+1),np.arange(b0,b1+1))
            l=((z[1]-z[2])*(gx-x[2])+(x[2]-x[1])*(gz-z[2]))/D; m=((z[2]-z[0])*(gx-x[2])+(x[0]-x[2])*(gz-z[2]))/D
            ok=(l>=0)&(m>=0)&(l+m<=1); y=l*q[0,1]+m*q[1,1]+(1-l-m)*q[2,1]+dy
            h=H[b0:b1+1,a0:a1+1]; u=ok&(y>h); h[u]=y[u]; I[b0:b1+1,a0:a1+1][u]=k
    return H,I
import re
ground=lambda b:not re.search('tree|ki|grass|saku|flame',b)
quad=[k for k,s in enumerate(S) if s[0]=='T' and s[1].endswith('/obj28') and len(s[3])==2]; print('quad',quad,S[quad[0]][3].round(1).tolist())
HT,IT=height(lambda a,b,c:a=='T' and ground(b)); HB,IB=height(lambda a,b,c:a=='B' and ground(b)); HF,IF=height(lambda a,b,c:a=='F' and ground(b))
Q=np.isin(IT,quad); print('quad on top of town cells',Q.sum()*st*st,'m2; backing above it',(Q&(HB>HT)).sum()*st*st,'within .3',(Q&(abs(HB-HT)<.3)).sum()*st*st)
p=(HB>HT)&(HT>-1e8); print('backing pokes through town',p.sum()*st*st)
c=collections.Counter()
for z,x in zip(*np.where(p)): c[(int((X0+x*st)//20*20),int((Z0+z*st)//20*20),S[IT[z,x]][1],S[IB[z,x]][2])]+=st*st
for k,v in c.most_common(14): print(v,k)
pf=(HF>HT-.05)&(HT>-1e8)&(HF>-1e8)&(HF<HT+1.5); c=collections.Counter()
for z,x in zip(*np.where(pf)): c[(int((X0+x*st)//20*20),int((Z0+z*st)//20*20),S[IT[z,x]][1],S[IF[z,x]][1])]+=st*st
print('field over town'); 
for k,v in c.most_common(10): print(v,k)
np.savez('vis.npz',HT=HT,HB=HB,HF=HF,IT=IT,IB=IB,IF=IF)
