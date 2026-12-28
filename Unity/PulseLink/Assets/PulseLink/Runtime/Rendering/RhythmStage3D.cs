using System;
using System.Collections.Generic;
using PulseLink.Core;
using PulseLink.UnityUI;
using UnityEngine;
using UnityEngine.Rendering;

namespace PulseLink.UnityRuntime
{
    /// <summary>Renders one player's four incoming paths to an isolated perspective camera.</summary>
    public sealed class RhythmStage3D : MonoBehaviour
    {
        public const float TileThickness = .40f;
        const float TileWidth = 1.85f;
        const float TargetRadius = 1.95f;
        const float TravelSeconds = 2.35f;
        const int Layer = 30;
        const string SceneryResource = "Stage/StageScenery";
        static readonly int ColorId = Shader.PropertyToID("_Color");
        static readonly int EmissionId = Shader.PropertyToID("_Emission");
        static readonly Color Fog = new Color(.017f, .027f, .065f, 1);
        static readonly Color[] LaneColors = {
            new Color(1, .57f, .18f), new Color(.72f, .34f, 1), new Color(.20f, .50f, 1), new Color(.06f, .95f, 1)
        };
        // Screen directions describe where an incoming note originates, while the top glyph shows the action.
        static readonly Vector3[] Outward = { Vector3.back, Vector3.right, Vector3.left, Vector3.forward };
        readonly List<Mesh> ownedMeshes = new List<Mesh>();
        readonly List<Material> ownedMaterials = new List<Material>();
        readonly List<NoteTile> pool = new List<NoteTile>();
        // A separate pool lets resolved tiles finish their exit without occupying an incoming note slot.
        readonly Departure[] departures = new Departure[6];
        readonly MeshRenderer[] receptors = new MeshRenderer[4];
        readonly MaterialPropertyBlock[] receptorProperties = new MaterialPropertyBlock[4];
        readonly double[] lastLaneHit = { -100, -100, -100, -100 };
        readonly float[] laneHitStrength = new float[4];
        readonly Material[] bodies = new Material[4], glows = new Material[4], reflections = new Material[4], underGlows = new Material[4];
        readonly Mesh[] arrows = new Mesh[4];
        readonly float[] entryRadii = { 8f, 10f, 10f, 8f };
        Mesh bodyMesh, ringMesh, floorQuad;
        Material arrowMaterial, arrowEdgeMaterial, reflectionArrowMaterial, glassSheenMaterial;
        GameObject stageRoot;
        Camera stageCamera;
        RenderTexture output;
        PulseLinkNoteView[] sourceNotes;
        bool visible;
        int visibleNotes, firstNote;
        double songTime;
        Vector3? comboAnchor;
        public int VisibleNoteCount => visibleNotes;
        public bool IsVisible => visible;
        public RenderTexture Output => output;
        public Camera StageCamera => stageCamera;

        sealed class NoteTile
        {
            public GameObject Root;
            public MeshRenderer Body, Rim, Reflection, FrontLight, Underglow;
            public MeshFilter Arrow, ArrowOutline, ReflectedArrow;
            public int Lane = -1, SourceIndex = -1;
        }

        sealed class Departure
        {
            public NoteTile Tile;
            public MeshRenderer Pulse;
            public MeshRenderer[] Parts;
            public Vector3 Origin;
            public double Start;
            public Grade Grade;
            public bool Milestone, Active;
            public int Index;
        }

        readonly MaterialPropertyBlock departureProperties = new MaterialPropertyBlock();

