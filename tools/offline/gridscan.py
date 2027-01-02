# The field alone, section by section (200 m blocks): what from above has no ground (and no water) and what is bare filler.
from world import *
from scipy import ndimage as nd
import glob,sys
B=sorted(os.path.basename(f)[:-10] for f in glob.glob('data/f01/?_??_f.unity3d'))
F=land(B); s=R(); box={}
for b,p in F:
    n=p['path'].split('/')[-1]
    if re.search('tree|grass',p['path']): continue
    V=W(p); lo,hi=V.min(0),V.max(0)
    if re.search(r'^[a-z]\d\d_01-m',n): box[b]=(lo,hi)
    for (m,im),t in zip(p['mats'],p['T']):
        if not len(t): continue
        u=p['U'][t];e=u[:,1]-u[:,0];g=u[:,2]-u[:,0];a=np.abs(e[:,0]*g[:,1]-e[:,1]*g[:,0]);q=V[t];A=np.linalg.norm(np.cross(q[:,1]-q[:,0],q[:,2]-q[:,0]),axis=1);fl=(a<1e-4*A)&(A>.5)
        s.add(V,p['U'],p['C'],t[~fl],m,im,b+'/'+n); s.add(V,p['U'],p['C'],t[fl],m,im,'!'+b+'/'+n)
out=[]
for b in B:
    if b not in box: print(b,'no ground piece'); continue
    lo,hi=box[b]; cx,cz=(lo[0]+hi[0])/2,(lo[2]+hi[2])/2
    im,I,Z=s.view((cx,600,cz),(cx,0,cz+.0001),W=800,H=800,ortho=200); kind=np.array([2 if n[0][0]=='!' else 0 for n in s.names]+[1])[I]
    r=[]
    for k in(1,2):
        L,n=nd.label(nd.binary_opening(kind==k,iterations=2)); z=nd.sum(kind==k,L,range(1,n+1))/16. if n else []
        r.append([round(float(x)) for x in z if x>4])
    print(b,'centre',round(float(cx)),round(float(cz)),'no ground m2:',sorted(r[0],reverse=True)[:6],'filler m2:',sorted(r[1],reverse=True)[:6])
    v=im.copy(); v[kind==1]=(255,0,255); v[kind==2]=(255,255,0); out.append(Image.fromarray(v).resize((400,400)))
w=Image.new('RGB',(400*5,400*((len(out)+4)//5)))
for i,o in enumerate(out): w.paste(o,(i%5*400,i//5*400))
w.save('grid.png')
