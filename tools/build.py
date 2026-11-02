#!/usr/bin/env python3
"""Builds the hack-my-tizen plugin package "voice" (docs/ARCHITECTURE.md of hack-my-tizen-server).

  python3 tools/build.py

Builds the signed wake word app first (tools/build_wake_package.py --variant model --distributor ui --runtime
xnnpack, so the package never carries an older app), compiles the voice service, assembles
local/plugin-src/voice/ (plugin.json, bin/, app/wake.tpk) and signs local/plugins/voice-<version>.hmtp with
sdk/tools/build_plugin.py.
"""
import shutil,subprocess,sys
import sys as _sys,pathlib as _pathlib;_sys.path.insert(0,str(_pathlib.Path(__file__).resolve().parents[1]/'sdk/tools'))
from common import ROOT,dotnet,environment,run,LOCAL,DIST,NUGET_CONFIG
from build_plugin import build,verify
def main():
 subprocess.run([sys.executable,str(ROOT/'tools/build_wake_package.py'),'--variant','model','--distributor','ui','--runtime','xnnpack'],check=True,stdout=subprocess.DEVNULL)
 tpk=DIST/'HyperTizen-Native-Model-Test-ui-xnnpack.tpk'
 dst=LOCAL/'plugin-src/voice'
 if dst.exists():shutil.rmtree(dst)
 (dst/'bin').mkdir(parents=True);shutil.copy2(ROOT/'plugin.json',dst/'plugin.json')
 # The repository's license (and notice) and the SDK's license (compiled in) travel with the package.
 for n in ['LICENSE','NOTICE']:
  if (ROOT/n).exists():shutil.copy2(ROOT/n,dst/n)
 shutil.copy2(ROOT/'sdk/LICENSE',dst/'LICENSE-hmt-sdk')
 out=LOCAL/'build/echo'
 run([dotnet(),'build',ROOT/'src/service/EchoProbe.csproj','-c','Release','-o',out,'--disable-build-servers','-p:RestoreConfigFile='+str(NUGET_CONFIG)],environment(),'build-echo.log')
 for n in ['EchoProbe.dll','EchoProbe.deps.json','EchoProbe.runtimeconfig.json']:shutil.copy2(out/n,dst/'bin'/n)
 (dst/'app').mkdir();shutil.copy2(tpk,dst/'app/wake.tpk')
 verify(build(dst))
if __name__=='__main__':main()
