#!/usr/bin/env python3
"""Fetches the unmodified wake word models listed in src/wake-package/models.json into local/wake-models/.

  python3 tools/fetch_wake_models.py

Files already present with the right SHA256 are kept; anything else is downloaded again and must match the
listed hash, otherwise the build stops. The models are not part of this repository (see README for licenses).
"""
import hashlib,json,os,urllib.request
import sys as _sys,pathlib as _pathlib;_sys.path.insert(0,str(_pathlib.Path(__file__).resolve().parents[1]/'sdk/tools'))
from common import ROOT,LOCAL
DEST=LOCAL/'wake-models'
def models():return json.loads((ROOT/'src/wake-package/models.json').read_text())['models']
def fetch():
 DEST.mkdir(parents=True,exist_ok=True)
 for m in models():
  target=DEST/m['file']
  if target.exists() and hashlib.sha256(target.read_bytes()).hexdigest()==m['sha256']:continue
  with urllib.request.urlopen(m['url'],timeout=60) as r:data=r.read()
  if hashlib.sha256(data).hexdigest()!=m['sha256']:raise RuntimeError('SHA256 passt nicht: '+m['file']+' von '+m['url'])
  tmp=target.with_suffix('.part');tmp.write_bytes(data);os.replace(tmp,target);print('FETCHED',m['file'])
 return DEST
if __name__=='__main__':print('OK',fetch())
