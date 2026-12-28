using System;
using PulseLink.Core;

namespace PulseLink.UnityRuntime
{
    public static class ReservedModules
    {
        public static FeatureStatus Open(string name)
        {
            FeatureArea area;
            if (!Enum.TryParse(name, out area)) throw new ArgumentException("未知功能入口：" + name);
            if (area == FeatureArea.Shop)
                return new FeatureStatus(area, "商店", false, "商店与节拍币功能待开放。");
            string title = area == FeatureArea.Training ? "训练计划" : area == FeatureArea.Achievements ? "成就" : area == FeatureArea.FreePlay ? "自由演奏" : area == FeatureArea.Tutorial ? "新手教程" : "个人资料";
            return new FeatureStatus(area, title, false, title + "尚未开放，当前可选择曲目体验单人节奏演奏。");
        }
    }
}
