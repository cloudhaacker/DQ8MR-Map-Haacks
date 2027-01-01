src=open('vis.py').read(); src=src[:src.index("quad=[")]
import numpy as np
src=src.replace("X0,X1,Z0,Z1,st=-120,200,-120,110,.5","X0,X1,Z0,Z1,st=-235,185,-130,190,.5")
exec(src)
up={'g24_jikasa':.02,'g25_jikasa':.02,'michig24':.04,'michi2_4':.04,'michi2_6':.04,'g24kage':.06}
def lift(b):
    a=b.split('/')
    if b=='g25_jikasa/g25_ji': return .06
    return up.get(a[-1],0)
soft=re.compile(r'^f01g01_(01|13|22|27|28|29|30|38)_')
LA,IL=height(lambda a,b,c:a=='T' and lift(b)>0)
T0,IT=height(lambda a,b,c:a=='T' and ground(b) and lift(b)==0)
only=(LA>-1e8)&(LA-T0>.3)
print('lifted covers',(LA>-1e8).sum()/4,'of which with nothing of the town right beneath',only.sum()/4)
c=collections.Counter()
for z,x in zip(*np.where(only)): c[(S[IL[z,x]][1],S[IL[z,x]][2],int((X0+x*st)//20*20),int((Z0+z*st)//20*20))]+=.25
for k,v in c.most_common(25): print(v,k)
HF,_=height(lambda a,b,c:a=='F' and ground(b))
A,IA=height(lambda a,b,c:a=='B' and ground(b) and bool(soft.match(c)))
Rr,IR=height(lambda a,b,c:a=='B' and ground(b) and not soft.match(c))
HT=np.maximum(LA,T0); 
free=(HT<-1e8)
print('no town ground',free.sum()/4,'no field either',(free&(HF<-1e8)).sum()/4)
old=np.maximum(A,Rr); new=np.maximum(A-7,Rr)
hole=free&(HF<-1e8)
print('filled before by back',(hole&(old>-1e8)).sum()/4)
# what shows from above: back land on top
so=(old>np.maximum(HT,HF)); sn=(new>np.maximum(HT,HF)); print('back on top before',so.sum()/4,'now',sn.sum()/4)
c=collections.Counter()
for z,x in zip(*np.where(so&free&(A>=Rr))): c[(int((X0+x*st)//20*20),int((Z0+z*st)//20*20))]+=.25
print('back grass fills (dropped 7 m now):',sum(c.values())); 
for k,v in c.most_common(30): print(v,k)
np.savez('gap.npz',LA=LA,T0=T0,HF=HF,A=A,R=Rr)
from PIL import Image
im=np.zeros(HT.shape+(3,),np.uint8); g=np.clip((np.maximum(HT,-15)+15)*5,0,160)
im[...]=g[...,None]; im[HT<-1e8]=(0,0,60); im[free&(HF>-1e8)]=(60,60,0); im[so&free&(A>=Rr)]=(255,0,0); im[so&free&(A<Rr)]=(255,140,0); im[only]=(0,200,255); im[hole&(old<-1e8)]=(255,0,255)
Image.fromarray(im[::-1]).resize((1680,1280),0).save('gap.png')