        public void Initialize(int stageIndex)
        {
            Shader surface = Resources.Load<Shader>("Shaders/StageSurface");
            Shader glow = Resources.Load<Shader>("Shaders/StageGlow");
            if (surface == null || glow == null) throw new InvalidOperationException("PulseLink 3D stage shaders are missing.");
            stageRoot = new GameObject("PulseLink 3D stage " + (stageIndex + 1)) { layer = Layer, hideFlags = HideFlags.DontSave };
            stageRoot.transform.SetParent(transform, false);
            // A separation larger than either camera's far plane keeps split-screen meshes out of the other camera.
            stageRoot.transform.localPosition = new Vector3(stageIndex * 150, -12000, 0);
            stageCamera = Child("Stage perspective camera", stageRoot.transform).AddComponent<Camera>();
            stageCamera.enabled = false;
            stageCamera.clearFlags = CameraClearFlags.SolidColor;
            stageCamera.backgroundColor = Fog;
            stageCamera.cullingMask = 1 << Layer;
            stageCamera.nearClipPlane = .25f;
            stageCamera.farClipPlane = 70;
            stageCamera.allowHDR = false;
            stageCamera.useOcclusionCulling = false;
            stageCamera.depth = -20;
            stageCamera.transform.localPosition = new Vector3(0, 16.5f, -5.7f);
            stageCamera.transform.localRotation = Quaternion.LookRotation(-stageCamera.transform.localPosition);

            bodyMesh = Own(RhythmStageGeometry.RoundedBlock());
            ringMesh = Own(RhythmStageGeometry.RoundedFace(true));
            floorQuad = Own(RhythmStageGeometry.FloorQuad());
            for (int i = 0; i < 4; i++)
            {
                arrows[i] = Own(RhythmStageGeometry.Arrow(i));
                Color lane = LaneColors[i];
                bodies[i] = MaterialFor(surface, Color.Lerp(lane, Color.white, .23f), 1.27f);
                glows[i] = MaterialFor(glow, new Color(lane.r, lane.g, lane.b, .9f), 1.50f);
                reflections[i] = MaterialFor(glow, new Color(lane.r, lane.g, lane.b, .19f), 1);
                reflections[i].SetFloat("_Softness", .32f);
                underGlows[i] = MaterialFor(glow, new Color(lane.r, lane.g, lane.b, .32f), 1.25f);
                underGlows[i].SetFloat("_Softness", .40f);
            }
            arrowMaterial = MaterialFor(surface, new Color(.011f, .022f, .052f, 1), .9f);
            arrowEdgeMaterial = MaterialFor(glow, new Color(.65f, .93f, 1, .30f), 1.05f);
            reflectionArrowMaterial = MaterialFor(glow, new Color(.3f, .6f, .9f, .10f), .9f);
            glassSheenMaterial = MaterialFor(glow, new Color(.65f, .9f, 1, .17f), 1.1f);
            glassSheenMaterial.SetFloat("_Softness", .2f);
            LoadScenery();
            for (int i = 0; i < 20; i++) pool.Add(CreateTile(i));
            for (int i = 0; i < departures.Length; i++)
            {
                NoteTile tile = CreateTile(pool.Count + i);
                // The motion FX should not lift a rectangular fake floor reflection into the air.
                tile.Reflection.gameObject.SetActive(false);
                tile.ReflectedArrow.gameObject.SetActive(false);
                tile.Underglow.gameObject.SetActive(false);
                MeshRenderer pulse = Draw("Pooled impact ring " + i, ringMesh, glows[0], stageRoot.transform);
                pulse.gameObject.SetActive(false);
                departures[i] = new Departure { Tile = tile, Pulse = pulse, Parts = tile.Root.GetComponentsInChildren<MeshRenderer>(true) };
            }
            stageRoot.SetActive(false);
        }

        public void Resize(int width, int height)
        {
            width = Mathf.Clamp(width, 160, 1920);
            height = Mathf.Clamp(height, 120, 1080);
            if (output != null && output.width == width && output.height == height) return;
            stageCamera.targetTexture = null;
            if (output != null) { output.Release(); Destroy(output); }
            output = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
            {
                name = "PulseLink perspective stage",
                antiAliasing = 4, filterMode = FilterMode.Bilinear, useMipMap = false, hideFlags = HideFlags.DontSave
            };
            output.Create();
            stageCamera.targetTexture = output;
            float aspect = (float)width / height;
            stageCamera.aspect = aspect;
            float halfHeight = Mathf.Max(6.4f, 6.2f / aspect);
            stageCamera.fieldOfView = 2 * Mathf.Atan(halfHeight / stageCamera.transform.localPosition.magnitude) * Mathf.Rad2Deg;
            var ground = new Plane(Vector3.up, stageRoot.transform.position);
            entryRadii[0] = EntryDistance(ground, 0, .50f, .07f);
            entryRadii[1] = EntryDistance(ground, 1, .94f, .50f);
            entryRadii[2] = EntryDistance(ground, 2, .06f, .50f);
            entryRadii[3] = EntryDistance(ground, 3, .50f, .93f);
        }

