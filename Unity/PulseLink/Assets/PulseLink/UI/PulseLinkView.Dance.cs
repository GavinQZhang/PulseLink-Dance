using System;
using System.Collections.Generic;
using System.Linq;
using PulseLink.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PulseLink.UnityUI
{
    public sealed partial class PulseLinkView
    {
        public WristCue Cue {get;private set;}
        Label danceHint,danceFeedback;DropdownField genreFilter,danceDifficultyFilter;
        Label calorieHud,calorieResult,calorieHelp;IntegerField calorieWeight;DropdownField calorieMode;
        public event Action<string> AvatarColorChanged;
        SliderInt avatarR,avatarG,avatarB;string currentAvatar="A1D1DB";
        public void ConfigureDance()
        {
            single.text="舞蹈跟跳";Display(dual,false);begin.text="开始跟跳";
            Display(shell.Q("StageLegend0"),false);Display(shell.Q("StageLegend1"),false);
            Display(shell.Q("BpmRow"),false);Display(shell.Q("RegenerateButton"),false);
            shell.Q<Button>("ImportButton").text="上传新歌曲 · 暂未开放";
            Display(shell.Q("VibrationRow"),false);Display(shell.Q("MenuVolumeRow"),false);
            var beat=shell.Q<DropdownField>("BeatSource");if(beat!=null)Display(beat.parent,false);
            Display(shell.Q("TutorialCards"),false);Display(tutorialDeviceList,false);
            var inputButtons=shell.Q("InputChoices");
            var keyboard=inputButtons.Q<Button>("KeyboardInput");if(keyboard!=null){keyboard.Clear();keyboard.text="";keyboard.Add(Text("触控板 / 鼠标","section-title"));keyboard.Add(Text("自由方向轻划，无需点击","muted small"));}
            var phone=inputButtons.Q<Button>("PhoneInput");if(phone!=null){phone.Clear();phone.text="";phone.Add(Text("iPhone 扫码跟跳","section-title"));phone.Add(Text("Safari 打开，无需安装 App","muted small"));}
            inputButtons.Add(Choice("Android 原版 App","IP＋配对码 · 支持震动","AndroidInput","UseAndroid"));shell.Q("InputPanel").style.width=790;
            var inputIntro=shell.Q("InputPanel").Children().OfType<Label>().FirstOrDefault();if(inputIntro!=null)inputIntro.text="用触控板自由划动，或拿着 iPhone 跟随人物挥动。";
            var tools=Element("DanceClassification","row song-tools");
            shell.Q("SongTable").Insert(1,tools);
            genreFilter=new DropdownField("曲风",new List<string>{"全部曲风"},0){name="DanceGenreFilter"};
            danceDifficultyFilter=new DropdownField("歌曲难度",new List<string>{"全部难度","简单","中等","困难"},0){name="DanceSongDifficultyFilter"};
            genreFilter.style.flexGrow=1;danceDifficultyFilter.style.flexGrow=1;
            tools.Add(genreFilter);tools.Add(danceDifficultyFilter);
            genreFilter.RegisterValueChangedCallback(_=>RefreshSongs());danceDifficultyFilter.RegisterValueChangedCallback(_=>RefreshSongs());
            Cue=new WristCue();StageViewport(0).Add(Cue);
            danceHint=Text("看腕环，沿箭头方向挥动","dance-instruction");StageViewport(0).Add(danceHint);
            danceFeedback=Text("","dance-feedback");StageViewport(0).Add(danceFeedback);
            var simple=new Toggle("简化舞台特效"){name="DanceSimpleEffects"};
            simple.RegisterValueChangedCallback(e=>SettingChanged?.Invoke("SimpleEffects",e.newValue?1:0));shell.Q("SettingsScroll").Insert(0,simple);
            foreach(var oldHelp in shell.Q("SettingsScroll").Children().OfType<Label>())if(oldHelp.text.Contains("BPM"))Display(oldHelp,false);
            var calorieSettings=Element("CalorieSettings","calorie-settings");shell.Q("SettingsScroll").Insert(0,calorieSettings);
            calorieSettings.Add(Text("本局活动消耗估算","section-title"));
            calorieWeight=new IntegerField("体重（kg）"){name="BodyWeightKg",value=60,isDelayed=true};
            calorieWeight.RegisterValueChangedCallback(e=>{int kg=Mathf.Clamp(e.newValue,20,250);calorieWeight.SetValueWithoutNotify(kg);SettingChanged?.Invoke("BodyWeightKg",kg);});
            calorieSettings.Add(calorieWeight);
            calorieMode=new DropdownField("运动方式",SessionEnergy.Efforts.ToList(),1){name="CalorieEffort"};
            calorieMode.RegisterValueChangedCallback(_=>SettingChanged?.Invoke("CalorieEffort",calorieMode.index));calorieSettings.Add(calorieMode);
            calorieHelp=Text("体重默认 60 kg，可调整。按运动方式与本局跟跳时长估算；倒数、练习与暂停不累计。修改运动设置在下局生效。","muted small wrap");calorieSettings.Add(calorieHelp);
            calorieHud=Text("活动消耗 ≈0.0 千卡","calorie-hud");shell.Q("PlayerHud0").Insert(1,calorieHud);
            calorieResult=Text("","calorie-result wrap");resultCards[0].Insert(2,calorieResult);
            var appearance=Element("AvatarAppearance","calorie-settings");shell.Q("SettingsScroll").Insert(0,appearance);
            appearance.Add(Text("人物颜色","section-title"));var palette=Element("AvatarPalette","row");palette.style.flexWrap=Wrap.Wrap;appearance.Add(palette);
            string[] names={"冰蓝","月白","珊瑚","晴蓝","薰衣草","暖金","青绿"};string[] colors={"A1D1DB","E4E9E5","F19287","72AAEA","B39AE3","DAB770","6DCCA9"};
            for(int i=0;i<colors.Length;i++){string hex=colors[i];var swatch=MakeButton(names[i],"AvatarPreset"+i,()=>AvatarColorChanged?.Invoke(hex),"avatar-swatch");ColorUtility.TryParseHtmlString("#"+hex,out var color);swatch.style.backgroundColor=color;swatch.style.color=new Color(.025f,.06f,.09f);palette.Add(swatch);}
            avatarR=ColorSlider(appearance,"红 R",161,0);avatarG=ColorSlider(appearance,"绿 G",209,1);avatarB=ColorSlider(appearance,"蓝 B",219,2);
            appearance.Add(Text("预设色或RGB自由调整，即时应用并保存在本机。","muted small wrap"));
            shell.Q("SelectionSide").Insert(4,Button("人物颜色…","OpenAvatarColors","AvatarSettings","secondary"));
            calibrate[0].text="重做手机方向校准";
            // One phone is used in the first integrated version.
            Display(shell.Q("Device2"),false);Display(shell.Q("CopyPin"),false);
            var instructions=shell.Q("Instructions");
            var methods=Element("PhoneVersionChoices","row");shell.Q("ConnectionPanel").Insert(1,methods);
            methods.Add(Button("iPhone / Safari","ChooseIPhoneVersion","UsePhone","secondary grow"));
            methods.Add(Button("Android 原版 App","ChooseAndroidVersion","UseAndroid","secondary grow"));
            var first=instructions.Children().OfType<Label>().FirstOrDefault();if(first!=null)first.text="iPhone 与电脑连同一网络，用相机扫描二维码，选择 Safari 打开。首次按页面指引信任本机证书，然后允许动作权限并校准。";
        }
        SliderInt ColorSlider(VisualElement parent,string title,int value,int channel)
        {
            var slider=new SliderInt(title,0,255){value=value};slider.style.minHeight=30;parent.Add(slider);
            slider.RegisterValueChangedCallback(e=>{ColorUtility.TryParseHtmlString("#"+currentAvatar,out var color);color[channel]=e.newValue/255f;currentAvatar=ColorUtility.ToHtmlStringRGB(color);AvatarColorChanged?.Invoke(currentAvatar);});return slider;
        }
        public void RenderAvatar(string hex)
        {
            currentAvatar=hex;if(!ColorUtility.TryParseHtmlString("#"+hex,out var color))return;
            avatarR.SetValueWithoutNotify(Mathf.RoundToInt(color.r*255));avatarG.SetValueWithoutNotify(Mathf.RoundToInt(color.g*255));avatarB.SetValueWithoutNotify(Mathf.RoundToInt(color.b*255));
        }
        public void FocusAvatar(){shell.Q<ScrollView>("SettingsScroll").schedule.Execute(()=>shell.Q<ScrollView>("SettingsScroll").ScrollTo(shell.Q("AvatarAppearance"))).ExecuteLater(30);}
        public void RenderController(bool native,bool phone,bool connected,bool ready)
        {
            Display(copyPairingPin,native);Display(shell.Q("VibrationRow"),native);
            shell.Q<Button>("ChooseIPhoneVersion").EnableInClassList("active",phone&&!native);
            shell.Q<Button>("ChooseAndroidVersion").EnableInClassList("active",phone&&native);
            var first=shell.Q("Instructions").Children().OfType<Label>().FirstOrDefault();
            if(first!=null)first.text=native?"Android：请自备兼容 UDP v1 的控制器，输入下方电脑IP、六位配对码，选择1号手机。连接后竖握静止约1.2秒，完成校准。原版App需手动输入连接信息。":"iPhone：同一网络，相机扫码后用 Safari 打开；首次按页面指引信任本机证书，允许动作权限后向右、向上校准。";
            if(native){devices.text=connected?ready?"Android App · 已校准":"Android App · 静止校准中":"Android App · 等待连接";input.text="Android 原版 App · 单手人物跟跳";gameMode.text="Android 跟跳";}
        }
        public void RenderEnergy(double active,double total,double seconds,int weight,int effort,bool confirmed,string phase)
        {
            calorieHud.text=$"活动消耗 ≈{active:0.0} 千卡";
            calorieHud.tooltip="按体重、运动方式与有效跟跳时长估算，扣除静息部分；非手机实测。";
            calorieResult.text=$"活动消耗估算 ≈{active:0.0} 千卡\n跟跳 {TimeText(seconds)} · 总消耗估算 {total:0.0} 千卡（含静息）";
            var focused=calorieWeight.focusController?.focusedElement as VisualElement;
            if(focused==null||focused!=calorieWeight&&!calorieWeight.Contains(focused))calorieWeight.SetValueWithoutNotify(weight);
            calorieMode.SetValueWithoutNotify(SessionEnergy.Efforts[Mathf.Clamp(effort,0,3)]);
            calorieHelp.text=(confirmed?$"当前体重 {weight} kg。":$"体重暂按默认 {weight} kg，可调整。")+"运动方式独立于谱面难度。按持续跟跳时长估算，非传感器实测；倒数、练习与暂停不累计，设置修改在下局生效。";
        }
        bool DanceFilterMatches(PulseLinkSongView song)
        {
            return (genreFilter==null||genreFilter.index==0||song.Genre==genreFilter.value)&&
                   (danceDifficultyFilter==null||danceDifficultyFilter.index==0||song.SongDifficulty==danceDifficultyFilter.value);
        }
        public void DanceRender(bool phone,bool connected,bool calibrated,string phase,string hint,string feedback,string[] genres)
        {
            if(genreFilter.choices.Count!=genres.Length+1)genreFilter.choices=new[]{"全部曲风"}.Concat(genres).ToList();
            devices.text=connected?calibrated?"iPhone · 已校准":"iPhone · 等待校准":"iPhone · 等待连接";
            input.text=phone?"iPhone 单手跟跳 · 可用手机选歌与暂停":"触控板模式 · 单指朝箭头方向轻划";
            gameMode.text=phone?"iPhone 跟跳":"触控板跟跳";
            resultTitle.text=state.RoundTitle+" · 跟跳完成";
            tutorialInfo.text="看人物亮起腕环的那只手。短光轨预告方向，音符抵达箭头尖端的圆环时轻挥。支持任意斜向；人物转身后仍以屏幕方向为准。iPhone 竖握屏幕朝自己，先在手机完成向右和向上校准；触控板无需点击或按住。";
            Display(shell.Q("TutorialCards"),false);Display(tutorialDeviceList,false);
            Display(shell.Q("StageLegend0"),false);Display(shell.Q("StageLegend1"),false);
            danceHint.text=hint;danceFeedback.text=feedback;
            danceFeedback.style.color=Cue.Grade==0?new Color(1,.84f,.4f):new Color(.55f,1,.9f);
            Display(danceHint,phase!="Browse"&&phase!="Result");
            Display(danceFeedback,!string.IsNullOrEmpty(feedback));
        }
    }
}

