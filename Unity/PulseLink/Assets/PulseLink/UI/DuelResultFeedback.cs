using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace PulseLink.UnityUI
{
    /// <summary>Two independent award counters, followed by one shared outcome.</summary>
    public sealed class DuelResultFeedback
    {
        enum Phase { Idle, Counting, Crown, Confetti, Finished }
        const float DropSeconds = .46f, BurstSeconds = 1.34f;
        static readonly Color32[] Colors = { new Color32(255, 205, 85, 255), new Color32(122, 253, 209, 255),
            new Color32(191, 155, 255, 255), new Color32(255, 117, 147, 255), new Color32(118, 194, 255, 255) };
        readonly SoloResultFeedback[] counters = new SoloResultFeedback[2];
        readonly VisualElement[] cards, layers = new VisualElement[2];
        readonly Image[] crowns = new Image[2];
        readonly Paper[] pieces = new Paper[38];
        readonly System.Random random = new System.Random();
        readonly Label outcome;
        readonly Texture2D crown = Resources.Load<Texture2D>("Feedback/Icons/DuelCrown");
        IVisualElementScheduledItem schedule;
        Phase phase;
        double phaseStart;
        int done, winner;
        string winningName;
        public event Action TickRequested, Victory;

        struct Paper
        {
            public VisualElement Element;
            public float X, Y, VX, VY, Angle, Spin, Life;
        }

        public DuelResultFeedback(VisualElement[] cards, Label outcome)
        {
            this.cards = cards;
            this.outcome = outcome;
            for (int i = 0; i < cards.Length; i++)
            {
                int player = i;
                var stage = new VisualElement { name = "DuelCrownStage" + i, pickingMode = PickingMode.Ignore };
                stage.AddToClassList("duel-crown-stage");
                cards[i].Insert(0, stage);
                crowns[i] = new Image { name = "DuelCrown" + i, image = crown, scaleMode = ScaleMode.ScaleToFit,
                    pickingMode = PickingMode.Ignore };
                crowns[i].AddToClassList("duel-crown");
                stage.Add(crowns[i]);
                counters[i] = new SoloResultFeedback("Duel" + i, solo: false);
                cards[i].Insert(2, counters[i].Root);
                counters[i].Finished += _ => CounterFinished(player);
                counters[i].TickRequested += () => { if (player == winner || winner < 0 && player == 0) TickRequested?.Invoke(); };
                layers[i] = new VisualElement { name = "DuelWinnerConfetti" + i, pickingMode = PickingMode.Ignore };
                layers[i].AddToClassList("solo-result-confetti");
                cards[i].Add(layers[i]);
            }
            cards[0].RegisterCallback<DetachFromPanelEvent>(evt => { if (evt.target == cards[0]) Reset(); });
            Clear();
        }

        public static int WinnerIndex(int firstScore, int secondScore) => firstScore == secondScore ? -1 : firstScore > secondScore ? 0 : 1;

        public void Present(PulseLinkPlayerView first, PulseLinkPlayerView second)
        {
            if (phase != Phase.Idle) return;
            winner = WinnerIndex(first.Score, second.Score);
            winningName = winner < 0 ? "" : (winner == 0 ? first.Title : second.Title);
            phase = Phase.Counting;
            done = 0;
            outcome.text = "双方结算中…";
            counters[0].Present(first);
            counters[1].Present(second);
        }

        public void Reset()
        {
            if (phase == Phase.Idle) return;
            phase = Phase.Idle;
            schedule?.Pause();
            schedule = null;
            foreach (SoloResultFeedback counter in counters) counter.Reset();
            Clear();
        }

        void Clear()
        {
            outcome.text = "";
            for (int i = 0; i < cards.Length; i++)
            {
                layers[i].Clear();
                cards[i].RemoveFromClassList("duel-winner");
                crowns[i].style.display = DisplayStyle.None;
                crowns[i].style.opacity = 1;
                crowns[i].style.translate = Offset(0, 0);
                crowns[i].style.scale = new Scale(Vector2.one);
            }
            Array.Clear(pieces, 0, pieces.Length);
        }

        void CounterFinished(int player)
        {
            if (phase != Phase.Counting) return;
            done |= 1 << player;
            if (done != 3) return;
            if (winner < 0)
            {
                outcome.text = "平局 · 双方同分";
                phase = Phase.Finished;
                return;
            }
            outcome.text = winningName + " 胜利";
            cards[winner].AddToClassList("duel-winner");
            crowns[winner].style.display = crown != null ? DisplayStyle.Flex : DisplayStyle.None;
            crowns[winner].style.opacity = 0;
            crowns[winner].style.translate = Offset(0, -30);
            phaseStart = Time.realtimeSinceStartupAsDouble;
            phase = Phase.Crown;
            schedule = cards[winner].schedule.Execute(Update).Every(16);
        }

        void Update()
        {
            float age = (float)(Time.realtimeSinceStartupAsDouble - phaseStart);
            if (phase == Phase.Crown)
            {
                float t = Mathf.Clamp01(age / DropSeconds);
                float bounce = Mathf.Sin(t * Mathf.PI * 2) * (1 - t) * 11;
                crowns[winner].style.translate = Offset(0, -30 * (1 - t) * (1 - t) + bounce);
                crowns[winner].style.opacity = Mathf.Clamp01(t * 4);
                float size = 1 + .13f * Mathf.Sin(t * Mathf.PI);
                crowns[winner].style.scale = new Scale(Vector2.one * size);
                if (t < 1) return;
                phaseStart = Time.realtimeSinceStartupAsDouble;
                phase = Phase.Confetti;
                StartBurst();
                Victory?.Invoke();
                age = 0;
            }
            if (phase != Phase.Confetti) return;
            if (age >= BurstSeconds)
            {
                layers[winner].Clear();
                phase = Phase.Finished;
                schedule.Pause();
                schedule = null;
                return;
            }
            foreach (Paper p in pieces)
            {
                p.Element.style.opacity = Mathf.Clamp01((p.Life - age) / .31f);
                p.Element.style.translate = Offset(p.X + p.VX * age, p.Y + p.VY * age + 285 * age * age);
                p.Element.style.rotate = new Rotate(new Angle(p.Angle + p.Spin * age));
            }
        }

        void StartBurst()
        {
            VisualElement layer = layers[winner];
            Vector2 origin = layer.WorldToLocal(crowns[winner].worldBound.center);
            if (crown == null || float.IsNaN(origin.x) || float.IsNaN(origin.y) || origin.y < 0)
                origin = new Vector2(cards[winner].layout.width * .5f, 22);
            for (int i = 0; i < pieces.Length; i++)
            {
                var fleck = new VisualElement { pickingMode = PickingMode.Ignore };
                fleck.AddToClassList("solo-confetti-piece");
                fleck.style.backgroundColor = (Color)Colors[random.Next(Colors.Length)];
                fleck.style.width = Between(4, 8);
                fleck.style.height = Between(7, 14);
                layer.Add(fleck);
                pieces[i] = new Paper { Element = fleck, X = origin.x + Between(-23, 23), Y = origin.y,
                    VX = Between(-178, 178), VY = Between(-115, -12), Angle = Between(0, 360),
                    Spin = Between(-480, 480), Life = Between(.82f, BurstSeconds) };
            }
        }

        float Between(float a, float b) => a + (b - a) * (float)random.NextDouble();
        static Translate Offset(float x, float y) => new Translate(new Length(x), new Length(y));
    }
}
