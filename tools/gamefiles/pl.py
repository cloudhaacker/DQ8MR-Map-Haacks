# Map Haacks: reading and drawing the game's own map files outside the game. Idea: cloudhaacker; code: Claude (AI).
import UnityPy,sys,re,math,numpy as np
sys.path.insert(0,__file__.rsplit('/',1)[0])
from ex import loc
for f in sys.argv[1:]:
    k=f.split('/')[-1]
    try: e=UnityPy.load(f)
    except Exception as x: print(k,'?',x); continue
    for o in e.objects:
        if o.type.name!='Transform': continue
        t=o.read(); n=t.m_GameObject.read().m_Name
        if not re.match(r'p01_f01(?!\d)|p01_f0\d[a-z]\d\d',n): continue
        M=np.eye(4); x=t
        while x is not None: M=loc(x)@M; x=x.m_Father.read() if x.m_Father else None
        kids=[c.read().m_GameObject.read().m_Name for c in t.m_Children]
        print(k,n,'S %.4f R %.2f T %.2f %.2f y %.2f'%(math.hypot(M[0,0],M[2,0]),math.degrees(math.atan2(M[2,0],M[0,0])),M[0,3],M[2,3],M[1,3]),kids[:8])
