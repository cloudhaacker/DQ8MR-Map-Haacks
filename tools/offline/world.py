import UnityPy,ex,re,numpy as np,pickle,os
from rv import R; from PIL import Image
from m import fn
if os.path.exists('pk/tex.pkl'): TEX=pickle.load(open('pk/tex.pkl','rb'))
else:
    TEX={}
    for o in UnityPy.load('data/f01/world01res.unity3d').objects:
        if o.type.name=='Material':
            m=o.read(); te=m.m_SavedProperties.m_TexEnvs; im=None
            for k,v in (te.items() if isinstance(te,dict) else te):
                if k=='_MainTex' and v.m_Texture:
                    try: im=v.m_Texture.read().image.convert('RGBA').resize((256,256))
                    except Exception: pass
            TEX[m.m_Name]=im
    pickle.dump(TEX,open('pk/tex.pkl','wb'))
O=np.array([-2071.832,31.501,-840.466]); far=re.compile(r'^tree\w*_[1-9]\d*(-m\d*)?$',re.I)
back=('g24_01-m1','sakug24','g25_01-m1'); near=re.compile(r'^f01g01_(21____n1|38____n1|37____n1__z0__t__c0)$')
skip='sky|kemuri|fire|lightr|kumo|smork|maunn|CharacterShadow|glare'
def W(p): return p['V'] if p['static'] else (p['M'][:3,:3]@p['V'].T).T+p['M'][:3,3]
def town(path='data/m02/m02.unity3d'):
    return [p for p in ex.load(path) if p['active'] and p['en'] and not re.search('null29|/f_11/|p01_m02g03|'+skip,p['path'])]
def land(blocks):
    o=[]
    for b in blocks:
        f='data/f01/%s_f.unity3d'%b
        if not os.path.exists(f): continue
        for p,n in zip(ex.load(f),fn(b)):
            if not p['active'] or 'p01_f01m02' in p['path'] or far.match(p['path'].split('/')[-1]) or re.search(skip,p['path']): continue
            p['mats']=[(x,TEX.get(x)) if x!='?' else ('own_'+m[0],m[1]) for x,m in zip(n,p['mats'])]; o.append((b,p))
    return o
NEAR9='f_22 f_23 f_24 f_25 f_26 g_22 g_23 g_24 g_25 g_26 h_24 h_25'.split()
def build(T,F,patches=None,trees=True,tag=False):
    s=R()
    for p in T:
        if not trees and re.search('tree|kusa|m02t0',p['path']): continue
        V=W(p)
        for (m,im),t in zip(p['mats'],p['T']): s.add(V,p['U'],p['C'],t,'T:'+m,im,'T:'+'/'.join(p['path'].split('/')[-2:]))
    for b,p in F:
        q=p['path'];n=q.split('/')[-1]
        if not trees and re.search('tree|grass',q): continue
        V=W(p)-O
        for (m,im),t in zip(p['mats'],p['T']):
            bk=n in back; d=-.1
            if bk: d=-.1 if n=='g24_01-m1' and near.match(m) else -4.1 if m=='f01g01_01____n1' else -11.1
            s.add(V+[0,d,0],p['U'],p['C'],t,m,im,('B:' if bk else 'F:')+b+'/'+n)
    if patches:
        hm={m:im for p in T for m,im in p['mats']}
        for m,V,U,C,t in patches: s.add(V-O-[0,.1,0],U,C,np.array(t),'P:'+m,TEX.get(m) or hm.get(m),'P')
    return s
