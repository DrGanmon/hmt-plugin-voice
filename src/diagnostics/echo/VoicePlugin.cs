using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
// hack-my-tizen plugin mode of the voice service (plugin "voice", docs/ARCHITECTURE.md), active when the server's
// supervisor started the process (HMT_ROOT set). No own overlay window: the assistant symbol and hiding the
// doorbell picture go through the server's overlay API. The Home Assistant address and token come from the plugin
// "homeassistant" (dependency), the pipeline and the answer settings from this plugin's settings. The wake word app
// is launched through the server when its heartbeat stops.
static class VoicePlugin {
 static string server="http://127.0.0.1:8097",token,root,plugin;static long since;
 static readonly HttpClient http=new HttpClient(new HttpClientHandler{UseProxy=false}){Timeout=TimeSpan.FromSeconds(40)};
 public static bool Active=>Environment.GetEnvironmentVariable("HMT_ROOT")!=null;
 public static volatile bool StopRequested;
 static JsonElement settings;
 public static string SettingsFile=>Path.Combine(Environment.GetEnvironmentVariable("HMT_ROOT"),"data",Environment.GetEnvironmentVariable("HMT_PLUGIN")??"voice","ht-voice-settings.json");
 static async Task<JsonElement> Call(HttpMethod method,string path,object body=null){
  using var req=new HttpRequestMessage(method,server+path);req.Headers.Authorization=new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",token);
  if(body!=null)req.Content=new StringContent(JsonSerializer.Serialize(body),Encoding.UTF8,"application/json");
  using var r=await http.SendAsync(req);var text=await r.Content.ReadAsStringAsync();if(!r.IsSuccessStatusCode)throw new Exception("server "+(int)r.StatusCode+" "+text);
  return JsonDocument.Parse(text).RootElement.Clone();
 }
 static void Fire(string path,object body){Task.Run(async()=>{try{await Call(HttpMethod.Post,path,body);}catch(Exception e){Console.WriteLine("HMT_CALL_ERROR "+path+" "+e.Message);}});}
 // Registers, writes the answer settings file the service reads per answer, and returns the HA client (or null).
 public static HaAssistant Prepare(){
  root=Environment.GetEnvironmentVariable("HMT_ROOT");plugin=Environment.GetEnvironmentVariable("HMT_PLUGIN")??"voice";
  token=File.ReadAllText(Path.Combine(root,"secrets",plugin,".token-"+(Environment.GetEnvironmentVariable("HMT_PROCESS")??"service"))).Trim();
  var reg=Call(HttpMethod.Post,"/hmt/v1/register",new{pid=System.Diagnostics.Process.GetCurrentProcess().Id,version="1.0.0",capabilities=new[]{"wake","assist"}}).GetAwaiter().GetResult();
  settings=reg.GetProperty("settings");since=reg.GetProperty("since").GetInt64();
  File.WriteAllText(SettingsFile,JsonSerializer.Serialize(new{duck=B("duck"),duck_ratio=N("duck_ratio",0.3),follow_up=S("follow_up","auto"),answer_volume=N("answer_volume",0.75)}));
  var ha=Call(HttpMethod.Get,"/hmt/v1/settings/homeassistant").GetAwaiter().GetResult();
  string url=ha.TryGetProperty("ha_url",out var u)?u.GetString():"",haToken=null;
  // HA token through the server's secret broker (granted in the manifest: uses_secrets homeassistant/token).
  try{haToken=Call(HttpMethod.Get,"/hmt/v1/secrets/homeassistant/token").GetAwaiter().GetResult().GetProperty("value").GetString();}catch(Exception e){Console.WriteLine("HMT_SECRET "+e.Message);}
  if(string.IsNullOrEmpty(url)||string.IsNullOrEmpty(haToken)){Console.WriteLine("HMT_VOICE no Home Assistant connection configured");return null;}
  return HaAssistant.FromValues(url,haToken,S("pipeline_id",""));
 }
 static string S(string k,string d)=>settings.TryGetProperty(k,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():d;
 static double N(string k,double d)=>settings.TryGetProperty(k,out var v)&&v.TryGetDouble(out double n)?n:d;
 static bool B(string k)=>settings.TryGetProperty(k,out var v)&&v.ValueKind==JsonValueKind.True;
 public static void State(AssistantIcon.State s)=>Fire("/hmt/v1/overlay/state",new{state=s.ToString().ToLowerInvariant()});
 public static void HideDoorbell()=>Fire("/hmt/v1/overlay/panel",new{id="doorbell",hide=true});
 public static void Start(){
  new Thread(()=>{while(true){Thread.Sleep(30000);try{object status=null;try{status=JsonDocument.Parse(File.ReadAllText(ServicePaths.Status)).RootElement.Clone();}catch(Exception){}
   Call(HttpMethod.Post,"/hmt/v1/heartbeat",new{status}).GetAwaiter().GetResult();}catch(Exception e){if(e.Message.StartsWith("server 401")){StopRequested=true;return;}}}}){IsBackground=true,Name="hmt-heartbeat"}.Start();
  new Thread(()=>{while(true){try{var r=Call(HttpMethod.Get,"/hmt/v1/events?since="+since+"&wait=25").GetAwaiter().GetResult();since=r.GetProperty("last").GetInt64();
   foreach(var e in r.GetProperty("events").EnumerateArray()){var type=e.GetProperty("type").GetString();var src=e.GetProperty("source").GetString();
    // Own settings or the HA connection (homeassistant plugin) changed: restart with the new configuration.
    if(type=="settings.changed"||type=="secrets.changed"||(src=="homeassistant"&&type=="homeassistant.registered")){Console.WriteLine("HMT_RESTART "+type);StopRequested=true;return;}}}
   catch(Exception e){if(e.Message.StartsWith("server 401")){StopRequested=true;return;}Thread.Sleep(5000);}}}){IsBackground=true,Name="hmt-events"}.Start();
  // Wake word app watchdog: its heartbeat file is written every 5 s while it follows the stream.
  new Thread(()=>{DateTime last=DateTime.MinValue;Thread.Sleep(15000);while(!StopRequested){Thread.Sleep(5000);
   bool alive=File.Exists(ServicePaths.Stage+"ht-wake-heartbeat.txt")&&DateTime.UtcNow-File.GetLastWriteTimeUtc(ServicePaths.Stage+"ht-wake-heartbeat.txt")<TimeSpan.FromSeconds(20);
   if(!alive&&DateTime.UtcNow-last>TimeSpan.FromSeconds(30)){last=DateTime.UtcNow;Console.WriteLine("HMT_WAKE_APP_LAUNCH");Fire("/hmt/v1/apps/launch",new{id="org.example.htwake.Probe"});}}}){IsBackground=true,Name="hmt-wake"}.Start();
 }
}
