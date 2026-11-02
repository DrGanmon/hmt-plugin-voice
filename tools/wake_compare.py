#!/usr/bin/env python3
"""Compare the C# WakeEngine with the openWakeWord 0.6.0 reference on identical audio. Local only.

  python3 tools/wake_compare.py [in.pcm] [--xnnpack]

With --xnnpack the engine uses the host XNNPACK build (the reference stays on the plain runtime).

Without an input the deterministic 8 s test signal from wake_reference.py is used. Both sides use the same
TFLite 2.15 C API host build and the same models. Scores are compared once 16 own embeddings exist,
because the reference starts its feature history with random embeddings.
"""
import sys,json,os,subprocess
from pathlib import Path
import sys as _sys,pathlib as _pathlib;_sys.path.insert(0,str(_pathlib.Path(__file__).resolve().parents[1]/'sdk/tools'))
from common import ROOT,dotnet,environment,run,LOCAL,NUGET_CONFIG
from fetch_wake_models import fetch
PY=LOCAL/'wake-ref/venv/bin/python';WORK=LOCAL/'wake-ref/run';FIRST_SCORE=15
def main():
 xnnpack='--xnnpack' in sys.argv;argv=[a for a in sys.argv[1:] if a!='--xnnpack']
 WORK.mkdir(parents=True,exist_ok=True)
 run([dotnet(),'build',ROOT/'src/wake-app/WakeNativeProbe.csproj','-c','Release','-o',LOCAL/'build/wake-chain','--no-incremental','--disable-build-servers','-p:RestoreConfigFile='+str(NUGET_CONFIG)],environment(),'build-wake-chain.log')
 for name,target in [('libtensorflowlite_c.so',LOCAL/'wake-build'/('host-build-xnnpack' if xnnpack else 'host-build')/'libtensorflowlite_c.so')]+[(n,fetch()/n) for n in ['melspectrogram.tflite','embedding_model.tflite','ok_nabu_v0.1.tflite']]:
  link=WORK/name
  if link.is_symlink() or link.exists():link.unlink()
  link.symlink_to(target)
 pcm=Path(argv[0]).resolve() if argv else WORK/'signal.pcm'
 if not argv:subprocess.run([PY,ROOT/'tools/wake_reference.py','signal',pcm],check=True)
 subprocess.run([PY,ROOT/'tools/wake_reference.py','run',pcm,WORK/'reference.json'],check=True)
 r=subprocess.run([str(dotnet()),str(LOCAL/'build/wake-chain/WakeNativeProbe.dll'),'--chain',str(pcm),str(WORK/'engine.json')],cwd=WORK,env={**environment(),'DOTNET_ROLL_FORWARD':'Major'},capture_output=True,text=True)
 print(r.stdout.strip())
 if r.returncode:sys.exit(r.stderr[-2000:] or 'engine failed')
 ref=json.loads((WORK/'reference.json').read_text())['chunks'];eng=json.loads((WORK/'engine.json').read_text())['chunks']
 if len(ref)!=len(eng):sys.exit('chunk count differs: %d vs %d'%(len(ref),len(eng)))
 mel=emb=score=0.0;shape_errors=0;rows=[]
 for i,(a,b) in enumerate(zip(ref,eng)):
  if len(a['mel'])!=len(b['mel']):shape_errors+=1;continue
  mel=max(mel,max(abs(x-y) for ra,rb in zip(a['mel'],b['mel']) for x,y in zip(ra,rb)))
  emb=max(emb,max(abs(x-y) for x,y in zip(a['embedding'],b['embedding'])))
  if i>=FIRST_SCORE:score=max(score,abs(a['score']-b['score']))
  rows.append((i,a['score'],b['score']))
 print('COMPARE chunks=%d mel_shape_errors=%d max_abs_mel=%.3g max_abs_embedding=%.3g max_abs_score(from chunk %d)=%.3g'%(len(ref),shape_errors,mel,emb,FIRST_SCORE,score))
 print('SCORES ref/engine at chunks 15,30,60,90:',[(i,round(a,5),round(b,5)) for i,a,b in rows if i in (15,30,60,90)])
 ok=shape_errors==0 and mel<1e-4 and emb<1e-4 and score<1e-4
 if not argv:
  # Expected per-chunk check values for the on-device benchmark of the same signal (see wake_install_test.py).
  b=subprocess.run([str(dotnet()),str(LOCAL/'build/wake-chain/WakeNativeProbe.dll'),'--benchmark',str(pcm),'4'],cwd=WORK,env={**environment(),'DOTNET_ROLL_FORWARD':'Major'},capture_output=True,text=True,check=True)
  (WORK/('host-benchmark'+('-xnnpack' if xnnpack else '')+'.txt')).write_text(b.stdout);print([l for l in b.stdout.splitlines() if l.startswith('CHAIN_SUMMARY')][0])
 print('PASS identical feature chain within 1e-4' if ok else 'FAIL difference above 1e-4');sys.exit(0 if ok else 1)
if __name__=='__main__':main()
