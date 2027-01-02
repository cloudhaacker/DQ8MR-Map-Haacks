# Mends ground: where the real ground (village + field) has a hole, a sunken strip or bare filler, a fine net of our own fills it: height and
# colour both run on smoothly from the real ground around. Works on any piece of the map.
from world import *
from scipy import ndimage as nd
GR=re.compile(r'f01g01_(0|1|2[0-36-9]|29|22|30)|m02g01|f01g01')
def ground(T,F):
    s=R()
    for p in T:
        V=W(p); n=p['path'].split('/')
        for (m,im),t in zip(p['mats'],p['T']):
            if not re.search('f01g01|m02g01|m02g03',m) or not len(t) or 'hata' in p['path']: continue
            if 'm02h' in p['path']: continue
            u=p['U'][t]; e=u[:,1]-u[:,0];g=u[:,2]-u[:,0]; a=np.abs(e[:,0]*g[:,1]-e[:,1]*g[:,0]); q=V[t]; A=np.linalg.norm(np.cross(q[:,1]-q[:,0],q[:,2]-q[:,0]),axis=1); fl=(a<1e-4*A)&(A>.5)      # one single spot of the picture over a whole triangle
            s.add(V,p['U'],p['C'],t[~fl],'T:'+m,im,'T:'+'/'.join(n[-2:])); s.add(V,p['U'],p['C'],t[fl],'T:'+m,im,'!T:'+'/'.join(n[-2:]))
    for b,p in F:
        q=p['path'];n=q.split('/')[-1]
        if re.search('tree|grass',q): continue
        V=W(p)-O
        for (m,im),t in zip(p['mats'],p['T']):
            bk=n in back; d=-.1
            if bk: d=-.1 if n=='g24_01-m1' and near.match(m) else -4.1 if m=='f01g01_01____n1' else -11.1
            s.add(V+[0,d,0],p['U'],p['C'],t,m,im,('B:' if bk else 'F:')+b+'/'+n)
    return s
def sample(s,x0,x1,z0,z1,step):
    """from above: colour, which, height on a grid; [iz][ix], z rising"""
    w=int(round((x1-x0)/step));h=int(round((z1-z0)/step)); k=4
    im,I,Z=s.view(((x0+x1)/2,300,(z0+z1)/2),((x0+x1)/2,0,(z0+z1)/2+.0001),W=w*k,H=h*k,ortho=(z1-z0))
    return im,I,300-Z,k
if __name__=='__main__':
    T,F=pickle.load(open('pk/scene.pkl','rb')); s=ground(T,F)
    im,I,Y,k=sample(s,-30,46,-28,40,.5); Y[I<0]=-99
    import collections
    c=collections.defaultdict(list)
    for i in np.unique(I):
        if i>=0: c[s.names[i]].append(((I==i).sum(),Y[I==i].min().round(1),Y[I==i].max().round(1)))
    for a,b in c.items(): print(a,b)
    y=np.clip((Y+14)/24,0,1)*255
    Image.fromarray(np.hstack([im,np.repeat(y.astype(np.uint8)[...,None],3,2)])).save('gr.png')
