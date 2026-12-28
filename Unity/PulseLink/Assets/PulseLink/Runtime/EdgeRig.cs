using System.IO;
using UnityEngine;

namespace PulseLink.UnityRuntime
{
    // A jointed stage puppet. Offsets in metres, arms at rest along X.
    // Joint indices match the 24-channel playback contract, including left wrist 20.
    internal sealed class EdgeRig
    {
        internal readonly GameObject Actor = new("Pulse · practice rig");
        internal readonly Transform[] Bones = new Transform[24];
        internal readonly Renderer Renderer;
        readonly Material shell, graphite, glow;
        static readonly int[] Parent = {-1,0,0,0,1,2,3,4,5,6,7,8,9,9,9,12,13,14,16,17,18,19,20,21};
        static readonly Vector3[] Offset = {
            new(0,.95f,0), new(-.102f,-.065f,0), new(.102f,-.065f,0), new(0,.16f,0),
            new(0,-.415f,0), new(0,-.415f,0), new(0,.16f,0),
            new(0,-.405f,0), new(0,-.405f,0), new(0,.16f,0),
            new(0,-.023f,.125f), new(0,-.023f,.125f), new(0,.10f,0),
            new(-.08f,.025f,0), new(.08f,.025f,0), new(0,.16f,0),
            new(-.125f,0,0), new(.125f,0,0), new(-.30f,0,0), new(.30f,0,0),
            new(-.29f,0,0), new(.29f,0,0), new(-.065f,0,0), new(.065f,0,0)
        };
        static Material Paint(Color c) => new Material(Resources.Load<Shader>("DanceFlat")) { color=c };

        Renderer Part(Transform parent, Vector3 position, Vector3 scale, Material material,
                      Vector3 along = default)
        {
            bool limb = along.sqrMagnitude > 0;
            var obj = GameObject.CreatePrimitive(limb ? PrimitiveType.Capsule : PrimitiveType.Sphere);
            Object.Destroy(obj.GetComponent<Collider>());
            obj.transform.SetParent(parent,false);
            obj.transform.localPosition = position;
            obj.transform.localScale = scale;
            if(limb) obj.transform.localRotation = Quaternion.FromToRotation(Vector3.up,along);
            var r=obj.GetComponent<Renderer>();
            r.sharedMaterial=material;
            return r;
        }
        internal EdgeRig()
        {
            shell=Paint(new Color(.63f,.82f,.86f));
            graphite=Paint(new Color(.13f,.17f,.29f));
            glow=Paint(new Color(1,.75f,.25f));
            for(int i=0;i<24;i++)
            {
                Transform t=Bones[i]=new GameObject($"Joint {i:00}").transform;
                t.SetParent(i==0 ? Actor.transform : Bones[Parent[i]],false);
                t.localPosition=Offset[i];
                if(i is 4 or 5 or 7 or 8 or 18 or 19 or 20 or 21)
                {
                    var v=Offset[i];
                    float width=i<10?.125f:.094f;
                    Part(t.parent,v/2,new Vector3(width,v.magnitude*.50f,width),shell,v);
                    Part(t,Vector3.zero,Vector3.one*width,i==20?glow:graphite);
                }
                if(i is 16 or 17 or 22 or 23) Part(t,Vector3.zero,Vector3.one*.126f,shell);
                if(i is 10 or 11) Part(t,new Vector3(0,0,-.064f),new Vector3(.143f,.095f,.255f),shell);
            }
            Renderer=Part(Bones[6],Vector3.zero,new Vector3(.404f,.475f,.244f),shell);
            Part(Bones[0],Vector3.up*.014f,new Vector3(.335f,.242f,.21f),graphite);
            Part(Bones[12],Vector3.zero,new Vector3(.145f,.25f,.14f),graphite);
            Part(Bones[15],Vector3.zero,new Vector3(.32f,.31f,.31f),shell);
            Part(Bones[15],new Vector3(0,0,.111f),new Vector3(.282f,.152f,.12f),graphite);
            foreach(float x in new[]{-.052f,.052f})
                Part(Bones[15],new Vector3(x,0,.166f),new Vector3(.026f,.05f,.02f),glow);
        }
        internal void Dispose()
        {
            Object.Destroy(Actor);
            Object.Destroy(shell);
            Object.Destroy(graphite);
            Object.Destroy(glow);
        }
        internal static Vector3 Vector(BinaryReader file) => new(file.ReadSingle(),file.ReadSingle(),file.ReadSingle());
    }
}
