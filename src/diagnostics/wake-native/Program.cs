using System;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
partial class Program {
 static string NativePath=Path.GetFullPath("libtensorflowlite_c.so");
 static string ModelDirectory=Directory.GetCurrentDirectory();
 static string SignalPath;
 [DllImport("libcapi-appfw-application.so.0")] static extern IntPtr app_get_data_path();
 [DllImport("libc.so.6")] static extern void free(IntPtr p);
 static StreamWriter packageLog;
 static void PreparePackage(){
  string root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,".."));
  NativePath=Path.Combine(root,"lib","libtensorflowlite_c.so");ModelDirectory=Path.Combine(root,"res","models");SignalPath=Path.Combine(root,"res","test","signal.pcm");
  var data=app_get_data_path();if(data==IntPtr.Zero)throw new Exception("application data path unavailable");
  string path;try{path=Marshal.PtrToStringAnsi(data);}finally{free(data);}
  packageLog=new StreamWriter(Path.Combine(path,"wake-native-result.log"),false){AutoFlush=true};Console.SetOut(packageLog);
  Console.WriteLine("PACKAGED_SYNTHETIC_TEST no_microphone no_network");
  Console.WriteLine("BASE "+AppContext.BaseDirectory);
  NativeLibrary.SetDllImportResolver(typeof(Program).Assembly,(name,asm,flags)=>name==Lib?NativeLibrary.Load(NativePath):IntPtr.Zero);
 }

 [DllImport("libdl.so.2",SetLastError=true)] static extern IntPtr dlopen(string path,int flags);
 [DllImport("libdl.so.2")] static extern IntPtr dlerror();
 [DllImport("libdl.so.2")] static extern int dlclose(IntPtr handle);
 static void LoadCheck(){
  Console.WriteLine("IDENTITY "+File.ReadAllText("/proc/self/attr/current").Trim());
  foreach(var path in new[]{"libspeexdsp.so.1",NativePath}){
   dlerror();var handle=dlopen(path,2);int error=Marshal.GetLastWin32Error();var detail=dlerror();
   Console.WriteLine("DLOPEN "+Path.GetFileName(path)+" loaded="+(handle!=IntPtr.Zero)+" errno="+error+" detail="+(detail==IntPtr.Zero?"(none)":Marshal.PtrToStringAnsi(detail)));
   if(handle!=IntPtr.Zero)dlclose(handle);else if(path.EndsWith("libtensorflowlite_c.so"))throw new Exception("native load failed");
  }
 }

 const string Lib="libtensorflowlite_c.so";
 [DllImport(Lib)] static extern IntPtr TfLiteVersion();
 [DllImport(Lib)] static extern IntPtr TfLiteModelCreateFromFile(string path);
 [DllImport(Lib)] static extern void TfLiteModelDelete(IntPtr p);
 [DllImport(Lib)] static extern IntPtr TfLiteInterpreterOptionsCreate();
 [DllImport(Lib)] static extern void TfLiteInterpreterOptionsDelete(IntPtr p);
 [DllImport(Lib)] static extern void TfLiteInterpreterOptionsSetNumThreads(IntPtr p,int n);
 [DllImport(Lib)] static extern IntPtr TfLiteInterpreterCreate(IntPtr m,IntPtr o);
 [DllImport(Lib)] static extern void TfLiteInterpreterDelete(IntPtr p);
 [DllImport(Lib)] static extern int TfLiteInterpreterAllocateTensors(IntPtr p);
 [DllImport(Lib)] static extern int TfLiteInterpreterResizeInputTensor(IntPtr p,int i,int[] dims,int n);
 [DllImport(Lib)] static extern int TfLiteInterpreterGetInputTensorCount(IntPtr p);
 [DllImport(Lib)] static extern int TfLiteInterpreterGetOutputTensorCount(IntPtr p);
 [DllImport(Lib)] static extern IntPtr TfLiteInterpreterGetInputTensor(IntPtr p,int i);
 [DllImport(Lib)] static extern IntPtr TfLiteInterpreterGetOutputTensor(IntPtr p,int i);
 [DllImport(Lib)] static extern int TfLiteTensorType(IntPtr t);
 [DllImport(Lib)] static extern int TfLiteTensorNumDims(IntPtr t);
 [DllImport(Lib)] static extern int TfLiteTensorDim(IntPtr t,int i);
 [DllImport(Lib)] static extern UIntPtr TfLiteTensorByteSize(IntPtr t);
 [DllImport(Lib)] static extern int TfLiteTensorCopyFromBuffer(IntPtr t,byte[] b,UIntPtr n);
 [DllImport(Lib)] static extern int TfLiteTensorCopyToBuffer(IntPtr t,byte[] b,UIntPtr n);
 // float[] overloads: blittable arrays are pinned and passed directly, without an extra byte copy.
 [DllImport(Lib)] static extern int TfLiteTensorCopyFromBuffer(IntPtr t,float[] b,UIntPtr n);
 [DllImport(Lib)] static extern int TfLiteTensorCopyToBuffer(IntPtr t,float[] b,UIntPtr n);
 [DllImport(Lib)] static extern int TfLiteInterpreterInvoke(IntPtr p);
 static void Check(int n,string name){if(n!=0)throw new Exception(name+" status="+n);}
 static int Size(IntPtr t){ulong n=TfLiteTensorByteSize(t).ToUInt64();if(n==0||n>16*1024*1024)throw new Exception("tensor size bound");return (int)n;}
 static string Shape(IntPtr t){int n=TfLiteTensorNumDims(t);if(n<0||n>8)throw new Exception("rank bound");int[] dims=new int[n];for(int i=0;i<n;i++)dims[i]=TfLiteTensorDim(t,i);return string.Join("x",dims);}
 static void Probe(string path,bool mel){
  path=Path.Combine(ModelDirectory,path);
  IntPtr model=IntPtr.Zero,opts=IntPtr.Zero,runner=IntPtr.Zero;
  try{
   if(!File.Exists(path)||new FileInfo(path).Length>16*1024*1024)throw new Exception("model missing or too large");
   model=TfLiteModelCreateFromFile(path);if(model==IntPtr.Zero)throw new Exception("model load");
   opts=TfLiteInterpreterOptionsCreate();if(opts==IntPtr.Zero)throw new Exception("options");TfLiteInterpreterOptionsSetNumThreads(opts,1);
   runner=TfLiteInterpreterCreate(model,opts);if(runner==IntPtr.Zero)throw new Exception("interpreter create");
   if(mel)Check(TfLiteInterpreterResizeInputTensor(runner,0,new[]{1,1280},2),"resize mel");
   Check(TfLiteInterpreterAllocateTensors(runner),"allocate");
   int inputs=TfLiteInterpreterGetInputTensorCount(runner),outputs=TfLiteInterpreterGetOutputTensorCount(runner);
   if(inputs<1||inputs>8||outputs<1||outputs>8)throw new Exception("tensor count");
   for(int i=0;i<inputs;i++){
    var t=TfLiteInterpreterGetInputTensor(runner,i);if(TfLiteTensorType(t)!=1)throw new Exception("expected float input");
    byte[] bytes=new byte[Size(t)];if(mel){var samples=new float[bytes.Length/4];for(int x=0;x<samples.Length;x++)samples[x]=(float)(1000*Math.Sin(2*Math.PI*440*x/16000));Buffer.BlockCopy(samples,0,bytes,0,bytes.Length);}
    Check(TfLiteTensorCopyFromBuffer(t,bytes,(UIntPtr)bytes.Length),"copy input");Console.WriteLine("INPUT "+Path.GetFileName(path)+" "+Shape(t));
   }
   var timer=Stopwatch.StartNew();Check(TfLiteInterpreterInvoke(runner),"invoke");timer.Stop();
   for(int i=0;i<outputs;i++){
    var t=TfLiteInterpreterGetOutputTensor(runner,i);if(TfLiteTensorType(t)!=1)throw new Exception("expected float output");
    var bytes=new byte[Size(t)];Check(TfLiteTensorCopyToBuffer(t,bytes,(UIntPtr)bytes.Length),"copy output");
    for(int x=0;x<bytes.Length;x+=4){float v=BitConverter.ToSingle(bytes,x);if(float.IsNaN(v)||float.IsInfinity(v))throw new Exception("nonfinite output");}
    Console.WriteLine("OUTPUT "+Path.GetFileName(path)+" "+Shape(t)+" bytes="+bytes.Length+" finite=True invoke_ms="+timer.Elapsed.TotalMilliseconds);
   }
  }finally{if(runner!=IntPtr.Zero)TfLiteInterpreterDelete(runner);if(opts!=IntPtr.Zero)TfLiteInterpreterOptionsDelete(opts);if(model!=IntPtr.Zero)TfLiteModelDelete(model);}
 }
 static int Main(string[] args){
#if PACKAGED_TEST
  try{PreparePackage();}catch(Exception e){Console.WriteLine("PACKAGE_INIT_ERROR "+e.Message);return 1;}
  // Voice service stream present: run the persistent detector (no test watchdog, no synthetic probes).
  if(File.Exists(StreamPath)&&!StopRequested()){try{FollowStream();return 0;}catch(Exception e){Console.WriteLine("ERROR "+e.GetType().Name+" "+e.Message);return 1;}}
#if MINIMAL_TEST
  try{Console.WriteLine("IDENTITY "+File.ReadAllText("/proc/self/attr/current").Trim());Console.WriteLine("PASS minimal package; no bundled native library, no models, no audio devices opened");return 0;}
  catch(Exception e){Console.WriteLine("ERROR "+e.GetType().Name+" "+e.Message);return 1;}
#endif
#else
  NativeLibrary.SetDllImportResolver(typeof(Program).Assembly,(name,asm,flags)=>name==Lib?NativeLibrary.Load(NativePath):IntPtr.Zero);
  if(args.Length==3&&args[0]=="--benchmark"){try{Benchmark(args[1],int.Parse(args[2]));return 0;}catch(Exception e){Console.WriteLine("ERROR "+e.GetType().Name+" "+e.Message);return 1;}}
  if(args.Length==2&&args[0]=="--follow-fifo"){FollowStream(args[1]);return 0;}
  if(args.Length==2&&args[0]=="--follow"){try{Follow(args[1],180);return 0;}catch(Exception e){Console.WriteLine("ERROR "+e.GetType().Name+" "+e.Message);return 1;}}
  if(args.Length==2&&args[0]=="--mic"){try{ScoreMicrophone(args[1],"file");return 0;}catch(Exception e){Console.WriteLine("ERROR "+e.GetType().Name+" "+e.Message);return 1;}}
  if(args.Length==3&&args[0]=="--gate-test"){try{GateTest(args[1],double.Parse(args[2],System.Globalization.CultureInfo.InvariantCulture));return 0;}catch(Exception e){Console.WriteLine("ERROR "+e.GetType().Name+" "+e.Message);return 1;}}
  if(args.Length==3&&args[0]=="--chain"){try{Chain(args[1],args[2]);return 0;}catch(Exception e){Console.WriteLine("ERROR "+e.GetType().Name+" "+e.Message);return 1;}}
  // --installed: load runtime, models and test signal from the installed test package while running in the
  // SDK context, to check whether one process could hold both the microphone and the wake word chain.
  if(args.Length==1&&args[0]=="--installed"){const string root="/opt/usr/apps/org.example.htwake";NativePath=root+"/lib/libtensorflowlite_c.so";ModelDirectory=root+"/res/models";SignalPath=root+"/res/test/signal.pcm";Console.WriteLine("INSTALLED_PATHS "+root);}
  else if(args.Length!=1||args[0]!="--synthetic")return 2;
#endif
  new Thread(()=>{Thread.Sleep(200000);Environment.Exit(124);}){IsBackground=true}.Start();
  try{LoadCheck();Console.WriteLine("TFLITE "+Marshal.PtrToStringAnsi(TfLiteVersion()));Probe("melspectrogram.tflite",true);Probe("embedding_model.tflite",false);Probe("ok_nabu_v0.1.tflite",false);Console.WriteLine("PASS synthetic native runtime; no audio devices opened");
   // Packaged builds with a bundled test signal also stream it through the full chain (4 passes, ~32 s of audio).
   // Microphone tracks from a guided EchoProbe run take precedence over the synthetic benchmark.
   const string MicDir="/home/owner/share/tmp/sdk_tools/";bool mic=false;
   // Answer playback test: only when the host placed the trigger file; plays the bundled answer once.
   if(File.Exists(MicDir+"ht-wake-play.txt")&&SignalPath!=null){PlayAnswer(Path.Combine(Path.GetDirectoryName(SignalPath),"answer.pcm"),File.ReadAllText(MicDir+"ht-wake-play.txt").Trim()=="duck");Console.WriteLine("PASS answer playback");return 0;}
   if(File.Exists(MicDir+"ht-wake-live.pcm")){Follow(MicDir+"ht-wake-live.pcm",180);mic=true;}
   else foreach(var label in new[]{"raw","aec"}){var path=MicDir+"ht-wake-mic-"+label+".pcm";if(File.Exists(path)){ScoreMicrophone(path,label);mic=true;}}
   if(mic)Console.WriteLine("PASS microphone wake scoring; scores only");
   else if(SignalPath!=null&&File.Exists(SignalPath)){Benchmark(SignalPath,4);Console.WriteLine("PASS chain benchmark; synthetic signal only");}
   return 0;}
  catch(Exception e){Console.WriteLine("ERROR "+e.GetType().Name+" "+e.Message);return 1;}
 }
}
