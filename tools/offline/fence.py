import ex,pickle,numpy as np,re,sys
from rd import S as R; from PIL import Image
T=ex.load('data/m02/m02.unity3d')
S=pickle.load(open('S.pkl','rb')); O=np.array([-2071.832,31.501,-840.466]); pv,pt=pickle.load(open('patch.pkl','rb'))
soft=re.compile(r'^f01g01_(01|13|22|27|28|29|30|38)_'); near=re.compile(r'^f01g01_(21____n1|38____n1|37____n1__z0__t__c0)$')
def col(m):
    if re.match('f01g01_(01|29|22)',m): return (230,60,200)
    if re.match('f01g01_(21|23|38)',m): return (240,140,60)
    return (230,230,60)
NT=''
def scene(ver,skip=None):
    s=R()
    for i,p in enumerate(T):
        q=p['path']
        if not(p['active'] and p['en']) or re.search('null29|/f_11/|p01_m02g03|sky|kemuri|fire|lightring|kumo|shadow|smork|maunn|kage|tree|kusa'+NT,q): continue
        s.add(p,only=[k for k,m in enumerate(p['mats']) if not('zp1' in m[0] and ('_22_' in m[0]))])
    for a,b,c,t in S:
        if a=='T' or 'zp1' in c and '13' not in c or re.search('tree|flame|grass',b): continue
        d=0.; c0=col(c) if a=='B' else (120,120,160)
        if a=='B':
            if ver=='34':
                if 'g24_01-m1' in b and near.match(c): d=3.9
                elif c!='f01g01_01____n1' and soft.match(c): d=-7
            elif ver=='35':
                if 'g24_01-m1' in b and near.match(c): d=3.9
                elif c!='f01g01_01____n1': d=-7
            elif ver=='33' and soft.match(c): d=-7
        s.add(dict(V=t.reshape(-1,3)+[0,d,0],U=np.zeros((len(t)*3,2)),T=[np.arange(len(t)*3).reshape(-1,3)],mats=[(str(c0),Image.new('RGBA',(2,2),c0+(255,)))],static=True))
    return s
if __name__=='__main__':
    V=[((0,110,-5.1),(0,0,-5),55),((16,14,-22),(16,0,0),60)]
    Image.fromarray(np.hstack([np.vstack([scene(n).view(e,t,fov=f,W=1000,H=800,cull=1,bg=(0,255,255))[0] for e,t,f in V]) for n in('32','34')])).save('fence.png')
