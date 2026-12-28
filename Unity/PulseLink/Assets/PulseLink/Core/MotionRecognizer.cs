using System;
using System.Collections.Generic;
using System.Linq;

namespace PulseLink.Core
{
    /// <summary>Recognizes one short translation in the calibrated phone's screen plane.</summary>
    public sealed class MotionRecognizer
    {
        const double TriggerAcceleration = 6.5, QuietAcceleration = 2.6;
        const double QuietSeconds = .11, CooldownSeconds = .24, MaxFrameGap = .09;
        readonly Queue<SensorFrame> calibration = new Queue<SensorFrame>();
        double baselineAngle, upX, upY, lastGesture = -10, lastFrame = -1, smoothedAngle;
        double quietSince = -1;
        bool armed;
        public bool Calibrated { get; private set; }
        public double CalibrationProgress { get; private set; }
        public double Sensitivity { get; set; } = 1;
        public double AngleDegrees { get; private set; }
        public double Acceleration { get; private set; }
        public HabitProfile Profile { get; private set; }

        public void SetHabitProfile(HabitProfile profile)
        {
            if (ReferenceEquals(Profile, profile)) return;
            Profile = profile;
            armed = false;
            quietSince = -1;
            lastGesture = lastFrame;
        }

        public void BeginCalibration()
        {
            calibration.Clear(); Calibrated = false; CalibrationProgress = 0;
            lastGesture = -10; lastFrame = -1; quietSince = -1; armed = false;
            smoothedAngle = AngleDegrees = Acceleration = 0;
        }

        Vec3 Planar(Vec3 acceleration) => new Vec3(acceleration.X * upY - acceleration.Y * upX,
            acceleration.X * upX + acceleration.Y * upY, 0);

        public GestureEvent Feed(SensorFrame frame)
        {
            if (frame == null || !frame.Acceleration.Valid || !frame.Gyroscope.Valid || !frame.Gravity.Valid ||
                !Numeric.Finite(frame.ServerTime) || frame.ServerTime <= lastFrame) return null;
            double now = frame.ServerTime;
            // A missing sample interval is not evidence that the phone was stationary.
            if (now - lastFrame > MaxFrameGap)
            {
                quietSince = -1;
                if (!Calibrated) calibration.Clear();
            }
            lastFrame = now; Acceleration = frame.Acceleration.Length;
            double angle = Math.Atan2(frame.Gravity.X, frame.Gravity.Y) * 180 / Math.PI;
            double rotationSpeed = frame.Gyroscope.Length;
            if (!Calibrated)
            {
                if (frame.Gravity.Length < 7 || frame.Gravity.Length > 12 || frame.Gravity.Y < 6 || Acceleration > 1.8 || rotationSpeed > .35)
                { calibration.Clear(); CalibrationProgress = 0; return null; }
                calibration.Enqueue(frame); while (calibration.Count > 100) calibration.Dequeue();
                CalibrationProgress = Numeric.Clamp((now - calibration.Peek().ServerTime) / 1.2, 0, 1);
                if (CalibrationProgress >= 1 && calibration.Count >= 30)
                {
                    Vec3 gravity = calibration.Select(value => value.Gravity).Aggregate((a, b) => a + b) / calibration.Count;
                    double planarLength = Math.Sqrt(gravity.X * gravity.X + gravity.Y * gravity.Y);
                    upX = gravity.X / planarLength; upY = gravity.Y / planarLength;
                    baselineAngle = Math.Atan2(upX, upY) * 180 / Math.PI;
                    Calibrated = armed = true; calibration.Clear();
                }
                return null;
            }

            double relative = (angle - baselineAngle + 540) % 360 - 180;
            smoothedAngle = .35 * relative + .65 * smoothedAngle; AngleDegrees = smoothedAngle;
            if (!armed)
            {
                if (Acceleration < QuietAcceleration && rotationSpeed < .65)
                {
                    if (quietSince < 0) quietSince = now;
                    // Absorb the brake/return pulse; only a quiet stroke boundary can rearm.
                    if (now - quietSince >= QuietSeconds && now - lastGesture >= CooldownSeconds) armed = true;
                }
                else quietSince = -1;
                return null;
            }

            // Android's +X points to screen right and +Y to screen top. Account for the calibrated hold angle.
            Vec3 planar = Planar(frame.Acceleration);
            double x = Math.Abs(planar.X), y = Math.Abs(planar.Y);
            double sensitivity = Numeric.Clamp(Sensitivity, .5, 1.8);
            Gesture gesture;
            if (Profile != null)
            {
                // Once a strong but unusable onset is seen, suppress any subsequent rebound of that stroke.
                if (!Profile.Classify(planar, sensitivity, out gesture, out bool strong))
                {
                    if (strong || (Acceleration >= 4 && (rotationSpeed > 3.2 || planar.Length < 1.35 * Math.Abs(frame.Acceleration.Z))))
                        Disarm(now);
                    return null;
                }
                if (planar.Length < 1.35 * Math.Abs(frame.Acceleration.Z) || rotationSpeed > 3.2)
                { Disarm(now); return null; }
            }
            else
            {
                double dominant = Math.Max(x, y);
                if (dominant < TriggerAcceleration / sensitivity || dominant < 1.25 * Math.Min(x, y) ||
                    dominant < 1.15 * Math.Abs(frame.Acceleration.Z) || rotationSpeed > 3.2) return null;
                gesture = x > y ? (planar.X > 0 ? Gesture.SwipeRight : Gesture.SwipeLeft)
                                : (planar.Y > 0 ? Gesture.SwipeUp : Gesture.SwipeDown);
            }
            Disarm(now);
            return new GestureEvent(frame.Player, gesture, now);
        }

