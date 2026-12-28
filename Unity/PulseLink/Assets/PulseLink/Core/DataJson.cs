using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace PulseLink.Core
{
    public static class DataJson
    {
        [Serializable] sealed class NoteDto { public double time; public string gesture; }
        [Serializable] sealed class ChartDto
        {
            public int schemaVersion;
            public string title;
            public double duration, bpm, confidence;
            public string method, difficulty;
            public NoteDto[] notes;
        }
        [Serializable] sealed class FrameDto
        {
            public int player;
            public long sequence;
            public double serverTime;
            public double[] acceleration, gyroscope, gravity;
        }
        public static string ChartToJson(Chart chart, bool pretty = true)
        {
            chart.Validate();
            var dto = new ChartDto
            {
                schemaVersion = chart.SchemaVersion, title = chart.Title, duration = chart.Duration,
                bpm = chart.Bpm, confidence = chart.Confidence, method = chart.Method, difficulty = chart.Difficulty.ToString(),
                notes = chart.Notes.Select(note => new NoteDto { time = note.Time, gesture = note.Gesture.ToString() }).ToArray()
            };
            return JsonUtility.ToJson(dto, pretty);
        }
        public static Chart ChartFromJson(string json)
        {
            var data = StrictJson.Object(json);
            if (StrictJson.Integer(data, "schemaVersion") != 1) throw new InvalidDataException("不支持的谱面版本。");
            StrictJson.String(data, "title"); StrictJson.String(data, "method");
            StrictJson.Real(data, "duration"); StrictJson.Real(data, "bpm"); StrictJson.Real(data, "confidence");
            var noteData = StrictJson.Array(data, "notes");
            if (noteData.Count == 0 || noteData.Count > 5000) throw new InvalidDataException("音符数量无效。");
            foreach (var value in noteData)
            {
                var note = value as Dictionary<string, object>;
                if (note == null) throw new InvalidDataException("音符结构无效。");
                StrictJson.Real(note, "time"); StrictJson.String(note, "gesture");
            }
            var dto = JsonUtility.FromJson<ChartDto>(json); Difficulty difficulty;
            if (dto == null || !Enum.TryParse(dto.difficulty, true, out difficulty) || !Enum.IsDefined(typeof(Difficulty), difficulty)) throw new InvalidDataException("难度无效。");
            var notes = new List<Note>();
            foreach (var note in dto.notes)
            {
                if (note == null || !TryReadGesture(note.gesture, out Gesture gesture)) throw new InvalidDataException("动作无效。");
                notes.Add(new Note(note.time, gesture));
            }
            var chart = new Chart(dto.title, dto.duration, dto.bpm, dto.confidence, dto.method, difficulty, notes) { SchemaVersion = dto.schemaVersion };
            chart.Validate(); return chart;
        }
        static bool TryReadGesture(string name, out Gesture gesture)
        {
            // Existing chart dumps keep their original lanes; only the movement required on that lane changes.
            switch (name.Trim().ToLowerInvariant())
            {
                case "swing": gesture = Gesture.SwipeDown; return true;
                case "tiltleft": gesture = Gesture.SwipeRight; return true;
                case "tiltright": gesture = Gesture.SwipeLeft; return true;
                case "rotate": gesture = Gesture.SwipeUp; return true;
                default: return Enum.TryParse(name, true, out gesture) && Enum.IsDefined(typeof(Gesture), gesture);
            }
        }

        public static string FrameToJson(SensorFrame frame, bool pretty = true)
        {
            return JsonUtility.ToJson(new FrameDto
            {
                player = (int)frame.Player, sequence = frame.Sequence, serverTime = frame.ServerTime,
                acceleration = Vector(frame.Acceleration), gyroscope = Vector(frame.Gyroscope), gravity = Vector(frame.Gravity)
            }, pretty);
        }
        static double[] Vector(Vec3 value) { return new[] { value.X, value.Y, value.Z }; }
    }
}
