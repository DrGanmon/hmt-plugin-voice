using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
// Streaming openWakeWord feature chain for exact 1280-sample (80 ms) chunks, mirroring openwakeword 0.6.0
// AudioFeatures._streaming_features and Model.predict. Buffers are bounded to what the chain reads.
partial class Program {
 [System.Runtime.InteropServices.DllImport(Lib)] static extern IntPtr TfLiteXNNPackDelegateCreate(IntPtr options);
 [System.Runtime.InteropServices.DllImport(Lib)] static extern void TfLiteXNNPackDelegateDelete(IntPtr d);
 [System.Runtime.InteropServices.DllImport(Lib)] static extern void TfLiteInterpreterOptionsAddDelegate(IntPtr o,IntPtr d);
 sealed class Net:IDisposable{
  IntPtr model,options,runner,xnnpack;int[] inputDims;
  public bool Xnnpack=>xnnpack!=IntPtr.Zero;
  // XNNPACK (when the runtime exports it) is attached explicitly; the C API does not apply it by default.
  // Not usable for the mel model: the delegate prepares at creation, before the input is resized.
  public Net(string path,bool useXnnpack=false){
   if(!File.Exists(path)||new FileInfo(path).Length>16*1024*1024)throw new Exception("model missing or too large");
   model=TfLiteModelCreateFromFile(path);if(model==IntPtr.Zero)throw new Exception("model load "+Path.GetFileName(path));
   options=TfLiteInterpreterOptionsCreate();TfLiteInterpreterOptionsSetNumThreads(options,1);
   if(useXnnpack){try{xnnpack=TfLiteXNNPackDelegateCreate(IntPtr.Zero);}catch(EntryPointNotFoundException){}if(xnnpack!=IntPtr.Zero)TfLiteInterpreterOptionsAddDelegate(options,xnnpack);}
   runner=TfLiteInterpreterCreate(model,options);if(runner==IntPtr.Zero)throw new Exception("interpreter create");
   // Tensors are allocated in Resize: the mel model has no usable default input shape.
  }
  // Input shape as stored in the model (before any resize), e.g. [1,16,96] for an openWakeWord classifier.
  public int[] ModelInputDims(){var t=TfLiteInterpreterGetInputTensor(runner,0);int n=TfLiteTensorNumDims(t);if(n<0||n>8)return new int[0];var d=new int[n];for(int i=0;i<n;i++)d[i]=TfLiteTensorDim(t,i);return d;}
  public void Resize(params int[] dims){
   if(inputDims!=null&&System.Linq.Enumerable.SequenceEqual(inputDims,dims))return;
   Check(TfLiteInterpreterResizeInputTensor(runner,0,dims,dims.Length),"resize");Check(TfLiteInterpreterAllocateTensors(runner),"allocate");inputDims=(int[])dims.Clone();outputShape=null;
  }
  // Input and output buffers are reused (12.5 calls per second in continuous operation, no garbage). The returned
  // array is only valid until the next Run of this network.
  float[] output=Array.Empty<float>();int[] outputShape;
  public float[] Run(float[] input,int count,out int[] shape){
   if(inputDims==null)throw new Exception("Resize before Run");
   var t=TfLiteInterpreterGetInputTensor(runner,0);if(TfLiteTensorType(t)!=1||Size(t)!=count*4||count>input.Length)throw new Exception("input type/size");
   Check(TfLiteTensorCopyFromBuffer(t,input,(UIntPtr)(count*4)),"copy input");
   Check(TfLiteInterpreterInvoke(runner),"invoke");
   var o=TfLiteInterpreterGetOutputTensor(runner,0);if(TfLiteTensorType(o)!=1)throw new Exception("output type");
   int bytes=Size(o);if(bytes%4!=0)throw new Exception("output size");
   if(output.Length!=bytes/4||outputShape==null){output=new float[bytes/4];outputShape=new int[TfLiteTensorNumDims(o)];for(int i=0;i<outputShape.Length;i++)outputShape[i]=TfLiteTensorDim(o,i);}
   Check(TfLiteTensorCopyToBuffer(o,output,(UIntPtr)bytes),"copy output");shape=outputShape;
   foreach(var v in output)if(float.IsNaN(v)||float.IsInfinity(v))throw new Exception("nonfinite output");
   return output;
  }
  public void Dispose(){if(runner!=IntPtr.Zero)TfLiteInterpreterDelete(runner);if(options!=IntPtr.Zero)TfLiteInterpreterOptionsDelete(options);if(model!=IntPtr.Zero)TfLiteModelDelete(model);if(xnnpack!=IntPtr.Zero)TfLiteXNNPackDelegateDelete(xnnpack);runner=options=model=xnnpack=IntPtr.Zero;}
 }
 sealed class WakeEngine:IDisposable{
  public const int Chunk=1280,MelBins=32,MelWindow=76,EmbeddingSize=96,ContextSamples=Chunk+3*160;
  readonly Net mel,embedding,classifier;readonly int featureFrames;
  readonly short[] raw=new short[ContextSamples];int rawCount;
  // Mel window (76 x 32) and feature history (16 x 96) as flat arrays shifted in place: no allocation per chunk.
  readonly float[] melInput=new float[ContextSamples],melWindow=new float[MelWindow*MelBins],context;
  public int Chunks{get;private set;}
  public int LastMelFrames{get;private set;}
  public double MelMs,EmbeddingMs,ClassifierMs;
  // wakeModel: file name in modelDirectory or an absolute path (uploaded model). featureFrames 0: taken from the
  // classifier's input shape [1,frames,96] (all bundled models use 16; own trainings may differ).
  public WakeEngine(string modelDirectory,string wakeModel,int featureFrames=0){
   mel=new Net(Path.Combine(modelDirectory,"melspectrogram.tflite"));embedding=new Net(Path.Combine(modelDirectory,"embedding_model.tflite"),true);
   classifier=new Net(Path.IsPathRooted(wakeModel)?wakeModel:Path.Combine(modelDirectory,wakeModel),true);
   if(featureFrames<=0){var d=classifier.ModelInputDims();featureFrames=d.Length==3&&d[2]==EmbeddingSize&&d[1]>=1&&d[1]<=64?d[1]:16;}
   this.featureFrames=featureFrames;classifier.Resize(1,featureFrames,EmbeddingSize);
   embedding.Resize(1,MelWindow,MelBins,1);
   // Reference starts the mel buffer with ones (76 x 32); its random initial feature history is replaced
   // by zeros here, so scores are only comparable once featureFrames own embeddings exist.
   Array.Fill(melWindow,1f);context=new float[featureFrames*EmbeddingSize];
  }
  public string Xnnpack=>"embedding="+(embedding.Xnnpack?"on":"off")+",classifier="+(classifier.Xnnpack?"on":"off");
  public float[] LastEmbedding{get{var r=new float[EmbeddingSize];Array.Copy(context,context.Length-EmbeddingSize,r,0,EmbeddingSize);return r;}}
  public float[][] LastMel(){var r=new float[LastMelFrames][];for(int i=0;i<LastMelFrames;i++){r[i]=new float[MelBins];Array.Copy(melWindow,(MelWindow-LastMelFrames+i)*MelBins,r[i],0,MelBins);}return r;}
  public float Process(short[] chunk){
   if(chunk.Length!=Chunk)throw new ArgumentException("chunk must be 1280 samples");
   // Keep the last 1760 samples: the reference feeds 1280 new samples plus 3 hops of context to the mel model.
   int keep=Math.Min(rawCount,ContextSamples-Chunk);Array.Copy(raw,rawCount-keep,raw,0,keep);Array.Copy(chunk,0,raw,keep,Chunk);rawCount=keep+Chunk;
   for(int i=0;i<rawCount;i++)melInput[i]=raw[i];
   var timer=Stopwatch.StartNew();mel.Resize(1,rawCount);var spec=mel.Run(melInput,rawCount,out var shape);MelMs+=timer.Elapsed.TotalMilliseconds;
   int frames=spec.Length/MelBins;if(frames*MelBins!=spec.Length||shape[shape.Length-1]!=MelBins)throw new Exception("mel shape");
   int fresh=Math.Min(frames,MelWindow),skip=frames-fresh;
   Array.Copy(melWindow,fresh*MelBins,melWindow,0,(MelWindow-fresh)*MelBins);
   for(int f=0;f<fresh;f++)for(int j=0;j<MelBins;j++)melWindow[(MelWindow-fresh+f)*MelBins+j]=spec[(skip+f)*MelBins+j]/10+2;
   LastMelFrames=fresh;
   timer.Restart();var emb=embedding.Run(melWindow,melWindow.Length,out _);EmbeddingMs+=timer.Elapsed.TotalMilliseconds;
   if(emb.Length!=EmbeddingSize)throw new Exception("embedding shape");
   Array.Copy(context,EmbeddingSize,context,0,context.Length-EmbeddingSize);Array.Copy(emb,0,context,context.Length-EmbeddingSize,EmbeddingSize);
   timer.Restart();var score=classifier.Run(context,context.Length,out _);ClassifierMs+=timer.Elapsed.TotalMilliseconds;
   if(score.Length!=1)throw new Exception("classifier shape");
   Chunks++;
   // Model.predict reports 0 until five predictions are buffered.
   return Chunks<=5?0:score[0];
  }
  public void Dispose(){mel.Dispose();embedding.Dispose();classifier.Dispose();}
 }
 // Level gate: the feature chain (mostly the embedding model) is skipped while the echo-cancelled signal is quiet.
 // The last History chunks stay in a ring; when sound returns they are replayed first, which rebuilds the mel
 // window (76 frames) and the 16 embeddings exactly as continuous processing would have, so the start of a word is
 // not lost. After History quiet chunks the chain pauses again. gate<=0 processes everything.
 sealed class WakeGate {
  public const int History=28;
  readonly short[][] ring=new short[History][];int head,count,quietRun=History;
  public long Seen,Processed;public double RmsSum,RmsMax;
  public WakeGate(){for(int i=0;i<History;i++)ring[i]=new short[WakeEngine.Chunk];}
  public float Process(WakeEngine engine,short[] chunk,double gate){
   Seen++;Array.Copy(chunk,ring[head],chunk.Length);head=(head+1)%History;if(count<History)count++;
   double sum=0;foreach(var v in chunk)sum+=v*(double)v;double rms=Math.Sqrt(sum/chunk.Length);RmsSum+=rms;RmsMax=Math.Max(RmsMax,rms);
   if(gate<=0||rms>=gate){
    if(quietRun>=History){float score=0;for(int i=0;i<count;i++){score=engine.Process(ring[(head-count+i+History)%History]);Processed++;}quietRun=0;return score;}
    quietRun=0;Processed++;return engine.Process(chunk);
   }
   if(quietRun<History){quietRun++;Processed++;return engine.Process(chunk);}
   return 0f;
  }
  public void ResetWindow(){Seen=Processed=0;RmsSum=RmsMax=0;}
 }
 // Offline check of the gate: same audio with and without gate, maximum score and share of processed chunks.
 static void GateTest(string pcmPath,double gate){
  var bytes=File.ReadAllBytes(pcmPath);var samples=new short[bytes.Length/2];Buffer.BlockCopy(bytes,0,samples,0,samples.Length*2);
  var ci=System.Globalization.CultureInfo.InvariantCulture;var chunk=new short[WakeEngine.Chunk];
  using var plain=new WakeEngine(ModelDirectory,"ok_nabu_v0.1.tflite");using var gated=new WakeEngine(ModelDirectory,"ok_nabu_v0.1.tflite");var g=new WakeGate();
  float maxPlain=0,maxGated=0,maxDiff=0;
  for(int start=0;start+WakeEngine.Chunk<=samples.Length;start+=WakeEngine.Chunk){Array.Copy(samples,start,chunk,0,chunk.Length);float a=plain.Process(chunk),b=g.Process(gated,chunk,gate);maxPlain=Math.Max(maxPlain,a);maxGated=Math.Max(maxGated,b);if(b>0)maxDiff=Math.Max(maxDiff,Math.Abs(a-b));}
  Console.WriteLine("GATE_TEST gate="+gate.ToString(ci)+" chunks="+g.Seen+" processed="+g.Processed+" share="+(100.0*g.Processed/Math.Max(1,g.Seen)).ToString("0.0",ci)+"% max_plain="+maxPlain.ToString("0.0000",ci)+" max_gated="+maxGated.ToString("0.0000",ci)+" max_diff_when_processed="+maxDiff.ToString("0.000000",ci));
 }
 // Streams the signal `passes` times and prints per-chunk check values (first pass) plus timing statistics.
 // The same output on host and TV allows a cross-architecture comparison without transferring audio.
 static void Benchmark(string pcmPath,int passes){
  var bytes=File.ReadAllBytes(pcmPath);if(bytes.Length>16000*2*60)throw new Exception("input too large");
  var samples=new short[bytes.Length/2];Buffer.BlockCopy(bytes,0,samples,0,samples.Length*2);
  var ci=System.Globalization.CultureInfo.InvariantCulture;var times=new List<double>();var chunk=new short[WakeEngine.Chunk];float max=0;
  var process=Process.GetCurrentProcess();var cpuStart=process.TotalProcessorTime;var wall=Stopwatch.StartNew();
  using var engine=new WakeEngine(ModelDirectory,"ok_nabu_v0.1.tflite");
  for(int pass=0;pass<passes;pass++)
   for(int start=0;start+WakeEngine.Chunk<=samples.Length;start+=WakeEngine.Chunk){
    Array.Copy(samples,start,chunk,0,chunk.Length);var timer=Stopwatch.StartNew();float score=engine.Process(chunk);times.Add(timer.Elapsed.TotalMilliseconds);max=Math.Max(max,score);
    if(pass==0){double sum=0;foreach(var v in engine.LastEmbedding)sum+=v;Console.WriteLine("CHECK "+(engine.Chunks-1)+" "+score.ToString("R",ci)+" "+sum.ToString("R",ci));}
   }
  wall.Stop();process.Refresh();var cpu=(process.TotalProcessorTime-cpuStart).TotalMilliseconds;
  var sorted=times.ToArray();Array.Sort(sorted);Func<double,double> q=f=>sorted[Math.Min(sorted.Length-1,(int)(f*sorted.Length))];
  double audioMs=times.Count*80.0;
  Console.WriteLine("CHAIN_SUMMARY xnnpack="+engine.Xnnpack+" chunks="+times.Count+" audio_s="+(audioMs/1000).ToString("0.0",ci)+" max_score="+max.ToString("0.0000",ci)+" p50_ms="+q(0.5).ToString("0.00",ci)+" p95_ms="+q(0.95).ToString("0.00",ci)+" max_ms="+sorted[sorted.Length-1].ToString("0.00",ci)
   +" mel_ms_avg="+(engine.MelMs/times.Count).ToString("0.00",ci)+" embedding_ms_avg="+(engine.EmbeddingMs/times.Count).ToString("0.00",ci)+" classifier_ms_avg="+(engine.ClassifierMs/times.Count).ToString("0.00",ci)
   +" wall_ms="+wall.Elapsed.TotalMilliseconds.ToString("0",ci)+" cpu_ms="+cpu.ToString("0",ci)+" realtime_load="+(cpu/audioMs).ToString("0.000",ci)+" peak_rss_kb="+(process.PeakWorkingSet64/1024));
 }
 // Scores a microphone track written by the guided EchoProbe run; prints only scores, never audio.
 static void ScoreMicrophone(string path,string label){
  var bytes=File.ReadAllBytes(path);if(bytes.Length>16000*2*30)throw new Exception("microphone file too large");
  var samples=new short[bytes.Length/2];Buffer.BlockCopy(bytes,0,samples,0,samples.Length*2);
  var ci=System.Globalization.CultureInfo.InvariantCulture;var chunk=new short[WakeEngine.Chunk];float max=0;int at=0;var peaks=new List<string>();
  using var engine=new WakeEngine(ModelDirectory,"ok_nabu_v0.1.tflite");
  for(int start=0;start+WakeEngine.Chunk<=samples.Length;start+=WakeEngine.Chunk){
   Array.Copy(samples,start,chunk,0,chunk.Length);float score=engine.Process(chunk);
   if(score>max){max=score;at=engine.Chunks;}
   if(score>=0.05f)peaks.Add((engine.Chunks*0.08).ToString("0.00",ci)+"s:"+score.ToString("0.000",ci));
  }
  Console.WriteLine("MIC_RESULT "+label+" chunks="+engine.Chunks+" max_score="+max.ToString("0.0000",ci)+" at_s="+(at*0.08).ToString("0.00",ci)+" detected="+(max>=0.7f)+" xnnpack="+engine.Xnnpack+" peaks="+(peaks.Count==0?"-":string.Join(",",peaks)));
 }
 // Live mode: follows the echo-cancelled track that EchoProbe --live appends, scoring every 80 ms.
 // Prints hits and a summary only; stops when the file stops growing for 3 s or after maxSeconds.
 static void Follow(string path,int maxSeconds){
  var ci=System.Globalization.CultureInfo.InvariantCulture;var total=Stopwatch.StartNew();
  using var engine=new WakeEngine(ModelDirectory,"ok_nabu_v0.1.tflite");
  for(int wait=0;!File.Exists(path)&&wait<150;wait++)System.Threading.Thread.Sleep(100);
  using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
  var bytes=new byte[WakeEngine.Chunk*2];var chunk=new short[WakeEngine.Chunk];int filled=0;float max=0;double lastHit=-10,maxLag=0;int hits=0;
  var idle=Stopwatch.StartNew();Stopwatch audioClock=null;var times=new List<double>();
  while(total.Elapsed.TotalSeconds<maxSeconds){
   int n=file.Read(bytes,filled,bytes.Length-filled);
   if(n<=0){if(audioClock!=null&&idle.Elapsed.TotalSeconds>3)break;System.Threading.Thread.Sleep(10);continue;}
   idle.Restart();if(audioClock==null)audioClock=Stopwatch.StartNew();filled+=n;if(filled<bytes.Length)continue;filled=0;
   Buffer.BlockCopy(bytes,0,chunk,0,bytes.Length);var timer=Stopwatch.StartNew();float score=engine.Process(chunk);times.Add(timer.Elapsed.TotalMilliseconds);
   double audioS=engine.Chunks*0.08;double lag=audioClock.Elapsed.TotalSeconds-audioS;maxLag=Math.Max(maxLag,lag);max=Math.Max(max,score);
   if(score>=0.7f&&audioS-lastHit>1.0){
    hits++;lastHit=audioS;Console.WriteLine("LIVE_HIT audio_s="+audioS.ToString("0.00",ci)+" score="+score.ToString("0.000",ci)+" behind_s="+lag.ToString("0.00",ci));
    // Hit line for the overlay in EchoProbe (other process); only time and score, no audio.
    try{File.AppendAllText(Path.Combine(Path.GetDirectoryName(path),"ht-wake-live-hits.txt"),audioS.ToString("0.00",ci)+" "+score.ToString("0.00",ci)+"\n");}catch(Exception e){Console.WriteLine("HITFILE_ERROR "+e.GetType().Name);}
   }
  }
  times.Sort();
  Console.WriteLine("LIVE_SUMMARY chunks="+engine.Chunks+" audio_s="+(engine.Chunks*0.08).ToString("0.00",ci)+" hits="+hits+" max_score="+max.ToString("0.0000",ci)+" max_behind_s="+maxLag.ToString("0.00",ci)
   +" p50_ms="+(times.Count>0?times[times.Count/2]:0).ToString("0.0",ci)+" p95_ms="+(times.Count>0?times[(int)(times.Count*0.95)]:0).ToString("0.0",ci)+" xnnpack="+engine.Xnnpack);
 }
 // Service mode: follows the voice service's FIFO indefinitely, scores every 80 ms, appends hits for the service
 // and writes a heartbeat for the helper. The FIFO is opened non-blocking and polled with a timeout: a blocking
 // open on a FIFO whose writer is gone (service restarted with a new FIFO) would hang forever. Exits on the
 // stop file in sdk_tools (apps may not see the service's /tmp).
 const string StreamPath="/home/owner/share/tmp/sdk_tools/ht-wake-stream",HeartbeatPath="/home/owner/share/tmp/sdk_tools/ht-wake-heartbeat.txt";
 // Set by the voice service while its own answer plays (plus echo tail): the residual of the answer masks the
 // user's voice, so "Okay Nabu, stop" gets a lower threshold then. Kept 1 s longer for the FIFO delay.
 const string AnsweringPath="/home/owner/share/tmp/sdk_tools/ht-wake-answering";
 // Wake word selection written by the voice plugin: {"model":"ok_nabu"|"custom:<file>.tflite","threshold":0.7,"answer":0.45}.
 // Bundled models are res/models/<id>_v0.1.tflite; an uploaded one is copied by the voice service to ht-wake-models/.
 const string SelectionPath="/home/owner/share/tmp/sdk_tools/ht-wake-model.json",UploadDir="/home/owner/share/tmp/sdk_tools/ht-wake-models/";
 static readonly string[] Bundled={"ok_nabu","hey_jarvis","alexa","hey_mycroft","hey_rhasspy"};
 sealed class Selection{public string Model="ok_nabu",Path;public float Threshold=0.7f,Answer=0.45f;public double Gate=0;}
 static Selection ReadSelection(){
  var s=new Selection();
  try{using var d=System.Text.Json.JsonDocument.Parse(File.ReadAllText(SelectionPath));var r=d.RootElement;
   if(r.TryGetProperty("model",out var m))s.Model=m.GetString();
   if(r.TryGetProperty("threshold",out var t)&&t.TryGetDouble(out double tv)&&tv>=0.2&&tv<=0.99)s.Threshold=(float)tv;
   if(r.TryGetProperty("answer",out var a)&&a.TryGetDouble(out double av)&&av>=0.2&&av<=0.99)s.Answer=(float)av;
   if(r.TryGetProperty("gate",out var gt)&&gt.TryGetDouble(out double gv)&&gv>=0&&gv<=5000)s.Gate=gv;}catch(Exception){}
  if(s.Model!=null&&s.Model.StartsWith("custom:")&&System.Text.RegularExpressions.Regex.IsMatch(s.Model.Substring(7),@"^[a-z0-9_-]{1,40}\.tflite$")&&File.Exists(UploadDir+s.Model.Substring(7)))s.Path=UploadDir+s.Model.Substring(7);
  else{if(Array.IndexOf(Bundled,s.Model)<0)s.Model="ok_nabu";s.Path=s.Model+"_v0.1.tflite";}
  return s;
 }
 static readonly string[] StopPaths={"/home/owner/share/tmp/sdk_tools/ht-voice.stop","/tmp/hypertizen-voice.stop"};
 [StructLayout(LayoutKind.Sequential)] struct PollFd{public int fd;public short events,revents;}
 [DllImport("libc.so.6",SetLastError=true)] static extern int open(string path,int flags);
 [DllImport("libc.so.6",SetLastError=true)] static extern int poll(ref PollFd fds,uint count,int timeoutMs);
 [DllImport("libc.so.6",SetLastError=true)] static extern int read(int fd,byte[] buffer,int count);
 [DllImport("libc.so.6")] static extern int close(int fd);
 const int O_NONBLOCK=0x800,POLLIN=1,POLLERR=8,POLLHUP=16;
 static bool StopRequested()=>Array.Exists(StopPaths,File.Exists);
 // On-device diagnosis requested by the voice service: score its three 30 s tracks on a separate thread (so live
 // detection continues), write only scores and times, and delete the audio files immediately.
 const string DiagRequest="/home/owner/share/tmp/sdk_tools/ht-wake-diag.request",DiagResult="/home/owner/share/tmp/sdk_tools/ht-wake-diag.txt";
 static int diagRunning;
 static void ScoreDiagnosis(){
  if(!File.Exists(DiagRequest)||System.Threading.Interlocked.Exchange(ref diagRunning,1)==1)return;
  try{File.Delete(DiagRequest);}catch(Exception){}
  new System.Threading.Thread(()=>{
   var ci=System.Globalization.CultureInfo.InvariantCulture;var lines=new List<string>{"DIAG "+DateTime.UtcNow.ToString("o",ci)};
   try{
    foreach(var name in new[]{"mic","aectv","aecown"}){
     var path="/home/owner/share/tmp/sdk_tools/ht-diag-"+name+".pcm";
     try{
      var bytes=File.ReadAllBytes(path);var samples=new short[bytes.Length/2];Buffer.BlockCopy(bytes,0,samples,0,samples.Length*2);Array.Clear(bytes,0,bytes.Length);
      using var engine=new WakeEngine(ModelDirectory,"ok_nabu_v0.1.tflite");var chunk=new short[WakeEngine.Chunk];float max=0;int at=0;var peaks=new List<string>();double rms=0;
      for(int start=0;start+WakeEngine.Chunk<=samples.Length;start+=WakeEngine.Chunk){
       Array.Copy(samples,start,chunk,0,chunk.Length);float score=engine.Process(chunk);foreach(var v in chunk)rms+=v*(double)v;
       if(score>max){max=score;at=engine.Chunks;}if(score>=0.05f)peaks.Add((engine.Chunks*0.08).ToString("0.0",ci)+":"+score.ToString("0.00",ci));
      }
      Array.Clear(samples,0,samples.Length);
      lines.Add(name+" max="+max.ToString("0.000",ci)+" at_s="+(at*0.08).ToString("0.0",ci)+" rms="+Math.Sqrt(rms/Math.Max(1,engine.Chunks*WakeEngine.Chunk)).ToString("0",ci)+" peaks="+(peaks.Count==0?"-":string.Join(",",peaks.GetRange(0,Math.Min(40,peaks.Count)))));
     }catch(Exception e){lines.Add(name+" ERROR "+e.GetType().Name);}
     finally{try{File.Delete(path);}catch(Exception){}}
    }
    File.WriteAllText(DiagResult,string.Join("\n",lines)+"\n");
   }finally{System.Threading.Interlocked.Exchange(ref diagRunning,0);}
  }){IsBackground=true,Name="wake-diag"}.Start();
 }
 static void FollowStream(string streamPath=StreamPath){
  var ci=System.Globalization.CultureInfo.InvariantCulture;var hitsPath=Path.Combine(Path.GetDirectoryName(streamPath),"ht-wake-live-hits.txt");
  var selection=ReadSelection();var engine=new WakeEngine(ModelDirectory,selection.Path);Console.WriteLine("STREAM_FOLLOW xnnpack="+engine.Xnnpack+" model="+selection.Model);
  long lastSelectionCheck=0;var selectionClock=Stopwatch.StartNew();var gate=new WakeGate();long gateSeen=0,gateProcessed=0;
  // The selection is checked every 5 s; another model is loaded in place (no restart of the app).
  void CheckSelection(){if(selectionClock.ElapsedMilliseconds-lastSelectionCheck<5000)return;lastSelectionCheck=selectionClock.ElapsedMilliseconds;var next=ReadSelection();
   if(next.Path!=selection.Path){try{var loaded=new WakeEngine(ModelDirectory,next.Path);engine.Dispose();engine=loaded;Console.WriteLine("STREAM_MODEL "+next.Model);}catch(Exception e){Console.WriteLine("STREAM_MODEL_ERROR "+next.Model+" "+e.Message);next.Path=selection.Path;next.Model=selection.Model;}}
   selection=next;}
  var heartbeat=Stopwatch.StartNew();long lastBeat=-5000;var bytes=new byte[WakeEngine.Chunk*2];var incoming=new byte[WakeEngine.Chunk*2];var chunk=new short[WakeEngine.Chunk];double lastHit=-10;long hits=0;
  // Heartbeat also reports the highest score since the last one (diagnosis of near misses).
  float windowMax=0;long lastFlagCheck=-1000,answeringUntil=-1;
  float CurrentThreshold(){long now=heartbeat.ElapsedMilliseconds;if(now-lastFlagCheck>=250){lastFlagCheck=now;if(File.Exists(AnsweringPath))answeringUntil=now+1000;}return now<answeringUntil?selection.Answer:selection.Threshold;}
  void Beat(){ScoreDiagnosis();CheckSelection();if(heartbeat.ElapsedMilliseconds-lastBeat<5000)return;lastBeat=heartbeat.ElapsedMilliseconds;try{File.WriteAllText(HeartbeatPath,DateTime.UtcNow.ToString("o",ci)+" chunks="+engine.Chunks+" hits="+hits+" max5s="+windowMax.ToString("0.000",ci)+" active5s="+(gate.Seen>gateSeen?(100.0*(gate.Processed-gateProcessed)/(gate.Seen-gateSeen)).ToString("0",ci):"-")+"% rms_max5s="+gate.RmsMax.ToString("0",ci));}catch(Exception){}windowMax=0;gateSeen=gate.Seen;gateProcessed=gate.Processed;gate.RmsMax=0;}
  while(!StopRequested()){
   Beat();
   int fd=File.Exists(streamPath)?open(streamPath,O_NONBLOCK):-1;
   if(fd<0){System.Threading.Thread.Sleep(1000);continue;}
   Console.WriteLine("STREAM_OPENED");int filled=0;bool hadData=false;var idle=Stopwatch.StartNew();
   try{
    while(!StopRequested()){
     Beat();var p=new PollFd{fd=fd,events=POLLIN};int r=poll(ref p,1,1000);
     // No data for 2 s means no writer (the service writes every 80 ms): reopen, since a restarted service
     // replaces the FIFO and an old read end would never see the new writer.
     if(r<0)break;if(r==0){if(idle.ElapsedMilliseconds>2000)break;continue;}
     if((p.revents&POLLIN)!=0){
      int n=read(fd,incoming,bytes.Length-filled);
      if(n>0){
       hadData=true;idle.Restart();Buffer.BlockCopy(incoming,0,bytes,filled,n);
       filled+=n;if(filled<bytes.Length)continue;filled=0;
       Buffer.BlockCopy(bytes,0,chunk,0,bytes.Length);float score=gate.Process(engine,chunk,selection.Gate);double audioS=gate.Seen*0.08;windowMax=Math.Max(windowMax,score);
       float threshold=CurrentThreshold();
       if(score>=threshold&&audioS-lastHit>1.0){
        hits++;lastHit=audioS;Console.WriteLine("STREAM_HIT audio_s="+audioS.ToString("0.00",ci)+" score="+score.ToString("0.000",ci)+" threshold="+threshold.ToString("0.00",ci));
        try{File.AppendAllText(hitsPath,audioS.ToString("0.00",ci)+" "+score.ToString("0.00",ci)+"\n");}catch(Exception e){Console.WriteLine("HITFILE_ERROR "+e.GetType().Name);}
       }
       continue;
      }
      if(n==0)break; // writer closed: reopen (a restarted service creates a new FIFO)
     }
     if((p.revents&(POLLHUP|POLLERR))!=0&&hadData)break;
     if((p.revents&(POLLHUP|POLLERR))!=0){if(idle.ElapsedMilliseconds>2000)break;System.Threading.Thread.Sleep(200);}
    }
   }finally{close(fd);}
   Console.WriteLine("STREAM_REOPEN");System.Threading.Thread.Sleep(500);
  }
  Console.WriteLine("STREAM_STOP chunks="+engine.Chunks+" hits="+hits);engine.Dispose();
 }
 static void Chain(string pcmPath,string outPath){
  var bytes=File.ReadAllBytes(pcmPath);if(bytes.Length>16000*2*600)throw new Exception("input too large");
  var samples=new short[bytes.Length/2];Buffer.BlockCopy(bytes,0,samples,0,samples.Length*2);
  var ci=System.Globalization.CultureInfo.InvariantCulture;
  using var engine=new WakeEngine(ModelDirectory,"ok_nabu_v0.1.tflite");using var w=new StreamWriter(outPath);
  w.Write("{\"implementation\":\"WakeEngine\",\"chunks\":[");var chunk=new short[WakeEngine.Chunk];float max=0;var total=Stopwatch.StartNew();
  for(int start=0;start+WakeEngine.Chunk<=samples.Length;start+=WakeEngine.Chunk){
   Array.Copy(samples,start,chunk,0,chunk.Length);float score=engine.Process(chunk);max=Math.Max(max,score);
   if(start>0)w.Write(",");
   w.Write("{\"score\":"+score.ToString("R",ci)+",\"mel\":[");var rows=engine.LastMel();
   for(int r=0;r<rows.Length;r++){if(r>0)w.Write(",");w.Write("["+string.Join(",",Array.ConvertAll(rows[r],v=>v.ToString("R",ci)))+"]");}
   w.Write("],\"embedding\":["+string.Join(",",Array.ConvertAll(engine.LastEmbedding,v=>v.ToString("R",ci)))+"]}");
  }
  w.Write("]}");
  Console.WriteLine("CHAIN chunks="+engine.Chunks+" max_score="+max.ToString("0.0000",ci)+" total_ms="+total.Elapsed.TotalMilliseconds.ToString("0.0",ci)+" mel_ms="+engine.MelMs.ToString("0.0",ci)+" embedding_ms="+engine.EmbeddingMs.ToString("0.0",ci)+" classifier_ms="+engine.ClassifierMs.ToString("0.0",ci));
 }
}
