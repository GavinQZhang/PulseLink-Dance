using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using PulseLink.Core;
using PulseLink.UnityUI;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UIElements;
using Cursor=UnityEngine.Cursor;

namespace PulseLink.UnityRuntime
{
    public sealed partial class DanceGame : MonoBehaviour
    {
        public static readonly string[] Levels={"简单","中等","困难"};
        PulseLinkView view;PanelSettings panel;VisualElement root;DanceStage stage;RenderTexture validationPanel;
        DanceCatalog catalog;DanceSong selected;PulseLinkSongView[] songViews;
        DanceChart chart;DanceJudge judge;AudioSource music,effects;AudioClip[] clicks;
        SessionEnergy energy;
        UserSettings settings;readonly FollowSwipe swipe=new FollowSwipe();
        string project,library,phase="Browse",resumePhase="Playing",notice="",pauseReason="",feedback="",phoneError="";
        string overlay="",testOutput;int selection,level=1,version,run,practice;
        bool loading,phoneMode=true,simpleEffects,tutorialDone,testing;float countdown,acceptAfter,feedbackUntil,nextRender,nextResize;
        readonly List<string> favorites=new List<string>();
        readonly List<float> frameTimes=new List<float>();
        PulseLinkGameFrame visualFrame=new PulseLinkGameFrame{Notes=Array.Empty<PulseLinkNoteView>()};
        float Position=>music&&music.clip?music.timeSamples/(float)music.clip.frequency:0;
        bool Ready=>chart!=null&&!loading&&selected!=null;
        [Serializable] sealed class SourceConfig{public string library;}

