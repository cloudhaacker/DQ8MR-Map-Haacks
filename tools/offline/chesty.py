import ex,numpy as np
B='/mnt/user-data/uploads/f01/%s_f.unity3d'
Q=[l.split() for l in '''1900 -1606.11 -1592.27 c_22
1901 -1986.84 -967.01 f_24
1902 -1170.45 -1302.29 d_20
1903 -1752.67 -1192.79 e_23
1904 -2217.68 -921.22 f_25
1905 -1764.72 -770.72 g_23
1906 -1976.7 -445.03 i_24
1907 -1693.05 -241.18 j_22
1934 -895.86 -1109.37 e_18
1935 -208.31 -548.95 h_15
1936 -822.81 -1096.47 f_18
1937 -1069.05 -1154.43 e_19_a
1938 -919.68 -591.26 h_19
1939 -1081.79 -452.53 i_19'''.split('\n')]
for f,x,z,b in Q:
    x=float(x);z=float(z);H=[]
    for p in ex.load(B%b):
        if not p['active']: continue
        V=p['V'] if p['static'] else (p['M'][:3,:3]@p['V'].T).T+p['M'][:3,3]
        for m,t in zip(p['mats'],p['T']):
            if not len(t): continue
            a=V[t]; X=a[:,:,0]-x; Z=a[:,:,2]-z
            d=(Z[:,1]-Z[:,2])*(X[:,0]-X[:,2])+(X[:,2]-X[:,1])*(Z[:,0]-Z[:,2]); ok=abs(d)>1e-9; d=np.where(ok,d,1)
            l0=((Z[:,1]-Z[:,2])*(-X[:,2])+(X[:,2]-X[:,1])*(-Z[:,2]))/d; l1=((Z[:,2]-Z[:,0])*(-X[:,2])+(X[:,0]-X[:,2])*(-Z[:,2]))/d; l2=1-l0-l1
            h=ok&(l0>=0)&(l1>=0)&(l2>=0)
            for y in (l0*a[:,0,1]+l1*a[:,1,1]+l2*a[:,2,1])[h]: H.append((round(float(y),2),p['path'].split('/')[-1],m[0]))
    print(f,b,sorted(H,reverse=True)[:7])
