#!/usr/bin/env python3
"""Positive wake word test with synthetic speech, without the TV or a microphone.

Home Assistant only renders text to speech (REST tts_get_url, nothing is played on any media player);
the audio is converted locally to 16 kHz mono S16_LE, padded with 1 s silence on both sides and streamed
through the verified C# WakeEngine on this computer. Prints the maximum score per phrase.

  python3 tools/wake_tts_test.py engines
  python3 tools/wake_tts_test.py run [--engine tts.x] [--language de_DE] [--xnnpack] [phrase ...]
"""
import argparse,json,subprocess,sys,urllib.request,hashlib,re
from pathlib import Path
import sys as _sys,pathlib as _pathlib;_sys.path.insert(0,str(_pathlib.Path(__file__).resolve().parents[1]/'sdk/tools'))
from common import ROOT,secret,dotnet,environment,LOCAL
HA='http://192.168.69.182:8123';OUT=LOCAL/'wake-ref/tts';WORK=LOCAL/'wake-ref/run'
PHRASES=['Okay Nabu','Okay Nabu, wie spät ist es?','Hey, okay Nabu','Okay','Nabu','Guten Abend, wie wird das Wetter morgen?']
def request(path,data=None):
 q=urllib.request.Request(HA+path,data=json.dumps(data).encode() if data is not None else None,headers={'Authorization':'Bearer '+secret('homeassistant-token.txt'),'Content-Type':'application/json'})
 with urllib.request.urlopen(q,timeout=60) as r:return r.read()
def engines():return sorted(s['entity_id'] for s in json.loads(request('/api/states')) if s['entity_id'].startswith('tts.'))
def render(engine,language,phrase):
 body={'engine_id':engine,'message':phrase,'options':{'preferred_format':'wav','preferred_sample_rate':16000,'preferred_sample_channels':1}}
 if language:body['language']=language
 url=json.loads(request('/api/tts_get_url',body))['url'];path='/'+url.split('/',3)[3]
 if not path.startswith('/api/tts_proxy/'):raise RuntimeError('unexpected TTS URL')
 audio=request(path);OUT.mkdir(parents=True,exist_ok=True)
 name=re.sub(r'[^a-z0-9]+','-',(engine+'-'+phrase).lower()).strip('-')[:60]+'-'+hashlib.sha256((engine+language+phrase).encode()).hexdigest()[:6]
 src=OUT/(name+'.src');src.write_bytes(audio);pcm=OUT/(name+'.pcm')
 # 1 s digital silence before and after, as in a real stream the wake word is surrounded by other audio.
 subprocess.run(['ffmpeg','-v','error','-y','-i',str(src),'-af','adelay=1000,apad=pad_dur=1','-ar','16000','-ac','1','-f','s16le',str(pcm)],check=True)
 return pcm
def score(pcm,xnnpack):
 lib=LOCAL/'wake-build'/('host-build-xnnpack' if xnnpack else 'host-build')/'libtensorflowlite_c.so';link=WORK/'libtensorflowlite_c.so'
 if link.is_symlink() or link.exists():link.unlink()
 link.symlink_to(lib)
 r=subprocess.run([str(dotnet()),str(LOCAL/'build/wake-chain/WakeNativeProbe.dll'),'--benchmark',str(pcm),'1'],cwd=WORK,env={**environment(),'DOTNET_ROLL_FORWARD':'Major'},capture_output=True,text=True,check=True)
 scores=[(int(p[1]),float(p[2])) for p in (l.split() for l in r.stdout.splitlines()) if len(p)==4 and p[0]=='CHECK']
 best=max(scores,key=lambda x:x[1]);return best,len(scores)
def main():
 a=argparse.ArgumentParser();a.add_argument('action',choices=['engines','run']);a.add_argument('--engine');a.add_argument('--language',default='');a.add_argument('--xnnpack',action='store_true');a.add_argument('phrases',nargs='*');args=a.parse_args()
 if args.action=='engines':print('\n'.join(engines()));return
 engine=args.engine or engines()[0];results=[]
 for phrase in args.phrases or PHRASES:
  pcm=render(engine,args.language,phrase);(chunk,value),n=score(pcm,args.xnnpack)
  results.append({'engine':engine,'phrase':phrase,'max_score':round(value,4),'at_s':round((chunk+1)*0.08,2),'chunks':n,'trigger_0.7':value>=0.7})
  print(json.dumps(results[-1],ensure_ascii=False))
 (OUT/'results.json').write_text(json.dumps(results,indent=1,ensure_ascii=False))
if __name__=='__main__':main()
