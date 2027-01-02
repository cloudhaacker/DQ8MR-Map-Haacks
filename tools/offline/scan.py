from ground import *
T,F=pickle.load(open('pk/scene.pkl','rb')); s=ground(T,F)
def scan(x0,x1,z0,z1,step=1.):
    im,I,Y,k=sample(s,x0,x1,z0,z1,step); kind=np.array([3 if n[0][0]=='B' else 2 if n[0][0]=='!' else 0 for n in s.names]+[1]); K=kind[I]
    v=im.copy()
    for c,col in((1,(0,255,255)),(2,(255,255,0)),(3,(255,0,0))): v[K==c]=(v[K==c]*.4+.6*np.array(col)).astype(np.uint8)
    return im,v,K,Y,I
if __name__=='__main__':
    im,v,K,Y,I=scan(-150,150,-100,100); Image.fromarray(v).save('sc.png')
    for c in(1,2,3): print(c,(K==c).mean())
