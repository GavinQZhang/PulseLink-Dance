using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using PulseLink.Core;
using UnityEngine;

namespace PulseLink.UnityRuntime
{
    public sealed partial class DanceGame
    {
        IEnumerator VerifyDance()
        {
            Directory.CreateDirectory(testOutput);var work=RunVerification();
            while(true)
            {
                bool next=false;Exception failure=null;try{next=work.MoveNext();}catch(Exception e){failure=e;}
                if(failure!=null){File.WriteAllText(Path.Combine(testOutput,"verification.json"),"{\"status\":\"failed\",\"error\":\""+failure.Message.Replace("\"","'")+"\"}");Debug.LogException(failure);Application.Quit(1);yield break;}
                if(!next)break;yield return work.Current;
            }
            Application.Quit(0);
        }
        void Require(bool condition,string message){if(!condition)throw new Exception(message);}
        IEnumerator RunVerification()
        {
            yield return new WaitUntil(()=>!loading);Require(Ready,"First song did not load");
            var originalColor=settings.avatarColor;var boneBefore=stage.Rig.Bones[20].position;SetAvatarColor("F19287");Require(stage.Rig.Bones[20].position==boneBefore,"Avatar color changed skeleton");
            var boundaryChart=new DanceChart{schema=2,difficulty=0,wrist=20,frames=90,fps=30,song="boundary-test",camera="orthographic-root-xz-v1",motionHash=new string('0',64),notes=new[]{new DanceNote{time=1,start=.8f,end=1.2f,x=1,y=0}}};
            foreach(float degrees in new[]{0f,45f,60f,80f,89f,89.9f}){float radians=degrees*Mathf.Deg2Rad;Require(new DanceJudge(boundaryChart).Hit(1,Mathf.Cos(radians),Mathf.Sin(radians),1)>=0,"Under90 direction rejected: "+degrees);}
            Require(new DanceJudge(boundaryChart).Hit(1,0,1,1)<0,"Exactly90 direction scored");
            foreach(float degrees in new[]{90.1f,120f,180f}){float radians=degrees*Mathf.Deg2Rad;Require(new DanceJudge(boundaryChart).Hit(1,Mathf.Cos(radians),Mathf.Sin(radians),1)<0,"Over90 direction scored: "+degrees);}
            Require(new DanceJudge(boundaryChart).Hit(1,0,0,1)<0,"Still vector scored");Require(new DanceJudge(boundaryChart).Hit(1.35f,1,0,1)<0,"Late under90 scored");
            var tinted=stage.Rig.Renderer.sharedMaterial.GetColor("_Color");Require(tinted.r>.94f&&tinted.g>.56f&&tinted.g<.58f,"Avatar material tint");SetAvatarColor(originalColor);
            var calorieCheck=new SessionEnergy(60,1);for(int i=1;i<=60;i++)calorieCheck.Tick(i,true);
            Require(Math.Abs(calorieCheck.ActiveKcal-2.1)<1e-9,"Calorie 60kg/3MET reference");Require(Math.Abs(calorieCheck.TotalKcal-3.15)<1e-9,"Gross calorie reference");
            double saved=calorieCheck.ActiveKcal;calorieCheck.Tick(61,false);calorieCheck.Tick(90,false);Require(calorieCheck.ActiveKcal==saved,"Paused calorie accumulation");
            calorieCheck.Tick(91,true);Require(calorieCheck.ActiveKcal>saved,"Calorie resume");saved=calorieCheck.ActiveKcal;calorieCheck.Tick(double.NaN,true);calorieCheck.Tick(120,true);Require(calorieCheck.ActiveKcal==saved,"Invalid/jump calorie accumulation");
            var heavier=new SessionEnergy(80,1);for(int i=1;i<=60;i++)heavier.Tick(i,true);Require(Math.Abs(heavier.ActiveKcal-2.8)<1e-9,"Weight proportional calorie calculation");
            bool rejected=false;try{_ = new SessionEnergy(0,1);}catch(ArgumentOutOfRangeException){rejected=true;}Require(rejected,"Invalid body weight");
            view.Navigate("Home");Show("");yield return CapturePanel("home");
            view.Navigate("SelectSong");Show("");yield return CapturePanel("library");
            Show("InputPanel");yield return CapturePanel("input");Show("SettingsPanel");yield return CapturePanel("settings");Show("");
            int charts=0,notes=0;float maxProjectionError=0;var sparse=new List<string>();
            foreach(var song in catalog.tracks)
            {
                byte[] raw=File.ReadAllBytes(Safe(song.motion_file));stage.Load(raw);string hash;
                using(var sha=SHA256.Create())hash=BitConverter.ToString(sha.ComputeHash(raw)).Replace("-","").ToLowerInvariant();
                HashSet<float> previous=null;
                for(int difficulty=0;difficulty<3;difficulty++)
                {
                    var c=JsonUtility.FromJson<DanceChart>(Resources.Load<TextAsset>($"DanceCharts/{song.id}-{difficulty}").text);c.Validate();
                    Require(c.motionHash==hash,"Motion hash mismatch "+song.id);var times=new HashSet<float>(c.notes.Select(n=>n.time));
                    if(previous!=null)Require(previous.IsSubsetOf(times),"Difficulty inclusion failed "+song.id);previous=times;
                    var replay=new DanceJudge(c);
                    foreach(var n in c.notes)
                    {
                        Require(replay.Hit(n.time,-n.x,-n.y,1)==-1,"Reverse direction scored");
                        Require(replay.Hit(n.time,n.x,n.y,0)==-1,"Still input scored");
                        Require(replay.Hit(n.time,n.x,n.y,1)==0,"Exact stroke not perfect");
                        Require(replay.Hit(n.time,n.x,n.y,1)==-1,"Duplicate scored");notes++;
                        stage.Apply(n.start);Vector2 a=stage.Project(stage.Rig.Bones[20]);stage.Apply(n.end);Vector2 b=stage.Project(stage.Rig.Bones[20]);
                        float angle=Vector2.Angle(Vector2.Scale(b-a,new Vector2(stage.Output.width,stage.Output.height)),new Vector2(n.x,n.y));maxProjectionError=Mathf.Max(maxProjectionError,angle);
                        Require(angle<=15.5f,"Rendered direction mismatch "+song.id+" "+n.time+" "+angle);
                    }
                    Require(replay.FinalPercent==100,"Full replay result");charts++;
                    var idle=new DanceJudge(c);idle.Advance(song.duration+1);Require(idle.Score==0&&idle.Counts[3]==c.notes.Length,"Idle replay");
                    var pause=new DanceJudge(c);pause.Paused=true;var first=c.notes[0];Require(pause.Hit(first.time,first.x,first.y,1)<0,"Paused input scored");
                    var good=new DanceJudge(c);float angle40=40*Mathf.Deg2Rad;float x=first.x*Mathf.Cos(angle40)-first.y*Mathf.Sin(angle40),y=first.x*Mathf.Sin(angle40)+first.y*Mathf.Cos(angle40);
                    Require(good.Hit(first.time+.27f,x,y,1)==2,"Forgiving input grade");
                    var late=new DanceJudge(c);Require(late.Hit(first.time+.35f,first.x,first.y,1)<0,"Late input scored");
                }
                if(song.sparse)sparse.Add(song.id);
                if(charts%30==0){Debug.Log("DANCE_VERIFY charts="+charts);yield return null;}
            }
            foreach(string id in catalog.tracks.Take(3).Select(s=>s.id))
            {
                for(int difficulty=0;difficulty<3;difficulty++)
                {
                    phase="Browse";level=difficulty;SelectSong(Array.FindIndex(catalog.tracks,s=>s.id==id));yield return new WaitUntil(()=>!loading);Require(Ready,"Representative song load");
                    StartRound(false);acceptAfter=0;
                    if(phase=="Tutorial"){Submit(0,1,0,1);Submit(0,0,1,1);}
                    Require(phase=="Countdown","Practice flow");phase="Playing";Show("");music.Play();
                    yield return new WaitForSecondsRealtime(.12f);float at=Position;Require(at>.02f,"Audio clock not advancing");
                    PauseRound("test");double pausedCalories=energy.ActiveKcal;yield return new WaitForSecondsRealtime(.09f);Require(Mathf.Abs(Position-at)<.03f,"Pause clock moved");Require(energy.ActiveKcal==pausedCalories,"Game pause changed calories");
                    ResumeRound();yield return new WaitForSecondsRealtime(.1f);Require(Position>at,"Resume clock failed");music.Pause();
                    foreach(var n in chart.notes){music.timeSamples=Mathf.RoundToInt(n.time*music.clip.frequency);Submit(n.time,n.x,n.y,1);}
                    Require(judge.FinalPercent==100,"Representative full replay");FinishRound();Require(phase=="Result","Result flow");
                    StartRound(true);Require(judge.Score==0,"Restart score not clear");Require(energy.ActiveKcal==0,"Restart calories not clear");ExitRound();
                }
            }
            // Render different stage styles and turning/edge cases as independent visual evidence.
            string[] samples=new[]{catalog.tracks.OrderByDescending(s=>s.duration).First().id,catalog.tracks.OrderBy(s=>s.duration).First().id}
                .Concat(catalog.tracks.GroupBy(s=>s.genre).Select(g=>g.First().id)).Distinct().ToArray();
            foreach(string id in samples.Distinct())
            {
                phase="Browse";level=1;SelectSong(Array.FindIndex(catalog.tracks,s=>s.id==id));yield return new WaitUntil(()=>!loading);
                StartRound(true);phase="Playing";Show("");var n=chart.notes[Math.Min(3,chart.notes.Length-1)];
                music.timeSamples=Mathf.RoundToInt((n.time-.4f)*music.clip.frequency);stage.Apply(Position);UpdateCue();Render();
                yield return null;yield return new WaitForEndOfFrame();stage.Camera.Render();
                var active=RenderTexture.active;RenderTexture.active=stage.Output;var image=new Texture2D(stage.Output.width,stage.Output.height,TextureFormat.RGB24,false);
                image.ReadPixels(new Rect(0,0,image.width,image.height),0,0);image.Apply();File.WriteAllBytes(Path.Combine(testOutput,id+"-stage.png"),image.EncodeToPNG());Destroy(image);RenderTexture.active=active;
                yield return null;yield return new WaitForEndOfFrame();
                active=RenderTexture.active;RenderTexture.active=validationPanel;image=new Texture2D(validationPanel.width,validationPanel.height,TextureFormat.RGB24,false);
                image.ReadPixels(new Rect(0,0,image.width,image.height),0,0);image.Apply();
                var colors=image.GetPixels32();Require(colors.Any(c=>c.r>100||c.g>100||c.b>100),"UI capture is empty");
                File.WriteAllBytes(Path.Combine(testOutput,id+"-game.png"),image.EncodeToPNG());Destroy(image);RenderTexture.active=active;ExitRound();
            }
            // Actual playback/skin rendering performance, warm-up excluded; does not estimate physical phone quality.
            phase="Browse";SelectSong(0);yield return new WaitUntil(()=>!loading);
            Screen.SetResolution(1920,1080,FullScreenMode.Windowed);panel.targetTexture=null;validationPanel.Release();Destroy(validationPanel);
            validationPanel=new RenderTexture(1920,1080,24,RenderTextureFormat.ARGB32);validationPanel.Create();panel.targetTexture=validationPanel;
            StartRound(true);phase="Playing";stage.SetStyle(2,false);music.Play();Show("");
            yield return new WaitForSecondsRealtime(1);frameTimes.Clear();yield return new WaitForSecondsRealtime(5);music.Pause();var ordered=frameTimes.OrderBy(t=>t).ToArray();
            float median=ordered.Length>0?ordered[ordered.Length/2]*1000:0,p95=ordered.Length>0?ordered[(int)(ordered.Length*.95f)]*1000:0;
            yield return CapturePanel("calories-game");FinishRound();yield return CapturePanel("calories-result");
            File.WriteAllText(Path.Combine(testOutput,"verification.json"),"{\"status\":\"passed\",\"songs\":"+catalog.tracks.Length+",\"charts\":"+charts+",\"notes\":"+notes+",\"maxProjectionErrorDegrees\":"+maxProjectionError.ToString(System.Globalization.CultureInfo.InvariantCulture)+
                ",\"difficultyInclusion\":true,\"reverseStillDuplicatePauseRestart\":true,\"calorieFormulaWeightPauseRestart\":true,\"representativeFlows\":"+Math.Min(3,catalog.tracks.Length)*3+",\"visualSongs\":"+samples.Length+",\"benchmarkWidth\":1920,\"benchmarkHeight\":1080,\"medianFrameMs\":"+median.ToString(System.Globalization.CultureInfo.InvariantCulture)+",\"p95FrameMs\":"+p95.ToString(System.Globalization.CultureInfo.InvariantCulture)+",\"unityReservedBytes\":"+UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong()+",\"physicalIPhoneTest\":false}");
            Debug.Log("DANCE_VERIFICATION_PASSED charts="+charts);ExitRound();
        }
        IEnumerator CapturePanel(string name)
        {
            yield return null;yield return new WaitForEndOfFrame();var old=RenderTexture.active;RenderTexture.active=validationPanel;
            var image=new Texture2D(validationPanel.width,validationPanel.height,TextureFormat.RGB24,false);image.ReadPixels(new Rect(0,0,image.width,image.height),0,0);image.Apply();
            File.WriteAllBytes(Path.Combine(testOutput,name+"-ui.png"),image.EncodeToPNG());Destroy(image);RenderTexture.active=old;
        }
    }
}
