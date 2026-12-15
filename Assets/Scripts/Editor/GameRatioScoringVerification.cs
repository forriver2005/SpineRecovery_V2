using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class GameRatioScoringVerification
{
    static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
    public static void Run()
    {
        Pure();CalibrationGeometry();ScoreDeliveryVerification.Run();
    }
    public static void CalibrationGeometry()
    {
        UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/Scenes/BridgeWave_StandardFollow.unity");
        var ui=UnityEngine.Object.FindObjectOfType<BridgeWave.BridgeWaveFollowController>(true);
        var patient=ui.input.patient;var timeline=ui.game.standardTrack.source;
        patient.runtimeAnimatorController=AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>("Assets/Movements/Recorded20261018/HipThrust_Recorded.controller");
        patient.enabled=true;patient.Rebind();patient.Update(0);
        patient.Play("hipthrust_routine",0,timeline.cycles[0].liftStartFrame/timeline.sourceClip.frameRate/timeline.sourceClip.length);patient.Update(0);
        Check(SupineGameCalibration.IsLying(patient),"Recorded flat supine rest rejected");
        var root=patient.transform.parent;
        if(root==null){root=new GameObject("Calibration presentation fixture").transform;patient.transform.SetParent(root,true);}
        var saved=root.rotation;
        root.rotation=Quaternion.AngleAxis(65,Vector3.forward)*saved;
        Check(SupineGameCalibration.IsLying(patient),"Presentation tilt changed lying calibration");
        var hips=patient.GetBoneTransform(HumanBodyBones.Hips);var chest=patient.GetBoneTransform(HumanBodyBones.Chest);
        chest.position=hips.position+root.up*.4f;
        Check(!SupineGameCalibration.IsLying(patient),"Upright torso passed lying calibration");
        root.rotation=saved;
        File.WriteAllText("output/game-ratio/calibration.txt","PASS recorded supine rest and 65-degree presentation tilt; upright torso rejected. Five-IMU model admission tested separately.\n");
    }
    public static void Pure()
    {
        Directory.CreateDirectory("output/game-ratio");
        int[] expected={40,62,75,88,100};
        for(int n=0;n<=4;n++) foreach(int fps in new[]{30,60,120})
        {
            var hit=new FinalTrainingScore();hit.Reset(FinalTrainingScore.Mode.Repetition,new[]{new FinalTrainingScore.Plan(4,2,1,1)});
            hit.ExpectHits(4);hit.ObserveCoverage(0,4,true);
            for(int i=0;i<4;i++)hit.RecordHit(i<n);
            hit.RecordHit(true);int emitted=0;hit.Settled+=_=>emitted++;hit.Finish();hit.Finish();
            Check(hit.Score==expected[n]&&hit.SuccessfulHits==n&&emitted==1,"HIT ratio/duplicate failure");
            var hold=new FinalTrainingScore();hold.Reset(FinalTrainingScore.Mode.TimedHold,new[]{new FinalTrainingScore.Plan(4,4,0,0)});
            for(int i=0;i<4*fps;i++){hold.ObserveCoverage(0,1d/fps,true);hold.ObserveHold(0,1d/fps,true,i<n*fps);}
            hold.Finish();Check(hold.Score==expected[n]&&hold.CanPublish,"Hold ratio failure");
            var frozen=new FinalTrainingResult(hold,"test","attempt");
            Check(frozen.Score==hold.Score&&frozen.ToDoctorModeJson().Contains("\"score\":"+expected[n]),"Frozen export differs");
        }
        Check(FinalTrainingScore.MapRatio(.001)==60&&FinalTrainingScore.MapRatio(0)==40,"Any-HIT floor or zero-HIT base incorrect");
        PrescriptionScoreVerification.Run();
        foreach(int fps in new[]{30,60,120})
        {
            var track=ScriptableObject.CreateInstance<BridgeWave.BridgeWaveTrack>();
            track.cycles=new[]{new BridgeWave.BridgeWaveTrack.Cycle{liftSeconds=1,holdSeconds=2,lowerSeconds=1}};
            var wave=new BridgeWave.BridgeWaveSession(track,2,.2f);
            int callbacks=0;wave.HitJudged+=_=>callbacks++;
            while(!wave.Finished)
            {
                float next=Mathf.Min(track.Duration(2),wave.Elapsed+1f/fps);
                wave.Advance(1f/fps,track.Evaluate(next,2).level,true);
            }
            Check(wave.Hits==wave.ExpectedHits&&callbacks==wave.ExpectedHits,"Curve HIT denominator/frame rate mismatch "+fps);
            UnityEngine.Object.DestroyImmediate(track);
        }
        File.WriteAllText("output/game-ratio/pure.txt","PASS 0/25/50/75/100 percent -> 40/62/75/88/100 at 30/60/120 FPS; immutable snapshots; duplicate finish; weighted sets; deterministic curve HIT opportunities.\n");
        Debug.Log("GAME_RATIO_PURE_PASS");
    }
}
