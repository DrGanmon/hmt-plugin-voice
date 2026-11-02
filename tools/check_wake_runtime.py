#!/usr/bin/env python3
"""Stage and statically check the ARM library; optionally emulate synthetic models locally."""
import argparse,hashlib,json,os,re,shutil,subprocess
import sys as _sys,pathlib as _pathlib;_sys.path.insert(0,str(_pathlib.Path(__file__).resolve().parents[1]/'sdk/tools'))
from common import ROOT,LOCAL
from fetch_wake_models import fetch
B=LOCAL/'wake-build'
def main():
 a=argparse.ArgumentParser();a.add_argument('--emulate',action='store_true');a.add_argument('--xnnpack',action='store_true');args=a.parse_args()
 # The XNNPACK variant is staged separately so the plain runtime stays available as fallback.
 suffix='-xnnpack' if args.xnnpack else '';DEST=LOCAL/('build/wake-native'+suffix)
 DEST.mkdir(parents=True,exist_ok=True)
 lib=DEST/'libtensorflowlite_c.so';shutil.copy2(B/('arm-build'+suffix)/'libtensorflowlite_c.so',lib)
 env={**os.environ,'LD_LIBRARY_PATH':str(B/'host-libs')}
 subprocess.run([str(B/'sysroot/usr/bin/arm-linux-gnueabi-strip'),'--strip-unneeded',str(lib)],check=True,env=env)
 header=subprocess.check_output(['readelf','-h',str(lib)],text=True)
 if 'soft-float ABI' not in header or 'ELF32' not in header or 'ARM' not in header:raise RuntimeError('wrong ABI')
 versions=subprocess.check_output(['readelf','--version-info',str(lib)],text=True)
 required=set(re.findall(r'GLIBC_(\d+\.\d+)',versions))
 if any(tuple(map(int,v.split('.')))>(2,30) for v in required):raise RuntimeError('too new glibc')
 records=[]
 for name in ['melspectrogram.tflite','embedding_model.tflite','ok_nabu_v0.1.tflite']:
  shutil.copy2(fetch()/name,DEST/name)
 for p in sorted(DEST.iterdir()):
  if p.is_file() and p.suffix in ('.so','.dll','.tflite','.json'):records.append({'name':p.name,'bytes':p.stat().st_size,'sha256':hashlib.sha256(p.read_bytes()).hexdigest()})
 (B/('staged-manifest'+suffix+'.json')).write_text(json.dumps({'abi':'ARMv7 softfp','xnnpack':args.xnnpack,'glibc':sorted(required),'files':records},indent=2))
 print('PASS ARMv7 soft-float ABI; glibc <= 2.30; staged manifest written')
 if args.emulate:
  exe=B/('synthetic-arm'+suffix);cc=B/'sysroot/usr/bin/arm-linux-gnueabi-g++-10'
  subprocess.run([str(cc),'--sysroot='+str(B/'sysroot'),'-march=armv7-a','-mfpu=neon-vfpv4','-mfloat-abi=softfp','-O2','-static-libstdc++','-static-libgcc','-I',str(B/'tensorflow-2.15.0'),str(ROOT/'src/wake-app/synthetic.cc'),'-L',str(DEST),'-ltensorflowlite_c','-ldl','-o',str(exe)],check=True,env=env)
  r=subprocess.run([str(B/'qemu/usr/bin/qemu-arm-static'),'-L',str(B/'sysroot/usr/arm-linux-gnueabi'),'-E','LD_LIBRARY_PATH='+str(DEST),str(exe)]+[str(DEST/x) for x in ['melspectrogram.tflite','embedding_model.tflite','ok_nabu_v0.1.tflite']],capture_output=True,text=True,timeout=120)
  print(r.stdout+r.stderr)
  if r.returncode:raise RuntimeError('emulation failed')
  if r.stdout.count('xnnpack=on')!=(2 if args.xnnpack else 0):raise RuntimeError('unexpected XNNPACK delegate state')
if __name__=='__main__':main()