        float EntryDistance(Plane ground, int lane, float x, float y)
        {
            Ray ray = stageCamera.ViewportPointToRay(new Vector3(x, y, 0));
            if (!ground.Raycast(ray, out float distance)) return 8;
            return Vector3.Dot(ray.GetPoint(distance) - stageRoot.transform.position, Outward[lane]);
        }

        public void SetVisible(bool value)
        {
            if (visible == value) return;
            visible = value;
            stageRoot.SetActive(value);
            stageCamera.enabled = value;
            if (!value)
                foreach (Departure departure in departures) HideDeparture(departure);
        }

        public void SetFrame(PulseLinkGameFrame frame)
        {
            PulseLinkNoteView[] notes = frame.Notes;
            if (!ReferenceEquals(sourceNotes, notes) || frame.SongTime < songTime)
            {
                sourceNotes = notes;
                firstNote = 0;
                comboAnchor = null;
                for (int lane = 0; lane < 4; lane++) lastLaneHit[lane] = -100;
                foreach (Departure departure in departures) HideDeparture(departure);
            }
            songTime = frame.SongTime;
            // Use the same compensated clock as the judge so the tile reaches its pad at the valid hit time.
            double time = frame.JudgmentTime;
            foreach (PulseLinkImpact impact in frame.Impacts)
                SpawnDeparture(impact, notes[impact.NoteIndex], time);
            frame.ComboAnchorViewport = comboAnchor.HasValue ? ProjectImpact(comboAnchor.Value) : Vector3.zero;
            UpdateDepartures();
            visibleNotes = 0;
            for (int i = firstNote; i < notes.Length; i++)
            {
                PulseLinkNoteView note = notes[i];
                double delta = note.Time - time;
                if (delta > TravelSeconds) break;
                if (note.Resolved)
                {
                    if (i == firstNote) firstNote++;
                    continue;
                }
                if (delta < -.24) continue;
                NoteTile tile = pool[visibleNotes++];
                if (tile.Lane != note.Gesture) ConfigureTile(tile, note.Gesture);
                tile.SourceIndex = i;
                float radius = TargetRadius + (float)(delta / TravelSeconds) * (entryRadii[note.Gesture] - TargetRadius);
                tile.Root.transform.localPosition = Outward[note.Gesture] * Mathf.Max(.65f, radius);
                tile.Root.SetActive(true);
            }
            for (int i = visibleNotes; i < pool.Count; i++) pool[i].Root.SetActive(false);
            for (int lane = 0; lane < 4; lane++)
            {
                float age = Mathf.Max(0, (float)(songTime - lastLaneHit[lane]));
                MeshRenderer pad = receptors[lane];
                Material material = pad != null ? pad.sharedMaterial : null;
                if (material == null || !material.HasProperty(ColorId)) continue;
                // Keep the prefab's material tint; only animate its alpha for the hit flash.
                Color color = material.GetColor(ColorId);
                color.a *= (.15f + laneHitStrength[lane] * Mathf.Exp(-age * 10)) / .9f;
                receptorProperties[lane].SetColor(ColorId, color);
                pad.SetPropertyBlock(receptorProperties[lane]);
            }
        }

