#!/usr/bin/env python3
"""Separately approved installation of one diagnostic TPK through sdbd `0 vd_appinstall`.

stage: build check, upload installer and package with SHA256 comparison (no execution).
install --approved: start src/diagnostics/sdb-install in the background with its own log.
result: installer output, pkginfo and installer-log lines for the package (read only).
cleanup: remove only the staged files and log of this test.
launch --approved: stage only the installer tool, record running apps, start the test app once via `0 was_execute`.
launch-result: app result log, running apps and capture state (read only), then remove the staged tool.
restore --approved: bring back the recorded foreground app (YouTube) only if it was displaced.
mic-stage / mic-capture --approved / mic-log / mic-cleanup: guided EchoProbe run (overlay cues) that leaves the
 aligned raw and echo-cancelled microphone tracks only as temporary files on the TV; `launch` then scores them
 inside the test app and only scores leave the TV. mic-cleanup deletes the tracks and the staged EchoProbe.
Never kills, uninstalls or replaces other packages."""
import argparse,json,time,hashlib,shlex,os,sys,re
import sys as _sys,pathlib as _pathlib;_sys.path.insert(0,str(_pathlib.Path(__file__).resolve().parents[1]/'sdk/tools'))
from common import ROOT,dotnet,environment,run,PRIVATE,LOCAL,DIST,NUGET_CONFIG
from tvapi import api,upload
REMOTE='/home/owner/share/tmp/sdk_tools/'
TOOL=['SdbInstall.dll','SdbInstall.runtimeconfig.json','SdbInstall.deps.json']
LOG=REMOTE+'ht-sdbinstall.log'
APP='org.example.htwake.Probe';FOREGROUND='com.samsung.tv.cobalt-yt'
APP_LOG='/home/owner/apps_rw/org.example.htwake/data/wake-native-result.log'
def packages():return {r['file']:r for r in json.loads((LOCAL/'wake-build/package-manifest.json').read_text())}
def backup(new=False):
 pointer=PRIVATE/'wake-vdinstall-current.txt'
 if new:
  d=PRIVATE/'backups'/time.strftime('wake-vdinstall-%Y%m%d-%H%M%S');d.mkdir(parents=True);pointer.write_text(str(d.relative_to(ROOT))+'\n');return d
 return ROOT/pointer.read_text().strip()
def save(d,name,value):(d/(name+'.json')).write_text(json.dumps(value,indent=1,ensure_ascii=False))
def sdk(d,name,command):out=api('sdk-exec',{'command':command})['output'];save(d,name,{'command':command,'output':out});print('=====',name);print(out);return out
def capture(d,name):
 st=api('capture/status');save(d,name,st);print('CAPTURE',name,'pid',st.get('pid'),'running',st.get('running'),'connected',st.get('connected'))
def running(d,name):
 t=REMOTE+'ht-ro-status.txt'
 return sdk(d,name,'app_launcher -S >'+t+' 2>&1 & p=$!; sleep 6; kill $p 2>/dev/null; grep -E "'+FOREGROUND+'|htwake|Ht6" '+t+'; rm -f '+t+'; ps -eo pid,args | grep WakeNativeProbe | grep -v grep; printf RUN_DONE')
def stage(file,tool_only=False):
 out=LOCAL/'build/sdb-install'
 run([dotnet(),'build',ROOT/'src/diagnostics/sdb-install/SdbInstall.csproj','-c','Release','-o',out,'--disable-build-servers','-p:RestoreConfigFile='+str(NUGET_CONFIG)],environment(),'build-sdb-install.log')
 run([dotnet(),out/'SdbInstall.dll','--selftest'],{**environment(),'DOTNET_ROLL_FORWARD':'Major'},'selftest-sdb-install.log')
 if not tool_only:
  record=packages()[file];local=DIST/file
  if hashlib.sha256(local.read_bytes()).hexdigest()!=record['sha256']:raise RuntimeError('Paketprüfsumme passt nicht zum Manifest')
 d=backup(True);capture(d,'before-stage')
 for path in [out/n for n in TOOL]+([] if tool_only else [local]):
  r=upload(path);expected=hashlib.sha256(path.read_bytes()).hexdigest()
  if r.get('sha256')!=expected or r.get('bytes')!=path.stat().st_size:raise RuntimeError('Upload nicht bestätigt: '+path.name)
  save(d,'upload-'+path.name,r);print('STAGED',path.name,r['bytes'],r['sha256'])
