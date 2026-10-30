using System;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
// Installs one separate diagnostic TPK through sdbd's `0 vd_appinstall`, the path used for the working WGTs.
// Same minimal SDB wire protocol as src/helper/service/adb.js (CNXN -> OPEN -> WRTE/OKAY/CLSE, no AUTH).
// `--launch` starts one allowed app through `0 was_execute` (used by the helper's open-ui); never kills or uninstalls.
// Fixed package/app IDs and staging directory only.
class Program {
 const uint CNXN=0x4e584e43,OPEN=0x4e45504f,OKAY=0x59414b4f,WRTE=0x45545257,CLSE=0x45534c43,AUTH=0x48545541;
 const int Port=26101,MaxPayload=4096,LocalId=12345,WatchdogMs=150000;
 static readonly string[] Packages={"org.example.htwake","org.example.htmin"};
 // The test app, plus the previously recorded foreground app for an explicitly approved restore.
 static readonly string[] Apps={"org.example.htwake.Probe","org.example.htmin.Probe","com.samsung.tv.cobalt-yt"};
 static readonly Regex TpkPath=new Regex(@"^/home/owner/share/tmp/sdk_tools/[A-Za-z0-9_.-]{1,96}\.tpk$");
 static uint Checksum(byte[] d){uint t=0;foreach(var b in d)t+=b;return t;}
 static byte[] Encode(uint cmd,uint a1,uint a2,string payload){
  var data=payload==null?new byte[0]:Encoding.UTF8.GetBytes(payload+"\0");var p=new byte[24+data.Length];
  BitConverter.GetBytes(cmd).CopyTo(p,0);BitConverter.GetBytes(a1).CopyTo(p,4);BitConverter.GetBytes(a2).CopyTo(p,8);
  BitConverter.GetBytes((uint)data.Length).CopyTo(p,12);BitConverter.GetBytes(Checksum(data)).CopyTo(p,16);BitConverter.GetBytes(cmd^0xFFFFFFFF).CopyTo(p,20);
  data.CopyTo(p,24);return p;
 }
 static void ReadExact(Stream s,byte[] b){for(int at=0;at<b.Length;){int n=s.Read(b,at,b.Length-at);if(n<=0)throw new IOException("sdbd closed");at+=n;}}
 static (uint cmd,uint a1,uint a2,byte[] data) Receive(Stream s){
  var h=new byte[24];ReadExact(s,h);uint cmd=BitConverter.ToUInt32(h,0),len=BitConverter.ToUInt32(h,12);
  if(BitConverter.ToUInt32(h,20)!=(cmd^0xFFFFFFFF))throw new IOException("bad magic");if(len>MaxPayload)throw new IOException("oversized payload");
  var d=new byte[len];ReadExact(s,d);if(Checksum(d)!=BitConverter.ToUInt32(h,16))throw new IOException("bad checksum");
  return (cmd,BitConverter.ToUInt32(h,4),BitConverter.ToUInt32(h,8),d);
 }
 static string Name(uint c)=>Encoding.ASCII.GetString(BitConverter.GetBytes(c));
 static NetworkStream Connect(TcpClient c){
  c.Connect("127.0.0.1",Port);var s=c.GetStream();s.ReadTimeout=WatchdogMs;var hello=Encode(CNXN,0x01000000,MaxPayload,"host::");s.Write(hello,0,hello.Length);
  for(;;){var p=Receive(s);if(p.cmd==AUTH)throw new IOException("sdbd asked for key auth");if(p.cmd==CNXN){Console.WriteLine("SDB_CONNECTED max_payload="+p.a2);return s;}Console.WriteLine("SDB_IGNORED "+Name(p.cmd));}
 }
 static string Validate(string package,string path){
  if(!Packages.Contains(package))return "package not allowed";
  if(!TpkPath.IsMatch(path))return "path not allowed";
  if(!File.Exists(path))return "package file missing";
  return null;
 }
 static int Install(string package,string path)=>Shell("0 vd_appinstall "+package+" "+path);
 static int Launch(string app)=>Shell("0 was_execute "+app);
 static int Shell(string command){
  using var client=new TcpClient();var s=Connect(client);var output=new StringBuilder();uint remote=0;
  var open=Encode(OPEN,LocalId,0,"shell:"+command);s.Write(open,0,open.Length);Console.WriteLine("SDB_OPEN "+command);
  for(;;){
   var p=Receive(s);
   if(p.cmd==OKAY&&p.a2==LocalId){remote=p.a1;continue;}
   if(p.cmd==WRTE&&p.a2==LocalId){var text=Encoding.UTF8.GetString(p.data);output.Append(text);Console.Write(text);var ack=Encode(OKAY,LocalId,p.a1,null);s.Write(ack,0,ack.Length);continue;}
   if(p.cmd==CLSE&&p.a2==LocalId){if(remote!=0){var close=Encode(CLSE,LocalId,remote,null);s.Write(close,0,close.Length);}break;}
   Console.WriteLine("SDB_IGNORED "+Name(p.cmd));
  }
  // Output formats are not verified; success is judged afterwards via pkginfo, installer log or the app log.
  Console.WriteLine();Console.WriteLine("SDB_STREAM_CLOSED bytes="+output.Length);
  Console.WriteLine("MARKER_INSTALL_COMPLETED="+(output.ToString().IndexOf("install completed",StringComparison.OrdinalIgnoreCase)>=0));return 0;
 }
 static int SelfTest(){
  var p=Encode(OPEN,LocalId,0,"shell:x");var r=Receive(new MemoryStream(p));
  if(r.cmd!=OPEN||r.a1!=LocalId||Encoding.UTF8.GetString(r.data)!="shell:x\0")throw new Exception("roundtrip");
  p[30]^=1;try{Receive(new MemoryStream(p));throw new Exception("checksum not checked");}catch(IOException){}
  if(Name(CNXN)!="CNXN"||Name(WRTE)!="WRTE"||Name(CLSE)!="CLSE"||Name(OKAY)!="OKAY"||Name(AUTH)!="AUTH")throw new Exception("command codes");
  foreach(var bad in new[]{("org.example.other","/home/owner/share/tmp/sdk_tools/a.tpk"),("org.example.htmin","/tmp/a.tpk"),("org.example.htmin","/home/owner/share/tmp/sdk_tools/../a.tpk"),("org.example.htmin","/home/owner/share/tmp/sdk_tools/a.tpk;reboot"),("org.example.htmin","/home/owner/share/tmp/sdk_tools/a.wgt")})
   if(Validate(bad.Item1,bad.Item2)==null)throw new Exception("accepted "+bad.Item2);
  foreach(var bad in new[]{"org.example.htwake","org.example.htwake.Probe;reboot","com.samsung.tv.other"})if(Apps.Contains(bad))throw new Exception("accepted "+bad);
  Console.WriteLine("PASS selftest: packet framing, checksum, command codes, package/path allowlist, app allowlist");return 0;
 }
 static int Main(string[] args){
  new Thread(()=>{Thread.Sleep(WatchdogMs);Console.WriteLine("WATCHDOG");Environment.Exit(124);}){IsBackground=true}.Start();
  try{
   if(args.Length==1&&args[0]=="--selftest")return SelfTest();
   if(args.Length==1&&args[0]=="--handshake"){using var c=new TcpClient();Connect(c);Console.WriteLine("PASS handshake only; no service opened");return 0;}
   if(args.Length==2&&args[0]=="--launch"){if(!Apps.Contains(args[1])){Console.WriteLine("REFUSED app not allowed");return 2;}return Launch(args[1]);}
   if(args.Length==3&&args[0]=="--install"){var error=Validate(args[1],args[2]);if(error!=null){Console.WriteLine("REFUSED "+error);return 2;}return Install(args[1],args[2]);}
   Console.WriteLine("usage: --selftest | --handshake | --launch <allowed app id> | --install <org.example.htwake|org.example.htmin> /home/owner/share/tmp/sdk_tools/<file>.tpk");return 2;
  }catch(Exception e){Console.WriteLine("ERROR "+e.GetType().Name+" "+e.Message);return 1;}
 }
}
