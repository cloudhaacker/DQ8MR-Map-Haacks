# Packs all pieces (mend2.py's p3.pkl, after fence2.py) into DualScreenBridge/patches.bin: how many; each: material (piece/material: that of a piece of the town),
# corners, indices, each corner x y z u v (floats) and its colour (3 bytes), the indices.
import pickle,struct,sys,numpy as np
P=pickle.load(open('p3.pkl','rb')); b=struct.pack('<i',len(P))
for m,V,U,C,T in P:
    C=np.asarray(C,float); C=np.repeat(C[:,None],3,1) if C.ndim==1 else C[:,:3]; T=np.asarray(T)
    n=('m02h05_01-m/'+m if m.startswith('m02h05') else 'm02g01_01-m/'+m if m.startswith('m02g02') else m).encode(); assert len(V)<65000
    b+=struct.pack('<B',len(n))+n+struct.pack('<ii',len(V),T.size)+np.c_[V,U].astype('<f4').tobytes()+(np.clip(C,0,1)*255+.5).astype('u1').tobytes()+T.astype('<u2').tobytes(); print(n,len(V),len(T))
open(sys.argv[1],'wb').write(b); print(len(b))
