using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
// Live mode: microphone and digital TV reference block-wise, speex AEC every 10 ms, and the echo-cancelled
// 16 kHz mono track appended to a temporary file that the packaged wake word app reads while it grows.
// Overlay cues stay coupled to the capture clock: 8 s quiet (delay calibration), 20 s speak, 4 s quiet.
static class LivePlan {
 public const int CalibrationMs=8000;
 // Speech phase length from HT_LIVE_SPEAK_SECONDS (10-120 s, default 20) for longer false-alarm runs.
 public static readonly int SpeakMs=SpeakSeconds(Environment.GetEnvironmentVariable("HT_LIVE_SPEAK_SECONDS"))*1000,DurationMs=CalibrationMs+SpeakMs+4000;
 static int SpeakSeconds(string v){if(string.IsNullOrEmpty(v))return 20;if(!int.TryParse(v,out var s)||s<10||s>120)throw new Exception("live speak seconds not allowed");return s;}
 public const string OutputPath="/home/owner/share/tmp/sdk_tools/ht-wake-live.pcm";
 // Written by the wake word app (one line "<audio_s> <score>" per hit); polled here to show the overlay banner.
 public const string HitsPath="/home/owner/share/tmp/sdk_tools/ht-wake-live-hits.txt";
 public static int Phase(int elapsedMs)=>elapsedMs<CalibrationMs?0:elapsedMs<CalibrationMs+SpeakMs?1:elapsedMs<DurationMs?2:3;
 public static void SelfTest(){
  if(SpeakMs==20000&&(Phase(0)!=0||Phase(7999)!=0||Phase(8000)!=1||Phase(27999)!=1||Phase(28000)!=2||Phase(31999)!=2||Phase(32000)!=3))throw new Exception("live cue boundaries");
  if(SpeakSeconds("120")!=120)throw new Exception("live speak seconds");foreach(var bad in new[]{"9","121","x"}){try{SpeakSeconds(bad);throw new InvalidOperationException();}catch(InvalidOperationException){throw new Exception("accepted "+bad);}catch(Exception){}}
  // Alignment queue: a reference that leads by 100 ms must be delayed by the same amount.
  var q=new SampleQueue();q.Add(new short[]{1,2,3,4},4);q.Drop(2);var o=new short[2];if(!q.Take(o)||o[0]!=3||o[1]!=4||q.Count!=0)throw new Exception("sample queue");
  // Reader: data from both devices, then EAGAIN, then an overrun on the reference must be reported, not hidden.
  int calls=0;var r=new AlsaReader((IntPtr)1,(IntPtr)2,Stopwatch.StartNew(),(dev,buf,frames)=>{calls++;if(calls<=2){buf[0]=7;return 480;}if(calls<=4)return -11;return dev==(IntPtr)2?-32:-11;});
  r.Start();for(int i=0;i<100&&r.ErrorSource<0;i++)Thread.Sleep(10);r.Stop();
  if(r.ErrorSource!=1||r.ErrorCode!=-32||r.Items.Count<2||!r.Items.TryDequeue(out var first)||first.frames!=480||first.data[0]!=7)throw new Exception("alsa reader");
  int calls2=0;var r2=new AlsaReader((IntPtr)1,(IntPtr)2,Stopwatch.StartNew(),(dev,buf,frames)=>{calls2++;if(calls2==3)return -32;return calls2<8?160:-11;}){Recover=()=>true};
  r2.Start();Thread.Sleep(200);r2.Stop();bool marker=false;foreach(var it in r2.Items)if(it.source<0)marker=true;
  if(r2.ErrorSource>=0||r2.Recoveries!=1||!marker)throw new Exception("alsa reader recovery");
  Console.WriteLine("PASS live cue boundaries: quiet 0-8s, speak 8-28s, quiet 28-32s; sample queue; reader thread with recovery");
 }
}
// Dedicated ALSA reader: only snd_pcm_readi into a bounded queue, so delays in processing (AEC, file writes,
// overlay, network) can no longer overrun the devices. Reports its own pauses with GC counts: a pause here means
// the whole process was not scheduled (GC or CPU), a pause only in processing means our own work.
sealed class AlsaReader {
 public readonly ConcurrentQueue<(int source,short[] data,int frames)> Items=new ConcurrentQueue<(int,short[],int)>();
 public volatile int ErrorSource=-1;public int ErrorCode;public long ErrorAtMs;volatile bool stop;
 readonly IntPtr[] devices;readonly Stopwatch clock;readonly Func<IntPtr,short[],int,int> read;Thread thread;
 // Optional (service mode): restart both devices together after an overrun instead of failing; a (-1,null,0)
 // item tells the processing to resynchronise. Live/guided tests keep failing so their results stay clean.
 public Func<bool> Recover;public int Recoveries;
 // Signalled after new audio was queued, so the processing can wait instead of polling.
 public readonly AutoResetEvent DataReady=new AutoResetEvent(false);
 public AlsaReader(IntPtr mic,IntPtr reference,Stopwatch clock,Func<IntPtr,short[],int,int> read){devices=new[]{mic,reference};this.clock=clock;this.read=read;}
 public void Start(){thread=new Thread(Run){IsBackground=true,Priority=ThreadPriority.Highest,Name="alsa-reader"};thread.Start();}
 public void Stop(){stop=true;thread?.Join(1000);}
 void Run(){
  var buffer=new short[4800*2];long lastPass=clock.ElapsedMilliseconds;
  while(!stop){
   long now=clock.ElapsedMilliseconds;
   if(now-lastPass>150)Console.WriteLine("READER_STALL ms="+(now-lastPass)+" at_ms="+now+" gc="+GC.CollectionCount(0)+"/"+GC.CollectionCount(1)+"/"+GC.CollectionCount(2));
   lastPass=now;bool got=false;
   for(int source=0;source<2&&!stop;source++)
    for(int reads=0;reads<20;reads++){
     int n=read(devices[source],buffer,4800);
     if(n>0){var copy=new short[n*2];Array.Copy(buffer,copy,n*2);Items.Enqueue((source,copy,n));got=true;}
     else if(n==-11||n==0)break;
     else if(Recover!=null&&Recover()){Recoveries++;Items.Enqueue((-1,null,0));Console.WriteLine("READER_RECOVERED source="+source+" code="+n+" at_ms="+clock.ElapsedMilliseconds+" count="+Recoveries);break;}
     else{ErrorCode=n;ErrorAtMs=clock.ElapsedMilliseconds;ErrorSource=source;return;}
    }
   // About 10 s of audio: if processing is that far behind, stop instead of growing without bound.
   if(Items.Count>400){ErrorCode=-1000;ErrorAtMs=clock.ElapsedMilliseconds;ErrorSource=2;return;}
   // 10 ms between passes keeps the wakeups and empty non-blocking reads low (each costs a system call per
   // device); the smallest ALSA buffer (reference, about 170 ms) still has ample headroom.
   if(got)DataReady.Set();else Thread.Sleep(10);
  }
 }
}
sealed class SampleQueue {
 short[] data=new short[16000*12];int head,count;
 public int Count=>count;
 public void Add(short[] x,int n){if(count+n>data.Length)throw new Exception("live queue bound");for(int i=0;i<n;i++)data[(head+count+i)%data.Length]=x[i];count+=n;}
 public void Drop(int n){n=Math.Min(n,count);head=(head+n)%data.Length;count-=n;}
 public bool Take(short[] o){if(count<o.Length)return false;for(int i=0;i<o.Length;i++)o[i]=data[(head+i)%data.Length];Drop(o.Length);return true;}
}
partial class EchoProbe {
 // Listening -> thinking -> answering (with ducking) or error, shown with the overlay symbol. One request per run.
 static System.Threading.Tasks.Task StartAssistant(HaAssistant assistant){
  assistant.BeginSpeech();GuidedOverlay.ShowState(AssistantIcon.State.Listening);Console.WriteLine("ASSISTANT_LISTENING");
  return System.Threading.Tasks.Task.Run(async()=>{
   try{
    using var cancel=new System.Threading.CancellationTokenSource(40000);var clock=Stopwatch.StartNew();
    var r=await assistant.Run(()=>GuidedOverlay.ShowState(AssistantIcon.State.Thinking),cancel.Token);
    Console.WriteLine("ASSISTANT_RESULT text_chars="+(r.Text??"").Length+" answer_chars="+(r.Speech??"").Length+" ms="+clock.ElapsedMilliseconds);
    Console.WriteLine("HA_TEXT "+r.Text);Console.WriteLine("HA_ANSWER "+r.Speech);Console.Out.Flush();
    if(r.Pcm!=null){GuidedOverlay.ShowState(AssistantIcon.State.Answering);AnswerAudio.Play(r.Pcm,true);Console.WriteLine("ASSISTANT_SPOKEN ms="+clock.ElapsedMilliseconds);}
    GuidedOverlay.ShowState(AssistantIcon.State.Hidden);
   }catch(Exception e){assistant.Finish();Console.WriteLine("ASSISTANT_ERROR "+e.GetType().Name+" "+e.Message);GuidedOverlay.ShowState(AssistantIcon.State.Error);Thread.Sleep(3000);GuidedOverlay.ShowState(AssistantIcon.State.Hidden);}
  });
 }
 static System.Threading.Tasks.Task StartUpload(short[] raw,short[] clean,int count){
  Console.WriteLine("HANDOFF_UPLOAD seconds="+(count/16000.0).ToString("0.0",CultureInfo.InvariantCulture));
  return System.Threading.Tasks.Task.Run(()=>{try{AssistUpload.Send(raw,0,clean,0,count);}catch(Exception e){Console.WriteLine("HANDOFF_ERROR "+e.GetType().Name);}finally{Array.Clear(raw,0,raw.Length);Array.Clear(clean,0,clean.Length);}});
 }
 static int Live(Action<int> cue){
  uint original=getegid();bool changed=false;IntPtr mic=IntPtr.Zero,reference=IntPtr.Zero;FileStream output=null;
  try{
   // 1 s ALSA buffers: the one-time delay estimate after calibration must not overrun the reference (EPIPE).
   OpenDevices(ref mic,ref reference,ref changed,1000000);
   if(File.Exists(LivePlan.HitsPath))File.Delete(LivePlan.HitsPath);int shownHits=0;long lastHitPoll=0;
   // Optional hand-off after the first hit: the next 8 s (raw and AEC, RAM only) go once to the approved test
   // receiver (HT_ASSIST_URL), on a background task so the capture loop never blocks.
   bool handoff=Environment.GetEnvironmentVariable("HT_ASSIST_URL")!=null,collecting=false;int collected=0;
   short[] handRaw=handoff?new short[16000*8]:null,handClean=handoff?new short[16000*8]:null;System.Threading.Tasks.Task upload=null;
   // Direct Home Assistant request after the first hit when the helper setup page stored a token and pipeline.
   HaAssistant assistant=null;System.Threading.Tasks.Task assistantTask=null;
   if(!handoff){try{assistant=HaAssistant.TryLoad();if(assistant!=null){var pc=Stopwatch.StartNew();assistant.Prepare();Console.WriteLine("ASSISTANT_PREPARED ms="+pc.ElapsedMilliseconds);}}catch(Exception e){Console.WriteLine("ASSISTANT_PREPARE_ERROR "+e.GetType().Name+" "+e.Message);assistant=null;GuidedOverlay.ShowState(AssistantIcon.State.Error);}}
   Console.WriteLine("ASSISTANT_CONFIGURED "+(assistant!=null));
   output=new FileStream(LivePlan.OutputPath,FileMode.Create,FileAccess.Write,FileShare.Read);Check(chmod(LivePlan.OutputPath,0x1a4),"chmod");
   var micQ=new SampleQueue();var refQ=new SampleQueue();var calibMic=new List<short>();var calibRef=new List<short>();
   using var resampler=new EchoDsp.StreamResampler(48000,16000);using var echo=new EchoDsp.Canceller();
   var a=new short[160];var b=new short[160];var c=new short[160];var bytes=new byte[320];bool aligned=false;long written=0,lastFlush=0,totalMic=0,totalRef=0,trackStartMs=0;int phase=0;System.Threading.Tasks.Task<(int shift,double lag,double correlation)> alignTask=null;
   cue(0);Check(snd_pcm_start(reference),"start reference");Check(snd_pcm_start(mic),"start microphone");Console.WriteLine("LIVE_STARTED duration_s="+LivePlan.DurationMs/1000+" speak_s="+LivePlan.SpeakMs/1000);Console.Out.Flush();
   var clock=Stopwatch.StartNew();
   var reader=new AlsaReader(mic,reference,clock,(dev,buf,frames)=>(int)snd_pcm_readi(dev,buf,(UIntPtr)frames).ToInt64());reader.Start();
   try{
   long lastPass=0;bool stopEarly=false;
   while(clock.ElapsedMilliseconds<LivePlan.DurationMs&&!stopEarly){
    long passStart=clock.ElapsedMilliseconds;if(passStart-lastPass>250&&lastPass>0)Console.WriteLine("LOOP_STALL ms="+(passStart-lastPass)+" at_ms="+passStart);lastPass=passStart;
    // Non-blocking overlay change: waiting for the EFL main loop stalled processing by up to 1 s.
    int next=LivePlan.Phase((int)clock.ElapsedMilliseconds);if(next!=phase&&next<3){GuidedOverlay.Post(next);phase=next;Console.WriteLine("CUE "+phase+" elapsed_ms="+clock.ElapsedMilliseconds);}
    bool received=false;
    for(int items=0;items<40&&reader.Items.TryDequeue(out var item);items++){
     int n=item.frames;var mono=EchoDsp.Mono(item.data,n);received=true;
     if(item.source==0){micQ.Add(mono,n);totalMic+=n;if(calibMic!=null)calibMic.AddRange(mono);}
     else{var r16=resampler.Process(mono,n);refQ.Add(r16,r16.Length);totalRef+=r16.Length;if(calibRef!=null)calibRef.AddRange(r16);}
    }
    if(reader.ErrorSource>=0&&reader.Items.IsEmpty){
     // After a hit the request is already running: end the capture early but still deliver the answer.
     if(assistantTask!=null){Console.WriteLine("CAPTURE_STOPPED_EARLY source="+reader.ErrorSource+" code="+reader.ErrorCode+" at_ms="+reader.ErrorAtMs);stopEarly=true;}
     else throw new Exception("PCM discontinuity "+reader.ErrorSource+" "+reader.ErrorCode+" at_ms="+reader.ErrorAtMs);
    }
    // After calibration, estimate the delay once on a background thread so the read loop never stalls
    // (a ~0.2 s pause overran the reference even with 1 s requested buffers). Apply it when ready, using
    // the totals received so far: both streams start at capture start, the queues hold the newest samples.
    if(!aligned&&phase>=1&&alignTask==null){
     var cm=calibMic.ToArray();var cr=calibRef.ToArray();calibMic=null;calibRef=null;
     alignTask=System.Threading.Tasks.Task.Run(()=>{
      bool silent=EchoDsp.Rms(cr,0,cr.Length)==0;if(silent)return (shift:0,lag:-1.0,correlation:0.0);
      var d=EchoDsp.Delay(EchoDsp.Resample(cm,16000,2000),EchoDsp.Resample(cr,16000,2000),1200,6000,1000);return (shift:d.lag*8-320,lag:d.lag*.5,correlation:d.correlation);
     });
    }
    if(!aligned&&alignTask!=null&&alignTask.IsCompleted){
     var r=alignTask.Result;long lead=micQ.Count-refQ.Count+r.shift+(totalRef-totalMic);if(lead>0)micQ.Drop((int)lead);else refQ.Drop((int)-lead);
     // Drop the aligned backlog (up to ~3 s) from both queues so the track starts close to real time.
     int backlog=Math.Max(0,Math.Min(micQ.Count,refQ.Count)-160);micQ.Drop(backlog);refQ.Drop(backlog);trackStartMs=clock.ElapsedMilliseconds;
     aligned=true;Console.WriteLine("LIVE_ALIGNED track_start_ms="+trackStartMs+" lag_ms="+(r.lag<0?"none":r.lag.ToString(CultureInfo.InvariantCulture))+" correlation="+r.correlation.ToString("0.00",CultureInfo.InvariantCulture)+" at_ms="+clock.ElapsedMilliseconds);
    }
    if(aligned)while(micQ.Count>=160&&refQ.Count>=160){
     micQ.Take(a);refQ.Take(b);echo.Run(a,b,c);Buffer.BlockCopy(c,0,bytes,0,320);output.Write(bytes,0,320);written+=160;assistant?.Feed(c);
     if(collecting){Array.Copy(a,0,handRaw,collected,160);Array.Copy(c,0,handClean,collected,160);collected+=160;
      if(collected==handRaw.Length){collecting=false;upload=StartUpload(handRaw,handClean,collected);}}
    }
    if(aligned&&clock.ElapsedMilliseconds-lastFlush>=80){output.Flush();lastFlush=clock.ElapsedMilliseconds;}
    if(!aligned){if(micQ.Count>16000*3)micQ.Drop(micQ.Count-16000*3);if(refQ.Count>16000*3)refQ.Drop(refQ.Count-16000*3);}
    if(clock.ElapsedMilliseconds-lastHitPoll>=100){
     lastHitPoll=clock.ElapsedMilliseconds;
     try{
      if(File.Exists(LivePlan.HitsPath)){
       var lines=File.ReadAllLines(LivePlan.HitsPath);
       for(;shownHits<lines.Length&&shownHits<50;shownHits++){
        var parts=lines[shownHits].Split(' ');if(parts.Length!=2)continue;
        bool listen=handoff&&!collecting&&upload==null&&collected==0;if(listen){collecting=true;Console.WriteLine("HANDOFF_COLLECTING seconds=8");}
        if(assistant!=null&&assistantTask==null){listen=true;assistantTask=StartAssistant(assistant);}
        GuidedOverlay.ShowHit(parts[1],listen);Console.WriteLine("OVERLAY_HIT audio_s="+parts[0]+" score="+parts[1]+" at_ms="+clock.ElapsedMilliseconds);
       }
      }
     }catch(Exception e){Console.WriteLine("HITFILE_ERROR "+e.GetType().Name);lastHitPoll=long.MaxValue/2;}
    }
    if(!received)reader.DataReady.WaitOne(20);
   }
   }finally{reader.Stop();}
   cue(3);
   if(collecting){collecting=false;if(collected>=16000*7)upload=StartUpload(handRaw,handClean,collected);else Console.WriteLine("HANDOFF_SKIPPED collected_s="+(collected/16000.0).ToString("0.0",CultureInfo.InvariantCulture));}
   snd_pcm_close(mic);mic=IntPtr.Zero;snd_pcm_close(reference);reference=IntPtr.Zero;Check(setegid(original),"restore group");changed=false;
   if(upload!=null&&!upload.Wait(15000))Console.WriteLine("HANDOFF_TIMEOUT");
   assistant?.Finish();if(assistantTask!=null&&!assistantTask.Wait(45000))Console.WriteLine("ASSISTANT_TIMEOUT");
   Console.WriteLine("LIVE_CLOSED group_restored=True written_s="+(written/16000.0).ToString("0.00",CultureInfo.InvariantCulture));return 0;
  }catch(Exception e){Console.WriteLine("ERROR "+e.GetType().Name+" "+e.Message);return 1;}
  finally{output?.Dispose();if(mic!=IntPtr.Zero)snd_pcm_close(mic);if(reference!=IntPtr.Zero)snd_pcm_close(reference);if(changed)setegid(original);}
 }
}
