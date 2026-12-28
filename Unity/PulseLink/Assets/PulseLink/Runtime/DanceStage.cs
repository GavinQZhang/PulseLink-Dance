using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace PulseLink.UnityRuntime
{
    internal sealed class DanceStage : IDisposable
    {
        public readonly EdgeRig Rig=new EdgeRig();
        public readonly Camera Camera;
        public RenderTexture Output;
        readonly GameObject scenery=new GameObject("Music-responsive performance stage");
        readonly Transform[] bars=new Transform[25],particles=new Transform[100];
        readonly Material[] barMaterials=new Material[25];
        readonly Material floor,accent,back;
        Vector3[] roots;Quaternion[,] rotations;
        readonly float[] audio=new float[1024];float pulse,envelope,average=.01f,nextAnalysis,lastBeat=-10;
        int style;bool simplified;
        static readonly Color[] Palette={new Color(.45f,.69f,.89f),new Color(.25f,.91f,.83f),new Color(.88f,.39f,.69f)};
        public int Frames=>roots?.Length??0;
        public void SetTint(string hex){if(ColorUtility.TryParseHtmlString("#"+hex,out var color))Rig.Renderer.sharedMaterial.SetColor("_Color",color);}
        public DanceStage()
        {
            Camera=new GameObject("Dance projection camera · fixed orientation").AddComponent<Camera>();
            Camera.orthographic=true;Camera.orthographicSize=1.37f;Camera.clearFlags=CameraClearFlags.SolidColor;
            Camera.backgroundColor=new Color(.018f,.029f,.055f);Camera.nearClipPlane=.1f;Camera.farClipPlane=60;
            Camera.allowHDR=false;Camera.allowMSAA=true;
            Rig.Renderer.sharedMaterial.SetColor("_Color",new Color(.63f,.82f,.86f));
            floor=Material(new Color(.027f,.052f,.085f));accent=Material(Palette[1]*.6f);back=Material(new Color(.035f,.076f,.105f));
            var disc=GameObject.CreatePrimitive(PrimitiveType.Cylinder);disc.name="Dark circular dance floor";disc.transform.SetParent(scenery.transform);
            disc.transform.localScale=new Vector3(5,.015f,5);disc.transform.localPosition=new Vector3(0,-.04f,0);disc.GetComponent<Renderer>().sharedMaterial=floor;
            for(int ring=0;ring<3;ring++)Ring(1.05f+ring*.55f,.006f-ring*.002f,accent);
            for(int i=0;i<25;i++)
            {
                var item=GameObject.CreatePrimitive(PrimitiveType.Cube);item.name="Rear light column "+i;item.transform.SetParent(scenery.transform);
                item.transform.localPosition=new Vector3((i-12)*.22f,.65f,-2.4f);bars[i]=item.transform;
                barMaterials[i]=Material(new Color(.035f,.10f,.14f));item.GetComponent<Renderer>().sharedMaterial=barMaterials[i];
            }
            for(int i=0;i<100;i++)
            {
                var item=GameObject.CreatePrimitive(PrimitiveType.Quad);item.name="Pixel dust "+i;item.transform.SetParent(scenery.transform);
                particles[i]=item.transform;item.GetComponent<Renderer>().sharedMaterial=i%4==0?accent:back;
                item.transform.localScale=Vector3.one*(i%9==0?.022f:.009f);
            }
            Resize(1400,700);Apply(0);
        }
        static Material Material(Color c){var m=new Material(Resources.Load<Shader>("DanceFlat"));m.color=c;return m;}
        void Ring(float radius,float y,Material material)
        {
            var item=new GameObject("Floor light ring");item.transform.SetParent(scenery.transform,false);
            var line=item.AddComponent<LineRenderer>();line.useWorldSpace=false;line.loop=true;line.positionCount=96;
            line.startWidth=line.endWidth=.012f;line.sharedMaterial=material;
            for(int i=0;i<96;i++){float a=i*Mathf.PI*2/96;line.SetPosition(i,new Vector3(Mathf.Cos(a)*radius,y,Mathf.Sin(a)*radius));}
        }
        public void Resize(int width,int height)
        {
            width=Mathf.Clamp(width,400,1920);height=Mathf.Clamp(height,300,1080);
            if(Output&&Output.width==width&&Output.height==height)return;
            Camera.targetTexture=null;if(Output){Output.Release();UnityEngine.Object.Destroy(Output);}
            Output=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32){antiAliasing=4,name="Dance performance"};Output.Create();Camera.targetTexture=Output;Camera.aspect=width/(float)height;
        }
        public void Load(byte[] raw)
        {
            using var f=new BinaryReader(new MemoryStream(raw));if(new string(f.ReadChars(4))!="EDG1")throw new InvalidDataException("动作格式错误");
            int frames=f.ReadInt32(),fps=f.ReadInt32();if(frames<1||fps!=30||raw.Length!=12+frames*396)throw new InvalidDataException("动作长度错误");
            var nextRoots=new Vector3[frames];var nextRot=new Quaternion[frames,24];
            for(int i=0;i<frames;i++)
            {
                nextRoots[i]=EdgeRig.Vector(f);
                for(int j=0;j<24;j++){var q=new Quaternion(f.ReadSingle(),f.ReadSingle(),f.ReadSingle(),f.ReadSingle());
                    if(float.IsNaN(q.x+q.y+q.z+q.w)||float.IsInfinity(q.x+q.y+q.z+q.w))throw new InvalidDataException("动作包含非法旋转");nextRot[i,j]=q;}
            }
            roots=nextRoots;rotations=nextRot;Apply(0);
        }
        public void Apply(float seconds)
        {
            if(roots!=null){float index=Mathf.Clamp(seconds*30,0,roots.Length-1);int a=(int)index,b=Mathf.Min(a+1,roots.Length-1);float t=index-a;
                Rig.Bones[0].localPosition=Vector3.Lerp(roots[a],roots[b],t);for(int j=0;j<24;j++)Rig.Bones[j].localRotation=Quaternion.Slerp(rotations[a,j],rotations[b,j],t);}
            var center=new Vector3(Rig.Bones[0].position.x,0,Rig.Bones[0].position.z);
            Camera.transform.position=center+new Vector3(.55f,1.55f,4.8f);Camera.transform.LookAt(center+new Vector3(0,1.02f,0));
            scenery.transform.position=center;
        }
        public Vector2 Wrist(){var v=Camera.WorldToViewportPoint(Rig.Bones[20].position);return new Vector2(v.x,1-v.y);}
        public Vector2 Project(Transform bone){var v=Camera.WorldToViewportPoint(bone.position);return new Vector2(v.x,v.y);}
        public void SetStyle(int value,bool simple){style=Mathf.Clamp(value,0,2);simplified=simple;for(int i=0;i<particles.Length;i++)particles[i].gameObject.SetActive(!simple||i<24);}
        public void Animate(AudioSource source,float dt)
        {
            if(Time.unscaledTime>=nextAnalysis)
            {
                nextAnalysis=Time.unscaledTime+.06f;float rms=0;
                if(source&&source.isPlaying&&source.clip&&source.clip.GetData(audio,source.timeSamples)){foreach(float a in audio)rms+=a*a;rms=Mathf.Sqrt(rms/audio.Length);}
                average=Mathf.Lerp(average,rms,.035f);envelope=Mathf.Lerp(envelope,Mathf.Clamp01(rms*7),.35f);
                if(rms>Mathf.Max(.025f,average*1.35f)&&Time.unscaledTime-lastBeat>.27f){pulse=1;lastBeat=Time.unscaledTime;}
            }
            pulse=Mathf.MoveTowards(pulse,0,dt*2.8f);var color=Palette[style];float strength=style==0?.45f:style==2?1:.7f;
            accent.color=color*(.35f+pulse*.4f*strength);back.color=color*.20f;
            for(int i=0;i<bars.Length;i++)
            {
                float v=(.35f+.3f*Mathf.Sin(i*.7f+Time.unscaledTime*.45f))*envelope+Mathf.Abs(Mathf.Sin(i*1.7f))*.15f*pulse;
                float h=.25f+v*2.4f*strength;bars[i].localScale=new Vector3(.035f,h,.025f);var pos=bars[i].localPosition;pos.y=h/2+.12f;bars[i].localPosition=pos;
                barMaterials[i].color=color*(.10f+v*.36f);
            }
            for(int i=0;i<particles.Length;i++)if(particles[i].gameObject.activeSelf)
            {
                float t=Time.unscaledTime*.025f;
                particles[i].localPosition=new Vector3(Mathf.Sin(i*91.3f)*3.9f,(Mathf.Repeat(i*.137f+t,1)*3.3f)-.1f,-1.1f-Mathf.Repeat(i*.53f,1)*1.1f);
                particles[i].rotation=Camera.transform.rotation;
            }
        }
        public void Dispose(){if(Camera)Camera.targetTexture=null;if(Output){Output.Release();UnityEngine.Object.Destroy(Output);}if(Camera)UnityEngine.Object.Destroy(Camera.gameObject);if(scenery)UnityEngine.Object.Destroy(scenery);Rig.Dispose();}
    }
}
