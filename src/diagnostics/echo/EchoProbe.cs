using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
class EchoProbe {
 const string Alsa="libasound.so.2";
 [DllImport(Alsa)] static extern int snd_pcm_open(out IntPtr pcm,string name,int stream,int mode);
 [DllImport(Alsa)] static extern int snd_pcm_close(IntPtr pcm);
 [DllImport(Alsa)] static extern int snd_pcm_set_params(IntPtr pcm,int format,int access,uint channels,uint rate,int resample,uint latency);
 [DllImport(Alsa)] static extern int snd_pcm_start(IntPtr pcm);
 [DllImport(Alsa)] static extern IntPtr snd_pcm_readi(IntPtr pcm,short[] buffer,UIntPtr frames);
 [DllImport("libc.so.6")] static extern uint getegid();
 [DllImport("libc.so.6",SetLastError=true)] static extern int setegid(uint gid);
 static void Check(int code,string action){if(code<0)throw new Exception(action+" "+code);}
 static int Main(string[] args){
  if(args.Length==1&&args[0]=="--selftest"){EchoDsp.SelfTest();return 0;}
  if(args.Length!=1||args[0]!="--capture")return 2;
  new Thread(()=>{Thread.Sleep(35000);Environment.Exit(124);}){IsBackground=true}.Start();
  uint original=getegid();bool changed=false;IntPtr mic=IntPtr.Zero,reference=IntPtr.Zero;
  try{
   ulong caps=0;foreach(var line in File.ReadLines("/proc/self/status"))if(line.StartsWith("CapEff:"))caps=ulong.Parse(line.Substring(7).Trim(),NumberStyles.HexNumber);
   if((caps&(1UL<<6))==0)throw new Exception("CAP_SETGID unavailable");
   uint group=0;foreach(var line in File.ReadLines("/etc/group")){var p=line.Split(':');if(p[0]=="soundpath")group=uint.Parse(p[2]);}if(group==0)throw new Exception("soundpath unavailable");
   Check(setegid(group),"setegid");changed=true;
   Check(snd_pcm_open(out mic,"hw:2,6",1,1),"open microphone");Check(snd_pcm_set_params(mic,2,3,2,16000,0,100000),"microphone params");
   Check(snd_pcm_open(out reference,"hw:0,5",1,1),"open reference");Check(snd_pcm_set_params(reference,2,3,2,48000,0,100000),"reference params");
   // Fixed upper bounds; raw PCM exists only in this process's memory.
   var m=new short[16000*2*14];var r=new short[48000*2*14];var chunk=new short[960*2];int nm=0,nr=0;int[] empty=new int[2];
   Check(snd_pcm_start(reference),"start reference");Check(snd_pcm_start(mic),"start microphone");Console.WriteLine("CAPTURE_STARTED duration_s=12");Console.Out.Flush();
   var clock=Stopwatch.StartNew();
   while(clock.ElapsedMilliseconds<12000){
    bool received=false;
    for(int source=0;source<2;source++){
     int n=(int)snd_pcm_readi(source==0?mic:reference,chunk,(UIntPtr)960).ToInt64();
     if(n>0){var target=source==0?m:r;int at=source==0?nm:nr;if(at+n>target.Length/2)throw new Exception("capture bound");Buffer.BlockCopy(chunk,0,target,at*4,n*4);if(source==0)nm+=n;else nr+=n;received=true;}
     else if(n==-11||n==0)empty[source]++;else throw new Exception("PCM discontinuity "+source+" "+n);
    }if(!received)Thread.Sleep(1);
   }
   snd_pcm_close(mic);mic=IntPtr.Zero;snd_pcm_close(reference);reference=IntPtr.Zero;Check(setegid(original),"restore group");changed=false;Console.WriteLine("CAPTURE_CLOSED group_restored=True");Console.Out.Flush();
   if(nm<16000*9||nr<48000*9)throw new Exception("insufficient simultaneous audio");
   var microphone=EchoDsp.Mono(m,nm);var ref16=EchoDsp.Resample(EchoDsp.Mono(r,nr),48000,16000);m=null;r=null;
   var ml=EchoDsp.Resample(microphone,16000,2000);var rl=EchoDsp.Resample(ref16,16000,2000);int usable=Math.Min(ml.Length,rl.Length);
   bool referenceSilent=EchoDsp.Rms(ref16,0,ref16.Length)==0;
   var early=referenceSilent?(lag:0,correlation:0.0):EchoDsp.Delay(ml,rl,1200,6000,1000);var late=referenceSilent?(lag:0,correlation:0.0):EchoDsp.Delay(ml,rl,Math.Max(1200,usable-8000),6000,1000);
   // Align on the calibration interval, retaining 20 ms causal filter headroom.
   int shift=referenceSilent?0:early.lag*8-320;int mi=Math.Max(shift,0),ri=Math.Max(-shift,0),length=Math.Min(microphone.Length-mi,ref16.Length-ri);length-=length%160;
   if(length<16000*8)throw new Exception("insufficient aligned audio");var output=new short[length];var a=new short[160];var b=new short[160];var c=new short[160];
   var compute=Stopwatch.StartNew();using(var echo=new EchoDsp.Canceller())for(int at=0;at<length;at+=160){Array.Copy(microphone,mi+at,a,0,160);Array.Copy(ref16,ri+at,b,0,160);echo.Run(a,b,c);Array.Copy(c,0,output,at,160);}compute.Stop();
   int score=length-16000*3;double before=EchoDsp.Rms(microphone,mi+score,length-score),after=EchoDsp.Rms(output,score,length-score),refRms=EchoDsp.Rms(ref16,ri+score,length-score);
   Console.WriteLine("RESULT "+JsonSerializer.Serialize(new{microphoneFrames=nm,referenceFrames=nr,microphoneSeconds=nm/16000.0,referenceSeconds=nr/48000.0,frameDurationDifferenceMs=(nm/16000.0-nr/48000.0)*1000,referenceSilent,earlyLagMs=referenceSilent?(double?)null:early.lag*.5,earlyCorrelation=early.correlation,lateLagMs=referenceSilent?(double?)null:late.lag*.5,lateCorrelation=late.correlation,alignedShiftMs=shift/16.0,scoredSeconds=3,beforeRms=before,afterRms=after,referenceRms=refRms,reductionDb=20*Math.Log10(Math.Max(before,1e-9)/Math.Max(after,1e-9)),outputNonSilent=after>1,rawOutputCorrelation=EchoDsp.Correlation(microphone,mi,output,score,length-score),processingMs=compute.Elapsed.TotalMilliseconds}));return 0;
  }catch(Exception e){Console.WriteLine("ERROR "+e.GetType().Name+" "+e.Message);return 1;}
  finally{if(mic!=IntPtr.Zero)snd_pcm_close(mic);if(reference!=IntPtr.Zero)snd_pcm_close(reference);if(changed)Console.WriteLine("RESTORE_GROUP "+setegid(original));}
 }
}
