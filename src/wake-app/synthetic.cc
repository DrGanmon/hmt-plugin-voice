#include "tensorflow/lite/c/c_api.h"
#include <cstdio>
#include <cmath>
#include <vector>
#include <dlfcn.h>
int main(int argc,char**argv){
 if(argc!=4)return 2;
 printf("TFLITE %s\n",TfLiteVersion());
 // XNNPACK is attached explicitly when the runtime exports it (the C API does not apply it by default).
 // Not for the mel model: the delegate prepares at interpreter creation, before its input can be resized.
 auto xnnCreate=(TfLiteDelegate*(*)(const void*))dlsym(RTLD_DEFAULT,"TfLiteXNNPackDelegateCreate");
 auto xnnDelete=(void(*)(TfLiteDelegate*))dlsym(RTLD_DEFAULT,"TfLiteXNNPackDelegateDelete");
 for(int k=1;k<=3;k++){
  auto*m=TfLiteModelCreateFromFile(argv[k]);if(!m)return 3;
  auto*o=TfLiteInterpreterOptionsCreate();TfLiteInterpreterOptionsSetNumThreads(o,1);
  TfLiteDelegate*d=k>1&&xnnCreate&&xnnDelete?xnnCreate(nullptr):nullptr;if(d)TfLiteInterpreterOptionsAddDelegate(o,d);
  auto*i=TfLiteInterpreterCreate(m,o);if(!i)return 4;
  if(k==1){int dims[]={1,1280};if(TfLiteInterpreterResizeInputTensor(i,0,dims,2))return 5;}
  if(TfLiteInterpreterAllocateTensors(i))return 6;
  auto*t=TfLiteInterpreterGetInputTensor(i,0);
  if(TfLiteTensorType(t)!=kTfLiteFloat32)return 7;
  std::vector<float>x(TfLiteTensorByteSize(t)/4);
  if(k==1)for(size_t n=0;n<x.size();n++)x[n]=1000*std::sin(2*3.141592653589793*440*n/16000);
  if(TfLiteTensorCopyFromBuffer(t,x.data(),x.size()*4)||TfLiteInterpreterInvoke(i))return 8;
  auto*y=TfLiteInterpreterGetOutputTensor(i,0);std::vector<float>v(TfLiteTensorByteSize(y)/4);
  if(TfLiteTensorCopyToBuffer(y,v.data(),v.size()*4))return 9;
  for(auto f:v)if(!std::isfinite(f))return 10;
  printf("PASS %s input=%zu output=%zu finite xnnpack=%s\n",argv[k],x.size(),v.size(),d?"on":"off");
  TfLiteInterpreterDelete(i);if(d)xnnDelete(d);TfLiteInterpreterOptionsDelete(o);TfLiteModelDelete(m);
 }
}
