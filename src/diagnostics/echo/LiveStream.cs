using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
// Live mode: microphone and digital TV reference block-wise, speex AEC every 10 ms, and the echo-cancelled
// 16 kHz mono track appended to a temporary file that the packaged wake word app reads while it grows.
// Overlay cues stay coupled to the capture clock: 8 s quiet (delay calibration), 20 s speak, 4 s quiet.
static class LivePlan {
 public const int CalibrationMs=8000,SpeakMs=20000,DurationMs=32000;
 public const string OutputPath="/home/owner/share/tmp/sdk_tools/ht-wake-live.pcm";
 public static int Phase(int elapsedMs)=>elapsedMs<CalibrationMs?0:elapsedMs<CalibrationMs+SpeakMs?1:elapsedMs<DurationMs?2:3;
 public static void SelfTest(){
  if(Phase(0)!=0||Phase(7999)!=0||Phase(8000)!=1||Phase(27999)!=1||Phase(28000)!=2||Phase(31999)!=2||Phase(32000)!=3)throw new Exception("live cue boundaries");
  // Alignment queue: a reference that leads by 100 ms must be delayed by the same amount.
  var q=new SampleQueue();q.Add(new short[]{1,2,3,4},4);q.Drop(2);var o=new short[2];if(!q.Take(o)||o[0]!=3||o[1]!=4||q.Count!=0)throw new Exception("sample queue");
  Console.WriteLine("PASS live cue boundaries: quiet 0-8s, speak 8-28s, quiet 28-32s; sample queue");
 }
}
sealed class SampleQueue {
 short[] data=new short[16000*4];int head,count;
 public int Count=>count;
 public void Add(short[] x,int n){if(count+n>data.Length)throw new Exception("live queue bound");for(int i=0;i<n;i++)data[(head+count+i)%data.Length]=x[i];count+=n;}
 public void Drop(int n){n=Math.Min(n,count);head=(head+n)%data.Length;count-=n;}
 public bool Take(short[] o){if(count<o.Length)return false;for(int i=0;i<o.Length;i++)o[i]=data[(head+i)%data.Length];Drop(o.Length);return true;}
}
partial class EchoProbe {
 static int Live(Action<int> cue){
  uint original=getegid();bool changed=false;IntPtr mic=IntPtr.Zero,reference=IntPtr.Zero;FileStream output=null;
  try{
   // 1 s ALSA buffers: the one-time delay estimate after calibration must not overrun the reference (EPIPE).
   OpenDevices(ref mic,ref reference,ref changed,1000000);
   output=new FileStream(LivePlan.OutputPath,FileMode.Create,FileAccess.Write,FileShare.Read);Check(chmod(LivePlan.OutputPath,0x1a4),"chmod");
   var chunk=new short[4800*2];var micQ=new SampleQueue();var refQ=new SampleQueue();var calibMic=new List<short>();var calibRef=new List<short>();
   using var resampler=new EchoDsp.StreamResampler(48000,16000);using var echo=new EchoDsp.Canceller();
   var a=new short[160];var b=new short[160];var c=new short[160];var bytes=new byte[320];bool aligned=false;long written=0,lastFlush=0;int phase=0;
   cue(0);Check(snd_pcm_start(reference),"start reference");Check(snd_pcm_start(mic),"start microphone");Console.WriteLine("LIVE_STARTED duration_s="+LivePlan.DurationMs/1000);Console.Out.Flush();
   var clock=Stopwatch.StartNew();
   while(clock.ElapsedMilliseconds<LivePlan.DurationMs){
    int next=LivePlan.Phase((int)clock.ElapsedMilliseconds);if(next!=phase&&next<3){cue(next);phase=next;Console.WriteLine("CUE "+phase+" elapsed_ms="+clock.ElapsedMilliseconds);}
    bool received=false;
    // Drain each device completely every pass (up to 100 ms per read): with processing in the loop, reading a
    // fixed 20 ms of reference per pass let it fall behind until the buffer overran.
    for(int source=0;source<2;source++)
     for(int reads=0;reads<20;reads++){
      int n=(int)snd_pcm_readi(source==0?mic:reference,chunk,(UIntPtr)4800).ToInt64();
      if(n>0){
       var mono=EchoDsp.Mono(chunk,n);received=true;
       if(source==0){micQ.Add(mono,n);if(!aligned)calibMic.AddRange(mono);}
       else{var r16=resampler.Process(mono,n);refQ.Add(r16,r16.Length);if(!aligned)calibRef.AddRange(r16);}
      }
      else if(n==-11||n==0)break;
      else throw new Exception("PCM discontinuity "+source+" "+n+" at_ms="+clock.ElapsedMilliseconds);
     }
    // After calibration, align once (same estimate as the offline path, 20 ms causal headroom), then stream.
    if(!aligned&&phase>=1){
     var ml=EchoDsp.Resample(calibMic.ToArray(),16000,2000);var rl=EchoDsp.Resample(calibRef.ToArray(),16000,2000);
     bool silent=EchoDsp.Rms(calibRef.ToArray(),0,calibRef.Count)==0;var d=silent?(lag:0,correlation:0.0):EchoDsp.Delay(ml,rl,1200,6000,1000);
     int shift=silent?0:d.lag*8-320;
     // Both streams start at capture start; the queues hold only their newest samples. Drop from the leading
     // queue so that the front microphone sample index equals the front reference index plus the shift.
     int lead=micQ.Count-refQ.Count+shift+(calibRef.Count-calibMic.Count);if(lead>0)micQ.Drop(lead);else refQ.Drop(-lead);
     aligned=true;calibMic=null;calibRef=null;Console.WriteLine("LIVE_ALIGNED lag_ms="+(silent?"none":(d.lag*.5).ToString(CultureInfo.InvariantCulture))+" correlation="+d.correlation.ToString("0.00",CultureInfo.InvariantCulture));
    }
    if(aligned)while(micQ.Count>=160&&refQ.Count>=160){micQ.Take(a);refQ.Take(b);echo.Run(a,b,c);Buffer.BlockCopy(c,0,bytes,0,320);output.Write(bytes,0,320);written+=160;}
    if(aligned&&clock.ElapsedMilliseconds-lastFlush>=80){output.Flush();lastFlush=clock.ElapsedMilliseconds;}
    if(!aligned){if(micQ.Count>16000*3)micQ.Drop(micQ.Count-16000*3);if(refQ.Count>16000*3)refQ.Drop(refQ.Count-16000*3);}
    if(!received)Thread.Sleep(1);
   }
   cue(3);
   snd_pcm_close(mic);mic=IntPtr.Zero;snd_pcm_close(reference);reference=IntPtr.Zero;Check(setegid(original),"restore group");changed=false;
   Console.WriteLine("LIVE_CLOSED group_restored=True written_s="+(written/16000.0).ToString("0.00",CultureInfo.InvariantCulture));return 0;
  }catch(Exception e){Console.WriteLine("ERROR "+e.GetType().Name+" "+e.Message);return 1;}
  finally{output?.Dispose();if(mic!=IntPtr.Zero)snd_pcm_close(mic);if(reference!=IntPtr.Zero)snd_pcm_close(reference);if(changed)setegid(original);}
 }
}
