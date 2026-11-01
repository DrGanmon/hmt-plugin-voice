using System;
// Small anti-aliased rasteriser for the overlay cards (premultiplied ARGB, as Evas expects): rounded rectangles
// with a soft shadow and a vertical gradient, and the Home Assistant house in an "info" variant (circuit inside,
// small "i" badge). Shapes are sampled 4x4 per pixel; a card is drawn once per accent colour and cached.
static class CardArt {
 public struct Rgb{public int R,G,B;public Rgb(int r,int g,int b){R=r;G=g;B=b;}}
 sealed class Surface{
  public readonly int W,H;public readonly float[] A,R,G,B;
  public Surface(int w,int h){W=w;H=h;A=new float[w*h];R=new float[w*h];G=new float[w*h];B=new float[w*h];}
  // Source-over with straight colour and per-pixel coverage.
  public void Paint(Func<float,float,bool> inside,int x0,int y0,int x1,int y1,Func<int,Rgb> color,float alpha){
   x0=Math.Max(0,x0);y0=Math.Max(0,y0);x1=Math.Min(W,x1);y1=Math.Min(H,y1);
   for(int y=y0;y<y1;y++){var c=color(y);for(int x=x0;x<x1;x++){
    // Fast path: all four corners agree -> full or no coverage (shapes are at least ~2 px wide).
    bool c00=inside(x,y),c10=inside(x+1,y),c01=inside(x,y+1),c11=inside(x+1,y+1);int hits;
    if(c00&&c10&&c01&&c11)hits=16;else if(!c00&&!c10&&!c01&&!c11&&!inside(x+0.5f,y+0.5f))hits=0;
    else{hits=0;for(int sy=0;sy<4;sy++)for(int sx=0;sx<4;sx++)if(inside(x+(sx+0.5f)/4,y+(sy+0.5f)/4))hits++;}
    if(hits==0)continue;float a=alpha*hits/16f;int i=y*W+x;float k=1-a;
    A[i]=a+A[i]*k;R[i]=c.R/255f*a+R[i]*k;G[i]=c.G/255f*a+G[i]*k;B[i]=c.B/255f*a+B[i]*k;}}
  }
  public uint[] Pixels(){var p=new uint[W*H];for(int i=0;i<p.Length;i++)p[i]=(uint)(Byte(A[i])<<24|Byte(R[i])<<16|Byte(G[i])<<8|Byte(B[i]));return p;}
  static int Byte(float v)=>(int)Math.Round(Math.Clamp(v,0,1)*255);
 }
 static Func<float,float,bool> RoundRect(float x,float y,float w,float h,float r)=>(px,py)=>{
  float dx=Math.Max(Math.Max(x+r-px,px-(x+w-r)),0),dy=Math.Max(Math.Max(y+r-py,py-(y+h-r)),0);
  return px>=x&&px<=x+w&&py>=y&&py<=y+h&&dx*dx+dy*dy<=r*r;};
 static Func<float,float,bool> Circle(float cx,float cy,float r)=>(px,py)=>(px-cx)*(px-cx)+(py-cy)*(py-cy)<=r*r;
 static Func<float,float,bool> Segment(float ax,float ay,float bx,float by,float half)=>(px,py)=>{
  float vx=bx-ax,vy=by-ay,t=Math.Clamp(((px-ax)*vx+(py-ay)*vy)/(vx*vx+vy*vy),0,1),dx=px-(ax+t*vx),dy=py-(ay+t*vy);return dx*dx+dy*dy<=half*half;};
 static Func<float,float,bool> Polygon(float[] xs,float[] ys)=>(px,py)=>{
  bool c=false;for(int i=0,j=xs.Length-1;i<xs.Length;j=i++)if((ys[i]>py)!=(ys[j]>py)&&px<(xs[j]-xs[i])*(py-ys[i])/(ys[j]-ys[i])+xs[i])c=!c;return c;};
 static Func<int,Rgb> Solid(Rgb c)=>_=>c;
 // Home Assistant house (roof, walls) with the circuit (stem, two branches, three nodes) and an info badge.
 static void Logo(Surface s,float cx,float cy,float size,Rgb accent){
  var white=new Rgb(255,255,255);float u=size/100f;
  s.Paint(Circle(cx,cy,50*u),(int)(cx-51*u),(int)(cy-51*u),(int)(cx+52*u),(int)(cy+52*u),Solid(accent),1f);
  float[] hx={cx,cx+30*u,cx+30*u,cx-30*u,cx-30*u},hy={cy-32*u,cy-6*u,cy+30*u,cy+30*u,cy-6*u};
  s.Paint(Polygon(hx,hy),(int)(cx-31*u),(int)(cy-33*u),(int)(cx+31*u),(int)(cy+31*u),Solid(white),1f);
  float w=2.6f*u;var stroke=new Rgb(accent.R*3/4,accent.G*3/4,accent.B*3/4);
  foreach(var seg in new[]{Segment(cx,cy+30*u,cx,cy-10*u,w),Segment(cx,cy+12*u,cx-12*u,cy+2*u,w),Segment(cx,cy+18*u,cx+12*u,cy+8*u,w)})
   s.Paint(seg,(int)(cx-20*u),(int)(cy-16*u),(int)(cx+20*u),(int)(cy+31*u),Solid(stroke),1f);
  foreach(var (nx,ny) in new[]{(cx,cy-12*u),(cx-13*u,cy+1*u),(cx+13*u,cy+7*u)}){
   s.Paint(Circle(nx,ny,5.5f*u),(int)(nx-7*u),(int)(ny-7*u),(int)(nx+7*u),(int)(ny+7*u),Solid(stroke),1f);
   s.Paint(Circle(nx,ny,2.6f*u),(int)(nx-4*u),(int)(ny-4*u),(int)(nx+4*u),(int)(ny+4*u),Solid(white),1f);
  }
  // Info badge bottom right: white disc, accent ring, "i".
  float bx=cx+34*u,by=cy+34*u,br=17*u;
  s.Paint(Circle(bx,by,br+3*u),(int)(bx-br-4*u),(int)(by-br-4*u),(int)(bx+br+4*u),(int)(by+br+4*u),Solid(new Rgb(18,24,33)),1f);
  s.Paint(Circle(bx,by,br),(int)(bx-br-1),(int)(by-br-1),(int)(bx+br+1),(int)(by+br+1),Solid(white),1f);
  s.Paint(Circle(bx,by-8*u,2.6f*u),(int)(bx-4*u),(int)(by-12*u),(int)(bx+4*u),(int)(by-4*u),Solid(accent),1f);
  s.Paint(Segment(bx,by-2*u,bx,by+9*u,2.4f*u),(int)(bx-4*u),(int)(by-5*u),(int)(bx+4*u),(int)(by+12*u),Solid(accent),1f);
 }
 // Card with shadow margin m: rounded body, gradient, thin accent bar on the left and the logo.
 public const int Margin=14;
 public static uint[] Card(int w,int h,Rgb accent,bool logo=true,float logoY=-1){
  var s=new Surface(w,h);int m=Margin;float bw=w-2*m,bh=h-2*m,r=22;
  for(int k=6;k>=1;k--)s.Paint(RoundRect(m-k*1.6f,m+4-k*1.2f,bw+k*3.2f,bh+k*2.4f,r+k*1.6f),0,0,w,h,Solid(new Rgb(0,0,0)),0.07f);
  s.Paint(RoundRect(m,m,bw,bh,r),0,0,w,h,y=>{float t=Math.Clamp((y-m)/bh,0,1);return new Rgb((int)(30-12*t),(int)(38-14*t),(int)(52-18*t));},0.94f);
  s.Paint(RoundRect(m+1,m+1,bw-2,bh-2,r-1),0,0,w,(int)(m+3),Solid(new Rgb(255,255,255)),0.06f);
  var body=RoundRect(m,m,bw,bh,r);s.Paint((px,py)=>px<m+7&&body(px,py),m,m,m+8,h-m,Solid(accent),1f);
  if(logo)Logo(s,m+64,m+(logoY<0?bh/2:logoY),72,accent);
  return s.Pixels();
 }
}
