using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace PulseLink.UnityUI
{
    sealed class HomeMotion
    {
        readonly VisualElement layer;
        readonly IVisualElementScheduledItem timer;
        readonly System.Random random = new System.Random();
        readonly Particle[] particles;
        readonly Texture2D[] notes;
        bool running;
        float lastTime;

        sealed class Particle
        {
            public VisualElement Element;
            public float X, Y, Speed, Drift, Phase, Angle, Spin, Size;
            public bool Note;
        }

        public HomeMotion(VisualElement layer)
        {
            this.layer = layer;
            // Add Note3/Note4 (or brighter Note3Glow/Note4Glow variants) without touching the animation.
            notes = Enumerable.Range(1, 4).Select(index => LoadNote("Note" + index)).Where(note => note != null).ToArray();
            int noteCount = random.Next(12, 19);
            particles = new Particle[noteCount + random.Next(29, 46)];
            for (int i = 0; i < particles.Length; i++)
            {
                bool isNote = i < noteCount && notes.Length != 0;
                var element = new VisualElement { pickingMode = PickingMode.Ignore };
                element.style.position = Position.Absolute;
                if (isNote)
                {
                    element.style.backgroundImage = new StyleBackground(notes[i % notes.Length]);
                    element.AddToClassList("home-flying-note");
                }
                else
                {
                    element.AddToClassList("home-particle");
                    element.style.backgroundColor = i % 3 == 0 ? new Color(.93f, .56f, .30f) : new Color(.48f, .83f, .87f);
                }
                layer.Add(element);
                particles[i] = new Particle { Element = element, Note = isNote };
                Reset(particles[i], true);
            }
            timer = layer.schedule.Execute(Tick).Every(33);
            timer.Pause();
        }

        static Texture2D LoadNote(string name) => Resources.Load<Texture2D>("Feedback/Icons/" + name + "Glow") ??
            Resources.Load<Texture2D>("Feedback/Icons/" + name);

        float Between(float min, float max) => min + (max - min) * (float)random.NextDouble();

        void Reset(Particle p, bool initial)
        {
            p.X = Between(.02f, .98f);
            p.Y = initial ? Between(-.05f, 1.05f) : Between(1.02f, 1.18f);
            p.Speed = p.Note ? Between(.027f, .068f) : Between(.042f, .115f);
            p.Drift = Between(.012f, .043f);
            p.Phase = Between(0, 6.28f);
            p.Angle = Between(0, 360);
            p.Spin = Between(11, 34) * (random.Next(2) == 0 ? -1 : 1);
            p.Size = p.Note ? Between(26, 64) : Between(1.1f, 3.8f);
            p.Element.style.width = p.Size;
            p.Element.style.height = p.Size;
            p.Element.style.opacity = p.Note ? Between(.17f, .39f) : Between(.19f, .57f);
            if (p.Note) p.Element.style.unityBackgroundImageTintColor = random.Next(2) == 0
                ? new Color(.49f, .90f, .95f) : new Color(.94f, .68f, .46f);
        }

        public void SetRunning(bool value)
        {
            if (running == value) return;
            running = value;
            if (value) { lastTime = Time.realtimeSinceStartup; timer.Resume(); }
            else timer.Pause();
        }

        void Tick()
        {
            float now = Time.realtimeSinceStartup;
            float dt = Mathf.Clamp(now - lastTime, 0, .08f);
            lastTime = now;
            Rect bounds = layer.contentRect;
            if (bounds.width <= 0 || bounds.height <= 0) return;
            foreach (Particle p in particles)
            {
                p.Y -= p.Speed * dt;
                if (p.Y < -.14f) Reset(p, false);
                float x = p.X + p.Drift * Mathf.Sin(now * .47f + p.Phase);
                p.Element.style.translate = new Translate(new Length(x * bounds.width - p.Size * .5f), new Length(p.Y * bounds.height - p.Size * .5f));
                if (p.Note)
                {
                    p.Angle = Mathf.Repeat(p.Angle + p.Spin * dt, 360);
                    p.Element.style.rotate = new Rotate(new Angle(p.Angle));
                }
            }
        }
    }
}
