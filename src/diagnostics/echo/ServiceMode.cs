using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
// Voice service of the hack-my-tizen plugin "voice" (started and supervised by the server): microphone and digital
// TV reference stay open, AEC runs every 10 ms and the echo-cancelled 16 kHz track streams through a FIFO to the wake
// word app, which reports hits in a small file. Each hit opens one request to Home Assistant; answers are played with
// the running app ducked as set in the plugin's settings. The assistant symbol is drawn by the server's overlay core.
static class ServicePaths {
 public const string Stage="/home/owner/share/tmp/sdk_tools/";
 public const string Stream=Stage+"ht-wake-stream",Hits=Stage+"ht-wake-live-hits.txt";
 // Answer settings: written by the voice plugin from the server's settings.
 public static string Settings=>VoicePlugin.SettingsFile;
 // On-device diagnosis: on request the last 30 s of three tracks are written for the wake word app to score;
 // the app deletes them right away and reports scores only. No audio leaves the TV.
 public const string DiagRequest=Stage+"ht-voice-diag.request",DiagForApp=Stage+"ht-wake-diag.request",DiagAuto=Stage+"ht-voice-diag.auto";
 public const string Status="/tmp/hypertizen-voice-status.json",Stop="/tmp/hypertizen-voice.stop";
 // Also in sdk_tools: the wake word app may not see the service's /tmp.
 public const string SharedStop=Stage+"ht-voice.stop";
 // Exists while our answer plays (and its echo tail): the wake word app then uses a lower threshold.
 public const string Answering=Stage+"ht-wake-answering";
}
// Duck settings from the setup page; read for every answer so changes apply without a restart.
static class VoiceSettings {
 public static (bool duck,double ratio,double volume) Read(){
  try{
   using var doc=JsonDocument.Parse(File.ReadAllText(ServicePaths.Settings));var r=doc.RootElement;
   bool duck=!r.TryGetProperty("duck",out var d)||d.GetBoolean();double ratio=r.TryGetProperty("duck_ratio",out var q)?q.GetDouble():0.3;
   if(ratio<0.05||ratio>0.9)ratio=0.3;
   // Answer loudness (software gain), default 75 %.
   double volume=r.TryGetProperty("answer_volume",out var v)?v.GetDouble():0.75;if(volume<0.2||volume>1)volume=0.75;
   return (duck,ratio,volume);
  }catch(Exception){return (true,0.3,0.75);}
 }
 // Follow-up listening after an answer: "auto" when the agent asks back, "always" after every answer, "off".
 public static string FollowUp(){
  try{using var doc=JsonDocument.Parse(File.ReadAllText(ServicePaths.Settings));if(doc.RootElement.TryGetProperty("follow_up",out var f)){var v=f.GetString();if(v=="auto"||v=="always"||v=="off")return v;}}catch(Exception){}
  return "auto";
 }
}
// Writes 80 ms blocks to the FIFO on its own thread. Opening blocks until the reader (wake word app) is there;
// while nobody reads, the oldest blocks are dropped so the capture never waits.
sealed class FifoWriter {
 [DllImport("libc.so.6",SetLastError=true)] static extern int mkfifo(string path,uint mode);
 [DllImport("libc.so.6",SetLastError=true)] static extern int chmod(string path,uint mode);
 readonly BlockingCollection<byte[]> queue=new BlockingCollection<byte[]>(25);public long Dropped,Written;public volatile bool Connected;
 public FifoWriter(){
  // Recreate the FIFO on every service start; the wake word app is (re)started afterwards and opens it again.
  if(File.Exists(ServicePaths.Stream))File.Delete(ServicePaths.Stream);
  if(mkfifo(ServicePaths.Stream,0x1a4)!=0)throw new Exception("mkfifo "+Marshal.GetLastWin32Error());
  chmod(ServicePaths.Stream,0x1a4);
  new Thread(Run){IsBackground=true,Name="fifo-writer"}.Start();
 }
 public void Add(byte[] block){if(!queue.TryAdd(block)){queue.TryTake(out _);queue.TryAdd(block);Dropped++;}}
 void Run(){
  while(true){
   try{
    using var fifo=new FileStream(ServicePaths.Stream,FileMode.Open,FileAccess.Write,FileShare.ReadWrite,4096);Connected=true;Console.WriteLine("FIFO_READER_CONNECTED");Console.Out.Flush();
    while(queue.TryTake(out var _)){}
    foreach(var block in queue.GetConsumingEnumerable()){fifo.Write(block,0,block.Length);fifo.Flush();Written++;}
   }catch(IOException){if(Connected)Console.WriteLine("FIFO_READER_GONE");Connected=false;Thread.Sleep(500);}
  }
 }
}
partial class EchoProbe {
 // Host simulation of barge-in: mic = played answer (delayed, attenuated, with a short echo tail) + user speech;
 // writes the raw mic and the output of the own-playback AEC stage for wake word scoring.
 static int BargeSimulation(string playedPath,string userPath,string outDir){
  short[] Load(string f){var b=File.ReadAllBytes(f);var x=new short[b.Length/2];Buffer.BlockCopy(b,0,x,0,x.Length*2);return x;}
  var played=Load(playedPath);var user=Load(userPath);int delay=3200,at=16000*3;int n=Math.Max(played.Length+delay,at+user.Length)+16000;n-=n%160;
  var mic=new short[n];var playRef=new short[n];Array.Copy(played,playRef,played.Length);
  for(int i=0;i<n;i++){double v=0;if(i-delay>=0&&i-delay<played.Length)v+=0.8*played[i-delay];if(i-delay-1600>=0&&i-delay-1600<played.Length)v+=0.25*played[i-delay-1600];if(i-at>=0&&i-at<user.Length)v+=0.6*user[i-at];mic[i]=(short)Math.Max(-32768,Math.Min(32767,v));}
  var output=new short[n];var a=new short[160];var b=new short[160];var c=new short[160];
  using(var echo=new EchoDsp.Canceller())for(int i=0;i<n;i+=160){Array.Copy(mic,i,a,0,160);Array.Copy(playRef,i,b,0,160);echo.Run(a,b,c);Array.Copy(c,0,output,i,160);}
  void Save(string name,short[] x){var bytes=new byte[x.Length*2];Buffer.BlockCopy(x,0,bytes,0,bytes.Length);File.WriteAllBytes(Path.Combine(outDir,name),bytes);}
  Save("barge-mic.pcm",mic);Save("barge-aec.pcm",output);
  Console.WriteLine("BARGE_SIM mic_rms="+EchoDsp.Rms(mic,0,n).ToString("0")+" aec_rms="+EchoDsp.Rms(output,0,n).ToString("0")+" user_at_s=3.0");
  return 0;
 }
 static void chmodFile(string path){chmod(path,0x1a4);}
 static void SetAnswering(bool on){try{if(on){File.WriteAllText(ServicePaths.Answering,"1");chmodFile(ServicePaths.Answering);}else File.Delete(ServicePaths.Answering);}catch(Exception){}}
 static int Service(Action<int> cue){
  uint original=getegid();bool changed=false;IntPtr mic=IntPtr.Zero,reference=IntPtr.Zero;var started=DateTime.UtcNow;
  long hits=0,requests=0,failures=0;string lastError="";double lagMs=-1;bool aligned=false;AlsaReader readerRef=null;
  void WriteStatus(bool running){
   try{File.WriteAllText(ServicePaths.Status+".tmp",JsonSerializer.Serialize(new{running,pid=Process.GetCurrentProcess().Id,startedUtc=started.ToString("o"),aligned,lagMs,hits,requests,failures,lastError,overruns=readerRef?.Recoveries??0}));File.Move(ServicePaths.Status+".tmp",ServicePaths.Status,true);}catch(Exception){}
  }
  try{
   try{File.Delete(ServicePaths.Stop);File.Delete(ServicePaths.SharedStop);}catch(Exception){}
   OpenDevices(ref mic,ref reference,ref changed,1000000);
   HaAssistant assistant=null;
   // A failed preparation (e.g. Home Assistant not yet reachable after boot) is retried on the next hit.
   try{assistant=VoicePlugin.Prepare();VoicePlugin.Start();}catch(Exception e){lastError="assistant config: "+e.Message;Console.WriteLine("ASSISTANT_CONFIG_ERROR "+e.Message);}
   try{assistant?.Prepare();if(assistant!=null)Console.WriteLine("ASSISTANT_PREPARED");}catch(Exception e){lastError="assistant: "+e.Message;Console.WriteLine("ASSISTANT_PREPARE_ERROR "+e.Message);}
   var fifo=new FifoWriter();if(File.Exists(ServicePaths.Hits))File.Delete(ServicePaths.Hits);
   var micQ=new SampleQueue();var refQ=new SampleQueue();var calibMic=new System.Collections.Generic.List<short>();var calibRef=new System.Collections.Generic.List<short>();
   // Lower load for continuous operation: resampler quality 3 is enough for an AEC reference, and the TV stage
   // needs only a 300 ms tail because the delay is compensated by the alignment.
   using var resampler=new EchoDsp.StreamResampler(48000,16000,3);using var echo=new EchoDsp.Canceller(4800);
   // Second stage: removes our own answer using the exact played samples as reference (barge-in), whatever path
   // the TV uses for it. Runs continuously; with no answer playing its reference is silence.
   using var echoOwn=new EchoDsp.Canceller();AnswerAudio.PublishReference=true;var playQ=new SampleQueue();var p=new short[160];var c2=new short[160];
   double sMic=0,sRef=0,sOut=0,sOwn=0,sPlay=0;int levelBlocks=0,ownTail=0;bool answeringFlag=false;SetAnswering(false);
   const int DiagSamples=16000*60;var ringMic=new short[DiagSamples];var ringTv=new short[DiagSamples];var ringOwn=new short[DiagSamples];int ringAt=0;long lastDiagPoll=0;
   var a=new short[160];var b=new short[160];var c=new short[160];var block=new byte[2560];int blockFill=0;long totalMic=0,totalRef=0,lastHitPoll=0,lastStatus=0;
   Task<(int shift,double lag,double correlation)> alignTask=null;Task assistantTask=null;CancellationTokenSource conversation=null;
   Check(snd_pcm_start(reference),"start reference");Check(snd_pcm_start(mic),"start microphone");
   foreach(var (name,dev) in new[]{("mic",mic),("reference",reference)})if(snd_pcm_get_params(dev,out var buf,out var period)==0)Console.WriteLine("ALSA_BUFFER "+name+" frames="+buf+" period="+period);
   var clock=Stopwatch.StartNew();var reader=new AlsaReader(mic,reference,clock,(dev,buf,frames)=>(int)snd_pcm_readi(dev,buf,(UIntPtr)frames).ToInt64());
   // Overruns happen when the TV is swapping heavily; restart both devices together and carry on.
   var micDev=mic;var refDev=reference;reader.Recover=()=>{snd_pcm_drop(micDev);snd_pcm_drop(refDev);return snd_pcm_prepare(micDev)==0&&snd_pcm_prepare(refDev)==0&&snd_pcm_start(refDev)==0&&snd_pcm_start(micDev)==0;};
   reader.Start();readerRef=reader;bool resynced=false;
   Console.WriteLine("SERVICE_STARTED assistant="+(assistant!=null));Console.Out.Flush();WriteStatus(true);
   try{
    while(!File.Exists(ServicePaths.Stop)&&!File.Exists(ServicePaths.SharedStop)&&!VoicePlugin.StopRequested){
     bool received=false;
     for(int items=0;items<40&&reader.Items.TryDequeue(out var item);items++){
      // Devices were restarted: drop queued audio and realign with the known delay once both have data again.
      if(item.source<0){micQ.Drop(micQ.Count);refQ.Drop(refQ.Count);totalMic=totalRef=0;blockFill=0;if(aligned){aligned=false;resynced=true;}Console.WriteLine("SERVICE_RESYNC count="+reader.Recoveries);continue;}
      int n=item.frames;var mono=EchoDsp.Mono(item.data,n);received=true;
      if(item.source==0){micQ.Add(mono,n);totalMic+=n;calibMic?.AddRange(mono);}
      else{var r16=resampler.Process(mono,n);refQ.Add(r16,r16.Length);totalRef+=r16.Length;calibRef?.AddRange(r16);}
     }
     if(reader.ErrorSource>=0&&reader.Items.IsEmpty)throw new Exception("PCM discontinuity "+reader.ErrorSource+" "+reader.ErrorCode+" at_ms="+reader.ErrorAtMs);
     // One-time delay estimate after 8 s; with a silent TV the measured default (~100 ms) is used.
     if(alignTask==null&&clock.ElapsedMilliseconds>8000){
      var cm=calibMic.ToArray();var cr=calibRef.ToArray();calibMic=null;calibRef=null;
      alignTask=Task.Run(()=>{
       if(EchoDsp.Rms(cr,0,cr.Length)<20)return (shift:100*16-320,lag:-1.0,correlation:0.0);
       var d=EchoDsp.Delay(EchoDsp.Resample(cm,16000,2000),EchoDsp.Resample(cr,16000,2000),1200,6000,1000);return (shift:d.lag*8-320,lag:d.lag*.5,correlation:d.correlation);
      });
     }
     if(!aligned&&alignTask!=null&&alignTask.IsCompleted&&(!resynced||micQ.Count>4000&&refQ.Count>4000)){
      var r=alignTask.Result;long lead=micQ.Count-refQ.Count+r.shift+(totalRef-totalMic);if(lead>0)micQ.Drop((int)lead);else refQ.Drop((int)-lead);
      int backlog=Math.Max(0,Math.Min(micQ.Count,refQ.Count)-160);micQ.Drop(backlog);refQ.Drop(backlog);
      aligned=true;lagMs=r.lag;Console.WriteLine("SERVICE_ALIGNED lag_ms="+(r.lag<0?"default":r.lag.ToString(CultureInfo.InvariantCulture))+" correlation="+r.correlation.ToString("0.00",CultureInfo.InvariantCulture));
     }
     if(aligned)while(micQ.Count>=160&&refQ.Count>=160){
      micQ.Take(a);refQ.Take(b);echo.Run(a,b,c);
      while(AnswerAudio.Played.TryDequeue(out var played))playQ.Add(played,played.Length);
      if(playQ.Count>16000)playQ.Drop(playQ.Count-16000);
      // The own-playback stage only runs while an answer plays and 1.5 s after it (echo tail); otherwise it is idle.
      bool ownActive=AnswerAudio.Playing||playQ.Count>0||ownTail>0;
      if(AnswerAudio.Playing||playQ.Count>0)ownTail=150;else if(ownTail>0)ownTail--;
      if(ownActive){if(!playQ.Take(p))Array.Clear(p,0,p.Length);echoOwn.Run(c,p,c2);}else Array.Copy(c,c2,160);
      if(ownActive!=answeringFlag){answeringFlag=ownActive;SetAnswering(ownActive);}
      assistant?.Feed(c2);
      Array.Copy(a,0,ringMic,ringAt,160);Array.Copy(c,0,ringTv,ringAt,160);Array.Copy(c2,0,ringOwn,ringAt,160);ringAt=(ringAt+160)%DiagSamples;
      Buffer.BlockCopy(c2,0,block,blockFill*2,320);blockFill+=160;if(blockFill==1280){fifo.Add((byte[])block.Clone());blockFill=0;}
      // Diagnostics while an answer plays: levels of microphone, TV reference, both AEC outputs and our playback.
      if(AnswerAudio.Playing){
       for(int i=0;i<160;i++){sMic+=a[i]*(double)a[i];sRef+=b[i]*(double)b[i];sOut+=c[i]*(double)c[i];sOwn+=c2[i]*(double)c2[i];sPlay+=p[i]*(double)p[i];}
       if(++levelBlocks==200){double n=200*160;Console.WriteLine("LEVELS mic="+Math.Sqrt(sMic/n).ToString("0")+" tv_ref="+Math.Sqrt(sRef/n).ToString("0")+" aec_tv="+Math.Sqrt(sOut/n).ToString("0")+" aec_own="+Math.Sqrt(sOwn/n).ToString("0")+" played="+Math.Sqrt(sPlay/n).ToString("0"));sMic=sRef=sOut=sOwn=sPlay=0;levelBlocks=0;}
      }
     }
     if(!aligned){if(micQ.Count>16000*3)micQ.Drop(micQ.Count-16000*3);if(refQ.Count>16000*3)refQ.Drop(refQ.Count-16000*3);}
     long now=clock.ElapsedMilliseconds;
     if(now-lastHitPoll>=100){
      lastHitPoll=now;
      try{
       if(File.Exists(ServicePaths.Hits)){
        // Take the file atomically; the app's next append creates a new one.
        var taking=ServicePaths.Hits+".taking";File.Move(ServicePaths.Hits,taking,true);var lines=File.ReadAllLines(taking);File.Delete(taking);
        foreach(var line in lines){
         var parts=line.Split(' ');if(parts.Length!=2)continue;hits++;
         // A hit during listening, thinking or an answer interrupts it ("Okay Nabu, stop" or a new question);
         // the echo canceller keeps our own answer out of the microphone signal.
         bool busy=assistantTask!=null&&!assistantTask.IsCompleted;
         Console.WriteLine((busy?"SERVICE_INTERRUPT":"SERVICE_HIT")+" score="+parts[1]);
         if(busy)conversation?.Cancel();
         if(assistant!=null){requests++;conversation=new CancellationTokenSource();assistantTask=Conversation(assistant,assistantTask,parts[1],conversation.Token,e=>{Interlocked.Increment(ref failures);lastError=e;});}
         else{GuidedOverlay.ShowState(AssistantIcon.State.Listening);Task.Delay(1500).ContinueWith(_=>GuidedOverlay.ShowState(AssistantIcon.State.Hidden));}
        }
       }
      }catch(Exception e){Console.WriteLine("HITFILE_ERROR "+e.GetType().Name);}
     }
     if(now-lastStatus>=2000){lastStatus=now;WriteStatus(true);}
     if(now-lastDiagPoll>=500){
      lastDiagPoll=now;
      if(File.Exists(ServicePaths.DiagRequest)){
       try{
        File.Delete(ServicePaths.DiagRequest);
        foreach(var (name,ring) in new[]{("mic",ringMic),("aectv",ringTv),("aecown",ringOwn)}){
         var bytes=new byte[DiagSamples*2];int first=(DiagSamples-ringAt)*2;Buffer.BlockCopy(ring,ringAt*2,bytes,0,first);Buffer.BlockCopy(ring,0,bytes,first,ringAt*2);
         var path=ServicePaths.Stage+"ht-diag-"+name+".pcm";File.WriteAllBytes(path,bytes);chmodFile(path);
        }
        File.WriteAllText(ServicePaths.DiagForApp,"score");chmodFile(ServicePaths.DiagForApp);Console.WriteLine("DIAG_WRITTEN seconds=60");
       }catch(Exception e){Console.WriteLine("DIAG_ERROR "+e.GetType().Name);}
      }
     }
     if(!received)reader.DataReady.WaitOne(20);
    }
    Console.WriteLine("SERVICE_STOP_REQUESTED");
   }finally{reader.Stop();}
   snd_pcm_close(mic);mic=IntPtr.Zero;snd_pcm_close(reference);reference=IntPtr.Zero;Check(setegid(original),"restore group");changed=false;
   assistant?.Finish();assistantTask?.Wait(30000);
   SetAnswering(false);WriteStatus(false);Console.WriteLine("SERVICE_CLOSED");return 0;
  }catch(Exception e){lastError=e.Message;Console.WriteLine("ERROR "+e.GetType().Name+" "+e.Message);SetAnswering(false);WriteStatus(false);return 1;}
  finally{if(mic!=IntPtr.Zero)snd_pcm_close(mic);if(reference!=IntPtr.Zero)snd_pcm_close(reference);if(changed)setegid(original);}
 }
 // One conversation after a hit: recognise speech (stop words end it locally), ask the agent with the previous
 // conversation id (kept 5 minutes), speak the answer (ducked as configured) and optionally listen for a
 // follow-up without the wake word. Cancelled by the next hit; a cancelled conversation leaves the symbol alone.
 static string conversationId;static DateTime conversationAt;
 static System.Collections.Generic.IEnumerable<byte[]> Prepend(byte[] first,System.Collections.Generic.IEnumerable<byte[]> rest){yield return first;foreach(var item in rest)yield return item;}
 static async Task Conversation(HaAssistant assistant,Task previous,string score,CancellationToken cancel,Action<string> failed){
  RequestTimings.Entry timing=null;
  if(previous!=null)await Task.WhenAny(previous,Task.Delay(3000));
  void Show(AssistantIcon.State s){if(!cancel.IsCancellationRequested)GuidedOverlay.ShowState(s);}
  try{
   for(int turn=0;turn<5&&!cancel.IsCancellationRequested;turn++){
    assistant.Reset();assistant.BeginSpeech();Show(AssistantIcon.State.Listening);
    if(!assistant.Prepared){await Task.Run(assistant.Prepare);Console.WriteLine("ASSISTANT_PREPARED late");}
    using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel);limit.CancelAfter(90000);var clock=Stopwatch.StartNew();
    timing=new RequestTimings.Entry{Turn=turn,Score=turn==0?score:"Folgefrage"};
    var text=await assistant.RecognizeAsync(()=>{timing.SpeechEnd=clock.ElapsedMilliseconds;Show(AssistantIcon.State.Thinking);},limit.Token);
    timing.Recognized=clock.ElapsedMilliseconds;timing.TextChars=text.Length;
    Console.WriteLine("SERVICE_TEXT chars="+text.Length+" turn="+turn);
    if(text.Length==0){Console.WriteLine("SERVICE_NO_SPEECH");RequestTimings.Add(timing,"nichts verstanden");Show(AssistantIcon.State.Hidden);return;}
    if(HaAssistant.IsStop(text)){Console.WriteLine("SERVICE_STOP_WORD");RequestTimings.Add(timing,"Stoppwort");VoicePlugin.HideDoorbell();Show(AssistantIcon.State.Hidden);return;}
    Show(AssistantIcon.State.Thinking);
    // Streamed answer: sentences go to TTS while the agent is still writing, the first part plays as soon as it is
    // rendered, later ones follow (one ducking for the whole answer).
    var texts=new BlockingCollection<string>();int textCount=0;
    var ask=assistant.AskAsync(text,(DateTime.UtcNow-conversationAt).TotalMinutes<5?conversationId:null,piece=>{if(textCount++==0){timing.FirstText=clock.ElapsedMilliseconds;Console.WriteLine("SERVICE_FIRST_TEXT ms="+clock.ElapsedMilliseconds);}texts.TryAdd(piece);},limit.Token);
    var asked=ask.ContinueWith(t=>{texts.CompleteAdding();timing.AgentDone=clock.ElapsedMilliseconds;if(t.IsCompletedSuccessfully)Console.WriteLine("SERVICE_RESULT answer_chars="+(t.Result.Speech??"").Length+" continue="+t.Result.Continue+" ms="+clock.ElapsedMilliseconds);},TaskScheduler.Default);
    {
     using var parts=new BlockingCollection<byte[]>(3);
     var producer=Task.Run(async()=>{try{foreach(var piece in texts.GetConsumingEnumerable(cancel)){var pcm=await assistant.SpeakAsync(piece,cancel);if(pcm!=null)parts.Add(pcm,cancel);}}finally{parts.CompleteAdding();}});
     byte[] first=null;try{first=parts.Take(cancel);}catch(InvalidOperationException){}
     if(first!=null&&!cancel.IsCancellationRequested){
      timing.FirstAudio=clock.ElapsedMilliseconds;Console.WriteLine("SERVICE_FIRST_AUDIO ms="+clock.ElapsedMilliseconds);
      var s=VoiceSettings.Read();Show(AssistantIcon.State.Answering);
      var played=Stopwatch.StartNew();await Task.Run(()=>AnswerAudio.PlayStream(Prepend(first,parts.GetConsumingEnumerable(cancel)),s.duck,s.ratio,cancel,s.volume));timing.PlayMs=played.ElapsedMilliseconds;conversationAt=DateTime.UtcNow;
      // Diagnosis switch set for a test: score the last 60 s once the answer has ended (no audio leaves the TV).
      if(File.Exists(ServicePaths.DiagAuto))try{File.WriteAllText(ServicePaths.DiagRequest,"auto");}catch(Exception){}
     }
     try{await producer;}catch(OperationCanceledException){}
    }
    await asked;var reply=await ask;timing.AnswerChars=(reply.Speech??"").Length;timing.ToolList=reply.Tools;timing.FirstDelta=reply.FirstDeltaMs<0?-1:timing.Recognized+reply.FirstDeltaMs;RequestTimings.Add(timing,cancel.IsCancellationRequested?"unterbrochen":"ok");timing=null;
    if(!string.IsNullOrEmpty(reply.ConversationId)){conversationId=reply.ConversationId;conversationAt=DateTime.UtcNow;}
    var mode=VoiceSettings.FollowUp();
    if(cancel.IsCancellationRequested||!(mode=="always"||mode=="auto"&&reply.Continue)){Show(AssistantIcon.State.Hidden);return;}
    Console.WriteLine("SERVICE_FOLLOW_UP mode="+mode);
   }
   Show(AssistantIcon.State.Hidden);
  }catch(OperationCanceledException)when(cancel.IsCancellationRequested){assistant.Finish();Console.WriteLine("SERVICE_CANCELLED");RequestTimings.Add(timing,"unterbrochen");}
  catch(Exception e){
   assistant.Finish();failed(e.Message);RequestTimings.Add(timing,"Fehler: "+e.Message);Console.WriteLine("SERVICE_REQUEST_ERROR "+e.GetType().Name+" "+e.Message);
   Show(AssistantIcon.State.Error);try{await Task.Delay(3000,cancel);}catch(OperationCanceledException){}Show(AssistantIcon.State.Hidden);
  }
 }
}
