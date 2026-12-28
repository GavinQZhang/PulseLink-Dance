using System;
using System.Collections.Generic;
using UnityEngine;

namespace PulseLink.UnityRuntime
{
    // Meshes are made once when the stage is created and shared by every pooled tile.
    internal static class RhythmStageGeometry
    {
        internal sealed class Builder
        {
            readonly List<Vector3> vertices = new List<Vector3>();
            readonly List<Vector3> normals = new List<Vector3>();
            readonly List<Color> colors = new List<Color>();
            readonly List<Vector2> uv = new List<Vector2>();
            readonly List<int> indices = new List<int>();

            public void Triangle(Vector3 a, Vector3 b, Vector3 c, Color color, Vector3 normal)
            {
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), normal) < 0) { Vector3 swap = b; b = c; c = swap; }
                int start = vertices.Count;
                vertices.Add(a); vertices.Add(b); vertices.Add(c);
                for (int i = 0; i < 3; i++) { normals.Add(normal); colors.Add(color); uv.Add(Vector2.zero); indices.Add(start + i); }
            }

            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color, Vector3 normal)
            {
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), normal) < 0) { Vector3 swap = b; b = d; d = swap; }
                int start = vertices.Count;
                vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
                for (int i = 0; i < 4; i++) { normals.Add(normal); colors.Add(color); }
                uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(0, 1)); uv.Add(new Vector2(1, 1)); uv.Add(new Vector2(1, 0));
                indices.Add(start); indices.Add(start + 1); indices.Add(start + 2);
                indices.Add(start); indices.Add(start + 2); indices.Add(start + 3);
            }

            public void Floor(float x, float z, float width, float depth, float y, Color color)
            {
                Quad(new Vector3(x - width / 2, y, z - depth / 2), new Vector3(x - width / 2, y, z + depth / 2),
                    new Vector3(x + width / 2, y, z + depth / 2), new Vector3(x + width / 2, y, z - depth / 2), color, Vector3.up);
            }

            public Mesh Finish(string name)
            {
                var mesh = new Mesh { name = name };
                if (vertices.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                mesh.SetVertices(vertices); mesh.SetNormals(normals); mesh.SetColors(colors); mesh.SetUVs(0, uv); mesh.SetTriangles(indices, 0);
                mesh.RecalculateBounds(); mesh.UploadMeshData(false); return mesh;
            }
        }

        static Vector3[] Outline(float inset, float y)
        {
            const int steps = 6;
            var result = new Vector3[steps * 4];
            float radius = .13f, extent = .5f - inset;
            for (int corner = 0; corner < 4; corner++)
            {
                float angle = corner * 90;
                float centerX = corner == 0 || corner == 3 ? extent - radius : -extent + radius;
                float centerZ = corner < 2 ? extent - radius : -extent + radius;
                for (int step = 0; step < steps; step++)
                {
                    float radians = (angle + step * 90f / (steps - 1)) * Mathf.Deg2Rad;
                    result[corner * steps + step] = new Vector3(centerX + Mathf.Cos(radians) * radius, y, centerZ + Mathf.Sin(radians) * radius);
                }
            }
            return result;
        }

        internal static Mesh RoundedBlock()
        {
            var b = new Builder();
            Vector3[][] rings = { Outline(.018f, 0), Outline(0, .76f), Outline(.038f, 1) };
            for (int ring = 0; ring < 2; ring++)
                for (int i = 0; i < rings[ring].Length; i++)
                {
                    int next = (i + 1) % rings[ring].Length;
                    Vector3 a = rings[ring][i], c = rings[ring + 1][next];
                    Vector3 outward = new Vector3((a.x + c.x) / 2, ring == 1 ? .42f : 0, (a.z + c.z) / 2).normalized;
                    b.Quad(a, rings[ring + 1][i], c, rings[ring][next], ring == 0 ? new Color(.68f, .68f, .68f, 1) : Color.white, outward);
                }
            Vector3[] top = rings[2];
            for (int i = 0; i < top.Length; i++) b.Triangle(new Vector3(0, 1, 0), top[i], top[(i + 1) % top.Length], new Color(.82f, .82f, .82f, 1), Vector3.up);
            return b.Finish("PulseLink bevelled rounded tile");
        }

        internal static Mesh RoundedFace(bool ring)
        {
            var b = new Builder(); Vector3[] outer = Outline(0, 0), inner = ring ? Outline(.052f, 0) : null;
            for (int i = 0; i < outer.Length; i++)
            {
                int next = (i + 1) % outer.Length;
                if (ring) b.Quad(outer[i], outer[next], inner[next], inner[i], Color.white, Vector3.up);
                else b.Triangle(Vector3.zero, outer[i], outer[next], Color.white, Vector3.up);
            }
            return b.Finish(ring ? "PulseLink rounded neon outline" : "PulseLink rounded tile face");
        }

        internal static Mesh Arrow(int gesture)
        {
            var b = new Builder();
            // Build all four icons from one up arrow. The tip points toward the note's entry side/modal action.
            float angle;
            switch ((PulseLink.Core.Gesture)gesture)
            {
                case PulseLink.Core.Gesture.SwipeDown: angle = 180; break;
                case PulseLink.Core.Gesture.SwipeRight: angle = 90; break;
                case PulseLink.Core.Gesture.SwipeLeft: angle = -90; break;
                case PulseLink.Core.Gesture.SwipeUp: angle = 0; break;
                default: throw new ArgumentOutOfRangeException(nameof(gesture));
            }
            Quaternion rotation = Quaternion.Euler(0, angle, 0);
            b.Quad(rotation * new Vector3(-.065f, 0, -.32f), rotation * new Vector3(-.065f, 0, .03f), rotation * new Vector3(.065f, 0, .03f), rotation * new Vector3(.065f, 0, -.32f), Color.white, Vector3.up);
            b.Triangle(rotation * new Vector3(-.24f, 0, -.01f), rotation * new Vector3(0, 0, .32f), rotation * new Vector3(.24f, 0, -.01f), Color.white, Vector3.up);
            return b.Finish("PulseLink gesture " + gesture);
        }

        internal static Mesh FloorQuad()
        { var b = new Builder(); b.Floor(0, 0, 1, 1, 0, Color.white); return b.Finish("PulseLink unit floor quad"); }

        internal static Mesh Skyline()
        {
            var b = new Builder(); var random = new System.Random(19740);
            for (int i = 0; i < 230; i++)
            {
                float x = (float)(random.NextDouble() * 110 - 55), y = (float)(random.NextDouble() * 18 + .3), z = (float)(random.NextDouble() * 32 + 55);
                float size = (float)(random.NextDouble() * .11 + .055);
                Color color = i % 4 == 0 ? new Color(.78f, .5f, 1, .75f) : new Color(.55f, .8f, 1, .65f);
                b.Quad(new Vector3(x - size, y - size, z), new Vector3(x - size, y + size, z), new Vector3(x + size, y + size, z), new Vector3(x + size, y - size, z), color, Vector3.back);
            }
            return b.Finish("PulseLink distant star field");
        }
    }
}