        void Awake()
        {
            Application.targetFrameRate=60;QualitySettings.vSyncCount=0;QualitySettings.skinWeights=SkinWeights.Unlimited;Application.runInBackground=true;
            project=Path.GetFullPath(Path.Combine(Application.dataPath,"..","..",".."));
            for(var dir=new DirectoryInfo(Application.dataPath);dir!=null;dir=dir.Parent)if(Directory.Exists(Path.Combine(dir.FullName,"Phone"))){project=dir.FullName;break;}
            StoragePaths.Initialize();settings=UserSettings.Load();level=settings.difficulty;favorites.AddRange(settings.favorites);
            music=gameObject.AddComponent<AudioSource>();music.playOnAwake=false;music.volume=settings.gameVolume/100f;
            effects=gameObject.AddComponent<AudioSource>();effects.volume=settings.effectsVolume/100f;gameObject.AddComponent<AudioListener>();
            clicks=new[]{Resources.Load<AudioClip>("Feedback/Audio/click_001"),Resources.Load<AudioClip>("Feedback/Audio/hit"),Resources.Load<AudioClip>("Feedback/Audio/count")};
            var uiCamera=new GameObject("UI clear camera").AddComponent<Camera>();uiCamera.clearFlags=CameraClearFlags.SolidColor;uiCamera.backgroundColor=new Color(.02f,.03f,.05f);uiCamera.cullingMask=0;
            panel=ScriptableObject.CreateInstance<PanelSettings>();panel.themeStyleSheet=Resources.Load<ThemeStyleSheet>("PulseLinkTheme");
            panel.scaleMode=PanelScaleMode.ScaleWithScreenSize;panel.referenceResolution=new Vector2Int(1500,900);panel.screenMatchMode=PanelScreenMatchMode.MatchWidthOrHeight;panel.match=.5f;
            var doc=gameObject.AddComponent<UIDocument>();doc.panelSettings=panel;root=doc.rootVisualElement;
            view=new PulseLinkView(root,new[]{settings.menuVolume,settings.gameVolume,settings.effectsVolume,settings.vibration,settings.offset,settings.sensitivity,1,0,0,0},new[]{"1500 × 900","1920 × 1080"});
            view.ConfigureDance();view.ActionRequested+=Dispatch;view.SongSelected+=SelectSong;view.DifficultySelected+=ChangeLevel;view.SettingChanged+=ChangeSetting;
            view.AvatarColorChanged+=SetAvatarColor;
            view.ButtonClicked+=()=>PlayEffect(0);view.ResultTick+=()=>PlayEffect(2);view.ResultFinished+=_=>PlayEffect(1);
            view.PairingEndpointSelected+=ChangeEndpoint;
            try
            {
                string configuredLibrary=JsonUtility.FromJson<SourceConfig>(File.ReadAllText(Path.Combine(Application.streamingAssetsPath,"dance-source.json"))).library;
                library=Path.IsPathRooted(configuredLibrary)?configuredLibrary:Path.GetFullPath(Path.Combine(project,configuredLibrary));
                catalog=JsonUtility.FromJson<DanceCatalog>(Resources.Load<TextAsset>("DanceCatalog").text);
                if(catalog.tracks.Length==0)throw new InvalidDataException("舞蹈清单为空");
                stage=new DanceStage();stage.SetTint(settings.avatarColor);stage.SetStyle(1,false);RebuildSongViews();
                var args=Environment.GetCommandLineArgs();int test=Array.IndexOf(args,"--dance-test");
                if(test>=0&&test+1<args.Length){testing=true;testOutput=args[test+1];phoneMode=false;music.mute=true;
                    validationPanel=new RenderTexture(1500,900,24,RenderTextureFormat.ARGB32){name="Independent UI validation capture"};validationPanel.Create();panel.targetTexture=validationPanel;}
                int songArg=Array.IndexOf(args,"--song");string initialSong=songArg>=0&&songArg+1<args.Length?args[songArg+1]:catalog.tracks[0].id;
                InitPhone();SelectSong(Math.Max(0,Array.FindIndex(catalog.tracks,s=>s.id==initialSong)));
                if(testing)StartCoroutine(VerifyDance());
                else if(phoneConfig==null)phoneMode=false;
                int nativeTest=Array.IndexOf(args,"--native-test");
                if(nativeTest>=0&&nativeTest+1<args.Length){nativeVerification=true;testOutput=args[nativeTest+1];music.mute=true;SelectController(true);StartCoroutine(VerifyNative());}
                else if(Array.IndexOf(args,"--native-phone")>=0)SelectController(true);
                else if(Array.IndexOf(args,"--trackpad")>=0){SelectController(false);phoneMode=false;notice="";Show("");}
            }
            catch(Exception e){notice=e.Message;Debug.LogException(e);}
            Render();
        }
        string Safe(string relative)
        {
            string path=Path.GetFullPath(Path.Combine(library,relative));string prefix=Path.GetFullPath(library).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            if(!path.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("曲库路径越界");return path;
        }
        void RebuildSongViews()
        {
            songViews=catalog.tracks.Select(s=>new PulseLinkSongView{Title=s.title,Genre=s.genre,SongDifficulty=Levels[s.songDifficulty],Duration=s.duration,
                Favorite=favorites.Contains(s.id),Imported=false,Artwork=""}).ToArray();
        }
        public void SelectSong(int index)
        {
            if(catalog==null||index<0||index>=catalog.tracks.Length||phase!="Browse")return;
            music.Stop();selection=index;selected=catalog.tracks[index];chart=null;loading=true;int revision=++version;
            StartCoroutine(LoadSelected(revision));Render();
        }
        IEnumerator LoadSelected(int revision)
        {
            DanceChart next=null;byte[] motion=null;
            try
            {
                next=JsonUtility.FromJson<DanceChart>(Resources.Load<TextAsset>($"DanceCharts/{selected.id}-{level}").text);next.Validate();
                motion=File.ReadAllBytes(Safe(selected.motion_file));
                using var sha=SHA256.Create();string hash=BitConverter.ToString(sha.ComputeHash(motion)).Replace("-","").ToLowerInvariant();
                if(next.motionHash!=hash)throw new InvalidDataException("动作哈希与谱面不一致");
            }catch(Exception e){notice=e.Message;loading=false;Debug.LogException(e);yield break;}
            string audioPath=Safe(selected.audio_file);
            using var req=UnityWebRequestMultimedia.GetAudioClip(new Uri(audioPath).AbsoluteUri,Path.GetExtension(audioPath).ToLowerInvariant()==".ogg"?AudioType.OGGVORBIS:AudioType.WAV);
            yield return req.SendWebRequest();if(revision!=version)yield break;
            if(req.result!=UnityWebRequest.Result.Success){notice="音乐读取失败："+req.error;loading=false;yield break;}
            var clip=DownloadHandlerAudioClip.GetContent(req);
            if(!clip||Mathf.Abs(clip.length-next.frames/30f)>1f/30+.015f){notice="音乐与舞蹈时长不一致";loading=false;if(clip)Destroy(clip);yield break;}
            var old=music.clip;music.clip=clip;if(old)Destroy(old);stage.Load(motion);stage.SetStyle(selected.stageStyle,simpleEffects);
            chart=next;judge=null;loading=false;notice=selected.sparse?"此曲可读挥动较少，三档计分密度可能接近。":"";
            Debug.Log($"DANCE_READY id={selected.id} difficulty={level} notes={chart.notes.Length}");Render();
        }
        void ChangeLevel(int value)
        {
            if(phase!="Browse"||value<0||value>2)return;level=value;settings.difficulty=value;SaveSettings();if(selected!=null)SelectSong(selection);
        }
        void ChangeSetting(string key,int value)
        {
            switch(key)
            {
                case "GameVolume":settings.gameVolume=value;music.volume=value/100f;break;
                case "MenuVolume":settings.menuVolume=value;break;
                case "EffectsVolume":settings.effectsVolume=value;effects.volume=value/100f;break;
                case "Vibration":settings.vibration=value;break;
                case "Offset":settings.offset=value;break;
                case "Sensitivity":settings.sensitivity=value;break;
                case "BodyWeightKg":settings.bodyWeightKg=Mathf.Clamp(value,20,250);settings.weightConfirmed=true;break;
                case "CalorieEffort":settings.calorieEffort=Mathf.Clamp(value,0,3);break;
                case "SimpleEffects":simpleEffects=value==1;stage?.SetStyle(selected?.stageStyle??1,simpleEffects);break;
                case "FrameRate":Application.targetFrameRate=new[]{30,60,120,-1}[Mathf.Clamp(value,0,3)];break;
                case "Display":Screen.fullScreenMode=new[]{FullScreenMode.Windowed,FullScreenMode.FullScreenWindow,FullScreenMode.ExclusiveFullScreen}[Mathf.Clamp(value,0,2)];break;
                case "Resolution":Screen.SetResolution(value==1?1920:1500,value==1?1080:900,Screen.fullScreenMode);break;
            }
            SaveSettings();
        }
        void SaveSettings(){settings.favorites=favorites.ToArray();settings.Save();}
        void SetAvatarColor(string hex)
        {
            if(hex==null||hex.Length!=6||!hex.All(Uri.IsHexDigit))return;
            settings.avatarColor=hex.ToUpperInvariant();stage?.SetTint(settings.avatarColor);SaveSettings();
        }
        void Show(string panelName){overlay=panelName;view.SetOverlay(panelName);Render();}
        void Dispatch(string action)
        {
            if(action.StartsWith("Favorite:")){int i=int.Parse(action.Substring(9));string id=catalog.tracks[i].id;if(!favorites.Remove(id))favorites.Add(id);SaveSettings();RebuildSongViews();Render();return;}
            switch(action)
            {
                case "Single":case "Library":if(phase=="Browse"){view.Navigate("SelectSong");Show("");}break;
                case "Home":case "Back":ExitRound();view.Navigate("Home");break;
                case "Start":if(Ready)StartRound(false);break;
                case "Restart":if(Ready)StartRound(true);break;
                case "Pause":if(phase=="Paused")ResumeRound();else PauseRound("已暂停，可以继续、重开或返回曲库。");break;
                case "UsePhone":SelectController(false);break;
                case "UseAndroid":SelectController(true);break;
                case "UseKeyboard":SelectController(false);phoneMode=false;Show("");break;
                case "Input":Show("InputPanel");break;
                case "Connection":case "TutorialConnection":if(phase=="Playing"||phase=="Countdown")PauseRound("手机连接设置");Show("ConnectionPanel");break;
                case "Settings":if(phase=="Playing"||phase=="Countdown")PauseRound("设置");Show("SettingsPanel");break;
                case "AvatarSettings":if(phase=="Playing"||phase=="Countdown")PauseRound("设置人物颜色");Show("SettingsPanel");view.FocusAvatar();break;
                case "CloseOverlay":if(phase=="Paused")Show("PausePanel");else Show("");break;
                case "Tutorial":Show("TutorialPanel");break;
                case "DoneTutorial":Show("");break;
                case "Random":if(phase=="Browse")SelectSong(UnityEngine.Random.Range(0,catalog.tracks.Length));break;
                case "Shop":view.SetShopMessage("人物跟跳试玩版 · 商店尚未开放");Show("ShopPanel");break;
                case "Credits":Show("CreditsPanel");break;
                case "Import":ImportMusic();break;
                case "Calibrate:1":if(nativePhoneMode){nativeInput.Reset();PauseRound("请将 Android 手机竖直握稳约1.2秒，重新完成静止校准。");}else{calibrationRevision++;PauseRound("请按手机提示重新校准握持方向。");}break;
                case "CopyPin":if(nativePhoneMode&&nativeServer!=null)GUIUtility.systemCopyBuffer=nativeServer.Pin;break;
                case "Diagnostics":ExportState();notice="诊断已保存到项目 Evidence。";Render();break;
                case "Exit":Application.Quit();break;
            }
        }
        void StartRound(bool skipTutorial)
        {
            if(!Ready)return;if(phoneMode&&(!phoneConnected||!phoneReady)){Show("ConnectionPanel");return;}
            if(nativePhoneMode&&nativeServer!=null&&!nativeServer.ReserveRound(new[]{PlayerSlot.One})){notice="Android 手机连接已变化，请重新连接。";Show("ConnectionPanel");return;}
            music.Stop();music.timeSamples=0;stage.Apply(0);judge=new DanceJudge(chart);energy=new SessionEnergy(settings.bodyWeightKg,settings.calorieEffort);practice=0;feedback="";feedbackUntil=0;run++;
            visualFrame=new PulseLinkGameFrame{Notes=new PulseLinkNoteView[0]};
            phase=tutorialDone||skipTutorial?"Countdown":"Tutorial";countdown=3;Show(phase=="Countdown"?"CountdownPanel":"");Capture();
        }
        void Capture(){swipe.Reset();nativeAcceptAfter=SensorServer.Now;nativeInput.DiscardStroke();while(nativeFrames.TryDequeue(out _)){}acceptAfter=Time.unscaledTime+.2f;if(!testing){Cursor.lockState=phoneMode?CursorLockMode.None:CursorLockMode.Locked;Cursor.visible=phoneMode;}}
        void Release(){swipe.Reset();Cursor.lockState=CursorLockMode.None;Cursor.visible=true;}
        void PauseRound(string reason)
        {
            if(phase is "Browse" or "Paused" or "Result")return;energy?.Tick(Position,phase=="Playing"&&music.isPlaying);resumePhase=phase;phase="Paused";pauseReason=reason;run++;if(judge!=null)judge.Paused=true;music.Pause();Release();Show("PausePanel");
        }
        void ResumeRound()
        {
            if(phase!="Paused")return;if(phoneMode&&(!phoneConnected||!phoneReady)){Show("ConnectionPanel");return;}
            run++;phase=resumePhase;if(judge!=null)judge.Paused=false;if(phase=="Playing")music.UnPause();Show(phase=="Countdown"?"CountdownPanel":"");Capture();
        }
        void ExitRound(){music.Stop();if(music.clip)music.timeSamples=0;stage?.Apply(0);phase="Browse";energy=null;nativeServer?.ReleaseRound();run++;Release();Show("");}
        void Submit(float at,float x,float y,float strength)
        {
            if(phase=="Tutorial")
            {
                var d=practice==0?Vector2.right:Vector2.up;
                if(!float.IsFinite(x+y+strength)||strength<.6f||new Vector2(x,y).sqrMagnitude<.01f||Vector2.Angle(d,new Vector2(x,y))>=90)return;
                practice++;Feedback("就是这样",0);
                if(practice==2){tutorialDone=true;phase="Countdown";countdown=3;swipe.Reset();Show("CountdownPanel");}return;
            }
            if(phase!="Playing"||judge==null)return;int grade=judge.Hit(at-settings.offset/1000f,x,y,strength);
            if(grade<0)return;Feedback(new[]{"PERFECT","GREAT","GOOD"}[grade]+new[]{"  +1000","  +750","  +400"}[grade],grade);PlayEffect(1);
            if(nativePhoneMode)nativeServer?.Vibrate(PlayerSlot.One,settings.vibration);
        }
        void Feedback(string text,int grade)
        {
            feedback=text;feedbackUntil=Time.unscaledTime+.65f;view.Cue.Grade=grade;
            if(phase=="Playing"&&judge!=null)visualFrame.Impacts.Add(new PulseLinkImpact(0,(Grade)grade,judge.Combo,grade==3));
        }
        void FinishRound(){energy?.Tick(Position,phase=="Playing"&&music.isPlaying);judge.Advance(selected.duration+1);music.Pause();phase="Result";nativeServer?.ReleaseRound();run++;Release();Show("");ExportState();}
        void Update()
        {
            if(stage==null)return;
            UpdateNative();
            if(frameTimes.Count<20000&&phase=="Playing")frameTimes.Add(Time.unscaledDeltaTime);
            if(Input.GetKeyDown(KeyCode.Escape)){if(phase=="Paused")ResumeRound();else if(phase!="Browse")PauseRound("已暂停");else Show(overlay==""?"SettingsPanel":"");}
            if(!testing&&phoneMode&&phase is "Tutorial" or "Countdown" or "Playing")
                if(!phoneConnected||!phoneReady||Epoch-phoneLastReply>2300)PauseRound("手机断线或传感器停止，请回到手机页面校准后继续。");
            if(phase=="Countdown"&&!testing){countdown-=Time.unscaledDeltaTime;if(countdown<=0){phase="Playing";music.Play();acceptAfter=Time.unscaledTime+.1f;Show("");}}
            if(phase=="Playing")
            {
                float time=Position;stage.Apply(time);
                if(!testing){if(judge.Advance(time-settings.offset/1000f)>0)Feedback("下一次跟上",3);
                    if(time>=music.clip.length-.045f||(!music.isPlaying&&time>music.clip.length-.2f))FinishRound();}
            }
            if(!testing&&!phoneMode&&phase is "Tutorial" or "Playing")
            {
                if(Cursor.lockState!=CursorLockMode.Locked)PauseRound("指针已释放");
                else if(Time.unscaledTime>=acceptAfter&&swipe.Push(new Vector2(Input.GetAxisRaw("Mouse X"),Input.GetAxisRaw("Mouse Y"))*(settings.sensitivity/100f),Time.unscaledTime,Position,out var g))Submit(g.Time,g.Direction.x,g.Direction.y,g.Strength);
            }
            energy?.Tick(Position,phase=="Playing"&&music.isPlaying);stage.Animate(music,Time.unscaledDeltaTime);UpdateCue();
            visualFrame.SongTime=Position;var wrist=stage.Wrist();visualFrame.ComboAnchorViewport=new Vector3(wrist.x,1-wrist.y,1);
            view.TickStageImpact(0,visualFrame);visualFrame.Impacts.Clear();
            if(Time.unscaledTime>nextResize){nextResize=Time.unscaledTime+.5f;var bounds=view.StageViewport(0).contentRect;
                if(bounds.width>50&&bounds.height>50){int w=Mathf.RoundToInt(bounds.width),h=Mathf.RoundToInt(bounds.height);stage.Resize(w,h);view.SetStageTexture(0,stage.Output);}}
            if(Time.unscaledTime>=nextRender){nextRender=Time.unscaledTime+.1f;Render();}
        }
        void UpdateCue()
        {
            var cue=view.Cue;cue.Active=phase is "Tutorial" or "Playing" or "Countdown" or "Paused";cue.Wrist=stage.Wrist();var head=stage.Project(stage.Rig.Bones[15]);cue.Head=new Vector2(head.x,1-head.y);cue.Remaining=10;cue.HasNext=false;
            cue.Flash=Mathf.Clamp01((feedbackUntil-Time.unscaledTime)/.65f);
            if(phase=="Tutorial"){cue.Direction=practice==0?Vector2.right:Vector2.up;cue.Remaining=.6f;}
            else if(judge!=null&&phase=="Playing")
            {
                int i=judge.Upcoming(Position-settings.offset/1000f);if(i>=0){var n=chart.notes[i];cue.Direction=new Vector2(n.x,n.y);cue.Remaining=n.time-(Position-settings.offset/1000f);
                    if(i+1<chart.notes.Length&&chart.notes[i+1].time-Position<2){cue.HasNext=true;cue.NextDirection=new Vector2(chart.notes[i+1].x,chart.notes[i+1].y);}}
            }
            cue.MarkDirtyRepaint();
        }
        void Render()
        {
            if(view==null||catalog==null||songViews==null)return;
            var state=new PulseLinkUiState{State=phase=="Browse"?PlayState.Lobby:phase=="Result"?PlayState.Finished:phase=="Paused"?PlayState.Paused:phase is "Countdown" or "Tutorial"?PlayState.Countdown:PlayState.Playing,
                Songs=songViews,SelectedSong=selection,Difficulty=level,KeyboardMode=!phoneMode,Ready=Ready,Busy=loading,NeedsInput=false,CanPrepareChart=false,
                CanContinue=phase=="Paused"&&(!phoneMode||phoneReady&&phoneConnected),CanRestart=Ready,ConnectedCount=phoneConnected?1:0,
                PairingEndpoints=phoneLabels,PairingIndex=phoneLabels.Length>0?endpointIndex:-1,PairingTexture=phoneQR,IP=phoneUrl,Pin=nativePhoneMode?nativeServer?.Pin??"":"",Notice=notice,PauseReason=pauseReason,
                Setup="单手人物跟跳 · 以屏幕方向为准",ChartInfo=selected==null?"":$"曲风：{selected.genre}\n歌曲难度：{Levels[selected.songDifficulty]}\n谱面：{Levels[level]} · {chart?.notes.Length??0} 个动作"+(selected.sparse?"\n计分动作较少":""),
                InputHint=phoneMode?"iPhone 扫码跟跳":"触控板自由方向跟跳",RoundTitle=selected?.title??"",
                Devices=new[]{new PulseLinkDeviceView{Name=nativePhoneMode?"Android App · 1号手机":"iPhone Safari",Connected=phoneConnected,Calibrated=phoneReady,Progress=nativePhoneMode?(float)nativeInput.Progress:phoneReady?1:0,Telemetry=phoneError!=""?phoneError:nativePhoneMode?"原版 App 输入电脑IP和配对码；竖直握稳约1.2秒完成校准":"打开手机页面，允许动作权限并按指引校准"}},
                Players=new[]{new PulseLinkPlayerView{Title="人物跟跳 · "+Levels[level],Score=judge?.Score??0,Combo=judge?.Combo??0,MaxCombo=judge?.MaxCombo??0,
                    Accuracy=phase=="Result"?(judge?.FinalPercent??0):(judge?.Accuracy??100),Counts=judge?.Counts??new int[4]}}};
            view.Render(state);
            string hint=phase=="Tutorial"?(practice==0?"练习 1 / 2 · 向右轻挥 →":"练习 2 / 2 · 向上轻挥 ↑"):"看发光腕环 · 音符抵达箭头圆环时，沿光轨方向轻挥";
            view.DanceRender(phoneMode,phoneConnected,phoneReady,phase,hint,Time.unscaledTime<feedbackUntil?feedback:"",catalog.tracks.Select(s=>s.genre).Distinct().OrderBy(s=>s).ToArray());
            view.RenderController(nativePhoneMode,phoneMode,phoneConnected,phoneReady);
            view.RenderAvatar(settings.avatarColor);
            view.RenderEnergy(energy?.ActiveKcal??0,energy?.TotalKcal??0,energy?.ActiveSeconds??0,settings.bodyWeightKg,settings.calorieEffort,settings.weightConfirmed,phase);
            view.TickGame(new[]{new PulseLinkGameFrame{SongTime=Position,JudgmentTime=Position,Notes=Array.Empty<PulseLinkNoteView>()}},1,selected?.duration??0,Mathf.CeilToInt(countdown));
        }
        void PlayEffect(int i){if(!testing&&clicks!=null&&clicks[i])effects.PlayOneShot(clicks[i],.35f);}
        void ImportMusic()
        {
            if(phase!="Browse")return;
            notice="上传新歌曲：暂未开放。请先选择现有曲库，本版不包含动作生成模型。";Render();
        }
        void OnApplicationFocus(bool focus){if(!focus&&!testing&&!nativeVerification)PauseRound("窗口失去焦点，已暂停。");}
        void OnDisable(){Release();}
        void OnDestroy(){nativeServer?.Dispose();stage?.Dispose();if(music&&music.clip)Destroy(music.clip);if(view!=null)view.ReleaseStageArt();if(validationPanel){if(panel)panel.targetTexture=null;validationPanel.Release();Destroy(validationPanel);}}
        void ExportState()
        {
            string dir=Path.Combine(project,"Evidence");Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir,"last-round.json"),JsonUtility.ToJson(new RoundReport{song=selected?.id,phase=phase,difficulty=level,score=judge?.Score??0,
                hits=judge?.Hits??0,total=chart?.notes.Length??0,activityKcal=energy?.ActiveKcal??0,totalKcal=energy?.TotalKcal??0,activeSeconds=energy?.ActiveSeconds??0,physicalIPhoneTest=false},true));
        }
        [Serializable] sealed class RoundReport{public string song,phase;public int difficulty,score,hits,total;public double activityKcal,totalKcal,activeSeconds;public bool physicalIPhoneTest;}
    }
}
