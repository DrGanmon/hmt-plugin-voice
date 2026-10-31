using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
// Plays a short 16 kHz mono S16_LE answer through Tizen audio-io (the normal output path, e.g. ARC soundbar).
// No volume, ducking or focus changes; bounded size; resources released in finally.
partial class Program {
 const string AudioIo="libcapi-media-audio-io.so.0";
 [DllImport(AudioIo)] static extern int audio_out_create_new(int sampleRate,int channel,int type,out IntPtr output);
 [DllImport(AudioIo)] static extern int audio_out_prepare(IntPtr output);
 [DllImport(AudioIo)] static extern int audio_out_write(IntPtr output,byte[] buffer,uint length);
 [DllImport(AudioIo)] static extern int audio_out_unprepare(IntPtr output);
 [DllImport(AudioIo)] static extern int audio_out_destroy(IntPtr output);
 const int AudioChannelMono=0x80,AudioSampleS16Le=0x71;
 static void PlayAnswer(string path){
  var data=File.ReadAllBytes(path);if(data.Length==0||data.Length>16000*2*15)throw new Exception("answer size");
  IntPtr output=IntPtr.Zero;bool prepared=false;var timer=Stopwatch.StartNew();
  try{
   int rc=audio_out_create_new(16000,AudioChannelMono,AudioSampleS16Le,out output);if(rc!=0||output==IntPtr.Zero)throw new Exception("audio_out_create_new "+rc);
   rc=audio_out_prepare(output);if(rc!=0)throw new Exception("audio_out_prepare "+rc);prepared=true;
   Console.WriteLine("PLAY_STARTED seconds="+(data.Length/32000.0).ToString("0.00",System.Globalization.CultureInfo.InvariantCulture));
   var block=new byte[3200];
   for(int at=0;at<data.Length;at+=block.Length){
    int n=Math.Min(block.Length,data.Length-at);if(n<block.Length)Array.Clear(block,0,block.Length);Buffer.BlockCopy(data,at,block,0,n);
    int written=audio_out_write(output,block,(uint)block.Length);if(written<0)throw new Exception("audio_out_write "+written);
   }
   System.Threading.Thread.Sleep(300);
   Console.WriteLine("PLAY_DONE wall_ms="+timer.ElapsedMilliseconds);
  }finally{if(prepared)audio_out_unprepare(output);if(output!=IntPtr.Zero)audio_out_destroy(output);}
 }
}
