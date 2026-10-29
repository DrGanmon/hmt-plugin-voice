// Diagnostic only. Must obtain fresh user permission before running on TV.
// ABI inferred from this TV's ARM32 library; no power/recognition/mic setters.
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
class FarfieldProbe {
 const string Lib="libfarfield-voice-api.so.0";
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void AudioCallback(IntPtr data,int length,IntPtr user);
 [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern IntPtr farfield_voice_init();
 [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int farfield_voice_register_audio_cb(IntPtr handle,AudioCallback cb,IntPtr user);
 [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int farfield_voice_unregister_audio_cb(IntPtr handle);
 [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int farfield_voice_final(IntPtr handle);
 [DllImport("libglib-2.0.so.0",CallingConvention=CallingConvention.Cdecl)] static extern int g_main_context_iteration(IntPtr context,int mayBlock);
 static long count,bytes;static int invalid;
 static readonly AudioCallback Callback=(data,length,user)=>{
  // Count only: never dereference, copy, print, save or transmit microphone data.
  if(data==IntPtr.Zero||length<=0||length>1048576){Interlocked.Increment(ref invalid);return;}
  Interlocked.Increment(ref count);Interlocked.Add(ref bytes,length);
 };
 static int Main(){
  new Thread(()=>{Thread.Sleep(11000);Environment.Exit(124);}){IsBackground=true}.Start();
  IntPtr handle=IntPtr.Zero;bool registered=false;
  try{
   handle=farfield_voice_init();if(handle==IntPtr.Zero){Console.WriteLine("INIT_FAILED");return 2;}
   int rc=farfield_voice_register_audio_cb(handle,Callback,IntPtr.Zero);Console.WriteLine("REGISTER "+rc);Console.Out.Flush();
   if(rc!=0)return 3;registered=true;
   var clock=Stopwatch.StartNew();
   while(clock.ElapsedMilliseconds<8000){g_main_context_iteration(IntPtr.Zero,0);Thread.Sleep(5);}
   Console.WriteLine("COUNTERS callbacks="+count+" bytes="+bytes+" invalid="+invalid);
   // No callbacks is a valid diagnostic outcome, not proof that no mic exists.
   return 0;
  }catch(Exception e){Console.WriteLine("ERROR "+e.GetType().Name);return 4;}
  finally{
   if(registered)Console.WriteLine("UNREGISTER "+farfield_voice_unregister_audio_cb(handle));
   if(handle!=IntPtr.Zero)Console.WriteLine("FINAL "+farfield_voice_final(handle));
   GC.KeepAlive(Callback);
  }
 }
}