        void Disarm(double now) { armed = false; quietSince = -1; lastGesture = now; }
        static double Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y;

        /// <summary>An immutable four-direction profile in baseline-relative coordinates, not a connection or baseline.</summary>
        public sealed class HabitProfile
        {
            readonly Vec3[] directions;
            readonly double[] triggers;
            // Only complete, validated profiles are published by the guided trainer.
            internal HabitProfile(Vec3[] directions, double[] triggers)
            { this.directions = (Vec3[])directions.Clone(); this.triggers = (double[])triggers.Clone(); }

            internal bool Classify(Vec3 planar, double sensitivity, out Gesture gesture, out bool strong)
            {
                double length = planar.Length;
                gesture = default; strong = false;
                if (length < 2.8) return false;
                Vec3 unit = planar / length;
                double best = -2, second = -2;
                int nearest = 0;
                for (int i = 0; i < directions.Length; i++)
                {
                    double similarity = Dot(unit, directions[i]);
                    if (similarity > best) { second = best; best = similarity; nearest = i; }
                    else if (similarity > second) second = similarity;
                }
                strong = length >= Math.Max(2.8, triggers[nearest] / sensitivity);
                gesture = (Gesture)nearest;
                return strong && best >= .80 && best - second >= .16;
            }
        }

        public enum HabitStep { Baseline, Settle, Move, Capturing, Ready, Retry }
        public enum HabitIssue { None, Weak, RotationOrDepth, WrongDirection, Unsteady, SimilarDirections, Interrupted }

        /// <summary>Isolated guided recording: never dispatches game gestures or gates samples on the default recognizer.</summary>
        public sealed class HabitTraining
        {
            public const int Repetitions = 2;
            const double Onset = 3.2, MinPeak = 4.5, SettleSeconds = .15;
            static readonly Vec3[] Nominal = { new Vec3(0, -1, 0), new Vec3(1, 0, 0), new Vec3(-1, 0, 0), new Vec3(0, 1, 0) };
            readonly MotionRecognizer baseline = new MotionRecognizer();
            readonly Vec3[] directions = new Vec3[Nominal.Length];
            readonly double[] triggers = new double[Nominal.Length];
            double lastTime = -1, quietAt = -1, started, firstPeak, peak;
            int direction, repetitions, lobeSamples;
            Vec3 firstVector, impulse;
            bool lobeEnded, tainted;

            public HabitStep Step { get; private set; } = HabitStep.Baseline;
            public HabitIssue Issue { get; private set; }
            public Gesture Direction => (Gesture)Math.Min(direction, Nominal.Length - 1);
            public int AcceptedInDirection => Step == HabitStep.Ready ? Repetitions : repetitions;
            public double Progress => Step == HabitStep.Baseline ? 0 : (direction * Repetitions + repetitions) / (double)(Nominal.Length * Repetitions);
            public double BaselineProgress => baseline.CalibrationProgress;
            public HabitProfile Profile { get; private set; }