        void SpawnDeparture(PulseLinkImpact impact, PulseLinkNoteView note, double time)
        {
            int lane = note.Gesture;
            Departure slot = departures[0];
            foreach (Departure candidate in departures)
            {
                if (!candidate.Active) { slot = candidate; break; }
                if (candidate.Start < slot.Start) slot = candidate;
            }
            slot.Active = true;
            slot.Start = songTime;
            slot.Grade = impact.Grade;
            slot.Milestone = impact.IsMilestone;
            slot.Index = impact.NoteIndex;
            float radius = TargetRadius + (float)((note.Time - time) / TravelSeconds) * (entryRadii[lane] - TargetRadius);
            slot.Origin = Outward[lane] * Mathf.Max(.65f, radius);
            // Anchor the label above the judged tile, not above its moving departure mesh.
            if (impact.IsMilestone) comboAnchor = slot.Origin + new Vector3(0, 1.18f, .61f);
            if (slot.Tile.Lane != lane) ConfigureTile(slot.Tile, lane);
            slot.Pulse.sharedMaterial = glows[lane];
            bool hit = impact.Grade != Grade.Miss;
            slot.Pulse.gameObject.SetActive(hit);
            slot.Tile.Root.SetActive(true);
            if (hit)
            {
                lastLaneHit[lane] = songTime;
                laneHitStrength[lane] = impact.IsMilestone || impact.Grade == Grade.Perfect ? .74f : impact.Grade == Grade.Great ? .47f : .27f;
            }
        }

        void UpdateDepartures()
        {
            foreach (Departure slot in departures)
            {
                if (!slot.Active) continue;
                bool miss = slot.Grade == Grade.Miss;
                float duration = miss || slot.Milestone ? .40f : .25f;
                float t = (float)(songTime - slot.Start) / duration;
                if (t >= 1) { HideDeparture(slot); continue; }
                t = Mathf.Clamp01(t);
                Vector3 outward = Outward[slot.Tile.Lane];
                Transform tile = slot.Tile.Root.transform;
                if (miss)
                {
                    // Coast toward the opening between the pads, then tip nose-down and fall below the floor.
                    float fall = Mathf.InverseLerp(.17f, 1f, t);
                    float slide = 1.22f * (1f - (1f - t) * (1f - t));
                    tile.localPosition = slot.Origin - outward * slide + Vector3.down * (1.90f * fall * fall);
                    tile.localRotation = Quaternion.AngleAxis(78f * fall, Vector3.Cross(outward, Vector3.up));
                    tile.localScale = Vector3.one * Mathf.Lerp(1, .70f, fall);
                    SetDepartureLight(slot, Mathf.Lerp(1, .17f, fall));
                }
                else
                {
                    float lift = 1f - (1f - t) * (1f - t);
                    float shrink = Mathf.Lerp(1, .03f, Mathf.SmoothStep(0f, 1f, t));
                    tile.localPosition = slot.Origin - outward * (.16f * t) + Vector3.up * (lift * (slot.Milestone ? 1.92f : 1.37f));
                    tile.localRotation = Quaternion.identity;
                    float height = slot.Milestone ? shrink + 2.3f * Mathf.Sin(t * Mathf.PI) : shrink;
                    tile.localScale = new Vector3(shrink, height, shrink);
                    SetDepartureLight(slot, Mathf.Lerp(1.17f, .55f, t));
                    Transform pulse = slot.Pulse.transform;
                    pulse.localPosition = slot.Origin + Vector3.up * .085f;
                    pulse.localScale = new Vector3(1.73f, 1, 1.12f) * (1 + 1.35f * lift);
                    Color color = slot.Pulse.sharedMaterial.GetColor(ColorId);
                    float strength = slot.Milestone ? .99f : slot.Grade == Grade.Perfect ? .74f : slot.Grade == Grade.Great ? .53f : .35f;
                    color.a = strength * (1f - t) * (1f - t);
                    departureProperties.Clear();
                    departureProperties.SetColor(ColorId, color);
                    slot.Pulse.SetPropertyBlock(departureProperties);
                }
            }
        }

