#include <math.h>
#include <stdlib.h>
// tris: n*3*(x,y,w,u,v) after projection; tex packed
void draw(int n,const float*p,const int*ti,const unsigned char*tx,const int*toff,const int*tw,const int*th,const float*shade,int W,int H,float*z,unsigned char*o,int*id,const int*tid,int cull){
 for(int k=0;k<n;k++){const float*a=p+k*15,*b=a+5,*c=a+10; if(a[2]<=0.3f||b[2]<=0.3f||c[2]<=0.3f)continue;
  float A=(b[0]-a[0])*(c[1]-a[1])-(b[1]-a[1])*(c[0]-a[0]); if(fabsf(A)<1e-6f)continue; if(cull&&A*cull<0)continue;
  int x0=fmaxf(0,floorf(fminf(a[0],fminf(b[0],c[0])))),x1=fminf(W-1,ceilf(fmaxf(a[0],fmaxf(b[0],c[0])))),y0=fmaxf(0,floorf(fminf(a[1],fminf(b[1],c[1])))),y1=fminf(H-1,ceilf(fmaxf(a[1],fmaxf(b[1],c[1]))));
  int t=ti[k];
  for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++){float px=x+.5f,py=y+.5f;
   float w0=((b[0]-px)*(c[1]-py)-(b[1]-py)*(c[0]-px))/A,w1=((c[0]-px)*(a[1]-py)-(c[1]-py)*(a[0]-px))/A,w2=1-w0-w1;
   if(w0<0||w1<0||w2<0)continue; float iw=w0/a[2]+w1/b[2]+w2/c[2],w=1/iw; if(w>=z[y*W+x])continue;
   float u=(w0*a[3]/a[2]+w1*b[3]/b[2]+w2*c[3]/c[2])*w,v=(w0*a[4]/a[2]+w1*b[4]/b[2]+w2*c[4]/c[2])*w;
   u-=floorf(u);v-=floorf(v);int i=(int)(u*tw[t]),j=(int)((1-v)*th[t]); if(i>=tw[t])i=tw[t]-1; if(j>=th[t])j=th[t]-1; if(j<0)j=0;
   const unsigned char*q=tx+toff[t]+4*(j*tw[t]+i); if(q[3]<100)continue;
   z[y*W+x]=w; if(id)id[y*W+x]=tid[k]; for(int e=0;e<3;e++)o[(y*W+x)*3+e]=fminf(255,q[e]*shade[k]);}}}
