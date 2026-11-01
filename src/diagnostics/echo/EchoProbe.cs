using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
partial class EchoProbe {
 const string Alsa="libasound.so.2";
 [DllImport(Alsa)] static extern int snd_pcm_open(out IntPtr pcm,string name,int stream,int mode);
 [DllImport(Alsa)] static extern int snd_pcm_close(IntPtr pcm);
 [DllImport(Alsa)] static extern int snd_pcm_set_params(IntPtr pcm,int format,int access,uint channels,uint rate,int resample,uint latency);
 [DllImport(Alsa)] static extern int snd_pcm_start(IntPtr pcm);
 [DllImport(Alsa)] static extern int snd_pcm_drop(IntPtr pcm);
 [DllImport(Alsa)] static extern int snd_pcm_prepare(IntPtr pcm);
 [DllImport(Alsa)] static extern int snd_pcm_get_params(IntPtr pcm,out UIntPtr bufferSize,out UIntPtr periodSize);
 [DllImport(Alsa)] static extern IntPtr snd_pcm_readi(IntPtr pcm,short[] buffer,UIntPtr frames);
 [DllImport("libc.so.6")] static extern uint getegid();
 [DllImport("libc.so.6",SetLastError=true)] static extern int setegid(uint gid);
 [DllImport("libc.so.6",SetLastError=true)] static extern int chmod(string path,uint mode);
 static void Check(int code,string action){if(code<0)throw new Exception(action+" "+code);}
 static int Main(string[] args){
  if(args.Length==1&&args[0]=="--selftest"){EchoDsp.SelfTest();GuidedPlan.SelfTest();LivePlan.SelfTest();HaAssistant.SelfTest();Doorbell.SelfTest();Notifications.SelfTest();return 0;}
  if(args.Length==4&&args[0]=="--barge-sim")return BargeSimulation(args[1],args[2],args[3]);
  if(args.Length==1&&args[0]=="--list-pipelines")return HaAssistant.ListPipelines();
  // Design check on the computer: writes the notification and doorbell card art as raw ARGB files.
  if(args.Length==2&&args[0]=="--card-preview"){foreach(var (name,w,h,acc,ly) in new[]{("info",640,140,new CardArt.Rgb(3,169,244),-1f),("unlock",640,140,new CardArt.Rgb(251,140,0),-1f),("bell",472,696,new CardArt.Rgb(255,179,0),48f)}){var px=CardArt.Card(w,h,acc,true,ly);var b=new byte[px.Length*4];Buffer.BlockCopy(px,0,b,0,b.Length);System.IO.File.WriteAllBytes(System.IO.Path.Combine(args[1],name+"-"+w+"x"+h+".argb"),b);}return 0;}
  // Doorbell camera player test (separately approved; see CameraProbe).
  if(args.Length==3&&args[0]=="--camera-test"){new Thread(()=>{Thread.Sleep(120000);Environment.Exit(124);}){IsBackground=true}.Start();return CameraProbe.Run(args[1],int.Parse(args[2]));}
  if(args.Length==4&&args[0]=="--ha-host-conversation")return HaAssistant.HostConversationTest(args[1],args[2],args[3]);
  if(args.Length==4&&args[0]=="--ha-host-test")return HaAssistant.HostTest(args[1],args[2],args[3]);
  // Persistent service started by the helper; ends via the stop file or a signal, no fixed duration.
  if(args.Length==1&&args[0]=="--service"){GuidedOverlay.Quiet=true;return GuidedOverlay.Run(Service);}
  // hack-my-tizen plugin "voice": no own overlay window, the symbol goes to the server's overlay core.
  if(args.Length==1&&args[0]=="--plugin"){if(!VoicePlugin.Active)return 2;GuidedOverlay.Remote=VoicePlugin.State;return Service(_=>{});}
  if(args.Length==1&&args[0]=="--live"){
   new Thread(()=>{Thread.Sleep(LivePlan.DurationMs+90000);Environment.Exit(124);}){IsBackground=true}.Start();
   return GuidedOverlay.Run(Live);
  }
  if(args.Length!=1||(args[0]!="--capture"&&args[0]!="--guided"))return 2;
  bool guided=args[0]=="--guided";
  if(Environment.GetEnvironmentVariable("HT_ASSIST_URL")!=null&&!guided)return 2;
  new Thread(()=>{Thread.Sleep(guided?55000:35000);Environment.Exit(124);}){IsBackground=true}.Start();
  return guided?GuidedOverlay.Run(cue=>Capture(true,cue)):Capture(false,null);
 }
 // Temporary soundpath group for this process only (file capability CAP_SETGID); caller restores the group.
 static void OpenDevices(ref IntPtr mic,ref IntPtr reference,ref bool changed,uint latencyUs=100000){
  ulong caps=0;foreach(var line in File.ReadLines("/proc/self/status"))if(line.StartsWith("CapEff:"))caps=ulong.Parse(line.Substring(7).Trim(),NumberStyles.HexNumber);
  if((caps&(1UL<<6))==0)throw new Exception("CAP_SETGID unavailable");
  uint group=0;foreach(var line in File.ReadLines("/etc/group")){var p=line.Split(':');if(p[0]=="soundpath")group=uint.Parse(p[2]);}if(group==0)throw new Exception("soundpath unavailable");
  Check(setegid(group),"setegid");changed=true;
  Check(snd_pcm_open(out mic,"hw:2,6",1,1),"open microphone");Check(snd_pcm_set_params(mic,2,3,2,16000,0,latencyUs),"microphone params");
  Check(snd_pcm_open(out reference,"hw:0,5",1,1),"open reference");Check(snd_pcm_set_params(reference,2,3,2,48000,0,latencyUs),"reference params");
 }
 static int Capture(bool guided,Action<int> cue){
  uint original=getegid();bool changed=false;IntPtr mic=IntPtr.Zero,reference=IntPtr.Zero;
  try{
   OpenDevices(ref mic,ref reference,ref changed);
   // Fixed upper bounds; raw PCM exists only in this process's memory.
   int durationMs=guided?GuidedPlan.DurationMs:12000,capacitySeconds=guided?24:14;
   var m=new short[16000*2*capacitySeconds];var r=new short[48000*2*capacitySeconds];var chunk=new short[960*2];int nm=0,nr=0;int[] empty=new int[2];
   var cueTimes=new System.Collections.Generic.List<double>();if(guided)cue(0);
   Check(snd_pcm_start(reference),"start reference");Check(snd_pcm_start(mic),"start microphone");Console.WriteLine("CAPTURE_STARTED duration_s="+(durationMs/1000));Console.Out.Flush();
   var clock=Stopwatch.StartNew();int phase=0;if(guided)cueTimes.Add(0);
   while(clock.ElapsedMilliseconds<durationMs){
    if(guided){int next=GuidedPlan.Phase((int)clock.ElapsedMilliseconds);if(next!=phase&&next<3){cue(next);phase=next;cueTimes.Add(clock.Elapsed.TotalMilliseconds);Console.WriteLine("CUE "+phase+" elapsed_ms="+clock.ElapsedMilliseconds);}}
    bool received=false;
    for(int source=0;source<2;source++){
     int n=(int)snd_pcm_readi(source==0?mic:reference,chunk,(UIntPtr)960).ToInt64();
     if(n>0){var target=source==0?m:r;int at=source==0?nm:nr;if(at+n>target.Length/2)throw new Exception("capture bound");Buffer.BlockCopy(chunk,0,target,at*4,n*4);if(source==0)nm+=n;else nr+=n;received=true;}
     else if(n==-11||n==0)empty[source]++;else throw new Exception("PCM discontinuity "+source+" "+n);
    }if(!received)Thread.Sleep(1);
   }
   if(guided)cue(3);
   snd_pcm_close(mic);mic=IntPtr.Zero;snd_pcm_close(reference);reference=IntPtr.Zero;Check(setegid(original),"restore group");changed=false;Console.WriteLine("CAPTURE_CLOSED group_restored=True");Console.Out.Flush();
   if(guided&&cueTimes.Count!=3)throw new Exception("overlay phase missed");
   if(nm<16000*(durationMs/1000-3)||nr<48000*(durationMs/1000-3))throw new Exception("insufficient simultaneous audio");
   var microphone=EchoDsp.Mono(m,nm);var ref16=EchoDsp.Resample(EchoDsp.Mono(r,nr),48000,16000);m=null;r=null;
   var ml=EchoDsp.Resample(microphone,16000,2000);var rl=EchoDsp.Resample(ref16,16000,2000);int usable=Math.Min(ml.Length,rl.Length);
   bool referenceSilent=EchoDsp.Rms(ref16,0,ref16.Length)==0;
   var early=referenceSilent?(lag:0,correlation:0.0):EchoDsp.Delay(ml,rl,1200,6000,1000);var late=referenceSilent?(lag:0,correlation:0.0):EchoDsp.Delay(ml,rl,Math.Max(1200,usable-8000),6000,1000);
   // Align on the calibration interval, retaining 20 ms causal filter headroom.
   int shift=referenceSilent?0:early.lag*8-320;int mi=Math.Max(shift,0),ri=Math.Max(-shift,0),length=Math.Min(microphone.Length-mi,ref16.Length-ri);length-=length%160;
   if(length<16000*8)throw new Exception("insufficient aligned audio");var output=new short[length];var a=new short[160];var b=new short[160];var c=new short[160];
   var compute=Stopwatch.StartNew();using(var echo=new EchoDsp.Canceller())for(int at=0;at<length;at+=160){Array.Copy(microphone,mi+at,a,0,160);Array.Copy(ref16,ri+at,b,0,160);echo.Run(a,b,c);Array.Copy(c,0,output,at,160);}compute.Stop();
   int score=length-16000*3;double before=EchoDsp.Rms(microphone,mi+score,length-score),after=EchoDsp.Rms(output,score,length-score),refRms=EchoDsp.Rms(ref16,ri+score,length-score);
   if(guided){
    for(int state=0;state<3;state++){
     double begin=cueTimes[state]+1000,end=(state+1<cueTimes.Count?cueTimes[state+1]:durationMs)-750;
     int from=Math.Max(0,(int)(begin*16)-mi),to=Math.Min(length,(int)(end*16)-mi);if(to-from<8000)throw new Exception("guided phase too short");
     double raw=EchoDsp.Rms(microphone,mi+from,to-from),clean=EchoDsp.Rms(output,from,to-from);
     Console.WriteLine("PHASE_RESULT "+JsonSerializer.Serialize(new{phase=state==0?"tv_only":state==1?"double_talk":"tv_recovery",cueElapsedMs=cueTimes[state],scoredSeconds=(to-from)/16000.0,beforeRms=raw,afterRms=clean,referenceRms=EchoDsp.Rms(ref16,ri+from,to-from),reductionDb=20*Math.Log10(Math.Max(raw,1e-9)/Math.Max(clean,1e-9)),rawOutputCorrelation=EchoDsp.Correlation(microphone,mi,output,from,to-from)}));
    }
   }
   if(guided&&Environment.GetEnvironmentVariable("HT_ASSIST_URL")!=null){
    int begin=Math.Max(0,(int)(cueTimes[1]*16)-mi),end=Math.Min(length,(int)(cueTimes[2]*16)-mi);
    if(end-begin<16000*7)throw new Exception("speech interval too short");
    AssistUpload.Send(microphone,mi+begin,output,begin,end-begin);
   }
   // On-device wake test: keep the aligned raw and echo-cancelled tracks as temporary files on the TV only;
   // the packaged wake word app scores them and the host deletes them. Nothing is uploaded.
   var wakeDir=Environment.GetEnvironmentVariable("HT_WAKE_PCM_DIR");
   if(guided&&wakeDir!=null){
    if(wakeDir!="/home/owner/share/tmp/sdk_tools")throw new Exception("wake PCM directory not allowed");
    foreach(var (name,data,offset) in new[]{("ht-wake-mic-raw.pcm",microphone,mi),("ht-wake-mic-aec.pcm",output,0)}){
     var bytes=new byte[length*2];Buffer.BlockCopy(data,offset*2,bytes,0,bytes.Length);var path=Path.Combine(wakeDir,name);File.WriteAllBytes(path,bytes);Check(chmod(path,0x1a4),"chmod");
    }
    Console.WriteLine("WAKE_PCM_WRITTEN seconds="+(length/16000.0).ToString(CultureInfo.InvariantCulture)+" speech_from_s="+((cueTimes[1]-mi/16.0)/1000).ToString("0.00",CultureInfo.InvariantCulture)+" speech_to_s="+((cueTimes[2]-mi/16.0)/1000).ToString("0.00",CultureInfo.InvariantCulture));
   }
   Console.WriteLine("RESULT "+JsonSerializer.Serialize(new{microphoneFrames=nm,referenceFrames=nr,microphoneSeconds=nm/16000.0,referenceSeconds=nr/48000.0,frameDurationDifferenceMs=(nm/16000.0-nr/48000.0)*1000,referenceSilent,earlyLagMs=referenceSilent?(double?)null:early.lag*.5,earlyCorrelation=early.correlation,lateLagMs=referenceSilent?(double?)null:late.lag*.5,lateCorrelation=late.correlation,alignedShiftMs=shift/16.0,scoredSeconds=3,beforeRms=before,afterRms=after,referenceRms=refRms,reductionDb=20*Math.Log10(Math.Max(before,1e-9)/Math.Max(after,1e-9)),outputNonSilent=after>1,rawOutputCorrelation=EchoDsp.Correlation(microphone,mi,output,score,length-score),processingMs=compute.Elapsed.TotalMilliseconds}));return 0;
  }catch(Exception e){Console.WriteLine("ERROR "+e.GetType().Name+" "+e.Message);return 1;}
  finally{if(mic!=IntPtr.Zero)snd_pcm_close(mic);if(reference!=IntPtr.Zero)snd_pcm_close(reference);if(changed)Console.WriteLine("RESTORE_GROUP "+setegid(original));}
 }
}
