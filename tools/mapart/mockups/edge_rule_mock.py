import numpy as np, cv2
from PIL import Image, ImageDraw, ImageFont
W=np.array(Image.open('/mnt/user-data/uploads/b1a19f92-image.png').convert('RGB')).astype(int)
Y=(np.array(Image.open('/mnt/user-data/uploads/58df0107-image.png').convert('L'))>127).astype(np.uint8)
H,Wd=Y.shape; cell=0.5
r,g,b=W[...,0],W[...,1],W[...,2]
red=((r>200)&(g<70)&(b<70)).astype(np.uint8)
out_red=red&(1-Y)
print('red cells outside yellow:',out_red.sum())
# yellow plus the red beyond it; close small gaps (2 m) so the strip between yellow and red fills; fill holes
# red with its small gaps bridged (1.5 m), plus yellow, as a fence; whatever the outside can't reach is inside
fence=Y|cv2.dilate(red,cv2.getStructuringElement(cv2.MORPH_ELLIPSE,(7,7)))
ff=fence.copy(); m=np.zeros((H+2,Wd+2),np.uint8); cv2.floodFill(ff,m,(0,0),1)
U=Y|(1-ff)|red
U=cv2.morphologyEx(U,cv2.MORPH_CLOSE,cv2.getStructuringElement(cv2.MORPH_ELLIPSE,(5,5)))
reg=U.copy()
gates=[((57.5)/cell,(H-1)-(0.05*533.2+92)/cell),((37+57.5)/cell,(H-1)-(0.05*-1152.5+92)/cell)]
ys,xs=np.nonzero(Y); cx,cy=xs.mean(),ys.mean()
yy,xx=np.mgrid[0:H,0:Wd]
for gx,gy in gates:
    dx,dy=gx-cx,gy-cy; L=np.hypot(dx,dy); dx/=L; dy/=L
    off=(xx-gx)*dx+(yy-gy)*dy; side=np.abs(-(xx-gx)*dy+(yy-gy)*dx)
    reg[(off>1/cell)&(side<20/cell)]=0
n,lab=cv2.connectedComponents(reg,connectivity=4); reg=(lab==lab[int(cy),int(cx)]).astype(np.uint8)
print('added',((reg==1)&(Y==0)).sum()*0.25,'m2 removed',((reg==0)&(Y==1)).sum()*0.25,'m2')
S=3
ov=np.array(Image.fromarray(W.astype(np.uint8)).resize((Wd*S,H*S),Image.NEAREST)).astype(float)
up=lambda a: cv2.resize(a.astype(np.uint8),(Wd*S,H*S),interpolation=cv2.INTER_NEAREST)>0
add=up((reg==1)&(Y==0)); rem=up((reg==0)&(Y==1))
ov[add]=ov[add]*0.4+np.array([0,220,220])*0.6
ov[rem]=ov[rem]*0.4+np.array([255,0,200])*0.6
img=ov.astype(np.uint8).copy()
cnts,_=cv2.findContours(up(reg).astype(np.uint8),cv2.RETR_EXTERNAL,cv2.CHAIN_APPROX_NONE)
cv2.drawContours(img,cnts,-1,(0,255,90),2)
im=Image.fromarray(img)
sheet=Image.new('RGB',(im.width+520,im.height),(25,25,25)); sheet.paste(im,(0,0))
d=ImageDraw.Draw(sheet)
f=ImageFont.truetype('/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf',22); fb=ImageFont.truetype('/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf',24)
x0=im.width+20; y=20
d.text((x0,y),"Proposed town edge (v3)",font=fb,fill=(255,255,255)); y+=45
for col,t in [((0,255,90),"green line = new edge"),((0,220,220),"cyan = added (red past yellow)"),((255,0,200),"pink = removed (gate cuts)"),((255,210,0),"yellow = today's edge"),((220,40,40),"red = walls the hero bumps")]:
    d.rectangle([x0,y+4,x0+22,y+24],fill=col); d.text((x0+34,y),t,font=f,fill=(230,230,230)); y+=38
y+=20
for t in ["Rule: yellow is the edge, except","where red goes past it - there","red is the edge. Then cut 1 m","past each gate exit."]:
    d.text((x0,y),t,font=f,fill=(200,200,200)); y+=32
sheet.save('edge_proposal_v3.png')
