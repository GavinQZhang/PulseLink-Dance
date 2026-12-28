using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace PulseLink.UnityUI
{
    /// <summary>Presentation only: the actual score is already finalized when this starts.</summary>
    public sealed class SoloResultFeedback
    {
        public enum TrophyTier { None, Bronze, Silver, Gold }

        internal const double CountSeconds = 3.05;
        const double ZeroScoreSeconds = .35;
        const double SlowTickSeconds = .135, FastTickSeconds = .057;
        const double PopSeconds = .33, CelebrationSeconds = 1.45;
        static readonly double[] Thresholds = { 30, 50, 70 };
        static readonly string[] TierClasses = { "tier-none", "tier-bronze", "tier-silver", "tier-gold" };
        static readonly string[] Names = { "未获得奖杯", "获得紫铜奖杯", "获得银奖杯", "获得金奖杯" };
        static readonly Color[] ConfettiColors = { new Color(1f, .64f, .26f), new Color(.33f, .94f, .80f), new Color(.73f, .59f, 1f), new Color(1f, .42f, .61f), new Color(.41f, .73f, 1f) };
        readonly Label score, percent, awardText;
        readonly VisualElement fill, award, confetti;
        readonly VisualElement[] indicators = new VisualElement[3];
        readonly Texture2D[] trophies = new Texture2D[4];
        readonly Image trophyIcon;
        readonly System.Random random = new System.Random();
        readonly Paper[] pieces = new Paper[34];
        IVisualElementScheduledItem animation;
        readonly bool solo;
        bool showing, counted;
        TrophyTier shownTier;
        int finalScore, visibleScore;
        double finalPercent, startedAt, nextTickAt, poppedAt, finishedAt;

        struct Paper
        {
            public VisualElement Element;
            public float X, Y, VX, VY, Angle, Spin, Life;
        }

        public VisualElement Root { get; }
        public event Action TickRequested;
        public event Action<TrophyTier> Finished;

        public SoloResultFeedback(string prefix = "Solo", bool solo = true)
        {
            this.solo = solo;
            Root = Element(prefix + "ResultFeedback", "solo-result-feedback");
            score = Label(prefix + "ResultScore", "solo-result-score");
            score.AddToClassList("result-score");
            Root.Add(score);

            var track = Element(prefix + "ResultProgress", "solo-result-progress");
            track.AddToClassList("progress");
            fill = Element(prefix + "ResultProgressFill", "progress-fill");
            fill.AddToClassList("solo-result-progress-fill");
            track.Add(fill);
            Root.Add(track);
            var scale = Element(prefix + "ResultScale", "solo-result-scale");
            Root.Add(scale);
            for (int i = 0; i < Thresholds.Length; i++)
            {
                string value = Thresholds[i].ToString("0");
                var mark = Element(prefix + "Mark" + value, "solo-mark");
                mark.style.left = Length.Percent((float)Thresholds[i]);
                track.Add(mark);
                var markerLabel = Label(prefix + "Label" + value, "solo-mark-label");
                markerLabel.text = value + "%";
                markerLabel.style.left = Length.Percent((float)Thresholds[i]);
                scale.Add(markerLabel);
                indicators[i] = mark;
            }
            percent = Label(prefix + "ResultPercent", "solo-result-percent");
            Root.Add(percent);

            var awardSpace = Element(prefix + "AwardSpace", "solo-award-space");
            Root.Add(awardSpace);
            award = Element(prefix + "ResultAward", "solo-result-award");
            awardSpace.Add(award);
            trophyIcon = new Image { name = prefix + "ResultTrophyIcon", pickingMode = PickingMode.Ignore, scaleMode = ScaleMode.ScaleToFit };
            trophyIcon.AddToClassList("solo-result-trophy-icon");
            award.Add(trophyIcon);
            awardText = Label(prefix + "ResultAwardText", "solo-result-award-text");
            awardText.AddToClassList("wrap");
            award.Add(awardText);
            confetti = Element(prefix + "ResultConfetti", "solo-result-confetti");
            Root.Add(confetti);

            trophies[1] = Resources.Load<Texture2D>("Feedback/Icons/TrophyBronze");
            trophies[2] = Resources.Load<Texture2D>("Feedback/Icons/TrophySilver");
            trophies[3] = Resources.Load<Texture2D>("Feedback/Icons/TrophyGold");
            ClearPresentation();
            Root.RegisterCallback<AttachToPanelEvent>(evt => { if (evt.target == Root) StartAnimation(); });
            Root.RegisterCallback<DetachFromPanelEvent>(evt => { if (evt.target == Root) Reset(); });
        }

        public void Present(PulseLinkPlayerView player)
        {
            if (showing || player == null) return;
            showing = true;
            finalScore = player.Score;
            // FinishRound resolves every note, so Accuracy is the percentage of chart maximum.
            finalPercent = finalScore > 0 && !double.IsNaN(player.Accuracy) && !double.IsInfinity(player.Accuracy)
                ? Math.Min(100, Math.Max(0, player.Accuracy)) : 0;
            Root.style.display = DisplayStyle.Flex;
            StartAnimation();
        }

        public void Reset()
        {
            if (!showing) return;
            showing = false;
            StopAnimation();
            ClearPresentation();
        }

        public static TrophyTier GetTrophyTier(double scorePercent)
        {
            if (double.IsInfinity(scorePercent)) return TrophyTier.None;
            for (int i = Thresholds.Length - 1; i >= 0; i--)
                if (scorePercent >= Thresholds[i]) return (TrophyTier)(i + 1);
            return TrophyTier.None;
        }

        void StartAnimation()
        {
            if (!showing || Root.panel == null || animation != null) return;
            startedAt = Time.realtimeSinceStartupAsDouble;
            nextTickAt = SlowTickSeconds;
            animation = Root.schedule.Execute(UpdateAnimation).Every(16);
        }

        void StopAnimation()
        {
            animation?.Pause();
            animation = null;
        }

        void UpdateAnimation()
        {
            if (!showing || animation == null) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (counted)
            {
                float age = (float)(now - finishedAt);
                trophyIcon.style.scale = new Scale(Vector2.one * (Mathf.Lerp(1f, 1.26f, Mathf.Clamp01(age / .26f)) + .22f * Mathf.Sin(age * 13) * Mathf.Exp(-age * 5)));
                AnimatePapers(age);
                if (age >= CelebrationSeconds)
                {
                    trophyIcon.style.scale = new Scale(Vector2.one * 1.26f);
                    confetti.Clear();
                    StopAnimation();
                }
                return;
            }

            double elapsed = now - startedAt;
            double duration = solo && finalScore == 0 ? ZeroScoreSeconds : CountSeconds;
            bool complete = elapsed >= duration;
            double fraction = Math.Min(1, Math.Max(0, elapsed / duration));
            int value = complete ? finalScore : (int)(finalScore * fraction);
            double rate = complete ? finalPercent : finalPercent * (finalScore > 0 ? value / (double)finalScore : 0);
            bool scoreChanged = value != visibleScore;
            SetScore(value);
            SetProgress(rate);
            TrophyTier tier = GetTrophyTier(rate);
            if (tier != shownTier) ShowTrophy(tier, now);
            if (complete)
            {
                counted = true;
                finishedAt = now;
                if (tier == TrophyTier.None)
                {
                    awardText.text = Names[0];
                    award.style.display = DisplayStyle.Flex;
                    StopAnimation();
                }
                else if (solo) StartConfetti();
                else
                {
                    trophyIcon.style.scale = new Scale(Vector2.one);
                    StopAnimation();
                }
                Finished?.Invoke(tier);
                return;
            }

            if (tier != TrophyTier.None)
            {
                float f = Mathf.Clamp01((float)((now - poppedAt) / PopSeconds));
                trophyIcon.style.scale = new Scale(Vector2.one * (Mathf.Lerp(.52f, 1f, f) + .35f * Mathf.Sin(f * Mathf.PI)));
            }
            if (!scoreChanged || elapsed < nextTickAt) return;
            nextTickAt = elapsed + SlowTickSeconds + (FastTickSeconds - SlowTickSeconds) * fraction;
            TickRequested?.Invoke();
        }

        void ClearPresentation()
        {
            Root.style.display = DisplayStyle.None;
            visibleScore = 0;
            score.text = "0";
            SetProgress(0);
            counted = false;
            shownTier = TrophyTier.None;
            award.style.display = DisplayStyle.None;
            awardText.text = "";
            trophyIcon.style.display = DisplayStyle.None;
            trophyIcon.style.scale = new Scale(Vector2.one);
            trophyIcon.image = null;
            confetti.Clear();
            Array.Clear(pieces, 0, pieces.Length);
            foreach (string name in TierClasses) award.RemoveFromClassList(name);
        }

        void SetScore(int value)
        {
            if (value == visibleScore) return;
            visibleScore = value;
            score.text = value.ToString("N0");
        }

        void SetProgress(double value)
        {
            fill.style.width = Length.Percent((float)value);
            percent.text = $"满分达成率  {Math.Floor(value * 10) / 10:F1}%";
            for (int i = 0; i < indicators.Length; i++) indicators[i].EnableInClassList("solo-mark-lit", value >= Thresholds[i]);
        }

        void ShowTrophy(TrophyTier tier, double now)
        {
            foreach (string name in TierClasses) award.RemoveFromClassList(name);
            shownTier = tier;
            awardText.text = Names[(int)tier];
            award.AddToClassList(TierClasses[(int)tier]);
            trophyIcon.image = trophies[(int)tier];
            trophyIcon.style.display = trophyIcon.image != null ? DisplayStyle.Flex : DisplayStyle.None;
            trophyIcon.style.scale = new Scale(Vector2.one * .52f);
            award.style.display = DisplayStyle.Flex;
            poppedAt = now;
        }

        float RandomBetween(float left, float right) => left + (right - left) * (float)random.NextDouble();

        void StartConfetti()
        {
            Vector2 center = confetti.WorldToLocal(trophyIcon.image != null ? trophyIcon.worldBound.center : awardText.worldBound.center);
            if (float.IsNaN(center.x) || float.IsNaN(center.y) || trophyIcon.worldBound.width <= 0)
                center = new Vector2(36, Root.resolvedStyle.height - 40);
            for (int i = 0; i < pieces.Length; i++)
            {
                var fleck = Element(null, "solo-confetti-piece");
                fleck.style.backgroundColor = ConfettiColors[random.Next(ConfettiColors.Length)];
                fleck.style.width = RandomBetween(4, 9);
                fleck.style.height = RandomBetween(7, 15);
                confetti.Add(fleck);
                pieces[i] = new Paper { Element = fleck, X = center.x, Y = center.y,
                    VX = RandomBetween(-230, 360), VY = RandomBetween(-390, -135),
                    Angle = RandomBetween(0, 360), Spin = RandomBetween(-500, 500), Life = RandomBetween(.85f, 1.44f) };
            }
            AnimatePapers(0);
        }

        void AnimatePapers(float age)
        {
            foreach (Paper p in pieces)
            {
                p.Element.style.opacity = Mathf.Clamp01((p.Life - age) / .30f);
                if (age >= p.Life) continue;
                p.Element.style.translate = new Translate(new Length(p.X + p.VX * age), new Length(p.Y + p.VY * age + 266f * age * age));
                p.Element.style.rotate = new Rotate(new Angle(p.Angle + p.Spin * age));
            }
        }

        static VisualElement Element(string name, string className)
        {
            var element = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            element.AddToClassList(className);
            return element;
        }

        static Label Label(string name, string className)
        {
            var label = new Label { name = name, pickingMode = PickingMode.Ignore };
            label.AddToClassList(className);
            return label;
        }
    }
}
