using System;
using System.Collections.Concurrent;
using System.Linq;
using PulseLink.Core;
using UnityEngine;

namespace PulseLink.UnityRuntime
{
    public sealed partial class DanceGame
    {
        SensorServer nativeServer;
        readonly ConcurrentQueue<SensorFrame> nativeFrames=new ConcurrentQueue<SensorFrame>();
        readonly NativeHandInput nativeInput=new NativeHandInput();
        PairingQr.Endpoint[] nativeEndpoints=Array.Empty<PairingQr.Endpoint>();
        bool nativePhoneMode,nativeWasConnected,nativeVerification;
        int nativeRevision=-1;double nativeLastSample=-10,nativeAcceptAfter;string nativeError="",nativeDevice="",nativeTestStage="";
        void SelectController(bool native)
        {
            if(phase is "Playing" or "Countdown" or "Tutorial")PauseRound("已切换控制器，请完成校准后继续。");
            run++;phoneMode=true;nativePhoneMode=native;swipe.Reset();
            while(nativeFrames.TryDequeue(out _)){}
            if(native)
            {
                try
                {
                    if(nativeServer==null){nativeServer=new SensorServer();nativeServer.FrameReceived+=f=>{if(nativePhoneMode&&nativeFrames.Count<300)nativeFrames.Enqueue(f);};}
                    nativeServer.ReleaseRound();nativeInput.Reset();nativeLastSample=-10;nativeRevision=-1;nativeDevice="";nativeWasConnected=false;nativeError="";
                    nativeEndpoints=PairingQr.LocalEndpoints();phoneLabels=nativeEndpoints.Select(e=>e.Label).ToArray();ChangeEndpoint(0);
                }
                catch(Exception e){nativeError="Android 连接端口 UDP19740 不可用，请关闭占用该端口的原游戏后重试。";notice=nativeError;Debug.LogWarning(e.Message);}
                phoneConnected=false;phoneReady=false;
            }
            else
            {
                nativeServer?.ReleaseRound();phoneLabels=phoneConfig==null?Array.Empty<string>():Array.ConvertAll(phoneConfig.urls,u=>u.network);
                ChangeEndpoint(0);phoneConnected=browserConnected;phoneReady=browserReady;
            }
            Show("ConnectionPanel");
        }
        void UpdateNative()
        {
            if(!nativePhoneMode||nativeServer==null)return;
            double now=SensorServer.Now;var status=nativeServer.Snapshot(PlayerSlot.One);
            if(status.Connected!=nativeWasConnected||status.Revision!=nativeRevision||status.DeviceId!=nativeDevice)
            {
                nativeInput.Reset();nativeLastSample=-10;nativeWasConnected=status.Connected;nativeRevision=status.Revision;nativeDevice=status.DeviceId;
                while(nativeFrames.TryDequeue(out _)){}
            }
            nativeInput.Sensitivity=settings.sensitivity/100d;
            if(nativeInput.Calibrated&&now-nativeLastSample>.5)nativeInput.Reset();
            while(nativeFrames.TryDequeue(out var f))
            {
                if(f.Player!=PlayerSlot.One||f.ConnectionRevision!=status.Revision||now-f.ServerTime>.5||now-f.ServerTime<-.1)continue;
                nativeLastSample=f.ServerTime;
                if(nativeInput.Feed(f,out var gesture)&&gesture.Time>=nativeAcceptAfter&&Time.unscaledTime>=acceptAfter&&phase is "Tutorial" or "Playing")
                    Submit(Mathf.Max(0,Position-(float)Math.Max(0,now-gesture.Time)),(float)gesture.X,(float)gesture.Y,(float)gesture.Strength);
            }
            phoneConnected=status.Connected;phoneReady=status.Connected&&nativeInput.Calibrated&&now-nativeLastSample<.5;
            if(status.Connected)phoneLastReply=Epoch;
            phoneError=nativeError;
        }
        void NativePairing(int index)
        {
            if(nativeEndpoints.Length==0){phoneUrl="没有可用的 IPv4 网络";return;}
            index=Mathf.Clamp(index,0,nativeEndpoints.Length-1);endpointIndex=index;
            string ip=nativeEndpoints[index].Address.ToString();phoneUrl=ip+" · UDP 19740";
            if(phoneQR)Destroy(phoneQR);
            // The original 1.1 APK is manual-pairing. QR opens the local APK download page.
            string url=phoneConfig==null?null:$"http://{ip}:8792/?token={phoneConfig.token}&mode=android";
            phoneQR=url==null?null:PairingQr.MakeTexture(url);
        }
    }
}
