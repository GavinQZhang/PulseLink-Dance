using System;
using System.Collections;
using System.IO;
using PulseLink.Core;
using UnityEngine;

namespace PulseLink.UnityRuntime
{
    public sealed partial class DanceGame
    {
        IEnumerator VerifyNative()
        {
            Directory.CreateDirectory(testOutput);var work=NativeChecks();
            while(true)
            {
                bool next=false;Exception error=null;try{next=work.MoveNext();}catch(Exception e){error=e;}
                if(error!=null){File.WriteAllText(Path.Combine(testOutput,"verification.json"),"{\"status\":\"failed\",\"error\":\""+error.Message.Replace("\"","'")+"\"}");Debug.LogException(error);Application.Quit(1);yield break;}
                if(!next)break;yield return work.Current;
            }
            Application.Quit(0);
        }
        IEnumerator NativeChecks()
        {
            var unit=new NativeHandInput();long seq=0;
            for(int i=0;i<80;i++)unit.Feed(new SensorFrame(PlayerSlot.One,seq++,1+i*.02,new Vec3(),new Vec3(),new Vec3(0,9.81,0)),out _);
            Require(unit.Calibrated,"Native static calibration");bool detected=false;NativeStroke diagonal=default;
            for(int i=0;i<8;i++)if(unit.Feed(new SensorFrame(PlayerSlot.One,seq++,2.6+i*.02,new Vec3(3,3,0),new Vec3(),new Vec3(0,9.81,0)),out var value)){detected=true;diagonal=value;}
            Require(detected&&Math.Abs(diagonal.X-Math.Sqrt(.5))<.001&&Math.Abs(diagonal.Y-Math.Sqrt(.5))<.001,"Native diagonal direction quantized");
            Require(!unit.Feed(new SensorFrame(PlayerSlot.One,seq++,2,new Vec3(4,0,0),new Vec3(),new Vec3(0,9.81,0)),out _),"Native old timestamp accepted");
            nativeTestStage="calibrating";float deadline=Time.unscaledTime+25;
            while((!phoneReady||loading)&&Time.unscaledTime<deadline)yield return null;
            Require(phoneReady&&Ready,"Native device did not calibrate");
            StartRound(false);nativeTestStage="tutorial";deadline=Time.unscaledTime+25;
            while(phase!="Playing"&&Time.unscaledTime<deadline)yield return null;
            Require(phase=="Playing","Native tutorial/countdown flow");nativeTestStage="scoring";deadline=Time.unscaledTime+25;
            while(judge.Score==0&&Time.unscaledTime<deadline)yield return null;
            Require(judge.Score>0,"Native UDP gestures did not score");Require(energy.ActiveKcal>0,"Native calorie accumulation");
            int score=judge.Score;PauseRound("Native pause verification");double calories=energy.ActiveKcal;yield return new WaitForSecondsRealtime(.25f);
            Require(phase=="Paused"&&energy.ActiveKcal==calories,"Native pause calories");ResumeRound();Require(phase=="Playing","Native resume");
            nativeTestStage="await_disconnect";deadline=Time.unscaledTime+6;
            while(phase!="Paused"&&Time.unscaledTime<deadline)yield return null;
            Require(phase=="Paused","Native data loss did not pause");
            File.WriteAllText(Path.Combine(testOutput,"verification.json"),"{\"status\":\"passed\",\"nativeProtocol\":\"UDP v1\",\"port\":19740,\"diagonalDirection\":true,\"calibration\":true,\"tutorial\":true,\"score\":"+score+",\"pauseResumeCalories\":true,\"disconnectPause\":true,\"physicalAndroid\":false}");
            nativeTestStage="complete";ExitRound();Debug.Log("NATIVE_VERIFICATION_PASSED");
        }
    }
}
