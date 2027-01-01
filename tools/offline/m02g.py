import pickle,numpy as np,math,re
from rd import S; from PIL import Image
T=pickle.load(open('pk/m02.pkl','rb'))
for p in T: p['mats']=[(m[0],m[1].resize((128,128)) if m[1] else None) for m in p['mats']]
F=pickle.load(open('pk/full2.pkl','rb'))
Txyz=np.array([-2071.832,31.501,-840.466]); L=np.eye(4); L[:3,3]=-Txyz
sky=('sky','kemuri','fire','lightring','kumo','shadow','smork','jikasa','kage')
ok=lambda q: not any(k in q.lower() for k in sky); far=re.compile(r'tree\w*_[1-9]\d*(-m\d*)?$')
blank=lambda n: 'z0__zp' in n or '__zp1' in n and 'f01g01_2' in n
def scene(low,mode):
    s=S(); M=L.copy(); M[1,3]-=low
    for p in T:
        if not(p['active'] and p['en'] and ok(p['path'])): continue
        if 'maunn' in p['path']: continue
        if 'm02g02' in p['path'] and mode=='A': continue
        if 'm02g03' in p['path']: continue
        s.add(p)
    for p in F:
        q=p['path']
        if not p['active'] or not ok(q) or far.search(q.split('/')[-1]) or 'p01_f01m02' in q: continue
        if mode=='B' and re.search(r'/(g24_01|g24_03|g25_01)-m',q): continue
        s.add(p,M,only=[i for i,m in enumerate(p['mats']) if not blank(m[0])])
    return s
V=[((0,210,-5),(0,0,-4),48),((45,35,85),(5,2,10),50),((-70,45,-40),(0,2,-10),50)]
if __name__=='__main__':
    o=[]
    for a in((.1,'A'),(.65,'A'),(0,'B')):
        s=scene(*a); o.append(np.vstack([s.view(e,t,fov=f,W=900,H=640,cull=1,bg=(40,60,130))[0] for e,t,f in V]))
    Image.fromarray(np.hstack(o)).save('m02g.png')
