using System;
using System.Linq;
// Aggregate statistics only. No sample arrays retained by this class.
class ChannelStats {
 readonly double[] sums,squares;readonly int[] peaks;double cross,monoSum,monoSquares;long equal,opposite;
 public long Frames{get;private set;}
 public ChannelStats(int channels){if(channels<1||channels>8)throw new ArgumentOutOfRangeException();sums=new double[channels];squares=new double[channels];peaks=new int[channels];}
 public void Add(short[] samples,int frames){
  if(frames<0||frames>samples.Length/sums.Length)throw new ArgumentOutOfRangeException();
  for(int f=0;f<frames;f++){
   double mono=0;int at=f*sums.Length;
   for(int c=0;c<sums.Length;c++){int v=samples[at+c];sums[c]+=v;squares[c]+=(double)v*v;peaks[c]=Math.Max(peaks[c],Math.Abs(v));mono+=v;}
   mono/=sums.Length;monoSum+=mono;monoSquares+=mono*mono;
   if(sums.Length>=2){int a=samples[at],b=samples[at+1];cross+=(double)a*b;if(a==b)equal++;if(a==-b)opposite++;}
  }Frames+=frames;
 }
 public Report Snapshot(){
  double n=Math.Max(1,Frames);var means=sums.Select(v=>v/n).ToArray();var variances=squares.Select((v,c)=>Math.Max(0,v/n-means[c]*means[c])).ToArray();
  double denominator=sums.Length>=2?Math.Sqrt(variances[0]*variances[1]):0;
  return new Report{frames=Frames,channels=sums.Length,dc=means,rms=squares.Select(v=>Math.Sqrt(v/n)).ToArray(),acRms=variances.Select(Math.Sqrt).ToArray(),peak=(int[])peaks.Clone(),monoAcRms=Math.Sqrt(Math.Max(0,monoSquares/n-Math.Pow(monoSum/n,2))),correlation=denominator>0?(double?)Math.Max(-1,Math.Min(1,(cross/n-means[0]*means[1])/denominator)):null,equalFraction=equal/n,oppositeFraction=opposite/n};
 }
 public class Report{public long frames{get;set;}public int channels{get;set;}public double[] dc{get;set;}public double[] rms{get;set;}public double[] acRms{get;set;}public int[] peak{get;set;}public double monoAcRms{get;set;}public double? correlation{get;set;}public double equalFraction{get;set;}public double oppositeFraction{get;set;}}
 public static void SelfTest(){
  var s=new ChannelStats(2);s.Add(new short[]{100,200,-100,-200,100,200,-100,-200},4);var r=s.Snapshot();Check(r.frames==4&&r.acRms[0]==100&&r.acRms[1]==200&&r.correlation==1&&r.monoAcRms==150,"channel order and correlated amplitudes");
  s=new ChannelStats(2);s.Add(new short[]{100,-100,-100,100},2);r=s.Snapshot();Check(r.correlation==-1&&r.monoAcRms==0&&r.oppositeFraction==1,"anti-phase mono cancellation");
  s=new ChannelStats(2);s.Add(new short[]{100,200,100,200},2);r=s.Snapshot();Check(r.acRms[0]==0&&r.acRms[1]==0&&r.correlation==null,"DC is not acoustic energy");
  s=new ChannelStats(2);s.Add(new short[]{-32768,32767},1);r=s.Snapshot();Check(r.peak[0]==32768&&r.peak[1]==32767,"signed full scale");
  s=new ChannelStats(8);s.Add(new short[]{1,2,3,4,5,6,7,8,-1,-2,-3,-4,-5,-6,-7,-8},2);r=s.Snapshot();Check(r.channels==8&&r.acRms[7]==8&&r.acRms[0]==1,"eight-channel reference ordering");
  Console.WriteLine("PASS per-channel amplitude, DC removal, correlation, mono phase cancellation and signed full scale");
 }
 static void Check(bool value,string message){if(!value)throw new Exception(message);}
}
