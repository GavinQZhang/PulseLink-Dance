using System;
using System.Collections;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace PulseLink.UnityRuntime
{
    public sealed partial class DanceGame
    {
        [Serializable] sealed class PhoneUrl{public string network,url;}
        [Serializable] sealed class PhoneConfig{public string token,local;public PhoneUrl[] urls;}
        [Serializable] sealed class PhoneEvent{public string kind,command;public float x,y,strength;public double at;public int run;}
        [Serializable] sealed class PhoneReply{public bool connected,ready;public double serverTime;public PhoneEvent[] events;}
        [Serializable] sealed class PhoneState{public string phase,song,songId,feedback,controller,nativeIp,nativePin,nativeTestStage,avatarColor,inputMessage;public float score,time,inputX,inputY;public int run,practice,difficulty,calibrationRevision,bodyWeightKg,calorieEffort,sensitivity,inputCount;public bool loading,weightConfirmed,phoneMode,nativeReady;public double updated,activityKcal,totalKcal,activeSeconds,inputAgeMs;}
        int phoneInputCount;string phoneInputMessage="";float phoneInputX,phoneInputY;double phoneInputAgeMs;
        PhoneConfig phoneConfig;Texture2D phoneQR;bool phoneConnected,phoneReady,browserConnected,browserReady;double phoneLastReply;int endpointIndex,calibrationRevision;
        string[] phoneLabels=Array.Empty<string>();string phoneUrl="请先在仓库根目录运行 node Phone/bridge.mjs";
        static double Epoch=>(DateTime.UtcNow-new DateTime(1970,1,1)).TotalMilliseconds;
        void InitPhone()
        {
            if(testing)return;
            try
            {
                string config=Path.Combine(project,"Phone","connection.json");if(!File.Exists(config))return;
                phoneConfig=JsonUtility.FromJson<PhoneConfig>(File.ReadAllText(config));
                if(phoneConfig.local!="http://127.0.0.1:8793/poll")throw new InvalidDataException("手机桥接地址不正确");
                phoneLabels=Array.ConvertAll(phoneConfig.urls,u=>u.network);ChangeEndpoint(0);StartCoroutine(PollPhone());
            }catch(Exception e){phoneError=e.Message;Debug.LogException(e);}
        }
        void ChangeEndpoint(int i)
        {
            if(nativePhoneMode){NativePairing(i);return;}
            if(phoneConfig==null||i<0||i>=phoneConfig.urls.Length)return;endpointIndex=i;phoneUrl=phoneConfig.urls[i].url;
            if(phoneQR)Destroy(phoneQR);phoneQR=PairingQr.MakeTexture(phoneUrl);
        }
        IEnumerator PollPhone()
        {
            while(true)
            {
                var payload=new PhoneState{phase=phase,song=selected?.title??"选择一首歌",songId=selected?.id,feedback=Time.unscaledTime<feedbackUntil?feedback:"",
                    score=judge?.FinalPercent??0,time=Position,run=run,practice=practice,difficulty=level,loading=loading,updated=Epoch,calibrationRevision=calibrationRevision,
                    bodyWeightKg=settings.bodyWeightKg,calorieEffort=settings.calorieEffort,weightConfirmed=settings.weightConfirmed,sensitivity=settings.sensitivity,phoneMode=phoneMode&&!nativePhoneMode,
                    controller=!phoneMode?"trackpad":nativePhoneMode?"android_udp":"iphone_safari",nativeIp=nativePhoneMode&&nativeEndpoints.Length>0?nativeEndpoints[endpointIndex].Address.ToString():"",
                    nativePin=nativePhoneMode?nativeServer?.Pin:"",nativeReady=nativePhoneMode&&phoneReady,nativeTestStage=nativeTestStage,
                    activityKcal=energy?.ActiveKcal??0,totalKcal=energy?.TotalKcal??0,activeSeconds=energy?.ActiveSeconds??0};
                payload.avatarColor=settings.avatarColor;
                payload.inputCount=phoneInputCount;payload.inputMessage=phoneInputMessage;payload.inputX=phoneInputX;payload.inputY=phoneInputY;payload.inputAgeMs=phoneInputAgeMs;
                using(var req=new UnityWebRequest(phoneConfig.local,"POST"))
                {
                    req.uploadHandler=new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(payload)));req.downloadHandler=new DownloadHandlerBuffer();
                    req.SetRequestHeader("Content-Type","application/json");req.SetRequestHeader("X-Pair-Token",phoneConfig.token);req.timeout=2;
                    yield return req.SendWebRequest();
                    if(req.result==UnityWebRequest.Result.Success)
                    {
                        PhoneReply reply=null;try{reply=JsonUtility.FromJson<PhoneReply>(req.downloadHandler.text);}catch(Exception e){phoneError=e.Message;}
                        if(reply!=null)
                        {
                            browserConnected=reply.connected;browserReady=reply.ready;
                            if(!nativePhoneMode){phoneConnected=browserConnected;phoneReady=browserReady;phoneLastReply=Epoch;phoneError="";}
                            if(phoneMode&&!nativePhoneMode&&reply.events!=null)foreach(var item in reply.events)HandlePhone(item);
                        }
                    }
                    else{browserConnected=browserReady=false;if(!nativePhoneMode){phoneConnected=false;phoneReady=false;phoneError="连接服务未运行，请重开 iPhone 启动器。";}}
                }
                yield return new WaitForSecondsRealtime(.025f);
            }
        }
        void HandlePhone(PhoneEvent item)
        {
            if(item.kind=="gesture")
            {
                phoneInputCount++;phoneInputX=item.x;phoneInputY=item.y;phoneInputAgeMs=Epoch-item.at;
                if(!phoneMode||nativePhoneMode){phoneInputMessage="已收到，当前未选择iPhone控制器";return;}
                if(item.run!=run){phoneInputMessage="已收到，局状态刚变化，请再挥一次";return;}
                if(phoneInputAgeMs< -100||phoneInputAgeMs>450){phoneInputMessage="已收到，输入时钟或网络延迟超出范围";return;}
                if(!phoneConnected||!phoneReady){phoneInputMessage="已收到，手机动作数据暂不可用，请重新校准";return;}
                if(Time.unscaledTime<acceptAfter){phoneInputMessage="已收到，刚进入或恢复，请再挥一次";return;}
                float age=Mathf.Max(0,(float)(phoneInputAgeMs/1000));float at=Mathf.Max(0,Position-age);
                int beforeScore=judge?.Score??0,beforePractice=practice;string beforePhase=phase;
                Submit(at,item.x,item.y,item.strength);
                if(beforePhase=="Tutorial")phoneInputMessage=practice>beforePractice?"电脑已收到：练习方向通过":"电脑已收到：请按练习箭头方向挥动";
                else if(beforePhase=="Playing")phoneInputMessage=(judge?.Score??0)>beforeScore?"电脑已收到：命中得分":"电脑已收到：未在音符判定时机或方向内命中";
                else phoneInputMessage="电脑已收到：当前未在跟跳计分阶段";
                return;
            }
            if(!phoneMode||item.run!=run||Epoch-item.at>600||Epoch-item.at< -100)return;
            string command=item.command??item.kind;
            if(command.StartsWith("avatar:")){SetAvatarColor(command.Substring(7));return;}
            if(command.StartsWith("weight:")||command.StartsWith("effort:"))
            {
                if(phase is "Browse" or "Result")
                {int colon=command.IndexOf(':');if(int.TryParse(command.Substring(colon+1),out int value))ChangeSetting(command.StartsWith("weight:")?"BodyWeightKg":"CalorieEffort",value);}return;
            }
            if(command.StartsWith("song:"))
            {
                if(phase is "Browse" or "Result"){if(phase=="Result")ExitRound();int i=Array.FindIndex(catalog.tracks,s=>s.id==command.Substring(5));if(i>=0)SelectSong(i);}return;
            }
            if(command.StartsWith("difficulty:"))
            {if(phase is "Browse" or "Result"){if(phase=="Result")ExitRound();if(int.TryParse(command.Substring(11),out int d))ChangeLevel(d);}return;}
            switch(command)
            {
                case "start":if(phase=="Browse"&&Ready)StartRound(false);break;
                case "restart":if(phase is "Paused" or "Result")StartRound(true);break;
                case "pause":PauseRound("手机暂停");break;
                case "resume":ResumeRound();break;
                case "exit":ExitRound();view.Navigate("SelectSong");break;
            }
        }
    }
}
