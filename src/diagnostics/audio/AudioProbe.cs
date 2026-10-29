// Bounded microphone meter. Never stores or transmits audio samples.
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
class AudioProbe {
 const string Lib="libasound.so.2";
 [DllImport(Lib)] static extern int snd_pcm_open(out IntPtr pcm,string name,int stream,int mode);
 [DllImport(Lib)] static extern int snd_pcm_close(IntPtr pcm);
 [DllImport(Lib)] static extern int snd_pcm_set_params(IntPtr pcm,int format,int access,uint channels,uint rate,int resample,uint latency);
 [DllImport(Lib)] static extern IntPtr snd_pcm_readi(IntPtr pcm,short[] buffer,UIntPtr frames);
 [DllImport(Lib)] static extern int snd_pcm_prepare(IntPtr pcm);
 [DllImport(Lib)] static extern IntPtr snd_strerror(int error);
 static string Error(int e)=>Marshal.PtrToStringAnsi(snd_strerror(e));
 static int Main(string[] args){
  new Thread(()=>{Thread.Sleep(8000);Environment.Exit(124);}){IsBackground=true}.Start();
  string device=args.Length==1?args[0]:"hw:2,12";
  if(device!="hw:2,6"&&device!="hw:2,12")return 2;
  IntPtr pcm;int rc=snd_pcm_open(out pcm,device,1,1);
  Console.WriteLine("DEVICE "+device+" OPEN "+rc+" "+Error(rc));if(rc<0)return 3;
  try {
   uint channels=0,rate=0;
   foreach(uint hz in new uint[]{16000,48000}){
    foreach(uint ch in new uint[]{1,2,4}){
     rc=snd_pcm_set_params(pcm,2,3,ch,hz,0,100000);Console.WriteLine("PARAMS rate="+hz+" channels="+ch+" result="+rc);
     if(rc>=0){channels=ch;rate=hz;break;}
    }if(channels>0)break;
   }
   if(channels==0)return 4;
   var samples=new short[480*channels];var clock=Stopwatch.StartNew();long count=0,nonzero=0;double sum=0;int peak=0,errors=0;
   while(clock.ElapsedMilliseconds<3000){
    int frames=(int)snd_pcm_readi(pcm,samples,(UIntPtr)480).ToInt64();
    if(frames>0){for(int i=0;i<frames*channels;i++){int v=samples[i];sum+=(double)v*v;peak=Math.Max(peak,Math.Abs(v));if(v!=0)nonzero++;}count+=frames*channels;}
    else if(frames==-11||frames==0)Thread.Sleep(10);
    else{Console.WriteLine("READ_ERROR "+frames+" "+Error(frames));if(++errors>2)break;snd_pcm_prepare(pcm);}
   }
   Console.WriteLine("METER samples="+count+" nonzero="+nonzero+" rms="+(count>0?Math.Sqrt(sum/count):0).ToString("F2",System.Globalization.CultureInfo.InvariantCulture)+" peak="+peak+" rate="+rate+" channels="+channels);
   return count>0?0:5;
  }finally{snd_pcm_close(pcm);}
 }
}
