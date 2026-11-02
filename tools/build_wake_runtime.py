#!/usr/bin/env python3
"""Build TFLite 2.15 C API for Tizen ARMv7 softfp; see docs/WAKE-ON-DEVICE.md.
Prerequisite: isolated Debian cross toolchain and source archive, as documented.
No TV access, microphone, system installation or credentials.
"""
from pathlib import Path
import urllib.request,re,tarfile,subprocess,os,sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'sdk/tools'))
from common import LOCAL
base=LOCAL/'wake-build';tf=base/'tensorflow-2.15.0';deps=base/'deps';deps.mkdir(exist_ok=True)
args=[]
# --xnnpack: additionally build the XNNPACK delegate (NEON kernels), applied by default by the C API.
xnnpack='--xnnpack' in sys.argv
for name in ['abseil-cpp','eigen','farmhash','flatbuffers','gemmlowp','cpuinfo','ml_dtypes','ruy']+(['xnnpack','fp16_headers'] if xnnpack else []):
 s=(tf/'tensorflow/lite/tools/cmake/modules'/(name+'.cmake')).read_text()
 declaration=re.search(r'OverridableFetchContent_Declare\(\s*([\w-]+)',s).group(1)
 repo=re.search(r'GIT_REPOSITORY\s+(\S+)',s).group(1).removesuffix('.git');tag=re.search(r'GIT_TAG\s+(\S+)',s).group(1)
 dest=deps/declaration
 if not dest.exists():
  if repo.startswith('https://github.com/'):
   url='https://codeload.github.com/'+repo.split('github.com/')[1]+'/tar.gz/'+tag
  else:url='https://storage.googleapis.com/mirror.tensorflow.org/gitlab.com/libeigen/eigen/-/archive/'+tag+'/eigen-'+tag+'.tar.gz'
  archive=base/'downloads'/(name+'.tar.gz');print('DOWNLOAD',name,flush=True);urllib.request.urlretrieve(url,archive)
  dest.mkdir()
  with tarfile.open(archive) as tar:
   for m in tar.getmembers():
    parts=Path(m.name).parts
    if len(parts)<2:continue
    m.name=str(Path(*parts[1:]));tar.extract(m,dest,filter='data')
 args.append('-DFETCHCONTENT_SOURCE_DIR_'+declaration.upper()+'='+str(dest))
# --host: same source and options for x86-64, only used to compare the feature chain with the Python reference.
host='--host' in sys.argv;build=base/(('host-build' if host else 'arm-build')+('-xnnpack' if xnnpack else ''))
common=['cmake','--fresh','-DCMAKE_BUILD_WITH_INSTALL_RPATH=ON','-DFLATBUFFERS_BUILD_FLATC=OFF','-S',str(tf/'tensorflow/lite/c'),'-B',str(build),'-G','Ninja','-DCMAKE_POLICY_VERSION_MINIMUM=3.5','-DCMAKE_BUILD_TYPE=Release','-DCMAKE_SHARED_LINKER_FLAGS=-static-libstdc++ -static-libgcc','-DTFLITE_ENABLE_XNNPACK='+('ON' if xnnpack else 'OFF'),'-DTFLITE_ENABLE_RUY=OFF','-DTFLITE_ENABLE_NNAPI=OFF','-DTFLITE_ENABLE_GPU=OFF','-DTFLITE_ENABLE_EXTERNAL_DELEGATE=OFF']
# Float models only: skip XNNPACK's FP16/BF16/int8-dot intrinsics kernels. Its aarch32 assembly is required
# (configs reference it) and includes dotprod files; the GCC driver drops +dotprod when -mfpu is explicit,
# so it is passed to the assembler directly. Kernels are still selected by runtime CPU detection.
if xnnpack and not host:common+=['-DXNNPACK_ENABLE_ARM_FP16_SCALAR=OFF','-DXNNPACK_ENABLE_ARM_FP16_VECTOR=OFF','-DXNNPACK_ENABLE_ARM_BF16=OFF','-DXNNPACK_ENABLE_ARM_DOTPROD=OFF','-DXNNPACK_ENABLE_ARM_I8MM=OFF','-DCMAKE_ASM_FLAGS=-Wa,-march=armv8.2-a+dotprod']
if host:cmd=common+args
else:
 sysroot=base/'sysroot';cc=sysroot/'usr/bin/arm-linux-gnueabi-gcc-10';cxx=sysroot/'usr/bin/arm-linux-gnueabi-g++-10'
 cmd=common+['-DCMAKE_SYSTEM_NAME=Linux','-DCMAKE_SYSTEM_PROCESSOR=armv7','-DCMAKE_SYSROOT='+str(sysroot),'-DCMAKE_C_COMPILER='+str(cc),'-DCMAKE_CXX_COMPILER='+str(cxx),'-DCMAKE_C_FLAGS=-march=armv7-a -mfpu=neon-vfpv4 -mfloat-abi=softfp','-DCMAKE_CXX_FLAGS=-march=armv7-a -mfpu=neon-vfpv4 -mfloat-abi=softfp']+args
 os.environ['LD_LIBRARY_PATH']=str(base/'host-libs')
# XNNPACK downloads helper projects in nested CMake runs that do not see -D options.
os.environ['CMAKE_POLICY_VERSION_MINIMUM']='3.5'
subprocess.run(cmd,check=True)
subprocess.run(['cmake','--build',str(build),'--target','tensorflowlite_c','-j','6'],check=True)
