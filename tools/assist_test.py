#!/usr/bin/env python3
"""One-shot, bounded RAM-only TV PCM receiver; HA STT only, never intents."""
import argparse,json,secrets,sys,time,os,hmac,math
from array import array
from pathlib import Path
from http.server import HTTPServer,BaseHTTPRequestHandler
from urllib.parse import urlsplit
import sys as _sys,pathlib as _pathlib;_sys.path.insert(0,str(_pathlib.Path(__file__).resolve().parents[1]/'sdk/tools'))
from common import ROOT,secret,PRIVATE,LOCAL,WORKSPACE
sys.path.append(str(LOCAL/'python-libs'))
import websocket
PIPELINE_NAME='Vollständiger lokaler Assistent'

def connect(base):
 u=urlsplit(base)
 if u.scheme not in ('http','https') or not u.hostname or u.username or u.password:raise ValueError('invalid HA URL')
 w=websocket.create_connection(('wss' if u.scheme=='https' else 'ws')+'://'+u.netloc+'/api/websocket',timeout=45)
 try:
  if json.loads(w.recv()).get('type')!='auth_required':raise RuntimeError('HA handshake')
  w.send(json.dumps({'type':'auth','access_token':secret('homeassistant-token.txt')}))
  if json.loads(w.recv()).get('type')!='auth_ok':raise RuntimeError('HA authentication failed')
  return w
 except Exception:
  w.close();raise

def pipeline(w,wake=False):
 w.send(json.dumps({'id':1,'type':'assist_pipeline/pipeline/list'}))
 r=json.loads(w.recv())
 if not r.get('success'):raise RuntimeError('pipeline list failed')
 found=[p for p in r['result']['pipelines'] if (p.get('wake_word_entity')=='wake_word.openwakeword' and p.get('wake_word_id')=='okay_nabu') ] if wake else [p for p in r['result']['pipelines'] if p['name']==PIPELINE_NAME]
 if len(found)!=1:raise RuntimeError('expected exactly one local pipeline')
 p=found[0]
 if p['stt_engine']!='stt.faster_whisper' or p['stt_language']!='de' or (not wake and p['conversation_engine']!='conversation.home_assistant'):raise RuntimeError('local pipeline changed; review required')
 return p

def transcribe(base,pcm,wake=False):
 w=connect(base)
 try:
  p=pipeline(w,wake)
  w.send(json.dumps({'id':2,'type':'assist_pipeline/run','pipeline':p['id'],'start_stage':'wake_word' if wake else 'stt','end_stage':'stt','input':{'sample_rate':16000,**({'timeout':10} if wake else {})},'timeout':40}))
  handler=None;text=None;started=False;wake_id=None
  deadline=time.monotonic()+45
  while time.monotonic()<deadline:
   msg=json.loads(w.recv())
   if msg.get('id')!=2:continue
   if msg.get('type')=='result' and not msg.get('success'):raise RuntimeError('STT rejected')
   event=msg.get('event',{});kind=event.get('type');data=event.get('data',{})
   if kind=='error':raise RuntimeError('STT error: '+str(data.get('code')))
   if kind in ('intent-start','tts-start'):raise RuntimeError('unexpected non-STT stage')
   if kind=='run-start':handler=data['runner_data']['stt_binary_handler_id']
   if kind==('wake_word-start' if wake else 'stt-start'):
    if handler is None:raise RuntimeError('missing binary handler')
    started=True
    for at in range(0,len(pcm),3200):w.send_binary(bytes([handler])+pcm[at:at+3200])
    w.send_binary(bytes([handler]))
   if kind=='wake_word-end':wake_id=data.get('wake_word_output',{}).get('wake_word_id')
   if kind=='stt-end':text=data['stt_output']['text']
   if kind=='run-end':
    if not started:raise RuntimeError('audio stage not started')
    if wake and wake_id is None:return {'wake_detected':False,'text':text}
    if text is None:raise RuntimeError('STT ended without text')
    return {'wake_detected':wake_id=='okay_nabu','wake_word_id':wake_id,'text':text} if wake else text
  raise RuntimeError('STT deadline')
 finally:w.close()

def split_pcm(data):
 if len(data)%4 or not 7*16000*4<=len(data)<=9*16000*4:raise ValueError('invalid stereo-planar test payload')
 n=len(data)//2
 return data[:n],data[n:]

def level_pcm(pcm):
 """One constant gain for the whole utterance: cap boost and preserve headroom.
 No gate, compression or adaptive gain; does not improve speech/noise ratio.
 """
 if not pcm or len(pcm)%2:raise ValueError('invalid PCM')
 samples=array('h');samples.frombytes(pcm)
 if sys.byteorder!='little':samples.byteswap()
 rms=math.sqrt(sum(float(x)*x for x in samples)/len(samples))
 peak=max(abs(x) for x in samples)
 # Do not amplify digital silence or almost-silent input (below ~-70 dBFS).
 gain=1.0 if rms<10 else max(1.0,min(12.0,2068.0/rms,26213.0/max(peak,1)))
 out=array('h',(int(round(x*gain)) for x in samples))
 if sys.byteorder!='little':out.byteswap()
 return out.tobytes(),{'gain':gain,'inputRms':rms,'inputPeak':peak}

