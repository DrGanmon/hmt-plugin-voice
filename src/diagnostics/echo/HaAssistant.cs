using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
// Direct TV -> Home Assistant voice request after a local wake word hit. Uses the token and pipeline stored by
// the helper setup page (sdk_tools/ht-assistant.json, 0600, SDK user only). Streams the echo-cancelled audio
// to assist_pipeline/run (STT -> intent, i.e. the selected conversation agent, which may control devices),
// then renders the spoken answer with the pipeline's TTS engine as 16 kHz mono WAV for local playback.
sealed class HaAssistant {
 public const string ConfigPath="/home/owner/share/tmp/sdk_tools/ht-assistant.json";
 const int MaxSpeechSamples=16000*8,FrameSamples=1600;
 readonly string baseUrl,token,pipeline;string connectBase,ttsEngine,ttsLanguage,ttsVoice;bool prepared;
 // One speech queue per request, so a cancelled request can never close the queue of the next one.
 sealed class SpeechSink{
  public readonly BlockingCollection<byte[]> Queue=new BlockingCollection<byte[]>(200);readonly byte[] frame=new byte[FrameSamples*2];int framed,fed;public volatile bool Accepting;
  public void Feed(short[] block){
   if(!Accepting)return;
   Buffer.BlockCopy(block,0,frame,framed*2,block.Length*2);framed+=block.Length;fed+=block.Length;
   if(framed==FrameSamples){Queue.TryAdd((byte[])frame.Clone());framed=0;}
   if(fed>=MaxSpeechSamples)End();
  }
  public void End(){Accepting=false;lock(Queue){if(!Queue.IsAddingCompleted)Queue.CompleteAdding();}}
 }
 volatile SpeechSink sink=new SpeechSink();
 HaAssistant(string baseUrl,string token,string pipeline){this.baseUrl=baseUrl;this.token=token;this.pipeline=pipeline;}
 // Host test: same client with values from the environment (token never on the command line).
 public static int HostTest(string pcmPath,string pipelineId,string answerPath){
  var a=new HaAssistant(Environment.GetEnvironmentVariable("HT_HA_URL"),Environment.GetEnvironmentVariable("HT_HA_TOKEN"),pipelineId);
  a.Prepare();var pcm=File.ReadAllBytes(pcmPath);var block=new short[160];a.BeginSpeech();
  var run=a.Run(()=>Console.WriteLine("HOST_THINKING"),new CancellationTokenSource(40000).Token);
  for(int at=0;at+320<=pcm.Length;at+=320){Buffer.BlockCopy(pcm,at,block,0,320);a.Feed(block);if(at%3200==0)Thread.Sleep(5);}
  a.Finish();var r=run.GetAwaiter().GetResult();
  Console.WriteLine("HOST_TEXT "+r.Text);Console.WriteLine("HOST_ANSWER "+r.Speech);
  if(r.Pcm!=null){File.WriteAllBytes(answerPath,r.Pcm);Console.WriteLine("HOST_ANSWER_AUDIO seconds="+(r.Pcm.Length/32000.0).ToString("0.00",System.Globalization.CultureInfo.InvariantCulture));}
  return 0;
 }
 // Host test of the service flow: recognise, check stop words, ask, then a second question in the same conversation.
 public static int HostConversationTest(string pcmPath,string pipelineId,string followUp){
  var a=new HaAssistant(Environment.GetEnvironmentVariable("HT_HA_URL"),Environment.GetEnvironmentVariable("HT_HA_TOKEN"),pipelineId);a.Prepare();
  var pcm=File.ReadAllBytes(pcmPath);var block=new short[160];a.Reset();a.BeginSpeech();var cancel=new CancellationTokenSource(40000).Token;
  var recognise=a.RecognizeAsync(()=>{},cancel);
  for(int at=0;at+320<=pcm.Length;at+=320){Buffer.BlockCopy(pcm,at,block,0,320);a.Feed(block);if(at%3200==0)Thread.Sleep(5);}
  a.Finish();var text=recognise.GetAwaiter().GetResult();Console.WriteLine("HOST_TEXT "+text+" stop="+IsStop(text));
  var first=a.AskAsync(text,null,cancel).GetAwaiter().GetResult();Console.WriteLine("HOST_ANSWER "+first.Speech+" | conversation="+(first.ConversationId!=null)+" continue="+first.Continue);
  var second=a.AskAsync(followUp,first.ConversationId,cancel).GetAwaiter().GetResult();Console.WriteLine("HOST_FOLLOW_UP "+second.Speech+" | same_conversation="+(second.ConversationId==first.ConversationId));
  var audio=a.SpeakAsync(second.Speech,cancel).GetAwaiter().GetResult();Console.WriteLine("HOST_AUDIO seconds="+((audio?.Length??0)/32000.0).ToString("0.00",System.Globalization.CultureInfo.InvariantCulture));
  return 0;
 }
 public const string MetaPath="/home/owner/share/tmp/sdk_tools/ht-assistant-meta.json";
 // The token comes from the 0600 file of the SDK user; address and pipeline from the non-secret metadata the helper
 // can change without the token (fallback: older combined file). pipelineOptional allows listing pipelines.
 // Plugin mode: address and token from the homeassistant plugin, pipeline from the voice plugin's settings.
 public static HaAssistant FromValues(string url,string tok,string id){
  url=(url??"").TrimEnd('/');id??="";
  if(!Regex.IsMatch(url,@"^https?://[A-Za-z0-9.-]{1,253}(:[0-9]{1,5})?$")||!Regex.IsMatch(tok??"",@"^[A-Za-z0-9._-]{20,512}$")||!(id.Length==0||Regex.IsMatch(id,@"^[A-Za-z0-9]{1,64}$")))throw new Exception("assistant config invalid");
  return new HaAssistant(url,tok,id);
 }
 public static HaAssistant TryLoad(bool pipelineOptional=false){
  if(!File.Exists(ConfigPath))return null;
  string url,tok,id;
  using(var doc=JsonDocument.Parse(File.ReadAllText(ConfigPath))){var r=doc.RootElement;tok=r.GetProperty("token").GetString();url=Str(r,"ha_url");id=Str(r,"pipeline_id");}
  if(File.Exists(MetaPath))using(var meta=JsonDocument.Parse(File.ReadAllText(MetaPath))){var m=meta.RootElement;url=Str(m,"ha_url")??url;id=Str(m,"pipeline_id")??id;}
  url=(url??"").TrimEnd('/');id??="";
  if(!Regex.IsMatch(url,@"^https?://[A-Za-z0-9.-]{1,253}(:[0-9]{1,5})?$")||!Regex.IsMatch(tok,@"^[A-Za-z0-9._-]{20,512}$")||!(pipelineOptional&&id.Length==0||Regex.IsMatch(id,@"^[A-Za-z0-9]{1,64}$")))throw new Exception("assistant config invalid");
  return new HaAssistant(url,tok,id);
 }
 void Resolve(){
  var uri=new Uri(baseUrl);string host=uri.Host;connectBase=baseUrl;
  if(System.Net.IPAddress.TryParse(host,out _))return;
  try{var ip=Array.Find(System.Net.Dns.GetHostAddresses(host),a=>a.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork);if(ip==null)throw new Exception("no IPv4");connectBase=uri.Scheme+"://"+ip+":"+uri.Port;Console.WriteLine("HA_RESOLVE dns "+ip);}
  catch(Exception) when(Getent(host)!=null){var g=Getent(host);connectBase=uri.Scheme+"://"+g+":"+uri.Port;Console.WriteLine("HA_RESOLVE getent "+g);}
  catch(Exception e){var env=Environment.GetEnvironmentVariable("HT_HA_ADDRESS");if(env==null||!System.Net.IPAddress.TryParse(env.Trim(),out var fallback))throw new Exception("cannot resolve "+host+" ("+e.GetType().Name+")");connectBase=uri.Scheme+"://"+fallback+":"+uri.Port;Console.WriteLine("HA_RESOLVE fallback "+fallback);}
 }
 // .local names: dotnet on the TV cannot resolve them, getent can (no helper-provided address in plugin mode).
 static string Getent(string host){
  try{var p=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/usr/bin/getent","hosts "+host){RedirectStandardOutput=true,UseShellExecute=false});
   var line=p.StandardOutput.ReadLine()??"";p.WaitForExit(3000);var addr=line.Split(' ',StringSplitOptions.RemoveEmptyEntries).Length>0?line.Split(' ',StringSplitOptions.RemoveEmptyEntries)[0]:null;
   return addr!=null&&System.Net.IPAddress.TryParse(addr,out var ip)&&ip.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork?addr:null;}catch(Exception){return null;}
 }
 // Plugin mode: the pipelines of the connected Home Assistant (id, name) for the selection on the setup page.
 public System.Collections.Generic.List<(string id,string name)> Pipelines(){
  if(connectBase==null)Resolve();using var cancel=new CancellationTokenSource(10000);
  return Session(async(send,receive)=>{
   await send(new{id=1,type="assist_pipeline/pipeline/list"});var r=await receive();if(!r.GetProperty("success").GetBoolean())throw new Exception("pipelines not available");
   var list=new System.Collections.Generic.List<(string,string)>();foreach(var p in r.GetProperty("result").GetProperty("pipelines").EnumerateArray())list.Add((Str(p,"id"),Str(p,"name")));return list;
  },cancel.Token).GetAwaiter().GetResult();
 }
 // For the setup page: lists pipelines with the stored token, so the browser never needs it again.
 public static int ListPipelines(){
  try{
   var a=TryLoad(true);if(a==null)throw new Exception("no token stored");a.Resolve();
   using var cancel=new CancellationTokenSource(10000);
   var json=a.Session(async(send,receive)=>{
    await send(new{id=1,type="assist_pipeline/pipeline/list"});var r=await receive();if(!r.GetProperty("success").GetBoolean())throw new Exception("pipelines not available");
    var res=r.GetProperty("result");var list=new System.Collections.Generic.List<object>();
    foreach(var p in res.GetProperty("pipelines").EnumerateArray())list.Add(new{id=Str(p,"id"),name=Str(p,"name"),stt_engine=Str(p,"stt_engine"),conversation_engine=Str(p,"conversation_engine"),tts_engine=Str(p,"tts_engine")});
    return JsonSerializer.Serialize(new{pipelines=list,preferred_pipeline=Str(res,"preferred_pipeline")});
   },cancel.Token).GetAwaiter().GetResult();
   Console.WriteLine("HT_PIPELINES "+json);return 0;
  }catch(Exception e){Console.WriteLine("HT_PIPELINES_ERROR "+e.Message);return 1;}
 }
 // Notifications and doorbell: follows the given entities over one long-lived websocket (subscribe_entities, no
 // admin rights needed). Reports the state ("s") and changed attributes ("a") of the initial and changed entries.
 public async Task WatchStates(System.Collections.Generic.List<string> entities,Action<string,string,System.Collections.Generic.IReadOnlyDictionary<string,string>> changed,CancellationToken cancel){
  if(connectBase==null)Resolve();
  static System.Collections.Generic.Dictionary<string,string> Attributes(JsonElement e){
   if(!e.TryGetProperty("a",out var a)||a.ValueKind!=JsonValueKind.Object)return null;var d=new System.Collections.Generic.Dictionary<string,string>();
   foreach(var p in a.EnumerateObject())d[p.Name]=p.Value.ValueKind==JsonValueKind.String?p.Value.GetString():p.Value.GetRawText();return d;}
  static string State(JsonElement e)=>e.TryGetProperty("s",out var s)&&s.ValueKind==JsonValueKind.String?s.GetString():null;
  await Session<int>(async(send,receive)=>{
   await send(new{id=1,type="subscribe_entities",entity_ids=entities});
   while(!cancel.IsCancellationRequested){
    var m=await receive();
    if(m.TryGetProperty("type",out var t)&&t.GetString()=="result"){if(!m.GetProperty("success").GetBoolean())throw new Exception("subscribe failed");continue;}
    if(!m.TryGetProperty("event",out var ev))continue;
    if(ev.TryGetProperty("a",out var add))foreach(var p in add.EnumerateObject())changed(p.Name,State(p.Value),Attributes(p.Value));
    if(ev.TryGetProperty("c",out var change))foreach(var p in change.EnumerateObject())if(p.Value.TryGetProperty("+",out var plus))changed(p.Name,State(plus),Attributes(plus));
   }
   return 0;
  },cancel);
 }
 public HttpClient CameraClient(){
  if(connectBase==null)Resolve();
  var http=new HttpClient(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(10)};
  http.DefaultRequestHeaders.Authorization=new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",token);return http;
 }
 // One camera snapshot scaled by HA/the camera to the display size (JPEG, at most 2 MB); null on a failed request.
 public async Task<byte[]> CameraSnapshot(HttpClient http,string camera,CancellationToken cancel){
  if(!Regex.IsMatch(camera,@"^camera\.[a-z0-9_]{1,100}$"))throw new Exception("camera entity invalid");
  using var r=await http.GetAsync(connectBase+"/api/camera_proxy/"+camera+"?width=640&height=360",cancel);
  if(!r.IsSuccessStatusCode){await Task.Delay(500,cancel);return null;}
  var data=await r.Content.ReadAsByteArrayAsync();return data.Length>0&&data.Length<2<<20?data:null;
 }
 // Live stream of a camera for the doorbell test: HA returns a tokenised HLS path that needs no bearer token.
 public static string CameraStream(string entity){
  if(!Regex.IsMatch(entity??"",@"^camera\.[a-z0-9_]{1,100}$"))throw new Exception("camera entity invalid");
  var a=TryLoad(true);if(a==null)throw new Exception("no token stored");a.Resolve();
  using var cancel=new CancellationTokenSource(15000);
  var path=a.Session(async(send,receive)=>{
   await send(new{id=1,type="camera/stream",entity_id=entity,format="hls"});var r=await receive();
   if(!r.GetProperty("success").GetBoolean())throw new Exception("camera stream not available");
   return r.GetProperty("result").GetProperty("url").GetString();
  },cancel.Token).GetAwaiter().GetResult();
  if(!Regex.IsMatch(path,@"^/api/hls/[A-Za-z0-9._-]+/master_playlist\.m3u8$"))throw new Exception("unexpected stream URL");
  return a.connectBase+path;
 }
 public void Prepare(){
  Resolve();
  using var cancel=new CancellationTokenSource(10000);
  Session(async(send,receive)=>{
   await send(new{id=1,type="assist_pipeline/pipeline/get",pipeline_id=pipeline});
   var info=await receive();if(!info.GetProperty("success").GetBoolean())throw new Exception("pipeline not found");
   var p=info.GetProperty("result");ttsEngine=Str(p,"tts_engine");ttsLanguage=Str(p,"tts_language");ttsVoice=Str(p,"tts_voice");
   return 0;
  },cancel.Token).GetAwaiter().GetResult();
  prepared=true;
 }
 async Task<T> Session<T>(Func<Func<object,Task>,Func<Task<JsonElement>>,Task<T>> body,CancellationToken cancel,Action<ClientWebSocket> opened=null){
  using var ws=new ClientWebSocket();
  await ws.ConnectAsync(new Uri(Regex.Replace(connectBase,"^http","ws")+"/api/websocket"),cancel);
  Func<object,Task> send=async o=>await ws.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(o)),WebSocketMessageType.Text,true,cancel);
  Func<Task<JsonElement>> receive=async()=>{
   var buffer=new byte[65536];using var ms=new MemoryStream();WebSocketReceiveResult r;
   do{r=await ws.ReceiveAsync(buffer,cancel);if(r.MessageType==WebSocketMessageType.Close)throw new Exception("HA closed connection");ms.Write(buffer,0,r.Count);if(ms.Length>1<<20)throw new Exception("HA message too large");}while(!r.EndOfMessage);
   return JsonDocument.Parse(ms.ToArray()).RootElement.Clone();
  };
  if((await receive()).GetProperty("type").GetString()!="auth_required")throw new Exception("HA handshake");
  await send(new{type="auth",access_token=token});
  if((await receive()).GetProperty("type").GetString()!="auth_ok")throw new Exception("HA authentication failed");
  opened?.Invoke(ws);var result=await body(send,receive);
  try{await ws.CloseAsync(WebSocketCloseStatus.NormalClosure,"done",cancel);}catch{}
  return result;
 }
 public bool Prepared=>prepared;
 // Fresh speech queue for the next request (service mode handles many requests with one instance).
 public void Reset(){sink=new SpeechSink();}
 public void BeginSpeech(){sink.Accepting=true;}
 // Called from the capture loop with 160-sample AEC blocks; never blocks (drops if HA is too slow).
 public void Feed(short[] block)=>sink.Feed(block);
 void EndSpeech()=>sink.End();
 public void Finish()=>EndSpeech();
 public sealed class Result{public string Text,Speech;public byte[] Pcm;}
 public async Task<Result> Run(Action thinking,CancellationToken cancel){
  if(!prepared)throw new Exception("assistant not prepared");var mine=sink;
  var result=new Result();
  await Session(async(send,receive)=>{
   await send(new{id=2,type="assist_pipeline/run",start_stage="stt",end_stage="intent",pipeline=pipeline,input=new{sample_rate=16000},timeout=30});
   Task sender=null;
   while(true){
    var m=await receive();if(m.GetProperty("id").GetInt32()!=2)continue;
    if(m.GetProperty("type").GetString()=="result"){if(!m.GetProperty("success").GetBoolean())throw new Exception("pipeline run rejected");continue;}
    var ev=m.GetProperty("event");string kind=ev.GetProperty("type").GetString();var data=ev.TryGetProperty("data",out var d)?d:default;
    Console.WriteLine("HA_EVENT "+kind);Console.Out.Flush();
    if(kind=="run-start"){
     byte handler=(byte)data.GetProperty("runner_data").GetProperty("stt_binary_handler_id").GetInt32();
     sender=Task.Run(async()=>{
      foreach(var chunk in mine.Queue.GetConsumingEnumerable(cancel)){var msg=new byte[chunk.Length+1];msg[0]=handler;Buffer.BlockCopy(chunk,0,msg,1,chunk.Length);await sendBinary(msg);}
      await sendBinary(new[]{handler});
     });
    }
    else if(kind=="stt-vad-end"){mine.End();thinking();}
    else if(kind=="stt-end"){mine.End();thinking();result.Text=data.GetProperty("stt_output").GetProperty("text").GetString();}
    else if(kind=="intent-end"){
     var speech=data.GetProperty("intent_output").GetProperty("response").GetProperty("speech");
     result.Speech=speech.TryGetProperty("plain",out var plain)?plain.GetProperty("speech").GetString():"";
    }
    else if(kind=="error")throw new Exception("HA "+Str(data,"code")+": "+Str(data,"message"));
    else if(kind=="run-end")break;
   }
   mine.End();if(sender!=null)await sender;return 0;
  },cancel,ws=>binarySocket=ws);
  if(!string.IsNullOrWhiteSpace(result.Speech)&&!string.IsNullOrEmpty(ttsEngine))result.Pcm=await Speak(ttsEngine,ttsLanguage,ttsVoice,result.Speech,cancel);
  return result;
 }
 // Service mode splits a request: speech recognition only (so "stop" can be handled locally and never reaches the
 // agent), then the conversation agent with the recognised text and the previous conversation id.
 public async Task<string> RecognizeAsync(Action thinking,CancellationToken cancel){
  if(!prepared)throw new Exception("assistant not prepared");var mine=sink;
  string text=null;
  await Session(async(send,receive)=>{
   await send(new{id=2,type="assist_pipeline/run",start_stage="stt",end_stage="stt",pipeline=pipeline,input=new{sample_rate=16000},timeout=30});
   Task sender=null;
   try{
    while(true){
     var m=await receive();if(m.GetProperty("id").GetInt32()!=2)continue;
     if(m.GetProperty("type").GetString()=="result"){if(!m.GetProperty("success").GetBoolean())throw new Exception("pipeline run rejected");continue;}
     var ev=m.GetProperty("event");string kind=ev.GetProperty("type").GetString();var data=ev.TryGetProperty("data",out var d)?d:default;
     Console.WriteLine("HA_EVENT "+kind);Console.Out.Flush();
     if(kind=="run-start"){
      byte handler=(byte)data.GetProperty("runner_data").GetProperty("stt_binary_handler_id").GetInt32();
      sender=Task.Run(async()=>{
       foreach(var chunk in mine.Queue.GetConsumingEnumerable(cancel)){var msg=new byte[chunk.Length+1];msg[0]=handler;Buffer.BlockCopy(chunk,0,msg,1,chunk.Length);await sendBinary(msg);}
       await sendBinary(new[]{handler});
      });
     }
     else if(kind=="stt-vad-end"){mine.End();thinking();}
     else if(kind=="stt-end"){mine.End();text=data.GetProperty("stt_output").GetProperty("text").GetString();}
     // Nothing said (e.g. an unanswered follow-up window): not an error for the user.
     else if(kind=="error"&&Str(data,"code")=="stt-no-text-recognized"){mine.End();text="";}
     else if(kind=="error")throw new Exception("HA "+Str(data,"code")+": "+Str(data,"message"));
     else if(kind=="run-end")break;
    }
   }finally{mine.End();}
   if(sender!=null)try{await sender;}catch(OperationCanceledException){}
   return 0;
  },cancel,ws=>binarySocket=ws);
  return (text??"").Trim();
 }
 public sealed class Reply{public string Speech,ConversationId;public bool Continue;}
 public async Task<Reply> AskAsync(string text,string conversationId,CancellationToken cancel){
  var reply=new Reply();
  await Session(async(send,receive)=>{
   var run=new System.Collections.Generic.Dictionary<string,object>{{"id",3},{"type","assist_pipeline/run"},{"start_stage","intent"},{"end_stage","intent"},{"pipeline",pipeline},{"input",new{text}},{"timeout",30}};
   if(!string.IsNullOrEmpty(conversationId))run["conversation_id"]=conversationId;
   await send(run);
   while(true){
    var m=await receive();if(m.GetProperty("id").GetInt32()!=3)continue;
    if(m.GetProperty("type").GetString()=="result"){if(!m.GetProperty("success").GetBoolean())throw new Exception("pipeline run rejected");continue;}
    var ev=m.GetProperty("event");string kind=ev.GetProperty("type").GetString();var data=ev.TryGetProperty("data",out var d)?d:default;
    if(kind!="intent-progress"){Console.WriteLine("HA_EVENT "+kind);Console.Out.Flush();}
    if(kind=="intent-end"){
     var output=data.GetProperty("intent_output");var speech=output.GetProperty("response").GetProperty("speech");
     reply.Speech=speech.TryGetProperty("plain",out var plain)?plain.GetProperty("speech").GetString():"";
     reply.ConversationId=Str(output,"conversation_id");
     reply.Continue=output.TryGetProperty("continue_conversation",out var c)&&c.ValueKind==JsonValueKind.True;
    }
    else if(kind=="error")throw new Exception("HA "+Str(data,"code")+": "+Str(data,"message"));
    else if(kind=="run-end")break;
   }
   return 0;
  },cancel);
  return reply;
 }
 public Task<byte[]> SpeakAsync(string message,CancellationToken cancel)=>string.IsNullOrWhiteSpace(message)||string.IsNullOrEmpty(ttsEngine)?Task.FromResult<byte[]>(null):Speak(ttsEngine,ttsLanguage,ttsVoice,message,cancel);
 // Splits an answer at sentence ends into parts of at most ~250 characters (the first one shorter, so playback
 // starts early); overlong sentences are split at commas or spaces. Nothing is dropped.
 public static System.Collections.Generic.List<string> SplitSpeech(string text,int first=120,int rest=250){
  var parts=new System.Collections.Generic.List<string>();var current=new StringBuilder();
  foreach(Match m in Regex.Matches((text??"").Trim(),@"[^.!?…\n]+[.!?…]*\s*|\n+")){
   var sentence=m.Value;int limit=parts.Count==0?first:rest;
   while(sentence.Length>limit){
    int cut=sentence.LastIndexOfAny(new[]{',',';',':'},limit-1);if(cut<limit/3)cut=sentence.LastIndexOf(' ',limit-1);if(cut<1)cut=limit-1;
    if(current.Length>0){parts.Add(current.ToString().Trim());current.Clear();}
    parts.Add(sentence.Substring(0,cut+1).Trim());sentence=sentence.Substring(cut+1);limit=rest;
   }
   if(current.Length+sentence.Length>limit&&current.Length>0){parts.Add(current.ToString().Trim());current.Clear();}
   current.Append(sentence);
  }
  if(current.ToString().Trim().Length>0)parts.Add(current.ToString().Trim());
  parts.RemoveAll(p=>p.Length==0);return parts;
 }
 // Local stop words after the wake word; matched on the recognised text only, never sent to the agent.
 static readonly string[] StopWords={"stop","stopp","halt","abbrechen","abbruch","ruhe","aufhören","hör auf","sei still","schluss","stopp bitte","stop bitte","bitte stopp","bitte stop","still","pause"};
 public static bool IsStop(string text){
  var t=Regex.Replace((text??"").ToLowerInvariant(),@"[^\p{L}\p{N} ]"," ");
  t=Regex.Replace(t,@"\s+"," ").Trim();
  t=Regex.Replace(t,@"^(okay|ok|o k|hey)?\s*(nabu|naboo|nabo)?\s*","").Trim();
  return Array.IndexOf(StopWords,t)>=0;
 }
 ClientWebSocket binarySocket;
 Task sendBinary(byte[] msg)=>binarySocket.SendAsync(msg,WebSocketMessageType.Binary,true,CancellationToken.None);
 static string Str(JsonElement e,string name)=>e.ValueKind==JsonValueKind.Object&&e.TryGetProperty(name,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;
 // Renders the answer with the pipeline's TTS engine as 16 kHz mono S16 WAV and returns the PCM samples.
 async Task<byte[]> Speak(string engine,string language,string voice,string message,CancellationToken cancel){
  using var http=new HttpClient(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(60)};
  http.DefaultRequestHeaders.Authorization=new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",token);
  var options=new System.Collections.Generic.Dictionary<string,object>{{"preferred_format","wav"},{"preferred_sample_rate",16000},{"preferred_sample_channels",1}};if(voice!=null)options["voice"]=voice;
  var body=new System.Collections.Generic.Dictionary<string,object>{{"engine_id",engine},{"message",message},{"options",options}};if(language!=null)body["language"]=language;
  using var response=await http.PostAsync(connectBase+"/api/tts_get_url",new StringContent(JsonSerializer.Serialize(body),Encoding.UTF8,"application/json"),cancel);response.EnsureSuccessStatusCode();
  using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync());var url=doc.RootElement.GetProperty("url").GetString();
  var path=new Uri(url).PathAndQuery;if(!path.StartsWith("/api/tts_proxy/"))throw new Exception("unexpected TTS URL");
  var wav=await http.GetByteArrayAsync(connectBase+path);return WavPcm(wav);
 }
 public static byte[] WavPcm(byte[] wav){
  if(wav.Length<44||Encoding.ASCII.GetString(wav,0,4)!="RIFF"||Encoding.ASCII.GetString(wav,8,4)!="WAVE")throw new Exception("TTS answer is not WAV");
  int at=12,rate=0,channels=0,bits=0;
  while(at+8<=wav.Length){
   string id=Encoding.ASCII.GetString(wav,at,4);int size=BitConverter.ToInt32(wav,at+4);
   // Streamed WAV from HA may carry an unknown data size (0xFFFFFFFF): the data then runs to the end of the file.
   if(id=="data"){if(rate!=16000||channels!=1||bits!=16)throw new Exception("TTS WAV is "+rate+" Hz, "+channels+" ch, "+bits+" bit");int n=size<0||size>wav.Length-at-8?wav.Length-at-8:size;var pcm=new byte[n-n%2];Buffer.BlockCopy(wav,at+8,pcm,0,pcm.Length);return pcm;}
   if(size<0||at+8+size>wav.Length)throw new Exception("WAV chunk");
   if(id=="fmt "){channels=BitConverter.ToInt16(wav,at+10);rate=BitConverter.ToInt32(wav,at+12);bits=BitConverter.ToInt16(wav,at+22);}
   at+=8+size+(size&1);
  }
  throw new Exception("WAV without data");
 }
 public static void SelfTest(){
  var pcm=new byte[]{1,0,2,0};var wav=new byte[44+pcm.Length];
  Encoding.ASCII.GetBytes("RIFF").CopyTo(wav,0);BitConverter.GetBytes(36+pcm.Length).CopyTo(wav,4);Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(wav,8);
  BitConverter.GetBytes(16).CopyTo(wav,16);BitConverter.GetBytes((short)1).CopyTo(wav,20);BitConverter.GetBytes((short)1).CopyTo(wav,22);BitConverter.GetBytes(16000).CopyTo(wav,24);
  BitConverter.GetBytes(32000).CopyTo(wav,28);BitConverter.GetBytes((short)2).CopyTo(wav,32);BitConverter.GetBytes((short)16).CopyTo(wav,34);Encoding.ASCII.GetBytes("data").CopyTo(wav,36);BitConverter.GetBytes(pcm.Length).CopyTo(wav,40);pcm.CopyTo(wav,44);
  var o=WavPcm(wav);if(o.Length!=4||o[0]!=1||o[2]!=2)throw new Exception("wav parse");
  BitConverter.GetBytes(-1).CopyTo(wav,40);o=WavPcm(wav);if(o.Length!=4)throw new Exception("streamed wav parse");BitConverter.GetBytes(pcm.Length).CopyTo(wav,40);
  BitConverter.GetBytes(22050).CopyTo(wav,24);try{WavPcm(wav);throw new InvalidOperationException();}catch(InvalidOperationException){throw new Exception("accepted 22050 Hz");}catch(Exception){}
  var h=new HaAssistant("http://x","t","p");h.BeginSpeech();var b=new short[160];for(int i=0;i<MaxSpeechSamples/160;i++)h.Feed(b);if(h.sink.Accepting||h.sink.Queue.Count!=MaxSpeechSamples/FrameSamples)throw new Exception("speech bound");
  var story=string.Concat(System.Linq.Enumerable.Repeat("Es war einmal ein Fernseher, der zuhören konnte. Er wartete geduldig auf sein Wort, und wenn es kam, hörte er genau hin! ",12))+string.Concat(System.Linq.Enumerable.Repeat("sehr lang ",60));
  var pieces=SplitSpeech(story);if(string.Join(" ",pieces).Replace(" ","")!=story.Replace(" ","").Trim()||pieces[0].Length>120||pieces.Exists(x=>x.Length>250)||pieces.Count<8)throw new Exception("split speech");
  if(SplitSpeech("Kurz.").Count!=1||SplitSpeech("").Count!=0)throw new Exception("split speech short");
  foreach(var t in new[]{" Stopp.","Okay Nabu, stop!","ok nabu stopp","Hör auf","Halt!","sei still"})if(!IsStop(t))throw new Exception("stop not recognised: "+t);
  foreach(var t in new[]{"Wie spät ist es?","Stoppuhr starten","Wohnzimmer Licht aus","",null})if(IsStop(t))throw new Exception("false stop: "+t);
  Console.WriteLine("PASS assistant client: WAV parsing, 8 s speech bound, local stop words, sentence-wise answer split");
 }
}
