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
 BlockingCollection<byte[]> audio=new BlockingCollection<byte[]>(200);
 readonly byte[] frame=new byte[FrameSamples*2];int framed,fed;volatile bool accepting;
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
 public static HaAssistant TryLoad(){
  if(!File.Exists(ConfigPath))return null;
  using var doc=JsonDocument.Parse(File.ReadAllText(ConfigPath));var r=doc.RootElement;
  string url=r.GetProperty("ha_url").GetString().TrimEnd('/'),tok=r.GetProperty("token").GetString(),id=r.GetProperty("pipeline_id").GetString();
  if(!Regex.IsMatch(url,@"^https?://[A-Za-z0-9.-]{1,253}(:[0-9]{1,5})?$")||!Regex.IsMatch(tok,@"^[A-Za-z0-9._-]{20,512}$")||!Regex.IsMatch(id,@"^[A-Za-z0-9]{1,64}$"))throw new Exception("assistant config invalid");
  return new HaAssistant(url,tok,id);
 }
 // Resolves the host (falling back to HT_HA_ADDRESS from the launcher's shell), connects once, authenticates and
 // loads the pipeline's TTS settings before the microphone opens; this also JIT-compiles the network code so the
 // capture loop is not starved later.
 public void Prepare(){
  var uri=new Uri(baseUrl);string host=uri.Host;connectBase=baseUrl;
  if(System.Net.IPAddress.TryParse(host,out _)){}
  else{
   try{var ip=Array.Find(System.Net.Dns.GetHostAddresses(host),a=>a.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork);if(ip==null)throw new Exception("no IPv4");connectBase=uri.Scheme+"://"+ip+":"+uri.Port;Console.WriteLine("HA_RESOLVE dns "+ip);}
   catch(Exception e){var env=Environment.GetEnvironmentVariable("HT_HA_ADDRESS");if(env==null||!System.Net.IPAddress.TryParse(env.Trim(),out var fallback))throw new Exception("cannot resolve "+host+" ("+e.GetType().Name+")");connectBase=uri.Scheme+"://"+fallback+":"+uri.Port;Console.WriteLine("HA_RESOLVE fallback "+fallback);}
  }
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
 public void Reset(){accepting=false;framed=0;fed=0;audio=new BlockingCollection<byte[]>(200);}
 public void BeginSpeech(){accepting=true;}
 // Called from the capture loop with 160-sample AEC blocks; never blocks (drops if HA is too slow).
 public void Feed(short[] block){
  if(!accepting)return;
  Buffer.BlockCopy(block,0,frame,framed*2,block.Length*2);framed+=block.Length;fed+=block.Length;
  if(framed==FrameSamples){audio.TryAdd((byte[])frame.Clone());framed=0;}
  if(fed>=MaxSpeechSamples)EndSpeech();
 }
 void EndSpeech(){accepting=false;if(!audio.IsAddingCompleted)audio.CompleteAdding();}
 public void Finish()=>EndSpeech();
 public sealed class Result{public string Text,Speech;public byte[] Pcm;}
 public async Task<Result> Run(Action thinking,CancellationToken cancel){
  if(!prepared)throw new Exception("assistant not prepared");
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
      foreach(var chunk in audio.GetConsumingEnumerable(cancel)){var msg=new byte[chunk.Length+1];msg[0]=handler;Buffer.BlockCopy(chunk,0,msg,1,chunk.Length);await sendBinary(msg);}
      await sendBinary(new[]{handler});
     });
    }
    else if(kind=="stt-vad-end"){EndSpeech();thinking();}
    else if(kind=="stt-end"){EndSpeech();thinking();result.Text=data.GetProperty("stt_output").GetProperty("text").GetString();}
    else if(kind=="intent-end"){
     var speech=data.GetProperty("intent_output").GetProperty("response").GetProperty("speech");
     result.Speech=speech.TryGetProperty("plain",out var plain)?plain.GetProperty("speech").GetString():"";
    }
    else if(kind=="error")throw new Exception("HA "+Str(data,"code")+": "+Str(data,"message"));
    else if(kind=="run-end")break;
   }
   EndSpeech();if(sender!=null)await sender;return 0;
  },cancel,ws=>binarySocket=ws);
  if(!string.IsNullOrWhiteSpace(result.Speech)&&!string.IsNullOrEmpty(ttsEngine))result.Pcm=await Speak(ttsEngine,ttsLanguage,ttsVoice,result.Speech,cancel);
  return result;
 }
 ClientWebSocket binarySocket;
 Task sendBinary(byte[] msg)=>binarySocket.SendAsync(msg,WebSocketMessageType.Binary,true,CancellationToken.None);
 static string Str(JsonElement e,string name)=>e.ValueKind==JsonValueKind.Object&&e.TryGetProperty(name,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;
 // Renders the answer with the pipeline's TTS engine as 16 kHz mono S16 WAV and returns the PCM samples.
 async Task<byte[]> Speak(string engine,string language,string voice,string message,CancellationToken cancel){
  using var http=new HttpClient(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(20)};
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
  var h=new HaAssistant("http://x","t","p");h.BeginSpeech();var b=new short[160];for(int i=0;i<MaxSpeechSamples/160;i++)h.Feed(b);if(h.accepting||h.audio.Count!=MaxSpeechSamples/FrameSamples)throw new Exception("speech bound");
  Console.WriteLine("PASS assistant client: WAV parsing and 8 s speech bound");
 }
}
