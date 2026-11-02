#!/usr/bin/env python3
"""Separate, privilege-free signed synthetic test packages. Does not contact TV.

--variant model: own TFLite runtime plus three models (org.example.htwake).
--variant minimal: same probe without bundled native library or models (org.example.htmin).
--distributor ui|helper: SDK test distributor or the device-bound Samsung partner distributor."""
import os,sys,shutil,html,json,hashlib,zipfile,base64,argparse,xml.etree.ElementTree as ET,tempfile
from pathlib import Path
from urllib.parse import unquote
import sys as _sys,pathlib as _pathlib;_sys.path.insert(0,str(_pathlib.Path(__file__).resolve().parents[1]/'sdk/tools'))
from common import ROOT,settings,environment,dotnet,run,sensitive_values,LOCAL,DIST,NUGET_CONFIG,WORKSPACE
from signing import public_certificate
NS={'ds':'http://www.w3.org/2000/09/xmldsig#'}
VARIANTS={'model':{'package':'org.example.htwake','manifest':'tizen-manifest.xml','file':'HyperTizen-Native-Model-Test','constants':'PACKAGED_TEST'},
 'minimal':{'package':'org.example.htmin','manifest':'tizen-manifest-minimal.xml','file':'HyperTizen-Package-Test','constants':'PACKAGED_TEST%3BMINIMAL_TEST'}}
