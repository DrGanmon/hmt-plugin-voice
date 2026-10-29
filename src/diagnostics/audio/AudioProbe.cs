// Bounded microphone meter. Never stores or transmits audio samples.
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.IO;
using System.Globalization;
using System.Text.Json;
class AudioProbe {
 const string Lib="libasound.so.2";
 [DllImport(Lib)] static extern int snd_pcm_open(out IntPtr pcm,string name,int stream,int mode);
 [DllImport(Lib)] static extern int snd_pcm_close(IntPtr pcm);
 [DllImport(Lib)] static extern int snd_pcm_set_params(IntPtr pcm,int format,int access,uint channels,uint rate,int resample,uint latency);
 [DllImport(Lib)] static extern IntPtr snd_pcm_readi(IntPtr pcm,short[] buffer,UIntPtr frames);
 [DllImport(Lib)] static extern int snd_pcm_start(IntPtr pcm);
 [DllImport(Lib)] static extern int snd_pcm_state(IntPtr pcm);
 [DllImport(Lib)] static extern int snd_pcm_get_params(IntPtr pcm,out UIntPtr buffer,out UIntPtr period);
 [DllImport(Lib)] static extern int snd_pcm_sw_params_malloc(out IntPtr parameters);
 [DllImport(Lib)] static extern int snd_pcm_sw_params_current(IntPtr pcm,IntPtr parameters);
 [DllImport(Lib)] static extern int snd_pcm_sw_params_get_start_threshold(IntPtr parameters,out UIntPtr threshold);
 [DllImport(Lib)] static extern void snd_pcm_sw_params_free(IntPtr parameters);
 [DllImport(Lib)] static extern int snd_pcm_prepare(IntPtr pcm);
 [DllImport(Lib)] static extern IntPtr snd_strerror(int error);
 [DllImport("libc.so.6")] static extern uint getegid();
 [DllImport("libc.so.6",SetLastError=true)] static extern int setegid(uint gid);
 static string Error(int e)=>Marshal.PtrToStringAnsi(snd_strerror(e));
 static int Main(string[] args){
  if(args.Length==1&&args[0]=="--stats-selftest"){ChannelStats.SelfTest();return 0;}
  new Thread(()=>{Thread.Sleep(args.Length==3&&args[2]=="--channels"||args.Length==2&&args[1]=="--reference"?10000:8000);Environment.Exit(124);}){IsBackground=true}.Start();
  bool referenceTest=args.Length==2&&(args[0]=="hw:2,5"||args[0]=="hw:0,5")&&args[1]=="--reference";
  bool channelTest=referenceTest||args.Length==3&&args[2]=="--channels";
  bool soundpath=(args.Length==2||args.Length==3)&&args[1]=="--soundpath";
  if(args.Length<1||args.Length>3||args.Length>1&&!soundpath&&!referenceTest||args.Length==3&&!channelTest)return 2;
  string device=args[0];if(!referenceTest&&device!="hw:2,6"&&device!="hw:2,12"||soundpath&&device!="hw:2,6")return 2;
  uint original=getegid();bool changed=false;
  try {
   if(soundpath){
    ulong effective=0;foreach(var line in File.ReadLines("/proc/self/status"))if(line.StartsWith("CapEff:"))effective=ulong.Parse(line.Substring(7).Trim(),NumberStyles.HexNumber);
    Console.WriteLine("CAP_SETGID "+((effective&(1UL<<6))!=0));
    if((effective&(1UL<<6))==0)return 6;
    uint target=0;foreach(var line in File.ReadLines("/etc/group")){var parts=line.Split(':');if(parts.Length>=3&&parts[0]=="soundpath")target=uint.Parse(parts[2]);}
    if(target==0)return 7;
    int rc=setegid(target);Console.WriteLine("SETEGID "+rc+" effective="+getegid());
    if(rc!=0)return 8;changed=true;
   }
   return Measure(device,channelTest,referenceTest);
  }finally{
   if(changed)Console.WriteLine("RESTORE_EGID "+setegid(original)+" effective="+getegid());
  }
 }
 static int Measure(string device,bool channelTest,bool referenceTest){
  IntPtr pcm;int rc=snd_pcm_open(out pcm,device,1,1);
  Console.WriteLine("DEVICE "+device+" OPEN "+rc+" "+Error(rc));if(rc<0)return 3;
  try {
   uint channels=0,rate=0;
   foreach(uint hz in referenceTest?new uint[]{48000}:new uint[]{16000,48000}){
    foreach(uint ch in referenceTest?new uint[]{device=="hw:2,5"?8U:2U}:new uint[]{1,2,4}){
     rc=snd_pcm_set_params(pcm,2,3,ch,hz,0,100000);Console.WriteLine("PARAMS rate="+hz+" channels="+ch+" result="+rc);
     if(rc>=0){channels=ch;rate=hz;break;}
    }if(channels>0)break;
   }
   if(channels==0)return 4;
   UIntPtr buffer,period;if(snd_pcm_get_params(pcm,out buffer,out period)==0)Console.WriteLine("BUFFER frames="+buffer+" period="+period);
   IntPtr parameters;if(snd_pcm_sw_params_malloc(out parameters)==0){try{UIntPtr threshold;if(snd_pcm_sw_params_current(pcm,parameters)==0&&snd_pcm_sw_params_get_start_threshold(parameters,out threshold)==0)Console.WriteLine("START_THRESHOLD "+threshold);}finally{snd_pcm_sw_params_free(parameters);}}
   int state=snd_pcm_state(pcm);Console.WriteLine("STATE_BEFORE_START "+state);
   if(state==2){rc=snd_pcm_start(pcm);Console.WriteLine("PCM_START "+rc+" "+Error(rc));if(rc<0)return 9;}
   Console.WriteLine("STATE_AFTER_START "+snd_pcm_state(pcm));
   var stats=new ChannelStats((int)channels);var bin=new ChannelStats((int)channels);int binIndex=0;
   var samples=new short[480*channels];long again=0;var clock=Stopwatch.StartNew();long count=0,nonzero=0;double sum=0;int peak=0,errors=0;
   while(clock.ElapsedMilliseconds<(channelTest?6000:3000)){
    int frames=(int)snd_pcm_readi(pcm,samples,(UIntPtr)480).ToInt64();
    if(frames>0){stats.Add(samples,frames);if(channelTest){bin.Add(samples,frames);if(bin.Frames>=rate/2){Console.WriteLine("CHANNEL_BIN "+(++binIndex)+" "+JsonSerializer.Serialize(bin.Snapshot()));bin=new ChannelStats((int)channels);}}for(int i=0;i<frames*channels;i++){int v=samples[i];sum+=(double)v*v;peak=Math.Max(peak,Math.Abs(v));if(v!=0)nonzero++;}count+=frames*channels;}
    else if(frames==-11||frames==0){again++;Thread.Sleep(10);}
    else{Console.WriteLine("READ_ERROR "+frames+" "+Error(frames));if(++errors>2)break;snd_pcm_prepare(pcm);snd_pcm_start(pcm);}
   }
   Console.WriteLine("STATE_FINAL "+snd_pcm_state(pcm)+" AGAIN "+again);
   Console.WriteLine("METER samples="+count+" nonzero="+nonzero+" rms="+(count>0?Math.Sqrt(sum/count):0).ToString("F2",System.Globalization.CultureInfo.InvariantCulture)+" peak="+peak+" rate="+rate+" channels="+channels);
   if(channelTest)Console.WriteLine("CHANNEL_TOTAL "+JsonSerializer.Serialize(stats.Snapshot()));
   return count>0?0:5;
  }finally{snd_pcm_close(pcm);}
 }
}
