using System;
static class GuidedPlan {
 public const int DurationMs=20000;
 public static int Phase(int elapsedMs)=>elapsedMs<8000?0:elapsedMs<16000?1:elapsedMs<20000?2:3;
 public static void SelfTest(){
  if(Phase(0)!=0||Phase(7999)!=0||Phase(8000)!=1||Phase(15999)!=1||Phase(16000)!=2||Phase(19999)!=2||Phase(20000)!=3)throw new Exception("guided cue boundaries");
  Console.WriteLine("PASS guided cue boundaries: quiet 0-8s, speak 8-16s, quiet 16-20s");
 }
}
