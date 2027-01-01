src=open('vis.py').read(); src=src[:src.index("quad=[")].replace("X0,X1,Z0,Z1,st=-120,200,-120,110,.5","X0,X1,Z0,Z1,st=-235,185,-130,190,.5")
exec(src)
v=np.load('gap.npz'); HT=np.maximum(v['LA'],v['T0']); HF=v['HF']; none=HT<-1e8
soft=re.compile(r'^f01g01_(01|13|22|27|28|29|30|38)_')
gx,gz=np.meshgrid(np.arange(HT.shape[1])*st+X0,np.arange(HT.shape[0])*st+Z0)
H={}
for k in sorted({(s[1],s[2]) for s in S if s[0]=='B' and ground(s[1])}):
    h,_=height(lambda a,b,c:a=='B' and (b,c)==k); h=np.where(h>-1e8,h+3.9,h); H[k]=h  # now .1 under
    on=h>-1e8
    if not on.any(): continue
    r=[]
    for d in(0,1,2,3.9,10.9):
        p=on&~none&(h-d>HT); r.append((round(p.sum()/4,1),round(float((h-d-HT)[p].max()),1) if p.any() else 0))
    f=on&none&(h>HF+.0); 
    print(k[0].split('/')[1],k[1],'soft' if soft.match(k[1]) else 'rock','| pokes at .1,1.1,2.1,4,11 m down:',r,'| fills',f.sum()/4,'of it SE',(f&(gx>75)&(gz<0)).sum()/4,'N',(f&(gz>90)).sum()/4)
import pickle as pk; pk.dump(H,open('H.pkl','wb'))