def install(file,approved):
 if not approved:raise SystemExit('Installation nur mit --approved nach ausdrücklicher Freigabe')
 record=packages()[file];d=backup();save(d,'consent',{'file':file,'package':record['package'],'install_approved':True,'launch_approved':False})
 capture(d,'before-install')
 command='(/usr/bin/dotnet '+REMOTE+'SdbInstall.dll --install '+record['package']+' '+shlex.quote(REMOTE+file)+'; printf "SDBINSTALL_EXIT=%s\\n" "$?") </dev/null >'+LOG+' 2>&1 & printf "SDBINSTALL_PID=%s\\n" "$!"'
 sdk(d,'install-launch',command)
def result(file):
 record=packages()[file];d=backup();pkg=record['package']
 sdk(d,'install-log','cat '+LOG+' 2>&1 | tail -c 6000')
 sdk(d,'pkginfo','pkginfo --pkg '+pkg+' 2>&1 | head -20')
 sdk(d,'history',"grep '|"+pkg+"|' /var/log/appfw/app-installers/installation-history.log | tail -4")
 sdk(d,'installer-log',"grep -n -A40 'Parsed package id: "+pkg+"' /var/log/appfw/app-installers/app-installers.log | tail -40 | sed 's/\\x1b\\[[0-9;]*m//g' | cut -c1-260")
 capture(d,'after-install')
def cleanup(file):
 d=backup();names=TOOL+[file]
 sdk(d,'cleanup','rm -f '+' '.join(shlex.quote(REMOTE+n) for n in names)+' '+LOG+'; printf CLEANUP_DONE')
 sdk(d,'cleanup-check','ls '+' '.join(shlex.quote(REMOTE+n) for n in names)+' '+LOG+' 2>&1 | grep -c "No such file"; printf CHECK_DONE')
def launch(approved):
 if not approved:raise SystemExit('Start nur mit --approved nach ausdrücklicher Freigabe')
 stage(None,True);d=backup();save(d,'consent',{'app':APP,'launch_approved':True,'foreground':FOREGROUND})
 capture(d,'before-launch');running(d,'running-before')
 # sdbd refuses a second connection while sdk-exec's own session is open; connect after it returns.
 sdk(d,'launch','(sleep 2; /usr/bin/dotnet '+REMOTE+'SdbInstall.dll --launch '+APP+'; printf "LAUNCH_EXIT=%s\\n" "$?") </dev/null >'+LOG+' 2>&1 & printf "LAUNCH_PID=%s\\n" "$!"')
def compare_checks(d,log):
 # CHECK <chunk> <score> <embedding sum> from the TV against the host run of the same chain and signal.
 expected=LOCAL/'wake-ref/run/host-benchmark.txt'
 parse=lambda text:{int(p[1]):(float(p[2]),float(p[3])) for p in (l.split() for l in text.splitlines()) if len(p)==4 and p[0]=='CHECK'}
 tv=parse(log)
 if not tv or not expected.exists():print('CHECK_COMPARE skipped (no check values)');return
 host=parse(expected.read_text());common=sorted(set(tv)&set(host))
 score=max(abs(tv[i][0]-host[i][0]) for i in common if i>=15);emb=max(abs(tv[i][1]-host[i][1]) for i in common)
 result={'chunks_tv':len(tv),'chunks_host':len(host),'max_abs_score_from_15':score,'max_abs_embedding_sum':emb}
 save(d,'check-compare',result);print('CHECK_COMPARE',json.dumps(result))
def launch_result():
 d=backup()
 sdk(d,'launch-log','cat '+LOG+' 2>&1 | tail -c 3000; rm -f '+LOG)
 log=sdk(d,'app-log','ls -la '+APP_LOG+' 2>&1; cat '+APP_LOG+' 2>&1 | tail -c 14000; printf APPLOG_DONE')
 compare_checks(d,log)
 running(d,'running-after');capture(d,'after-launch')
 sdk(d,'cleanup','rm -f '+' '.join(shlex.quote(REMOTE+n) for n in TOOL)+'; ls '+' '.join(REMOTE+n for n in TOOL)+' 2>&1 | grep -c "No such file"; printf CLEANUP_DONE')
