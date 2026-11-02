using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
// hack-my-tizen plugin mode of the voice service (plugin "voice", docs/ARCHITECTURE.md), active when the server's
// supervisor started the process (HMT_ROOT set). No own overlay window: the assistant symbol and hiding the
// doorbell picture go through the server's overlay API. The Home Assistant address comes from the plugin
// "homeassistant" (dependency), its token from the secret broker (granted), the pipeline and the answer settings
// from this plugin's settings. The wake word app is launched through the server when its heartbeat stops.
static class VoicePlugin {
 static HmtClient hmt;
 public static bool Active=>HmtClient.Active;
 public static volatile bool StopRequested;
 public static string SettingsFile=>Path.Combine(Environment.GetEnvironmentVariable("HMT_ROOT"),"data",Environment.GetEnvironmentVariable("HMT_PLUGIN")??"voice","ht-voice-settings.json");
 static readonly object[] UiSections=new object[]{
  new{title="Aktivierungswort",fields=new[]{"wake_word","wake_threshold","wake_threshold_answer","wake_models"},hint="Fertige Wörter oder ein eigenes openWakeWord-Modell (.tflite). Die Wake-Word-App wechselt innerhalb weniger Sekunden."},
  new{title="Pipeline",fields=new[]{"pipeline_id"},hint="ID der Home-Assistant-Sprachpipeline (Einstellungen → Sprachassistenten). Die Verbindung kommt vom Plugin homeassistant."},
  new{title="Antwort",fields=new[]{"answer_volume","duck","duck_ratio","follow_up"},hint="Lautstärke der Antwort (0,2–1), Absenkung der laufenden App (0,05–0,9) und Folgefragen."}};
 static readonly object Ui=new{sections=UiSections};
 // Registers, writes the answer settings file the service reads per answer, and returns the HA client (or null).
 public static HaAssistant Prepare(){
  hmt=new HmtClient("voice","service");hmt.Register("1.5.1",new[]{"wake","assist"},Ui);
  File.WriteAllText(SettingsFile,JsonSerializer.Serialize(new{duck=hmt.B("duck"),duck_ratio=hmt.N("duck_ratio",0.3),follow_up=hmt.S("follow_up","auto"),answer_volume=hmt.N("answer_volume",0.75)}));
  WriteWakeSelection();
  var ha=hmt.Call(HttpMethod.Get,"/hmt/v1/settings/homeassistant");
  string url=ha.TryGetProperty("ha_url",out var u)?u.GetString():"",haToken=null;
  // HA token through the server's secret broker (granted in the manifest: uses_secrets homeassistant/token).
  try{haToken=hmt.Secret("homeassistant","token");}catch(Exception e){Console.WriteLine("HMT_SECRET "+e.Message);}
  if(string.IsNullOrEmpty(url)||string.IsNullOrEmpty(haToken)){Console.WriteLine("HMT_VOICE no Home Assistant connection configured");return null;}
  var assistant=HaAssistant.FromValues(url,haToken,hmt.S("pipeline_id",""));
  // Pipelines of the connected Home Assistant as a selection list on the setup page (registered again with them).
  try{var choices=assistant.Pipelines().Select(p=>new{value=p.id,label=p.name}).ToArray();hmt.Register("1.5.1",new[]{"wake","assist"},new{sections=UiSections,choices=new{pipeline_id=choices}});Console.WriteLine("HMT_PIPELINES "+choices.Length);}
  catch(Exception e){Console.WriteLine("HMT_PIPELINES_ERROR "+e.Message);}
  return assistant;
 }
 [System.Runtime.InteropServices.DllImport("libc.so.6")] static extern int chmod(string path,uint mode);
 // Wake word selection for the wake word app (app context): bundled id or an uploaded model, copied into a folder
 // this service owns (the app reads files the service writes; the server's upload area is not assumed readable).
 static void WriteWakeSelection(){
  string word=hmt.S("wake_word","ok_nabu"),dir=ServicePaths.Stage+"ht-wake-models/";
  if(word.StartsWith("custom:")){
   string file=word.Substring(7),source=Path.Combine(hmt.Root,"uploads",hmt.Plugin,"wake_models",file);
   if(System.Text.RegularExpressions.Regex.IsMatch(file,@"^[a-z0-9_-]{1,40}\.tflite$")&&File.Exists(source)){Directory.CreateDirectory(dir);chmod(dir,0x1ed);File.Copy(source,dir+file,true);chmod(dir+file,0x1a4);}
   else{Console.WriteLine("HMT_WAKE_MODEL missing "+file+", using ok_nabu");word="ok_nabu";}
  }
  var path=ServicePaths.Stage+"ht-wake-model.json";
  File.WriteAllText(path,JsonSerializer.Serialize(new{model=word,threshold=hmt.N("wake_threshold",0.7),answer=hmt.N("wake_threshold_answer",0.45)}));chmod(path,0x1a4);
  Console.WriteLine("HMT_WAKE_MODEL "+word);
 }
 public static void Report(string id,object report)=>hmt?.Fire("/hmt/v1/reports/"+id,report);
 public static void State(AssistantIcon.State s)=>hmt.Fire("/hmt/v1/overlay/state",new{state=s.ToString().ToLowerInvariant()});
 public static void HideDoorbell()=>hmt.Fire("/hmt/v1/overlay/panel",new{id="doorbell",hide=true});
 public static void Start(){
  RequestTimings.Publish();
  hmt.StartHeartbeat(()=>{try{return JsonDocument.Parse(File.ReadAllText(ServicePaths.Status)).RootElement.Clone();}catch(Exception){return null;}},30,()=>StopRequested=true);
  // Own settings, the HA token or the HA connection (homeassistant plugin restarted) changed: restart with them.
  hmt.StartEvents((type,source,data)=>{if(type=="settings.changed"||type=="secrets.changed"||type=="uploads.changed"||(source=="homeassistant"&&type=="homeassistant.registered")){Console.WriteLine("HMT_RESTART "+type);StopRequested=true;}},()=>StopRequested=true);
  // Wake word app watchdog: its heartbeat file is written every 5 s while it follows the stream.
  new Thread(()=>{DateTime last=DateTime.MinValue;Thread.Sleep(15000);while(!StopRequested){Thread.Sleep(5000);
   bool alive=File.Exists(ServicePaths.Stage+"ht-wake-heartbeat.txt")&&DateTime.UtcNow-File.GetLastWriteTimeUtc(ServicePaths.Stage+"ht-wake-heartbeat.txt")<TimeSpan.FromSeconds(20);
   if(!alive&&DateTime.UtcNow-last>TimeSpan.FromSeconds(30)){last=DateTime.UtcNow;Console.WriteLine("HMT_WAKE_APP_LAUNCH");hmt.Fire("/hmt/v1/apps/launch",new{id="org.example.htwake.Probe"});}}}){IsBackground=true,Name="hmt-wake"}.Start();
 }
}
// Timings of the last 10 requests for the plugin's tab on the setup page (server report "requests"). Only times,
// lengths and tool names, never the recognised text or the answer. Kept in the plugin's data folder across restarts.
static class RequestTimings {
 public sealed class Entry{public string Time,Score,Result,Tools;public int Turn,TextChars,AnswerChars;public long SpeechEnd=-1,Recognized=-1,FirstDelta=-1,FirstText=-1,AgentDone=-1,FirstAudio=-1,PlayMs=-1;
  [System.Text.Json.Serialization.JsonIgnore]public System.Collections.Generic.List<string> ToolList{set=>Tools=value.Count==0?"–":string.Join(", ",value);}}
 static readonly object gate=new object();static System.Collections.Generic.List<Entry> entries;
 static string File_=>Path.Combine(Path.GetDirectoryName(VoicePlugin.SettingsFile),"ht-voice-requests.json");
 static readonly System.Globalization.CultureInfo ci=System.Globalization.CultureInfo.InvariantCulture;
 public static void Add(Entry e,string result){
  if(e==null||!VoicePlugin.Active)return;e.Time=DateTime.Now.ToString("HH:mm:ss",ci);e.Result=result.Length>80?result.Substring(0,80):result;
  lock(gate){Load();entries.Insert(0,e);if(entries.Count>10)entries.RemoveRange(10,entries.Count-10);try{File.WriteAllText(File_,JsonSerializer.Serialize(entries));}catch(Exception){}}
  Publish();
 }
 static void Load(){if(entries!=null)return;try{entries=JsonSerializer.Deserialize<System.Collections.Generic.List<Entry>>(File.ReadAllText(File_))??new System.Collections.Generic.List<Entry>();}catch(Exception){entries=new System.Collections.Generic.List<Entry>();}}
 static string S(long ms)=>ms<0?"–":(ms/1000.0).ToString("0.0",ci)+" s";
 static string D(long a,long b)=>a<0||b<0?"–":S(b-a);
 public static void Publish(){
  object[] rows;lock(gate){Load();rows=entries.Select(e=>(object)new object[]{e.Time,e.Score,S(e.SpeechEnd),D(e.SpeechEnd,e.Recognized),D(e.Recognized,e.FirstDelta),D(e.Recognized,e.AgentDone),e.Tools??"–",S(e.FirstAudio),e.PlayMs<0?"–":S(e.PlayMs),e.TextChars+" / "+e.AnswerChars,e.Result}).ToArray();}
  VoicePlugin.Report("requests",new{title="Letzte Anfragen",hint="Zeiten ab Wake Word (Folgefrage: ab Zuhörbeginn). Spracherkennung = Sprechende bis Text, KI = Text bis erstes Wort bzw. fertige Antwort.",
   columns=new[]{"Zeit","Wake-Score","Sprechende","Spracherkennung","KI erstes Wort","KI fertig","Werkzeuge","Erster Ton","Antwortdauer","Zeichen Frage / Antwort","Ergebnis"},rows});
 }
}
