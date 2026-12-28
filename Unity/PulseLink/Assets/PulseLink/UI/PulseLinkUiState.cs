using System;
using System.Collections.Generic;
using PulseLink.Core;
using UnityEngine;

namespace PulseLink.UnityUI
{
    public sealed class PulseLinkUiState
    {
        public PlayState State;
        public PulseLinkSongView[] Songs = Array.Empty<PulseLinkSongView>();
        public PulseLinkDeviceView[] Devices = Array.Empty<PulseLinkDeviceView>();
        public PulseLinkHabitView Habit;
        public PulseLinkPlayerView[] Players = Array.Empty<PulseLinkPlayerView>();
        public int SelectedSong = -1;
        public int Difficulty = 1;
        public bool KeyboardMode;
        public bool NeedsInput;
        public bool Busy;
        public bool Ready;
        public bool CanContinue;
        public bool CanRestart;
        public bool CanPrepareChart;
        public int ConnectedCount;
        public string[] PairingEndpoints = Array.Empty<string>();
        public int PairingIndex = -1;
        public Texture2D PairingTexture;
        public string IP = "";
        public string Pin = "";
        public string Notice = "";
        public string PauseReason = "";
        public string RoundTitle = "";
        public string Setup = "";
        public string ChartInfo = "";
        public string InputHint = "";
        public string DeleteTitle = "";
        public int TutorialMask;
    }

    public sealed class PulseLinkSongView
    {
        public string Title;
        public string Genre, SongDifficulty;
        public string Artwork;
        public double Duration;
        public bool Imported;
        public bool Favorite;
    }

    public sealed class PulseLinkDeviceView
    {
        public string Name;
        public bool Connected;
        public bool Calibrated;
        public float Progress;
        public string Telemetry;
        public bool CanTrainHabit, HasHabitProfile, UseHabitProfile;
    }

    public sealed class PulseLinkHabitView
    {
        public string Device;
        public MotionRecognizer.HabitStep Step;
        public MotionRecognizer.HabitIssue Issue;
        public Gesture Direction;
        public int Accepted;
        public float Progress;
        public bool CanRetry, CanApply;
    }

    public sealed class PulseLinkPlayerView
    {
        public string Title;
        public int Score;
        public int Combo;
        public int MaxCombo;
        public double Accuracy;
        public int[] Counts;
    }

    public sealed class PulseLinkGameFrame
    {
        public double SongTime;
        public double JudgmentTime;
        public string LastHit = "";
        public double Flash;
        public Vector3 ComboAnchorViewport;
        public PulseLinkNoteView[] Notes = Array.Empty<PulseLinkNoteView>();
        public readonly List<PulseLinkImpact> Impacts = new List<PulseLinkImpact>(8);
    }

    public readonly struct PulseLinkImpact
    {
        public readonly int NoteIndex, Combo;
        public readonly Grade Grade;
        public readonly bool BrokeCombo;
        public bool IsMilestone => Combo > 0 && Combo % 10 == 0;

        public PulseLinkImpact(int noteIndex, Grade grade, int combo, bool brokeCombo)
        {
            NoteIndex = noteIndex;
            Grade = grade;
            Combo = combo;
            BrokeCombo = brokeCombo;
        }
    }

    public sealed class PulseLinkNoteView
    {
        public double Time;
        public int Gesture;
        public bool Resolved;
        public bool Hit;
    }
}