        void SetDepartureLight(Departure slot, float brightness)
        {
            foreach (MeshRenderer renderer in slot.Parts)
            {
                Material material = renderer.sharedMaterial;
                Color color = material.GetColor(ColorId);
                color.a *= Mathf.Min(1, brightness);
                departureProperties.Clear();
                departureProperties.SetColor(ColorId, color);
                departureProperties.SetFloat(EmissionId, material.GetFloat(EmissionId) * brightness);
                renderer.SetPropertyBlock(departureProperties);
            }
        }

        static void HideDeparture(Departure departure)
        {
            departure.Active = false;
            departure.Tile.Root.SetActive(false);
            departure.Pulse.gameObject.SetActive(false);
        }

        internal bool TryGetDeparture(int noteIndex, out Vector3 origin, out Vector3 position, out Vector3 scale)
        {
            foreach (Departure slot in departures)
                if (slot.Active && slot.Index == noteIndex)
                {
                    origin = slot.Origin;
                    position = slot.Tile.Root.transform.localPosition;
                    scale = slot.Tile.Root.transform.localScale;
                    return true;
                }
            origin = position = scale = Vector3.zero;
            return false;
        }

        internal Vector3 ProjectImpact(Vector3 localPosition) => stageCamera.WorldToViewportPoint(stageRoot.transform.TransformPoint(localPosition));

        public bool TryGetNotePosition(int noteIndex, out Vector3 localPosition)
        {
            for (int i = 0; i < visibleNotes && visible; i++)
                if (pool[i].SourceIndex == noteIndex)
                {
                    localPosition = pool[i].Root.transform.localPosition;
                    return true;
                }
            localPosition = Vector3.zero;
            return false;
        }

        void LoadScenery()
        {
            var prefab = Resources.Load<GameObject>(SceneryResource);
            if (prefab == null || !prefab.TryGetComponent<StageScenery>(out var sceneryAsset))
                throw new InvalidOperationException("找不到舞台预制体 Stage/StageScenery。请保留它的 Resources 路径和 StageScenery 组件。");

            StageScenery scenery = Instantiate(sceneryAsset, stageRoot.transform, false);
            scenery.name = prefab.name;
            // Objects added in Prefab Mode default to other layers. Include them in the stage camera.
            foreach (Transform part in scenery.GetComponentsInChildren<Transform>(true))
                part.gameObject.layer = Layer;
            for (int lane = 0; lane < receptors.Length; lane++)
            {
                receptors[lane] = scenery.Pad(lane);
                receptorProperties[lane] = new MaterialPropertyBlock();
            }
        }

