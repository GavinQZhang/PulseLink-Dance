using System;

namespace PulseLink.Core
{
    public readonly struct NativeStroke
    {
        public readonly double Time,X,Y,Strength;
        public NativeStroke(double time,double x,double y,double strength){Time=time;X=x;Y=y;Strength=strength;}
    }
    // Continuous planar direction adapter for the unchanged original Android UDP sensor protocol.
    public sealed class NativeHandInput
    {
        public bool Calibrated {get;private set;}
        public double Progress {get;private set;}
        public double Sensitivity=1;
        double last=-1,quiet=-1,start=-1,emitted=-10,baseline=-1,upX,upY,sumGx,sumGy,sumX,sumY,sumLength;
        int count,samples;bool armed;
        public void Reset(){Calibrated=false;Progress=0;last=-1;quiet=start=baseline=-1;emitted=-10;count=samples=0;sumGx=sumGy=sumX=sumY=sumLength=0;armed=false;}
        public void DiscardStroke(){quiet=start=-1;armed=false;sumX=sumY=sumLength=0;samples=0;}
        public bool Feed(SensorFrame f,out NativeStroke stroke)
        {
            stroke=default;
            if(f==null||!f.Acceleration.Valid||!f.Gyroscope.Valid||!f.Gravity.Valid||!Numeric.Finite(f.ServerTime)||f.ServerTime<=last)return false;
            double now=f.ServerTime;
            if(last>=0&&now-last>.2){quiet=start=-1;armed=false;if(!Calibrated){baseline=-1;count=0;sumGx=sumGy=0;}}
            last=now;
            if(!Calibrated)
            {
                if(f.Gravity.Length<7||f.Gravity.Length>12||f.Gravity.Y<6||f.Acceleration.Length>1.8||f.Gyroscope.Length>.35)
                {baseline=-1;count=0;sumGx=sumGy=0;Progress=0;return false;}
                if(baseline<0)baseline=now;count++;sumGx+=f.Gravity.X;sumGy+=f.Gravity.Y;Progress=Numeric.Clamp((now-baseline)/1.2,0,1);
                if(Progress>=1&&count>=30){double norm=Math.Sqrt(sumGx*sumGx+sumGy*sumGy);upX=sumGx/norm;upY=sumGy/norm;Calibrated=true;armed=true;}
                return false;
            }
            double x=f.Acceleration.X*upY-f.Acceleration.Y*upX,y=f.Acceleration.X*upX+f.Acceleration.Y*upY;
            double magnitude=Math.Sqrt(x*x+y*y),threshold=1.3/Numeric.Clamp(Sensitivity,.5,1.8);
            if(f.Gyroscope.Length>3.2||magnitude<1.35*Math.Abs(f.Acceleration.Z))
            {start=quiet=-1;armed=false;emitted=now;return false;}
            if(magnitude<Math.Min(.85,threshold*.45)){if(quiet<0)quiet=now;if(now-quiet>.06&&now-emitted>.26)armed=true;}else quiet=-1;
            if(start<0&&armed&&magnitude>threshold){start=now;sumX=sumY=sumLength=0;samples=0;armed=false;}
            if(start<0)return false;
            sumX+=x;sumY+=y;sumLength+=magnitude;samples++;
            if(now-start<.065)return false;
            double at=start;start=quiet=-1;armed=false;emitted=now;double length=Math.Sqrt(sumX*sumX+sumY*sumY);
            if(length<1||length/Math.Max(sumLength,.001)<.8)return false;
            stroke=new NativeStroke(at,sumX/length,sumY/length,Math.Min(4,sumLength/samples/threshold));return true;
        }
    }
}