def restore(approved):
 if not approved:raise SystemExit('Wiederherstellung nur mit --approved')
 stage(None,True);d=backup();save(d,'restore-consent',{'app':FOREGROUND})
 sdk(d,'restore','/usr/bin/dotnet '+REMOTE+'SdbInstall.dll --launch '+FOREGROUND+' </dev/null 2>&1 | tail -c 2000; printf RESTORE_DONE')
 sdk(d,'restore-cleanup','rm -f '+' '.join(shlex.quote(REMOTE+n) for n in TOOL)+'; printf CLEANUP_DONE')
ECHO=['EchoProbe.dll','EchoProbe.runtimeconfig.json','EchoProbe.deps.json'];ECHO_LOG=REMOTE+'ht-wake-echo.log'
ASSIST_URL_FILE=REMOTE+'ht-assist-url.txt'
MIC_FILES=[ASSIST_URL_FILE,REMOTE+'ht-wake-play.txt',REMOTE+'ht-wake-mic-raw.pcm',REMOTE+'ht-wake-mic-aec.pcm',REMOTE+'ht-wake-live.pcm',REMOTE+'ht-wake-live-hits.txt']
def mic_stage():
 out=LOCAL/'build/echo'
 run([dotnet(),'build',ROOT/'src/service/EchoProbe.csproj','-c','Release','-o',out,'--no-incremental','--disable-build-servers','-p:RestoreConfigFile='+str(NUGET_CONFIG)],environment(),'build-echo.log')
 run([dotnet(),out/'EchoProbe.dll','--selftest'],{**environment(),'DOTNET_ROLL_FORWARD':'Major'},'selftest-echo.log')
 d=backup(True);capture(d,'before-mic-stage')
 for path in [out/n for n in ECHO]:
  r=upload(path);expected=hashlib.sha256(path.read_bytes()).hexdigest()
  if r.get('sha256')!=expected or r.get('bytes')!=path.stat().st_size:raise RuntimeError('Upload nicht bestätigt: '+path.name)
  save(d,'upload-'+path.name,r);print('STAGED',path.name,r['bytes'])
def mic_capture(approved,prompt=None):
 if not approved:raise SystemExit('Mikrofontest nur mit --approved nach ausdrücklicher Freigabe')
 # Phrase shown in the overlay; validated again by GuidedOverlay on the TV.
 if prompt is not None and not re.fullmatch(r'[A-Za-z0-9ÄÖÜäöüß ,.?!-]{1,48}',prompt):raise SystemExit('Sprechtext nicht erlaubt')
 d=backup();save(d,'mic-consent',{'guided_capture_approved':True,'audio_leaves_tv':False,'prompt':prompt})
 capture(d,'before-mic');running(d,'running-before-mic')
 sdk(d,'mic-launch','(HT_WAKE_PCM_DIR=/home/owner/share/tmp/sdk_tools '+('HT_SPEAK_PROMPT='+shlex.quote(prompt)+' ' if prompt else '')+'/usr/bin/dotnet '+REMOTE+'EchoProbe.dll --guided; printf "ECHO_EXIT=%s\\n" "$?") </dev/null >'+ECHO_LOG+' 2>&1 & printf "ECHO_PID=%s\\n" "$!"')