def build(variant,distributor,runtime='plain'):
 v=VARIANTS[variant];env=environment();name=variant+'-'+distributor+('-xnnpack' if runtime=='xnnpack' and variant=='model' else '');stage=LOCAL/'stage/wake-package'/name;out=LOCAL/'build/wake-package'/variant
 run([dotnet(),'build',ROOT/'src/wake-app/WakeNativeProbe.csproj','-c','Release','-o',out,'--no-incremental','--disable-build-servers','-p:DefineConstants='+v['constants'],'-p:RestoreConfigFile='+str(NUGET_CONFIG)],env,'build-wake-package-'+variant+'.log')
 if stage.exists():shutil.rmtree(stage)
 for directory in ['bin','res/licenses','shared/res']:(stage/directory).mkdir(parents=True,exist_ok=True)
 for item in ['WakeNativeProbe.dll','WakeNativeProbe.deps.json','WakeNativeProbe.runtimeconfig.json']:shutil.copy2(out/item,stage/'bin'/item)
 if variant=='model':
  for directory in ['lib','res/models','res/test']:(stage/directory).mkdir(parents=True,exist_ok=True)
  # Deterministic synthetic signal from tools/wake_reference.py for the on-device chain benchmark (no recorded audio).
  signal=LOCAL/'wake-ref/run/signal.pcm'
  if not signal.exists():raise SystemExit('Testsignal fehlt: zuerst python3 tools/wake_compare.py ausführen')
  shutil.copy2(signal,stage/'res/test/signal.pcm')
  # Optional synthetic answer for the playback test (Piper TTS rendered on the host, not a recording).
  answer=LOCAL/'wake-ref/run/answer.pcm'
  if answer.exists():shutil.copy2(answer,stage/'res/test/answer.pcm')
  shutil.copy2((LOCAL/('build/wake-native'+('-xnnpack' if runtime=='xnnpack' else '')))/'libtensorflowlite_c.so',stage/'lib/libtensorflowlite_c.so')
  for item in ['melspectrogram.tflite','embedding_model.tflite','ok_nabu_v0.1.tflite']:shutil.copy2(LOCAL/'build/wake-native'/item,stage/'res/models'/item)
  # Further selectable wake words (OHF-Voice/linux-voice-assistant, verified in .local/wake-research/models/manifest.json).
  for item in ['hey_jarvis_v0.1.tflite','alexa_v0.1.tflite','hey_mycroft_v0.1.tflite','hey_rhasspy_v0.1.tflite']:shutil.copy2(LOCAL/'wake-research/models'/item,stage/'res/models'/item)
  shutil.copy2(LOCAL/'wake-build/tensorflow-2.15.0/LICENSE',stage/'res/licenses/TENSORFLOW-LICENSE')
  (stage/'res/licenses/MODEL-SOURCES.txt').write_text('openWakeWord feature models v0.5.1: https://github.com/dscripka/openWakeWord/releases/tag/v0.5.1\nWake word models (Okay Nabu, Hey Jarvis, Alexa, Hey Mycroft, Hey Rhasspy): https://github.com/OHF-Voice/linux-voice-assistant/tree/5b980d0609e59a7baa0d3c8d05dde4c8698f3420/wakewords/openWakeWord\nPersonal diagnostic package, not for redistribution. Model license restrictions must be reviewed before distribution.\n')
 else:(stage/'res/licenses/NOTICE.txt').write_text('Personal diagnostic package without bundled native library or models.\n')
 shutil.copy2(ROOT/'src/wake-package'/v['manifest'],stage/'tizen-manifest.xml')
 cfg=settings()['signing'];key=distributor+'_distributor';assembly=LOCAL/'nuget/tizen.net.sdk/1.1.9/tools/netstandard1.6/Tizen.NET.Build.Tasks.dll'
 target=DIST/(v['file']+'-'+name.split('-',1)[1]+'.tpk');target.parent.mkdir(exist_ok=True)
 esc=lambda s:html.escape(str(s),quote=True)
 project=LOCAL/'stage'/('sign-wake-package-'+name+'.proj')
 project.write_text('<Project><UsingTask AssemblyFile="'+esc(assembly)+'" TaskName="Tizen.NET.Build.Tasks.Sign"/><Target Name="Sign"><Sign RootDir="'+esc(stage)+'" AuthorFile="'+esc(WORKSPACE/cfg['author'])+'" AuthorPassword="$(AuthorSigningPassword)" DistFile="'+esc(WORKSPACE/cfg[key])+'" DistPassword="$(DistributorSigningPassword)" OutputSignedTpk="'+esc(target)+'"/></Target></Project>')
 signenv={**env,'AuthorSigningPassword':(WORKSPACE/cfg['author_password_file']).read_text().strip(),'DistributorSigningPassword':(WORKSPACE/cfg[key+'_password_file']).read_text().strip()}
 run([dotnet(),'msbuild',project,'-t:Sign'],signenv,'sign-wake-package-'+name+'.log')
 with zipfile.ZipFile(target) as z:
  assert z.testzip() is None
  manifest=ET.fromstring(z.read('tizen-manifest.xml'));assert manifest.attrib['package']==v['package']
  # Only the model package may request volume.set (answer ducking test); nothing else.
  privileges=[e.text for e in manifest.findall('.//{http://tizen.org/ns/packages}privilege')];assert privileges==(['http://tizen.org/privilege/volume.set'] if variant=='model' else []),privileges
  names=z.namelist();assert (variant=='model')==any(n.startswith('lib/') for n in names)
  for item,cert,pw in [('author-signature.xml','author','author_password_file'),('signature1.xml',key,key+'_password_file')]:
   tree=ET.fromstring(z.read(item));certs=[base64.b64decode(e.text) for e in tree.findall('.//ds:X509Certificate',NS)];assert public_certificate(cfg[cert],cfg[pw]) in certs
   for ref in tree.findall('.//ds:Reference',NS):
    uri=ref.attrib.get('URI','')
    if not uri or uri.startswith('#'):continue
    algorithm=ref.find('ds:DigestMethod',NS).attrib['Algorithm'].split('#')[-1]
    assert algorithm in ['sha256','sha512']
    digest=hashlib.new(algorithm,z.read(unquote(uri))).digest()
    assert base64.b64decode(ref.find('ds:DigestValue',NS).text)==digest
  for item in names:
   if item.endswith('/') or item.endswith('signature.xml') or item=='signature1.xml':continue
   content=z.read(item)
   assert not any(s.encode() in content for s in sensitive_values())
  with tempfile.TemporaryDirectory(dir=LOCAL) as temp:
   temp=Path(temp)
   for item in z.infolist():
    assert not Path(item.filename).is_absolute() and '..' not in Path(item.filename).parts
   z.extractall(temp)
   verifier=LOCAL/'build/package-verify'
   run([dotnet(),'build',ROOT/'src/diagnostics/package-verify/PackageVerify.csproj','-c','Release','-o',verifier,'--disable-build-servers','-p:RestoreConfigFile='+str(NUGET_CONFIG)],env,'build-package-verify.log')
   run([dotnet(),verifier/'PackageVerify.dll',temp],env,'verify-wake-package-'+name+'.log')
 return {'file':target.name,'bytes':target.stat().st_size,'sha256':hashlib.sha256(target.read_bytes()).hexdigest(),'variant':variant,'distributor':distributor,'package':v['package'],'app':v['package']+'.Probe','native_library':variant=='model','runtime':runtime if variant=='model' else None,'privileges':['http://tizen.org/privilege/volume.set'] if variant=='model' else []}
def main():
 os.umask(0o077);parser=argparse.ArgumentParser()
 parser.add_argument('--runtime',choices=['plain','xnnpack'],default='plain');parser.add_argument('--variant',choices=sorted(VARIANTS)+['all'],default='all');parser.add_argument('--distributor',choices=['ui','helper','all'],default='all')
 args=parser.parse_args()
 variants=sorted(VARIANTS) if args.variant=='all' else [args.variant];distributors=['ui','helper'] if args.distributor=='all' else [args.distributor]
 manifest=LOCAL/'wake-build/package-manifest.json'
 try:records={r['file']:r for r in json.loads(manifest.read_text())}
 except (OSError,ValueError,TypeError,KeyError):records={}
 for variant in variants:
  for distributor in distributors:
   record=build(variant,distributor,args.runtime);records[record['file']]=record
   print('PASS',record['file'],'certificate identities, file digests, no privileges, no embedded secrets');print(json.dumps(record))
 manifest.write_text(json.dumps(sorted(records.values(),key=lambda r:r['file']),indent=2))
if __name__=='__main__':sys.exit(main())