        NoteTile CreateTile(int index)
        {
            var tile = new NoteTile { Root = Child("Pooled 3D note " + index, stageRoot.transform) };
            tile.Body = Draw("Bevelled solid body", bodyMesh, bodies[0], tile.Root.transform);
            tile.Body.transform.localPosition = new Vector3(0, .115f, 0); tile.Body.transform.localScale = new Vector3(TileWidth, TileThickness, 1.16f);
            tile.Rim = Draw("Luminous top bevel", ringMesh, glows[0], tile.Root.transform);
            tile.Rim.transform.localPosition = new Vector3(0, TileThickness + .122f, 0); tile.Rim.transform.localScale = new Vector3(TileWidth * .96f, 1, 1.10f);
            MeshRenderer sheen = Draw("Glass top highlight", floorQuad, glassSheenMaterial, tile.Root.transform);
            sheen.transform.localPosition = new Vector3(0, TileThickness + .125f, .26f); sheen.transform.localScale = new Vector3(TileWidth * .84f, 1, .18f);
            tile.FrontLight = Draw("Luminous front edge", floorQuad, glows[0], tile.Root.transform);
            tile.FrontLight.transform.localPosition = new Vector3(0, TileThickness + .075f, -.584f);
            tile.FrontLight.transform.localRotation = Quaternion.Euler(90, 0, 0); tile.FrontLight.transform.localScale = new Vector3(TileWidth * .93f, 1, .046f);
            tile.Underglow = Draw("Soft coloured underlight", floorQuad, underGlows[0], tile.Root.transform);
            tile.Underglow.transform.localPosition = new Vector3(0, .026f, -.08f); tile.Underglow.transform.localScale = new Vector3(TileWidth * 1.25f, 1, 1.75f);
            MeshRenderer arrowEdge = Draw("Subtle arrow outline", arrows[0], arrowEdgeMaterial, tile.Root.transform);
            arrowEdge.transform.localPosition = new Vector3(0, TileThickness + .132f, 0); arrowEdge.transform.localScale = new Vector3(1.80f, 1, 1.37f); tile.ArrowOutline = arrowEdge.GetComponent<MeshFilter>();
            MeshRenderer arrow = Draw("Raised gesture arrow", arrows[0], arrowMaterial, tile.Root.transform);
            arrow.transform.localPosition = new Vector3(0, TileThickness + .141f, 0); arrow.transform.localScale = new Vector3(1.68f, 1, 1.28f); tile.Arrow = arrow.GetComponent<MeshFilter>();
            tile.Reflection = Draw("Faint floor reflection", floorQuad, reflections[0], tile.Root.transform);
            tile.Reflection.transform.localPosition = new Vector3(0, .009f, -.65f); tile.Reflection.transform.localScale = new Vector3(TileWidth * 1.12f, 1, 2.5f);
            MeshRenderer reflectedArrow = Draw("Faint mirrored arrow", arrows[0], reflectionArrowMaterial, tile.Root.transform);
            reflectedArrow.transform.localPosition = new Vector3(0, .011f, -.82f); reflectedArrow.transform.localScale = new Vector3(1.45f, 1, -1.45f);
            tile.ReflectedArrow = reflectedArrow.GetComponent<MeshFilter>();
            tile.Root.SetActive(false); return tile;
        }

        void ConfigureTile(NoteTile tile, int lane)
        {
            tile.Lane = lane; tile.Body.sharedMaterial = bodies[lane]; tile.Rim.sharedMaterial = glows[lane];
            tile.Reflection.sharedMaterial = reflections[lane]; tile.Arrow.sharedMesh = arrows[lane];
            tile.FrontLight.sharedMaterial = glows[lane]; tile.Underglow.sharedMaterial = underGlows[lane]; tile.ArrowOutline.sharedMesh = arrows[lane];
            tile.ReflectedArrow.sharedMesh = arrows[lane];
        }

        Material MaterialFor(Shader shader, Color color, float emission)
        {
            var material = new Material(shader) { name = "PulseLink stage shared " + ownedMaterials.Count, hideFlags = HideFlags.DontSave };
            material.SetColor(ColorId, color); material.SetFloat("_Emission", emission); material.SetColor("_FogColor", Fog); material.SetFloat("_FogDensity", .0095f);
            ownedMaterials.Add(material); return material;
        }
        Mesh Own(Mesh mesh) { ownedMeshes.Add(mesh); return mesh; }
        static GameObject Child(string name, Transform parent)
        {
            var child = new GameObject(name) { layer = Layer, hideFlags = HideFlags.DontSave };
            child.transform.SetParent(parent, false); return child;
        }
        static MeshRenderer Draw(string name, Mesh mesh, Material material, Transform parent)
        {
            GameObject child = Child(name, parent); child.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = child.AddComponent<MeshRenderer>(); renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off; renderer.reflectionProbeUsage = ReflectionProbeUsage.Off; return renderer;
        }

        void OnDestroy()
        {
            if (stageCamera != null) stageCamera.targetTexture = null;
            if (output != null) { output.Release(); DestroyOwned(output); output = null; }
            if (stageRoot != null) DestroyOwned(stageRoot);
            foreach (Mesh mesh in ownedMeshes) DestroyOwned(mesh);
            foreach (Material material in ownedMaterials) DestroyOwned(material);
        }
        static void DestroyOwned(UnityEngine.Object value)
        { if (Application.isPlaying) Destroy(value); else DestroyImmediate(value); }
    }
}
