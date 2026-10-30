using System;
using System.Net.Http;
using System.IO;
static class AssistUpload {
 public static void Send(short[] raw,int rawOffset,short[] clean,int cleanOffset,int count){
  var uri=new Uri(Environment.GetEnvironmentVariable("HT_ASSIST_URL"));
  if(uri.Scheme!="http"||!uri.IsLoopback&&!System.Net.IPAddress.TryParse(uri.Host,out _))throw new Exception("invalid test receiver");
  if(count<1||count>16000*9)throw new Exception("speech upload bound");
  // Planar little-endian PCM: raw first, AEC second. No files or HA credentials on TV.
  var data=new byte[count*4];
  for(int i=0;i<count;i++){short a=raw[rawOffset+i],b=clean[cleanOffset+i];data[i*2]=(byte)a;data[i*2+1]=(byte)(a>>8);data[count*2+i*2]=(byte)b;data[count*2+i*2+1]=(byte)(b>>8);}
  using(var client=new HttpClient(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(10)}){
   using(var content=new ByteArrayContent(data)){
    content.Headers.ContentType=new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
    using(var response=client.PostAsync(uri,content).GetAwaiter().GetResult())response.EnsureSuccessStatusCode();
   }
  }
  Array.Clear(data,0,data.Length);Console.WriteLine("ASSIST_UPLOAD_ACCEPTED");
 }
}