            public void Feed(SensorFrame frame)
            {
                if (Step == HabitStep.Ready || Step == HabitStep.Retry || frame == null || !frame.Acceleration.Valid ||
                    !frame.Gyroscope.Valid || !frame.Gravity.Valid || !Numeric.Finite(frame.ServerTime) || frame.ServerTime <= lastTime) return;
                double time = frame.ServerTime;
                bool gap = time - lastTime > MaxFrameGap;
                lastTime = time;
                if (Step == HabitStep.Baseline)
                {
                    baseline.Feed(frame);
                    if (baseline.Calibrated) Step = HabitStep.Settle;
                    return;
                }
                if (gap)
                {
                    if (Step == HabitStep.Capturing) Issue = HabitIssue.Interrupted;
                    Step = HabitStep.Settle;
                    quietAt = -1;
                }

                Vec3 planar = baseline.Planar(frame.Acceleration);
                double length = planar.Length, rotation = frame.Gyroscope.Length;
                bool upright = frame.Gravity.Length >= 7 && frame.Gravity.Length <= 12 && frame.Gravity.Y >= 6;
                bool quiet = upright && frame.Acceleration.Length < QuietAcceleration && rotation < .65;
                if (quiet) { if (quietAt < 0) quietAt = time; }
                else quietAt = -1;
                bool settled = quietAt >= 0 && time - quietAt >= SettleSeconds;
                if (Step == HabitStep.Settle)
                {
                    if (settled) Step = HabitStep.Move;
                    return;
                }
                if (Step == HabitStep.Move)
                {
                    double acceleration = frame.Acceleration.Length;
                    if (acceleration < Onset && rotation < 2.4) return;
                    started = time; peak = 0; lobeSamples = 0;
                    impulse = default; lobeEnded = tainted = false;
                    firstVector = length >= Onset ? planar / length : default;
                    Step = HabitStep.Capturing;
                }

                bool planarEnough = length >= 1.35 * Math.Abs(frame.Acceleration.Z);
                tainted |= !upright || rotation > 2.4 || (!planarEnough && frame.Acceleration.Length >= Onset);
                if (!lobeEnded)
                {
                    // Learn the leading acceleration lobe; braking/return can be stronger and point the other way.
                    lobeEnded = time - started > .13 || length < Onset || Dot(planar, firstVector) < .65 * length;
                    if (!lobeEnded)
                    {
                        impulse += planar; lobeSamples++; peak = Math.Max(peak, length);
                    }
                }
                if (settled && time - started >= CooldownSeconds) AcceptStroke();
                else if (time - started > 1)
                { Issue = tainted ? HabitIssue.RotationOrDepth : HabitIssue.Unsteady; Step = HabitStep.Settle; quietAt = -1; }
            }

            void AcceptStroke()
            {
                Step = HabitStep.Move;
                if (tainted) { Issue = HabitIssue.RotationOrDepth; return; }
                if (lobeSamples < 2 || peak < MinPeak || impulse.Length < 1)
                { Issue = HabitIssue.Weak; return; }
                Vec3 unit = impulse / impulse.Length;
                // A broad half-plane guard catches mistaken/opposite prompts without requiring axis dominance.
                if (Dot(unit, Nominal[direction]) < .45) { Issue = HabitIssue.WrongDirection; return; }
                if (repetitions == 0)
                {
                    directions[direction] = unit; firstPeak = peak; repetitions = 1;
                    Issue = HabitIssue.None;
                    return;
                }
                if (Dot(unit, directions[direction]) < .89 || Math.Max(peak, firstPeak) > 2.25 * Math.Min(peak, firstPeak))
                { Issue = HabitIssue.Unsteady; return; }

                Vec3 combined = unit + directions[direction];
                Vec3 center = combined / combined.Length;
                for (int i = 0; i < direction; i++)
                    if (Dot(center, directions[i]) > .68)
                    { Issue = HabitIssue.SimilarDirections; Step = HabitStep.Retry; return; }
                directions[direction] = center;
                triggers[direction] = Numeric.Clamp(.65 * Math.Min(peak, firstPeak), 3.9, 8);
                direction++; repetitions = 0;
                Issue = HabitIssue.None;
                if (direction == Nominal.Length)
                { Profile = new HabitProfile(directions, triggers); Step = HabitStep.Ready; }
            }
        }
    }
}
