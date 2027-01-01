# before (0.33.0) and after: the spot from the air, pink = nothing there
import pickle,numpy as np,re,shutil,subprocess
subprocess.check_call('gcc -O2 -shared -fPIC -o r.so /home/claude/dq8mr-map-haacks/tools/gamefiles/r.c -lm',shell=True)
from rd import S as R; from PIL import Image
S=pickle.load(open('S.pkl','rb')); O=np.array([-2071.832,31.501,-840.466]); pv,pt=pickle.load(open('patch.pkl','rb'))
soft=re.compile(r'^f01g01_(01|13|22|27|28|29|30|38)_'); near=re.compile(r'^f01g01_(21____n1|38____n1|37____n1__z0__t__c0)$')
def col(m):
    if re.match('f01g01_(01|29)',m) or 'g01_01' in m: return (90,150,60)
    if re.match('f01g01_(21|23|38)',m): return (150,120,90)
    if '37' in m: return (70,130,190)
    if '13' in m: return (190,165,110)
    return (120,140,100)
def scene(new):
    s=R()
    for a,b,c,t in S:
        if 'zp1' in c and '13' not in c or re.search('tree|ki/|flame',b) or 'kage' in b: continue
        d=0.
        if a=='B':
            if new:
                if 'g24_01-m1' in b and near.match(c): d=3.9
                elif c!='f01g01_01____n1' and soft.match(c): d=-7
            elif soft.match(c): d=-7
        s.add(dict(V=t.reshape(-1,3)+[0,d,0],U=np.zeros((len(t)*3,2)),T=[np.arange(len(t)*3).reshape(-1,3)],mats=[(str(col(c)),Image.new('RGBA',(2,2),col(c)+(255,)))],static=True))
    if new: s.add(dict(V=pv-O-[0,.1,0],U=np.zeros((len(pv),2)),T=[pt],mats=[('p',Image.new('RGBA',(2,2),(90,150,60,255)))],static=True))
    return s
V=[((140,190,-45.1),(140,0,-45),45),((60,70,60),(130,0,-40),50),((140,60,-150),(130,0,-30),50)]
Image.fromarray(np.hstack([np.vstack([scene(n).view(e,t,fov=f,W=800,H=520,cull=1,bg=(255,0,200))[0] for e,t,f in V]) for n in(0,1)])).save('look.png')
