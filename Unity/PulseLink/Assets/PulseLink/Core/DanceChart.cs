using System;
using System.IO;
using System.Linq;

namespace PulseLink.Core
{
    [Serializable] public sealed class DanceNote { public float time,start,end,x,y,speed,clarity; }
    [Serializable] public sealed class DanceChart
    {
        public int schema,difficulty,wrist,frames,fps;
        public string song,camera,motionHash;
        public DanceNote[] notes;
        public void Validate()
        {
            if(schema!=2||difficulty<0||difficulty>2||wrist!=20||fps!=30||frames<1||camera!="orthographic-root-xz-v1"||
               notes==null||notes.Length==0||motionHash?.Length!=64)throw new InvalidDataException("舞蹈谱面格式错误");
            float previous=-10;float gap=new[]{48f/30,32f/30,22f/30}[difficulty];
            foreach(var n in notes)
            {
                if(!Numeric.Finite(n.time+n.start+n.end+n.x+n.y)||n.time<0||n.end>=frames/30f||n.start>=n.time||n.end<=n.time||
                   Math.Abs(n.x*n.x+n.y*n.y-1)>.002||n.time-previous<gap-.001)throw new InvalidDataException("计分动作时间或方向错误");
                previous=n.time;
            }
        }
    }
    [Serializable] public sealed class DanceSong
    {
        public string id,title,artist,genre,audio_file,motion_file;
        public float duration,bpm,difficultyScore;
        public int songDifficulty,stageStyle;public bool sparse;
        public int[] counts;
    }
    [Serializable] public sealed class DanceCatalog { public int schema;public DanceSong[] tracks; }
    public sealed class DanceJudge
    {
        public readonly DanceChart Chart;public readonly int[] Results;public readonly int[] Counts=new int[4];
        public int Score,Combo,MaxCombo,Resolved;public bool Paused;
        public int Hits=>Counts[0]+Counts[1]+Counts[2];
        public float Accuracy=>Resolved==0?100:Score/(Resolved*10f);
        public float FinalPercent=>Score/(Chart.notes.Length*10f);
        public DanceJudge(DanceChart c){c.Validate();Chart=c;Results=Enumerable.Repeat(-1,c.notes.Length).ToArray();}
        public int Hit(float songTime,float x,float y,float strength)
        {
            if(Paused||!Numeric.Finite(songTime+x+y+strength)||strength<.6f||x*x+y*y<.01)return -1;
            int best=-1;float error=.3001f,angle=0;
            for(int i=0;i<Results.Length;i++)
            {
                var n=Chart.notes[i];float dt=Math.Abs(songTime-n.time);
                if(Results[i]>=0||dt>error)continue;
                double a=Math.Acos(Numeric.Clamp((x*n.x+y*n.y)/Math.Sqrt(x*x+y*y),-1,1))*180/Math.PI;
                if(a>=90)continue;best=i;error=dt;angle=(float)a;
            }
            if(best<0)return -1;
            int grade=error<=.1501f&&angle<=25.001f?0:error<=.2201f&&angle<=40.001f?1:2;
            Resolve(best,grade);return grade;
        }
        void Resolve(int i,int grade){Results[i]=grade;Counts[grade]++;Resolved++;Score+=new[]{1000,750,400,0}[grade];Combo=grade==3?0:Combo+1;MaxCombo=Math.Max(MaxCombo,Combo);}
        public int Advance(float t){if(Paused)return 0;int missed=0;for(int i=0;i<Results.Length;i++)if(Results[i]<0&&t>Chart.notes[i].time+.3001f){Resolve(i,3);missed++;}return missed;}
        public int Upcoming(float t){for(int i=0;i<Results.Length;i++)if(Results[i]<0&&Chart.notes[i].time>=t-.3f)return i;return -1;}
    }
}
