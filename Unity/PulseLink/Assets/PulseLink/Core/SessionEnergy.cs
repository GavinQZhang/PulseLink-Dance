using System;

namespace PulseLink.Core
{
    // Activity-based estimate, not a measurement from a single wrist sensor.
    // 2024 Adult Compendium, video games: 22120 / 22200 / 22240 / 22280.
    public sealed class SessionEnergy
    {
        public static readonly double[] Mets={1.5,3.0,4.0,5.0};
        public static readonly string[] Efforts={"坐姿或仅轻挥手","站立，手臂为主","全身中等跟跳","全身活跃跟跳"};
        public readonly int WeightKg,Effort;
        public double ActiveSeconds {get;private set;}
        public double Met=>Mets[Effort];
        public double ActiveKcal=>Math.Max(0,Met-1)*3.5*WeightKg/200*(ActiveSeconds/60);
        public double TotalKcal=>Met*3.5*WeightKg/200*(ActiveSeconds/60);
        double lastTime;
        public SessionEnergy(int weightKg,int effort)
        {
            if(weightKg<20||weightKg>250||effort<0||effort>=Mets.Length)throw new ArgumentOutOfRangeException();
            WeightKg=weightKg;Effort=effort;
        }
        public void Tick(double songTime,bool playing)
        {
            if(!Numeric.Finite(songTime)||songTime<0)return;
            double delta=songTime-lastTime;
            // Large jumps represent seeking/test playback, not evidence of exercise time.
            if(playing&&delta>0&&delta<=2)ActiveSeconds+=delta;
            lastTime=songTime;
        }
    }
}
