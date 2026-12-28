using System;
using System.Collections.Generic;
using System.IO;

namespace PulseLink.Core
{
    // Keep the original physical lane indices: down, right, left, up.
    public enum Gesture { SwipeDown = 0, SwipeRight = 1, SwipeLeft = 2, SwipeUp = 3 }
    public enum Difficulty { Easy, Normal, Hard }
    public enum PlayState { Lobby, Countdown, Playing, Paused, Finished }
    public enum PlayerSlot { One = 1, Two = 2 }

    [Serializable]
    public sealed class Note : IEquatable<Note>
    {
        public double Time;
        public Gesture Gesture;
        public Note() { }
        public Note(double time, Gesture gesture) { Time = time; Gesture = gesture; }
        public bool Equals(Note other) { return other != null && Time.Equals(other.Time) && Gesture == other.Gesture; }
        public override bool Equals(object obj) { return Equals(obj as Note); }
        public override int GetHashCode() { return unchecked(Time.GetHashCode() * 397 ^ (int)Gesture); }
    }

    [Serializable]
    public sealed class Chart
    {
        public int SchemaVersion = 1;
        public string Title = "";
        public double Duration;
        public double Bpm;
        public double Confidence;
        public string Method = "";
        public Difficulty Difficulty;
        public List<Note> Notes = new List<Note>();
        public Chart() { }
        public Chart(string title, double duration, double bpm, double confidence, string method, Difficulty difficulty, List<Note> notes)
        { Title = title; Duration = duration; Bpm = bpm; Confidence = confidence; Method = method; Difficulty = difficulty; Notes = notes; }
        public void Validate()
        {
            if (SchemaVersion != 1 || !Numeric.Finite(Duration) || Duration < 4 || Duration > 901 ||
                !Numeric.Finite(Bpm) || Bpm < 30 || Bpm > 300 || !Numeric.Finite(Confidence) ||
                Confidence < 0 || Confidence > 1 || Notes == null || Notes.Count == 0 || Notes.Count > 5000 ||
                !Enum.IsDefined(typeof(Difficulty), Difficulty)) throw new InvalidDataException("谱面元数据无效。");
            double previous = -1;
            foreach (Note note in Notes)
            {
                if (note == null || !Numeric.Finite(note.Time) || note.Time < 0 || note.Time >= Duration ||
                    note.Time - previous < .20 || !Enum.IsDefined(typeof(Gesture), note.Gesture))
                    throw new InvalidDataException("谱面时间、动作或间隔无效。");
                previous = note.Time;
            }
        }
    }

    [Serializable]
    public struct Vec3
    {
        public double X, Y, Z;
        public Vec3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public double Length { get { return Math.Sqrt(X * X + Y * Y + Z * Z); } }
        public bool Valid { get { return Numeric.Finite(X) && Numeric.Finite(Y) && Numeric.Finite(Z); } }
        public static Vec3 operator +(Vec3 a, Vec3 b) { return new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
        public static Vec3 operator /(Vec3 value, double divisor) { return new Vec3(value.X / divisor, value.Y / divisor, value.Z / divisor); }
    }

    [Serializable]
    public sealed class SensorFrame
    {
        public PlayerSlot Player;
        public long Sequence;
        public int ConnectionRevision;
        public double ServerTime;
        public Vec3 Acceleration, Gyroscope, Gravity;
        public SensorFrame() { }
        public SensorFrame(PlayerSlot player, long sequence, double serverTime, Vec3 acceleration, Vec3 gyroscope, Vec3 gravity)
        { Player = player; Sequence = sequence; ServerTime = serverTime; Acceleration = acceleration; Gyroscope = gyroscope; Gravity = gravity; }
    }

    [Serializable]
    public sealed class GestureEvent
    {
        public PlayerSlot Player;
        public Gesture Gesture;
        public double ServerTime;
        public GestureEvent(PlayerSlot player, Gesture gesture, double serverTime) { Player = player; Gesture = gesture; ServerTime = serverTime; }
    }

    public interface IPlayerInputSource
    {
        event Action<GestureEvent> GestureDetected;
        bool IsConnected(PlayerSlot player);
    }
    public static class Numeric
    {
        public static bool Finite(double value) { return !double.IsNaN(value) && !double.IsInfinity(value); }
        public static double Clamp(double value, double min, double max) { return Math.Min(max, Math.Max(min, value)); }
        public static int Clamp(int value, int min, int max) { return Math.Min(max, Math.Max(min, value)); }
    }
}
