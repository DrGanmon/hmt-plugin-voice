#!/usr/bin/env python3
"""Separately approved installation of one diagnostic TPK through sdbd `0 vd_appinstall`.

stage: build check, upload installer and package with SHA256 comparison (no execution).
install --approved: start src/diagnostics/sdb-install in the background with its own log.
result: installer output, pkginfo and installer-log lines for the package (read only).
cleanup: remove only the staged files and log of this test.
launch --approved: stage only the installer tool, record running apps, start the test app once via `0 was_execute`.
launch-result: app result log, running apps and capture state (read only), then remove the staged tool.
restore --approved: bring back the recorded foreground app (YouTube) only if it was displaced.
Never kills, uninstalls or replaces other packages."""
import argparse,json,time,hashlib,shlex,os,sys
from common import ROOT,dotnet,environment,run
from tv import api,upload
REMOTE='/home/owner/share/tmp/sdk_tools/'
TOOL=['SdbInstall.dll','SdbInstall.runtimeconfig.json','SdbInstall.deps.json']
LOG=REMOTE+'ht-sdbinstall.log'
APP='org.example.htwake.Probe';FOREGROUND='com.samsung.tv.cobalt-yt'
APP_LOG='/home/owner/apps_rw/org.example.htwake/data/wake-native-result.log'
def packages():return {r['file']:r for r in json.loads((ROOT/'.local/wake-build/package-manifest.json').read_text())}
def backup(new=False):
 pointer=ROOT/'.private/wake-vdinstall-current.txt'
 if new:
  d=ROOT/'.private/backups'/time.strftime('wake-vdinstall-%Y%m%d-%H%M%S');d.mkdir(parents=True);pointer.write_text(str(d.relative_to(ROOT))+'\n');return d
 return ROOT/pointer.read_text().strip()
def save(d,name,value):(d/(name+'.json')).write_text(json.dumps(value,indent=1,ensure_ascii=False))
def sdk(d,name,command):out=api('sdk-exec',{'command':command})['output'];save(d,name,{'command':command,'output':out});print('=====',name);print(out);return out
def capture(d,name):
 st=api('capture/status');save(d,name,st);print('CAPTURE',name,'pid',st.get('pid'),'running',st.get('running'),'connected',st.get('connected'))
def running(d,name):
 t=REMOTE+'ht-ro-status.txt'
 return sdk(d,name,'app_launcher -S >'+t+' 2>&1 & p=$!; sleep 6; kill $p 2>/dev/null; grep -E "'+FOREGROUND+'|htwake|Ht6" '+t+'; rm -f '+t+'; ps -eo pid,args | grep WakeNativeProbe | grep -v grep; printf RUN_DONE')
def stage(file,tool_only=False):
 out=ROOT/'.local/build/sdb-install'
 run([dotnet(),'build',ROOT/'src/diagnostics/sdb-install/SdbInstall.csproj','-c','Release','-o',out,'--disable-build-servers','-p:RestoreConfigFile='+str(ROOT/'config/NuGet.offline.config')],environment(),'build-sdb-install.log')
 run([dotnet(),out/'SdbInstall.dll','--selftest'],{**environment(),'DOTNET_ROLL_FORWARD':'Major'},'selftest-sdb-install.log')
 if not tool_only:
  record=packages()[file];local=ROOT/'dist'/file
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
 expected=ROOT/'.local/wake-ref/run/host-benchmark.txt'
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
def main():
 os.umask(0o077);p=argparse.ArgumentParser();p.add_argument('step',choices=['stage','install','result','cleanup','launch','launch-result','restore']);p.add_argument('file',nargs='?',choices=sorted(packages()));p.add_argument('--approved',action='store_true')
 a=p.parse_args()
 if a.step in ['stage','install','result','cleanup'] and not a.file:p.error('Paketdatei erforderlich')
 {'stage':lambda:stage(a.file),'install':lambda:install(a.file,a.approved),'result':lambda:result(a.file),'cleanup':lambda:cleanup(a.file),'launch':lambda:launch(a.approved),'launch-result':launch_result,'restore':lambda:restore(a.approved)}[a.step]()
if __name__=='__main__':main()
