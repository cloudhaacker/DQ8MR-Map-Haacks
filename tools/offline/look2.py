from fence import *
import UnityPy
mv,mt=pickle.load(open('mend.pkl','rb'))
r=UnityPy.load('data/f01/world01res.unity3d'); grass=None
for o in r.objects:
    if o.type.name=='Material':
        m=o.read()
        if m.m_Name=='f01g01_01____n1__s1':
            te=m.m_SavedProperties.m_TexEnvs
            for k,v in (te.items() if isinstance(te,dict) else te):
                if k=='_MainTex' and v.m_Texture: grass=v.m_Texture.read().image
print(grass)
def full(new):
    s=scene('34') if not new else scene('35')
    if new: s.add(dict(V=mv,U=np.c_[-(mv[:,0]-131.832)/10,-(mv[:,2]-(-59.534))/10],T=[mt],mats=[('mend',grass)],static=True))
    return s
if __name__=='__main__':
    V=[((15,42,-5.1),(15,0,-5),62),((-22,30,-14.1),(-22,0,-14),55),((37,22,16.9),(37,0,17),60)]
    Image.fromarray(np.hstack([np.vstack([full(n).view(e,t,fov=f,W=950,H=620,cull=1,bg=(0,255,255))[0] for e,t,f in V]) for n in(0,1)])).save('look2.png')
