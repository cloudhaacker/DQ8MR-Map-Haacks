import os
exec(open('m02g.py').read().split("V=[((")[0])
D='/mnt/user-data/uploads/DualScreenBridge/fieldpic/'
src=open('fill.py').read(); i=src.index("dr=np.fromfile"); exec(src[i:].replace("n0=0\n",""))
BACK=re.compile(r'/(g24_01|g24_03|g25_01)-m')
def scene2(low=.1,back=4,fill=False,f25=False):
    s=S(); M=L.copy(); M[1,3]-=low; B=L.copy(); B[1,3]-=back
    for p in T:
        q=p['path']
        if not(p['active'] and p['en'] and ok(q)) or 'maunn' in q or 'm02g03' in q or ('/f_11/' in q and not f25): continue
        s.add(p)
    for p in F:
        q=p['path']
        if not p['active'] or not ok(q) or far.search(q.split('/')[-1]) or 'p01_f01m02' in q: continue
        s.add(p,B if BACK.search(q) else M,only=[i for i,m in enumerate(p['mats']) if not blank(m[0])])
    if fill:
        for q in fills():
            if re.search(r'(8|9|10)_(4|5)',q['path']): s.add(q,M)
    return s
V=[((20,330,-5),(20,0,-4),50),((150,60,-120),(20,0,-10),50),((-70,45,-40),(0,2,-10),50)]
o=[]
for kw in(dict(),dict(f25=True),dict(fill=True)):
    s=scene2(**kw); o.append(np.vstack([s.view(e,t,fov=f,W=900,H=640,cull=1,bg=(40,60,130))[0] for e,t,f in V]))
Image.fromarray(np.hstack(o)).save('m02h.png')
