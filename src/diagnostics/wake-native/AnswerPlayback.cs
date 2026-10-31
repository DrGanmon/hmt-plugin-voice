using System;
using System.IO;
// Answer playback test of the packaged app; the audio code is shared with EchoProbe (common-audio/AnswerAudio.cs).
partial class Program {
 static void PlayAnswer(string path,bool duck=false){
  var data=File.ReadAllBytes(path);if(data.Length==0||data.Length>16000*2*15)throw new Exception("answer size");
  AnswerAudio.Play(data,duck);
 }
}
