#!/usr/bin/env python3
"""openWakeWord v0.6.0 reference for the on-device feature chain. Local only, no TV, no microphone.

Runs the unmodified Model/AudioFeatures code from the official openwakeword-0.6.0 wheel (extracted under
.local/wake-ref/whl) with a minimal `tflite_runtime.interpreter` replacement that calls the same
TensorFlow Lite 2.15 C API (x86-64 host build) the TV uses on ARM.

  .local/wake-ref/venv/bin/python tools/wake_reference.py signal <out.pcm>
  .local/wake-ref/venv/bin/python tools/wake_reference.py run <in.pcm> <out.json>
"""
import sys,json,math,types,ctypes,importlib.util
from pathlib import Path
import numpy as np
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'sdk/tools'))
from common import ROOT,LOCAL
from fetch_wake_models import fetch
LIB=LOCAL/'wake-build/host-build/libtensorflowlite_c.so'
MODELS=fetch()
WHEEL=LOCAL/'wake-ref/whl/openwakeword'
CHUNK=1280

class Interpreter:
 """Subset of tflite_runtime.interpreter.Interpreter used by openwakeword 0.6.0 (float32 tensors only)."""
 c=None
 def __init__(self,model_path,num_threads=1):
  if Interpreter.c is None:
   c=Interpreter.c=ctypes.CDLL(str(LIB));P=ctypes.c_void_p
   for name,res,args in [('TfLiteModelCreateFromFile',P,[ctypes.c_char_p]),('TfLiteInterpreterOptionsCreate',P,[]),('TfLiteInterpreterOptionsSetNumThreads',None,[P,ctypes.c_int]),
    ('TfLiteInterpreterCreate',P,[P,P]),('TfLiteInterpreterAllocateTensors',ctypes.c_int,[P]),('TfLiteInterpreterResizeInputTensor',ctypes.c_int,[P,ctypes.c_int,ctypes.POINTER(ctypes.c_int),ctypes.c_int]),
    ('TfLiteInterpreterGetInputTensor',P,[P,ctypes.c_int]),('TfLiteInterpreterGetOutputTensor',P,[P,ctypes.c_int]),('TfLiteInterpreterInvoke',ctypes.c_int,[P]),
    ('TfLiteTensorType',ctypes.c_int,[P]),('TfLiteTensorNumDims',ctypes.c_int,[P]),('TfLiteTensorDim',ctypes.c_int,[P,ctypes.c_int]),('TfLiteTensorByteSize',ctypes.c_size_t,[P]),
    ('TfLiteTensorCopyFromBuffer',ctypes.c_int,[P,P,ctypes.c_size_t]),('TfLiteTensorCopyToBuffer',ctypes.c_int,[P,P,ctypes.c_size_t])]:
    f=getattr(c,name);f.restype=res;f.argtypes=args
  c=Interpreter.c;self.model=c.TfLiteModelCreateFromFile(str(model_path).encode());options=c.TfLiteInterpreterOptionsCreate()
  c.TfLiteInterpreterOptionsSetNumThreads(options,num_threads);self.p=c.TfLiteInterpreterCreate(self.model,options)
  if not self.model or not self.p:raise RuntimeError('interpreter '+str(model_path))
 def _check(self,status,what):
  if status!=0:raise RuntimeError(what+' status='+str(status))
 def _shape(self,t):return np.array([self.c.TfLiteTensorDim(t,i) for i in range(self.c.TfLiteTensorNumDims(t))],dtype=np.int32)
 def resize_tensor_input(self,index,shape,strict=False):
  dims=(ctypes.c_int*len(shape))(*shape);self._check(self.c.TfLiteInterpreterResizeInputTensor(self.p,index,dims,len(shape)),'resize')
 def allocate_tensors(self):self._check(self.c.TfLiteInterpreterAllocateTensors(self.p),'allocate')
 def get_input_details(self):return [{'index':0,'shape':self._shape(self.c.TfLiteInterpreterGetInputTensor(self.p,0))}]
 def get_output_details(self):return [{'index':0,'shape':self._shape(self.c.TfLiteInterpreterGetOutputTensor(self.p,0))}]
 def set_tensor(self,index,x):
  t=self.c.TfLiteInterpreterGetInputTensor(self.p,index);x=np.ascontiguousarray(x,dtype=np.float32)
  if self.c.TfLiteTensorType(t)!=1 or x.nbytes!=self.c.TfLiteTensorByteSize(t):raise RuntimeError('input type/size')
  self._check(self.c.TfLiteTensorCopyFromBuffer(t,x.ctypes.data,x.nbytes),'copy input')
 def invoke(self):self._check(self.c.TfLiteInterpreterInvoke(self.p),'invoke')
 def get_tensor(self,index):
  t=self.c.TfLiteInterpreterGetOutputTensor(self.p,index);out=np.empty(self._shape(t),dtype=np.float32)
  self._check(self.c.TfLiteTensorCopyToBuffer(t,out.ctypes.data,out.nbytes),'copy output');return out

