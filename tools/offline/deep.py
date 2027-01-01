src=open('vis.py').read(); exec(src[:src.index("quad=[")])
v=np.load('vis.npz'); HT=v['HT']
soft=re.compile(r'^f01g01_(01|13|22|27|28|29|30|38)_')
g=ground
A,_=height(lambda a,b,c:a=='B' and g(b) and bool(soft.match(c))); R,IR=height(lambda a,b,c:a=='B' and g(b) and not soft.match(c))
HF=v['HF']; free=(HT<-1e8)&(HF<-1e8)
for extra in(0,4,6,8):
    B=np.maximum(np.where(A>-1e8,A-extra,A),R); p=(B>HT)&(HT>-1e8)
    print(extra,'poke',p.sum()/4,'by rest alone',((R>HT)&(HT>-1e8)).sum()/4,'holes filled by soft',(free&(B>-1e8)&(A-extra>=R)).sum()/4,'by rest',(free&(R>-1e8)&(R>A-extra)).sum()/4)
q=(R>HT)&(HT>-1e8)
import collections
c=collections.Counter((int((X0+x*.5)//20*20),int((Z0+z*.5)//20*20),S[IR[z,x]][2]) for z,x in zip(*np.where(q))); print(c.most_common(8))
