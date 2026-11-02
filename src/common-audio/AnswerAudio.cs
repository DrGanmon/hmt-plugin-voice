using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
// Shared by the wake word test app and EchoProbe. Plays a short 16 kHz mono S16_LE answer through Tizen audio-io (the normal output path, e.g. ARC soundbar).
// Optional ducking: media streams (e.g. YouTube) are lowered only while the answer plays; the answer itself is a
// voice-information stream so it is not ducked, and no focus is acquired. Restored in finally.
static class AnswerAudio {
 // Played samples for a second echo-cancelling stage in the voice service ("barge-in"): exactly what we write to
 // the output, independent of how the TV routes it. Bounded; only filled when a consumer enabled it.
 public static volatile bool PublishReference;public static volatile bool Playing;
 public static readonly System.Collections.Concurrent.ConcurrentQueue<short[]> Played=new System.Collections.Concurrent.ConcurrentQueue<short[]>();
 const string AudioIo="libcapi-media-audio-io.so.0";
 [DllImport(AudioIo)] static extern int audio_out_create_new(int sampleRate,int channel,int type,out IntPtr output);
 [DllImport(AudioIo)] static extern int audio_out_prepare(IntPtr output);
 [DllImport(AudioIo)] static extern int audio_out_write(IntPtr output,byte[] buffer,uint length);
 [DllImport(AudioIo)] static extern int audio_out_unprepare(IntPtr output);
 [DllImport(AudioIo)] static extern int audio_out_destroy(IntPtr output);
 [DllImport(AudioIo)] static extern int audio_out_set_sound_stream_info(IntPtr output,IntPtr streamInfo);
 const string SoundManager="libcapi-media-sound-manager.so.0";
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void FocusChanged(IntPtr info,int mask,int state,int reason,int behavior,string extra,IntPtr user);
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void DuckingChanged(IntPtr ducking,bool isDucked,IntPtr user);
 [DllImport(SoundManager)] static extern int sound_manager_create_stream_information(int type,FocusChanged callback,IntPtr user,out IntPtr info);
 [DllImport(SoundManager)] static extern int sound_manager_destroy_stream_information(IntPtr info);
 [DllImport(SoundManager)] static extern int sound_manager_create_stream_ducking(int target,DuckingChanged callback,IntPtr user,out IntPtr ducking);
 [DllImport(SoundManager)] static extern int sound_manager_activate_ducking(IntPtr ducking,uint durationMs,double ratio);
 [DllImport(SoundManager)] static extern int sound_manager_deactivate_ducking(IntPtr ducking);
 [DllImport(SoundManager)] static extern int sound_manager_destroy_stream_ducking(IntPtr ducking);
 static readonly FocusChanged OnFocus=(i,m,s,r,b,e,u)=>{};
 static readonly DuckingChanged OnDucking=(d,isDucked,u)=>Console.WriteLine("DUCKING_STATE ducked="+isDucked);
 const int AudioChannelMono=0x80,AudioSampleS16Le=0x71,StreamMedia=0,StreamVoiceInformation=5;
 public static void Play(byte[] data,bool duck=false,double ratio=0.3,System.Threading.CancellationToken cancel=default,double volume=1.0){
  if(data==null||data.Length==0)throw new Exception("answer size");
  PlayStream(new[]{data},duck,ratio,cancel,volume);
 }
 // Plays answer parts as they arrive (e.g. sentence-wise TTS) with one output and one ducking for the whole answer.
 // At most 5 minutes in total; the enumeration may block while the next part is rendered.
 // volume scales the answer in software before output (and in the published reference, so the AEC sees what plays).
 public static void PlayStream(System.Collections.Generic.IEnumerable<byte[]> parts,bool duck=false,double ratio=0.3,System.Threading.CancellationToken cancel=default,double volume=1.0){
  if(ratio<0||ratio>=1)throw new ArgumentOutOfRangeException(nameof(ratio));if(volume<=0||volume>1)throw new ArgumentOutOfRangeException(nameof(volume));int gain=(int)Math.Round(volume*256);
  const long MaxBytes=16000L*2*300;long total=0;
  IntPtr output=IntPtr.Zero,info=IntPtr.Zero,ducking=IntPtr.Zero;bool prepared=false,ducked=false;var timer=Stopwatch.StartNew();
  try{
   int rc=audio_out_create_new(16000,AudioChannelMono,AudioSampleS16Le,out output);if(rc!=0||output==IntPtr.Zero)throw new Exception("audio_out_create_new "+rc);
   if(duck){
    rc=sound_manager_create_stream_information(StreamVoiceInformation,OnFocus,IntPtr.Zero,out info);if(rc!=0)throw new Exception("create_stream_information "+rc);
    rc=audio_out_set_sound_stream_info(output,info);if(rc!=0)throw new Exception("audio_out_set_sound_stream_info "+rc);
    rc=sound_manager_create_stream_ducking(StreamMedia,OnDucking,IntPtr.Zero,out ducking);if(rc!=0)throw new Exception("create_stream_ducking "+rc);
   }
   rc=audio_out_prepare(output);if(rc!=0)throw new Exception("audio_out_prepare "+rc);prepared=true;
   if(duck){rc=sound_manager_activate_ducking(ducking,500,ratio);Console.WriteLine("DUCKING_ACTIVATE rc="+rc);if(rc!=0)throw new Exception("activate_ducking "+rc);ducked=true;System.Threading.Thread.Sleep(600);}
   Console.WriteLine("PLAY_STARTED");Playing=true;
   var block=new byte[3200];int count=0;
   try{
    foreach(var data in parts){
     if(cancel.IsCancellationRequested)break;
     if(data==null||data.Length==0)continue;total+=data.Length;count++;if(total>MaxBytes)throw new Exception("answer size");
     // Cancellable between 100 ms blocks ("Okay Nabu, stop"); ducking is lifted in finally either way.
     for(int at=0;at<data.Length&&!cancel.IsCancellationRequested;at+=block.Length){
      int n=Math.Min(block.Length,data.Length-at);if(n<block.Length)Array.Clear(block,0,block.Length);Buffer.BlockCopy(data,at,block,0,n);
      if(gain<256)for(int i=0;i+1<block.Length;i+=2){int v=(short)(block[i]|block[i+1]<<8)*gain>>8;block[i]=(byte)v;block[i+1]=(byte)(v>>8);}
      int written=audio_out_write(output,block,(uint)block.Length);if(written<0)throw new Exception("audio_out_write "+written);
      if(PublishReference){var samples=new short[block.Length/2];Buffer.BlockCopy(block,0,samples,0,block.Length);Played.Enqueue(samples);while(Played.Count>50)Played.TryDequeue(out _);}
     }
    }
   }catch(OperationCanceledException){}
   if(!cancel.IsCancellationRequested)System.Threading.Thread.Sleep(300);else Console.WriteLine("PLAY_CANCELLED");
   Console.WriteLine("PLAY_DONE parts="+count+" seconds="+(total/32000.0).ToString("0.00",System.Globalization.CultureInfo.InvariantCulture)+" wall_ms="+timer.ElapsedMilliseconds);
  }finally{
   Playing=false;
   if(ducked){Console.WriteLine("DUCKING_DEACTIVATE rc="+sound_manager_deactivate_ducking(ducking));System.Threading.Thread.Sleep(600);}
   if(prepared)audio_out_unprepare(output);if(output!=IntPtr.Zero)audio_out_destroy(output);
   if(ducking!=IntPtr.Zero)sound_manager_destroy_stream_ducking(ducking);if(info!=IntPtr.Zero)sound_manager_destroy_stream_information(info);
  }
 }
}