def live(approved,prompt,seconds=None,assist=False):
 # Live mode: EchoProbe --live (overlay, AEC every 10 ms, track grows in sdk_tools) and, 3 s later, the test app
 # following that track. Both are started after this sdk-exec session ends (sdbd allows one connection).
 if not approved:raise SystemExit('Live-Test nur mit --approved nach ausdrücklicher Freigabe')
 if not prompt or not re.fullmatch(r'[A-Za-z0-9ÄÖÜäöüß ,.?!-]{1,48}',prompt):raise SystemExit('Sprechtext erforderlich')
 if '--no-stage' not in sys.argv:stage(None,True);mic_stage()
 d=backup();save(d,'live-consent',{'live_approved':True,'prompt':prompt,'speak_seconds':seconds or 20,'audio_leaves_tv':bool(assist),'assist_handoff':bool(assist)})
 capture(d,'before-live');running(d,'running-before-live')
 env=('HT_LIVE_SPEAK_SECONDS='+str(int(seconds))+' ' if seconds else '')
 # Fallback address for the Home Assistant host from the shell resolver (non-secret; the dotnet process may not resolve it).
 try:
  meta=json.loads(api('sdk-exec',{'command':'cat '+REMOTE+'ht-assistant-meta.json 2>/dev/null'})['output'] or '{}')
  host=re.sub(r'^https?://','',meta.get('ha_url','')).split(':')[0]
  if host and re.fullmatch(r'[A-Za-z0-9.-]{1,253}',host):env+='HT_HA_ADDRESS=$(getent hosts '+host+' | cut -d" " -f1) '
 except ValueError:pass
 # Two short commands: one long command exceeds the firmware argument limit and silently does nothing.
 if assist:
  # Hand-off after the first hit to the one-shot receiver of tools/assist_test.py receive (must be running).
  url=json.loads((PRIVATE/'assist-test-receiver.json').read_text())['url']
  if not re.fullmatch(r'http://[0-9.]+:[0-9]+/[A-Za-z0-9_-]+',url):raise SystemExit('Empfänger-URL ungültig')
  sdk(d,'assist-url','umask 077; printf %s '+shlex.quote(url)+' >'+ASSIST_URL_FILE+'; echo URL_READY')
  env+='HT_ASSIST_URL=$(cat '+ASSIST_URL_FILE+') '
 sdk(d,'live-echo','('+env+'HT_SPEAK_PROMPT='+shlex.quote(prompt)+' /usr/bin/dotnet '+REMOTE+'EchoProbe.dll --live; echo ECHO_EXIT=$?) </dev/null >'+ECHO_LOG+' 2>&1 & echo ECHO_PID=$!')
 sdk(d,'live-app','(sleep 2; /usr/bin/dotnet '+REMOTE+'SdbInstall.dll --launch '+APP+'; echo LAUNCH_EXIT=$?) </dev/null >'+LOG+' 2>&1 & echo LAUNCH_PID=$!')
def play(approved,duck=False):
 # Answer playback: trigger file, then one app start; the app plays res/test/answer.pcm once (no ducking).
 if not approved:raise SystemExit('Wiedergabetest nur mit --approved')
 stage(None,True);d=backup();save(d,'play-consent',{'play_approved':True,'ducking':duck})
 capture(d,'before-play');running(d,'running-before-play')
 sdk(d,'play-trigger','echo '+('duck' if duck else 'play')+' >'+REMOTE+'ht-wake-play.txt; echo TRIGGER_READY')
 sdk(d,'play-launch','(sleep 2; /usr/bin/dotnet '+REMOTE+'SdbInstall.dll --launch '+APP+'; echo LAUNCH_EXIT=$?) </dev/null >'+LOG+' 2>&1 & echo LAUNCH_PID=$!')
def mic_log():
 d=backup();sdk(d,'mic-log','cat '+ECHO_LOG+' 2>&1 | grep -v -i "warn" | tail -c 5000; ls -la '+' '.join(MIC_FILES)+' 2>&1')
def mic_cleanup():
 d=backup();names=' '.join(MIC_FILES+[REMOTE+n for n in ECHO]+[ECHO_LOG])
 sdk(d,'mic-cleanup','rm -f '+names+'; ls '+names+' 2>&1 | grep -c "No such file"; printf CLEANUP_DONE')
def main():
 os.umask(0o077);p=argparse.ArgumentParser();p.add_argument('step',choices=['stage','install','result','cleanup','launch','launch-result','restore','mic-stage','mic-capture','mic-log','mic-cleanup','live','play']);p.add_argument('file',nargs='?',choices=sorted(packages()));p.add_argument('--approved',action='store_true');p.add_argument('--prompt');p.add_argument('--no-stage',action='store_true');p.add_argument('--seconds',type=int);p.add_argument('--assist',action='store_true');p.add_argument('--duck',action='store_true')
 a=p.parse_args()
 if a.step in ['stage','install','result','cleanup'] and not a.file:p.error('Paketdatei erforderlich')
 {'stage':lambda:stage(a.file),'install':lambda:install(a.file,a.approved),'result':lambda:result(a.file),'cleanup':lambda:cleanup(a.file),'launch':lambda:launch(a.approved),'launch-result':launch_result,'restore':lambda:restore(a.approved),'mic-stage':mic_stage,'mic-capture':lambda:mic_capture(a.approved,a.prompt),'mic-log':mic_log,'mic-cleanup':mic_cleanup,'live':lambda:live(a.approved,a.prompt,a.seconds,a.assist),'play':lambda:play(a.approved,a.duck)}[a.step]()
if __name__=='__main__':main()
