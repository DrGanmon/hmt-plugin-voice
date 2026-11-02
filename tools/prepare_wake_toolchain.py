#!/usr/bin/env python3
"""Download/extract isolated Debian ARM soft-float build tools; never install globally."""
import argparse,hashlib,json,shutil,subprocess,tarfile,urllib.request
from pathlib import Path
import sys as _sys,pathlib as _pathlib;_sys.path.insert(0,str(_pathlib.Path(__file__).resolve().parents[1]/'sdk/tools'))
from common import ROOT,LOCAL
BASE=LOCAL/'wake-build'
TF_SHA='9cec5acb0ecf2d47b16891f8bc5bc6fbfdffe1700bdadc0d9ebe27ea34f0c220'
def main():
 p=argparse.ArgumentParser();p.add_argument('--qemu',action='store_true');a=p.parse_args()
 for name in ['downloads','apt/lists/partial','apt/cache/archives/partial','sysroot','host-libs']:(BASE/name).mkdir(parents=True,exist_ok=True)
 source=BASE/'apt/sources.list';source.write_text('deb [trusted=yes] https://deb.debian.org/debian bullseye main\n')
 status=BASE/'apt/status';status.touch()
 options=['apt-get','-o','Dir::State::status='+str(status),'-o','Dir::Etc::sourcelist='+str(source),'-o','Dir::Etc::sourceparts=-','-o','Dir::State::lists='+str(BASE/'apt/lists'),'-o','Dir::Cache='+str(BASE/'apt/cache'),'-o','Debug::NoLocking=1']
 packages=['g++-10-arm-linux-gnueabi=10.2.1-6cross1']+(['qemu-user-static=1:5.2+dfsg-11+deb11u3'] if a.qemu else [])
 subprocess.run(options+['update'],check=True)
 subprocess.run(options+['--download-only','--yes','--no-install-recommends','install']+packages,check=True)
 records=[]
 for deb in sorted((BASE/'apt/cache/archives').glob('*.deb')):
  records.append({'file':deb.name,'sha256':hashlib.sha256(deb.read_bytes()).hexdigest()})
  dest=BASE/('qemu' if deb.name.startswith('qemu-user-static') else 'sysroot')
  subprocess.run(['dpkg-deb','-x',str(deb),str(dest)],check=True)
 for pattern in ['*-2.35.2-armel.so','libctf*armel.so*']:
  for lib in (BASE/'sysroot/usr/lib/x86_64-linux-gnu').glob(pattern):shutil.copy2(lib,BASE/'host-libs'/lib.name)
 archive=BASE/'downloads/tensorflow-v2.15.0.tar.gz'
 if not archive.exists():urllib.request.urlretrieve('https://codeload.github.com/tensorflow/tensorflow/tar.gz/refs/tags/v2.15.0',archive)
 if hashlib.sha256(archive.read_bytes()).hexdigest()!=TF_SHA:raise RuntimeError('TensorFlow archive hash mismatch')
 if not (BASE/'tensorflow-2.15.0').exists():
  with tarfile.open(archive) as t:t.extractall(BASE,filter='data')
 (BASE/'build-inputs.json').write_text(json.dumps({'tensorflow_sha256':TF_SHA,'packages':records},indent=2))
 print('Prepared isolated toolchain; no system packages installed. See .local/wake-build/build-inputs.json')
if __name__=='__main__':main()