def level_selftest():
 import struct
 def pack(values):return struct.pack('<'+'h'*len(values),*values)
 assert level_pcm(pack([0]*160))[0]==pack([0]*160)
 assert level_pcm(pack([1,-1]*80))[1]['gain']==1
 quiet=pack([100,-100]*80);boost,info=level_pcm(quiet)
 assert info['gain']==12 and boost==pack([1200,-1200]*80)
 # A single transient must limit gain; retain polarity and avoid clipping.
 transient=[100,-100]*80+[20000,-20000]
 result,info=level_pcm(pack(transient))
 values=struct.unpack('<'+'h'*len(transient),result)
 assert max(abs(x) for x in values)<=26213 and values[-1]<0 and values[-2]>0
 loud=pack([30000,-30000]*80)
 assert level_pcm(loud)[0]==loud
 assert len(boost)==len(quiet)
 print('PASS fixed gain: silence, near-silence, boost cap, transient headroom, loud input')

def main():
 os.umask(0o077)
 a=argparse.ArgumentParser();a.add_argument('action',choices=['preflight','receive','selftest']);a.add_argument('--wake',action='store_true',help='Okay Nabu then STT only; no intents');a.add_argument('--ha',default='http://192.168.69.182:8123');a.add_argument('--bind',default='192.168.69.76');a.add_argument('--tv',default='192.168.69.161');a.add_argument('--port',type=int,default=18764);args=a.parse_args()
 if args.action=='selftest':
  for data in (b'',b'0'*15,b'0'*(10*16000*4)):
   try:split_pcm(data)
   except ValueError:pass
   else:raise AssertionError('accepted unbounded payload')
  x,y=split_pcm(b'a'*(8*32000)+b'b'*(8*32000));assert x==b'a'*(8*32000) and y==b'b'*(8*32000)
  print('PASS payload bounds and planar split');level_selftest();return
 w=connect(args.ha)
 try:p=pipeline(w,args.wake)
 finally:w.close()
 if args.action=='preflight':print(json.dumps({'ready':True,'pipeline':p['name'],'stt':p['stt_engine'],'language':p['stt_language'],'end_stage':'stt','wake_word':p.get('wake_word_id') if args.wake else None},ensure_ascii=False));return
 key=secrets.token_urlsafe(32);received=[]
 class Handler(BaseHTTPRequestHandler):
  def log_message(self,*_):pass
  def do_POST(self):
   self.connection.settimeout(10)
   if self.client_address[0]!=args.tv or not hmac.compare_digest(self.path,'/'+key):self.send_error(403);return
   try:
    n=int(self.headers.get('Content-Length','0'))
    if n<7*16000*4 or n>9*16000*4 or n%4:raise ValueError()
    data=self.rfile.read(n)
    if len(data)!=n:raise ValueError()
    split_pcm(data)
   except (ValueError,TimeoutError):self.send_error(400);return
   received.append(data);self.send_response(202);self.end_headers()
 with HTTPServer((args.bind,args.port),Handler) as server:
  server.timeout=1
  cfg=PRIVATE/'assist-test-receiver.json'
  cfg.write_text(json.dumps({'url':f'http://{args.bind}:{args.port}/{key}'}));cfg.chmod(0o600)
  print('RECEIVER_READY private config written',flush=True)
  try:
   deadline=time.monotonic()+120
   while not received and time.monotonic()<deadline:server.handle_request()
  finally:cfg.unlink(missing_ok=True)
 if not received:raise RuntimeError('no approved test received within 120 seconds')
 raw,clean=split_pcm(received.pop());leveled,level_info=level_pcm(clean);out={'level':level_info}
 for name,pcm in ([('raw',raw),('aec',clean)] if args.wake else [('raw',raw),('aec',clean),('aec_leveled',leveled)]):
  try:out[name]=transcribe(args.ha,pcm,True) if args.wake else {'text':transcribe(args.ha,pcm)}
  except Exception as e:out[name]={'error':str(e)}
 # Text is private test content; never print it to technical stdout.
 dest=WORKSPACE/('private/backups/assist-wake.json' if args.wake else 'private/backups/assist-recognition.json');dest.write_text(json.dumps(out,ensure_ascii=False,indent=2));dest.chmod(0o600)
 print('RESULT_READY private transcript saved; receiver closed')
if __name__=='__main__':
 try:main()
 except Exception as e:print('ERROR',type(e).__name__,str(e),file=sys.stderr);sys.exit(1)
