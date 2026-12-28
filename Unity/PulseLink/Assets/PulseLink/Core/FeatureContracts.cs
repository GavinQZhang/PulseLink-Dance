using System;

namespace PulseLink.Core
{
    public enum FeatureArea { Training, Achievements, FreePlay, Tutorial, Profile, Shop }
    [Serializable]
    public sealed class FeatureStatus
    {
        public FeatureArea Area;
        public string Title;
        public bool IsAvailable;
        public string Message;
        public FeatureStatus(FeatureArea area, string title, bool isAvailable, string message)
        { Area = area; Title = title; IsAvailable = isAvailable; Message = message; }
    }
    public interface IFeatureGateway { FeatureStatus GetStatus(FeatureArea area); FeatureStatus Open(FeatureArea area); }
    [Serializable]
    public sealed class ControllerTelemetry
    {
        public PlayerSlot Player;
        public int? BatteryPercent;
        public ControllerTelemetry(PlayerSlot player, int? batteryPercent) { Player = player; BatteryPercent = batteryPercent; }
    }
    public interface IControllerTelemetrySource { ControllerTelemetry GetSnapshot(PlayerSlot player); }
}
