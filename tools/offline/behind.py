# the land behind the village, with the field's real pictures; cyan = nothing there
import UnityPy,ex,re,numpy as np,pickle
from rd import S as R; from PIL import Image
res=UnityPy.load('data/f01/world01res.unity3d'); TEX={}
for o in res.objects:
    if o.type.name=='Material':
        m=o.read(); te=m.m_SavedProperties.m_TexEnvs; im=None
        for k,v in (te.items() if isinstance(te,dict) else te):
            if k=='_MainTex' and v.m_Texture:
                try: im=v.m_Texture.read().image
                except Exception: pass
        TEX[m.m_Name]=im.resize((256,256)) if im else None
from m import fn
T=ex.load('data/m02/m02.unity3d'); O=np.array([-2071.832,31.501,-840.466]); F=[]
far=re.compile(r'^tree\w*_[1-9]\d*(-m\d*)?$',re.I)
for b in 'f_22 f_23 f_24 f_25 f_26 g_22 g_23 g_24 g_25 g_26 h_24 h_25'.split():
    for p,n in zip(ex.load('data/f01/%s_f.unity3d'%b),fn(b)):
        if not p['active'] or 'p01_f01m02' in p['path'] or far.match(p['path'].split('/')[-1]): continue
        p['mats']=[(x,TEX.get(x)) for x in n]; F.append((b,p))
mv,mt=pickle.load(open('mend.pkl','rb')); pv,pt=pickle.load(open('patch.pkl','rb'))
back=('g24_01-m1','sakug24','g25_01-m1'); near=re.compile(r'^f01g01_(21____n1|38____n1|37____n1__z0__t__c0)$')
def scene(mark=False,new=True):
    s=R()
    for p in T:
        q=p['path']
        if not(p['active'] and p['en']) or re.search('null29|/f_11/|p01_m02g03|sky|kemuri|fire|lightr|kumo|shadow|smork|maunn|kage',q): continue
        s.add(p,tint=(255,80,80) if mark else None,only=[k for k,m in enumerate(p['mats']) if not('zp1' in m[0] and '_22_' in m[0])])
    for b,p in F:
        q=p['path'];n=q.split('/')[-1]
        for k,(m,_) in enumerate(p['mats']):
            if 'z0__zp' in m or 'kumo' in q: continue
            d=-.1
            if n in back: d=-.1 if n=='g24_01-m1' and near.match(m) and k<14 else -4 if m=='f01g01_01____n1' else -11
            X=np.eye(4); X[:3,3]=-O+[0,d,0]; s.add(p,X,only=[k],tint=(80,80,255) if mark and n in back else None)
    if new:
        for m,V,U,C,Tq in pickle.load(open('patches.pkl','rb')): s.add(dict(V=V-O-[0,.1,0],U=U,T=[np.array(Tq)],mats=[('p'+m,TEX[m])],static=True))
    w=np.array([[-400,-30.6,-400],[-400,-30.6,300],[400,-30.6,300],[400,-30.6,-400.]]); s.add(dict(V=w,U=w[:,[0,2]]*0,T=[np.array([[0,1,2],[0,2,3]])],mats=[('sea',Image.new('RGBA',(2,2),(40,90,170,255)))],static=True))
    return s
if __name__=='__main__':
    a,b=scene(False,False),scene()
    V=[((10,190,-60.1),(10,0,-60),55),((30,70,-190),(0,0,-40),50),((-90,80,-170),(-10,0,-50),50)]
    Image.fromarray(np.hstack([np.vstack([s.view(e,t,fov=f,W=950,H=640,cull=1,bg=(0,255,255))[0] for e,t,f in V]) for s in(a,b)])).save('behind.png')
