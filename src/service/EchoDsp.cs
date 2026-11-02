using System;
using System.Runtime.InteropServices;
// No files, playback, model loading or audio export. All arrays stay in RAM.
static class EchoDsp {
 const string Lib="libspeexdsp.so.1";
 [DllImport(Lib)] static extern IntPtr speex_resampler_init(uint channels,uint input,uint output,int quality,out int error);
 [DllImport(Lib)] static extern int speex_resampler_process_int(IntPtr state,uint channel,short[] input,ref uint inputLength,short[] output,ref uint outputLength);
 [DllImport(Lib)] static extern void speex_resampler_destroy(IntPtr state);
 [DllImport(Lib)] static extern IntPtr speex_echo_state_init(int frameSize,int filterLength);
 [DllImport(Lib)] static extern int speex_echo_ctl(IntPtr state,int request,ref int rate);
 [DllImport(Lib)] static extern void speex_echo_cancellation(IntPtr state,short[] microphone,short[] reference,short[] output);
 [DllImport(Lib)] static extern void speex_echo_state_destroy(IntPtr state);
 public static short[] Resample(short[] input,int from,int to){
  int error;var state=speex_resampler_init(1,(uint)from,(uint)to,5,out error);if(state==IntPtr.Zero||error!=0)throw new Exception("resampler init "+error);
  try{uint n=(uint)input.Length,m=(uint)((long)input.Length*to/from+1024);var output=new short[m];int rc=speex_resampler_process_int(state,0,input,ref n,output,ref m);if(rc!=0||n!=input.Length)throw new Exception("resampler incomplete "+rc);Array.Resize(ref output,(int)m);return output;}finally{speex_resampler_destroy(state);}
 }
 // Block-wise resampler for live operation; keeps the speex state between calls.
 public sealed class StreamResampler:IDisposable {
  IntPtr state;readonly int from,to;
  public StreamResampler(int from,int to,int quality=5){this.from=from;this.to=to;int error;state=speex_resampler_init(1,(uint)from,(uint)to,quality,out error);if(state==IntPtr.Zero||error!=0)throw new Exception("resampler init "+error);}
  public short[] Process(short[] input,int count){
   var block=new short[count];Array.Copy(input,block,count);uint n=(uint)count,m=(uint)((long)count*to/from+64);var output=new short[m];
   int rc=speex_resampler_process_int(state,0,block,ref n,output,ref m);if(rc!=0||n!=count)throw new Exception("resampler incomplete "+rc);Array.Resize(ref output,(int)m);return output;
  }
  public void Dispose(){if(state!=IntPtr.Zero)speex_resampler_destroy(state);state=IntPtr.Zero;}
 }
 public static short[] Mono(short[] input,int frames){var output=new short[frames];for(int i=0;i<frames;i++)output[i]=(short)(((int)input[2*i]+input[2*i+1])/2);return output;}
 public static double Rms(short[] x,int start,int count){double sum=0,sq=0;for(int i=start;i<start+count;i++){double v=x[i];sum+=v;sq+=v*v;}return Math.Sqrt(Math.Max(0,sq/count-Math.Pow(sum/count,2)));}
 public static double? Correlation(short[] a,int offset,short[] b,int start,int count){
  double aa=0,bb=0,ab=0,sa=0,sb=0;
  for(int i=0;i<count;i++){double x=a[offset+start+i],y=b[start+i];aa+=x*x;bb+=y*y;ab+=x*y;sa+=x;sb+=y;}
  double d=Math.Sqrt(Math.Max(0,(aa-sa*sa/count)*(bb-sb*sb/count)));return d>0?(double?)((ab-sa*sb/count)/d):null;
 }
 public static (int lag,double correlation) Delay(short[] mic,short[] reference,int start,int length,int limit){
  double best=0;int found=0;int end=Math.Min(start+length,Math.Min(mic.Length,reference.Length)-limit);
  for(int lag=-limit;lag<=limit;lag++){
   double dot=0,aa=0,bb=0,sa=0,sb=0;int count=end-start;
   for(int t=start;t<end;t++){double a=mic[t],b=reference[t-lag];dot+=a*b;aa+=a*a;bb+=b*b;sa+=a;sb+=b;}
   double denominator=Math.Sqrt(Math.Max(0,(aa-sa*sa/count)*(bb-sb*sb/count)));double corr=denominator>0?(dot-sa*sb/count)/denominator:0;
   if(Math.Abs(corr)>Math.Abs(best)){best=corr;found=lag;}
  }return(found,best);
 }
 public sealed class Canceller:IDisposable {
  IntPtr state;public Canceller(int filterLength=8000){state=speex_echo_state_init(160,filterLength);if(state==IntPtr.Zero)throw new Exception("AEC init");int rate=16000;if(speex_echo_ctl(state,24,ref rate)!=0){speex_echo_state_destroy(state);state=IntPtr.Zero;throw new Exception("AEC rate");}}
  public void Run(short[] mic,short[] reference,short[] output){if(mic.Length!=160||reference.Length!=160||output.Length!=160)throw new ArgumentException();speex_echo_cancellation(state,mic,reference,output);}
  public void Dispose(){if(state!=IntPtr.Zero)speex_echo_state_destroy(state);state=IntPtr.Zero;}
 }
 public static void SelfTest(){
  var random=new Random(42);int n=16000*8;var reference=new short[n];var mic=new short[n];var near=new short[n];
  for(int i=0;i<n;i++){reference[i]=(short)random.Next(-5000,5001);if(i>=80000)near[i]=(short)random.Next(-400,401);mic[i]=(short)((i>=1600?reference[i-1600]*.08:0)+near[i]+random.Next(-2,3));}
  var smallMic=Resample(mic,16000,2000);var smallRef=Resample(reference,16000,2000);var lag=Delay(smallMic,smallRef,1200,6000,1000);if(Math.Abs(lag.lag-200)>2||lag.correlation<.8)throw new Exception("delay recovery");
  double raw=0,clean=0,projection=0,nearPower=0;var a=new short[160];var b=new short[160];var c=new short[160];
  using(var echo=new Canceller())for(int at=0;at+160<n;at+=160){Array.Copy(mic,at,a,0,160);Array.Copy(reference,at,b,0,160);echo.Run(a,b,c);for(int i=0;i<160;i++){if(at>=48000&&at<80000){raw+=(double)a[i]*a[i];clean+=(double)c[i]*c[i];}if(at>=96000){projection+=(double)c[i]*near[at+i];nearPower+=(double)near[at+i]*near[at+i];}}}
  double reduction=10*Math.Log10(raw/Math.Max(clean,1)),retention=projection/nearPower;if(reduction<10||retention<.8||retention>1.2)throw new Exception("synthetic AEC failed "+reduction+" "+retention);
  Console.WriteLine("SELFTEST "+System.Text.Json.JsonSerializer.Serialize(new{delayMs=lag.lag*.5,lag.correlation,reductionDb=reduction,nearEndRetention=retention}));
 }
}
