// triangles with texture, vertex colour and see-through layers. tri: 3*(x,y,w,u,v,r,g,b,a) in screen space; kind 0 solid, 1 layer
#include <math.h>
void draw(int n,const float*p,const int*tx,const unsigned char*T,const int*off,const int*tw,const int*th,const int*kind,const int*id,int W,int H,float*Z,float*C,int*I,int cull,float gain){
 for(int pass=0;pass<2;pass++)for(int k=0;k<n;k++){ if(kind[k]!=pass)continue; const float*q=p+27*k; if(q[2]<=0||q[11]<=0||q[20]<=0)continue;
  float x0=q[0],y0=q[1],x1=q[9],y1=q[10],x2=q[18],y2=q[19]; float A=(x1-x0)*(y2-y0)-(x2-x0)*(y1-y0); if(fabsf(A)<1e-6f)continue; if(cull&&A*cull<0)continue;
  float i0=1/q[2],i1=1/q[11],i2=1/q[20]; int a=fmaxf(0,floorf(fminf(x0,fminf(x1,x2)))),b=fminf(W-1,ceilf(fmaxf(x0,fmaxf(x1,x2)))),c=fmaxf(0,floorf(fminf(y0,fminf(y1,y2)))),d=fminf(H-1,ceilf(fmaxf(y0,fmaxf(y1,y2))));
  const unsigned char*t=T+off[tx[k]];int w=tw[tx[k]],h=th[tx[k]];
  for(int y=c;y<=d;y++)for(int x=a;x<=b;x++){ float px=x+.5f,py=y+.5f; float l1=((px-x0)*(y2-y0)-(x2-x0)*(py-y0))/A,l2=((x1-x0)*(py-y0)-(px-x0)*(y1-y0))/A,l0=1-l1-l2; if(l0<0||l1<0||l2<0)continue;
   float iw=l0*i0+l1*i1+l2*i2,z=1/iw; int o=y*W+x; if(pass?z>Z[o]+.02f+z*.00002f:z>=Z[o])continue;
   float v[6]; for(int j=0;j<6;j++)v[j]=(l0*q[3+j]*i0+l1*q[12+j]*i1+l2*q[21+j]*i2)*z;
   float u_=v[0]-floorf(v[0]),v_=1-(v[1]-floorf(v[1])); int ix=(int)(u_*w)%w,iy=(int)(v_*h)%h; if(iy<0)iy+=h; const unsigned char*s=t+4*(iy*w+ix); float al=s[3]/255.f;
   if(!pass){ if(al<.4f)continue; Z[o]=z;I[o]=id[k]; for(int j=0;j<3;j++)C[3*o+j]=s[j]/255.f*v[2+j]*gain; }
   else { al*=v[5]; for(int j=0;j<3;j++)C[3*o+j]=C[3*o+j]*(1-al)+s[j]/255.f*v[2+j]*gain*al; } } } }
