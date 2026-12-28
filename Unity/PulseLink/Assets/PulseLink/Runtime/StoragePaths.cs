using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace PulseLink.UnityRuntime
{
    public static class StoragePaths
    {
        public static string DataRoot { get; private set; }
        public static string Library { get { return Path.Combine(DataRoot, "Library"); } }
        public static bool VerificationMode { get; private set; }

        public static void Initialize()
        {
            string[] args = Environment.GetCommandLineArgs();
            VerificationMode = Array.IndexOf(args, "--unity-verify") >= 0;
            string configured = Environment.GetEnvironmentVariable("PULSELINK_DATA_DIR");
            int index = Array.IndexOf(args, "--data-dir");
            if (index >= 0 && index + 1 < args.Length) configured = args[index + 1];
            if (string.IsNullOrWhiteSpace(configured))
                configured = Path.Combine(Path.GetFullPath(Path.Combine(Application.dataPath, "..")), "UserData");
            DataRoot = Path.GetFullPath(configured);
            Directory.CreateDirectory(DataRoot);
            Directory.CreateDirectory(Library);
        }

        public static string Argument(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }

        public static string SafeSongDirectory(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 64) throw new InvalidDataException("曲目标识无效。");
            foreach (char c in id)
                if (!char.IsLetterOrDigit(c) && c != '-') throw new InvalidDataException("曲目标识无效。");
            return Path.Combine(Library, id);
        }
    }

    [Serializable]
    public sealed class UserSettings
    {
        public int offset;
        public int sensitivity = 100;
        public int bodyWeightKg = 60, calorieEffort = 1;
        public bool weightConfirmed;
        public string avatarColor = "A1D1DB";
        public int difficulty = 1;
        public bool keyboard;
        // Zero is the default for existing saves: try the offline model for imported audio.
        public int beatSource;
        public int menuVolume = 20, gameVolume = 90, effectsVolume = 45, vibration = 35;
        public int frameRate = 1, displayMode, width, height;
        public string[] favorites = Array.Empty<string>();

        public static UserSettings Load()
        {
            string path = Path.Combine(StoragePaths.DataRoot, "settings.json");
            try
            {
                if (!File.Exists(path)) return new UserSettings();
                var value = new UserSettings();
                JsonUtility.FromJsonOverwrite(File.ReadAllText(path), value);
                value.menuVolume = Math.Max(0, Math.Min(100, value.menuVolume));
                value.gameVolume = Math.Max(0, Math.Min(100, value.gameVolume));
                value.effectsVolume = Math.Max(0, Math.Min(100, value.effectsVolume));
                value.vibration = Math.Max(0, Math.Min(100, value.vibration));
                value.beatSource = value.beatSource == 1 ? 1 : 0;
                value.frameRate = Math.Max(0, Math.Min(3, value.frameRate));
                value.displayMode = Math.Max(0, Math.Min(2, value.displayMode));
                value.favorites = value.favorites ?? Array.Empty<string>();
                value.offset = Math.Max(-300, Math.Min(300, value.offset));
                value.sensitivity = Math.Max(50, Math.Min(180, value.sensitivity));
                value.bodyWeightKg = Math.Max(20, Math.Min(250, value.bodyWeightKg));
                value.calorieEffort = Math.Max(0, Math.Min(3, value.calorieEffort));
                if(value.avatarColor==null||value.avatarColor.Length!=6||!value.avatarColor.All(Uri.IsHexDigit))value.avatarColor="A1D1DB";
                value.difficulty = Math.Max(0, Math.Min(2, value.difficulty));
                return value;
            }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is UnauthorizedAccessException)
            { Debug.LogWarning("设置读取失败：" + ex.Message); return new UserSettings(); }
        }

        public void Save()
        {
            AtomicFile.Write(Path.Combine(StoragePaths.DataRoot, "settings.json"), JsonUtility.ToJson(this, true));
        }
    }

    internal static class AtomicFile
    {
        public static void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, text, new System.Text.UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }
    }
}
