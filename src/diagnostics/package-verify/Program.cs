using System;
using System.IO;
using System.Xml;
using System.Security.Cryptography;
using System.Security.Cryptography.Xml;
using System.Security.Cryptography.X509Certificates;
class Verify {
 static byte[] Canonical(XmlNode node){
  var d=new XmlDocument{PreserveWhitespace=true,XmlResolver=null};d.LoadXml(node.OuterXml);
  var t=new XmlDsigC14NTransform();t.LoadInput(d);using(var s=(Stream)t.GetOutput(typeof(Stream)))using(var m=new MemoryStream()){s.CopyTo(m);return m.ToArray();}
 }
 static int Main(string[] args){
  if(args.Length!=1)return 2;Directory.SetCurrentDirectory(args[0]);
  foreach(string file in new[]{"author-signature.xml","signature1.xml"}){
   var d=new XmlDocument{PreserveWhitespace=true,XmlResolver=null};d.Load(Path.GetFullPath(file));
   var ns=new XmlNamespaceManager(d.NameTable);ns.AddNamespace("ds",SignedXml.XmlDsigNamespaceUrl);
   var info=d.SelectSingleNode("/ds:Signature/ds:SignedInfo",ns);var certNode=d.SelectSingleNode("//ds:X509Certificate",ns);
   if(info==null||certNode==null)return 3;
   var method=info.SelectSingleNode("ds:SignatureMethod",ns).Attributes["Algorithm"].Value;
   if(!method.EndsWith("rsa-sha512"))return 4;
   using(var cert=new X509Certificate2(Convert.FromBase64String(certNode.InnerText)))using(var key=cert.GetRSAPublicKey()){
    var signature=Convert.FromBase64String(d.SelectSingleNode("/ds:Signature/ds:SignatureValue",ns).InnerText);
    if(!key.VerifyData(Canonical(info),signature,HashAlgorithmName.SHA512,RSASignaturePadding.Pkcs1)){Console.WriteLine("INVALID signed info "+file);return 1;}
   }
   foreach(XmlNode reference in info.SelectNodes("ds:Reference",ns)){
    string uri=reference.Attributes["URI"].Value;
    var algo=reference.SelectSingleNode("ds:DigestMethod",ns).Attributes["Algorithm"].Value;if(!algo.EndsWith("sha512"))return 5;
    byte[] bytes;
    if(uri.StartsWith("#")){
     if(uri!="#prop")return 6;
     var prop=d.SelectSingleNode("//*[@Id='prop']");if(prop==null)return 7;bytes=Canonical(prop);
    }else{
     var path=Uri.UnescapeDataString(uri);if(Path.IsPathRooted(path)||path.Contains(".."))return 8;bytes=File.ReadAllBytes(path);
    }
    using(var h=SHA512.Create())if(!CryptographicOperations.FixedTimeEquals(h.ComputeHash(bytes),Convert.FromBase64String(reference.SelectSingleNode("ds:DigestValue",ns).InnerText))){Console.WriteLine("INVALID reference "+file+" "+uri);return 9;}
   }
  }
  Console.WriteLine("PASS cryptographic package signatures and references");return 0;
 }
}