def load_openwakeword():
 runtime=types.ModuleType('tflite_runtime');interpreter=types.ModuleType('tflite_runtime.interpreter');interpreter.Interpreter=Interpreter;runtime.interpreter=interpreter
 sys.modules['tflite_runtime']=runtime;sys.modules['tflite_runtime.interpreter']=interpreter
 # Only model.py and utils.py are needed; skip __init__ (VAD/verifier imports need onnxruntime/sklearn).
 package=types.ModuleType('openwakeword');package.__path__=[str(WHEEL)];sys.modules['openwakeword']=package
 for name in ['utils','model']:
  spec=importlib.util.spec_from_file_location('openwakeword.'+name,WHEEL/(name+'.py'));module=importlib.util.module_from_spec(spec)
  sys.modules['openwakeword.'+name]=module;spec.loader.exec_module(module);setattr(package,name,module)
 # Original __init__.py constants and helpers, without its three submodule imports.
 source=(WHEEL/'__init__.py').read_text().splitlines();kept=[l for l in source if not l.startswith('from openwakeword.')]
 assert len(source)-len(kept)==3
 package.__file__=str(WHEEL/'__init__.py');exec(compile('\n'.join(kept),package.__file__,'exec'),package.__dict__)
 return sys.modules['openwakeword.model']

def signal(path):
 """Deterministic 8 s test signal (16 kHz mono S16_LE): noise, chirp, voiced harmonics, digital silence, louder noise."""
 sr=16000;out=[];state=12345
 def noise(amplitude):
  nonlocal state;state=(1103515245*state+12345)&0x7fffffff;return amplitude*((state/0x7fffffff)*2-1)
 for n in range(8*sr):
  t=n/sr
  if t<1:v=noise(300)
  elif t<3:u=t-1;v=8000*math.sin(2*math.pi*(200*u+0.5*(3800/2)*u*u))
  elif t<5:v=(0.6+0.4*math.sin(2*math.pi*4*t))*sum(6000/k*math.sin(2*math.pi*140*k*t) for k in range(1,9))/2.7
  elif t<6:v=0
  else:v=noise(3000)
  out.append(max(-32768,min(32767,int(round(v)))))
 Path(path).write_bytes(np.array(out,dtype='<i2').tobytes())

def run(pcm,out):
 np.random.seed(0)
 model=load_openwakeword().Model(wakeword_models=[str(MODELS/'ok_nabu_v0.1.tflite')],melspec_model_path=str(MODELS/'melspectrogram.tflite'),
  embedding_model_path=str(MODELS/'embedding_model.tflite'),inference_framework='tflite')
 name=list(model.models)[0];audio=np.frombuffer(Path(pcm).read_bytes(),dtype='<i2');pre=model.preprocessor;chunks=[]
 for start in range(0,len(audio)-CHUNK+1,CHUNK):
  mel_before=pre.melspectrogram_buffer.shape[0]
  score=float(model.predict(audio[start:start+CHUNK])[name])
  frames=pre.melspectrogram_buffer.shape[0]-mel_before if mel_before<pre.melspectrogram_max_len else 8
  chunks.append({'score':score,'mel':pre.melspectrogram_buffer[-frames:].astype(np.float32).tolist(),'embedding':pre.feature_buffer[-1].astype(np.float32).tolist()})
 Path(out).write_text(json.dumps({'reference':'openwakeword 0.6.0','model':name,'chunk':CHUNK,'chunks':chunks}))
 print('REFERENCE chunks=%d max_score=%.4f'%(len(chunks),max(c['score'] for c in chunks)))

if __name__=='__main__':
 if len(sys.argv)==3 and sys.argv[1]=='signal':signal(sys.argv[2])
 elif len(sys.argv)==4 and sys.argv[1]=='run':run(sys.argv[2],sys.argv[3])
 else:sys.exit(__doc__)
