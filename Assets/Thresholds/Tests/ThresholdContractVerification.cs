using System;
using System.IO;
using System.Linq;
using UnityEngine;
using SpineRecovery.Thresholds;
using Bone = UnityEngine.HumanBodyBones;

// No scene, avatar, controller, editor window or device required.
public static class ThresholdContractVerification
{
#pragma warning disable 0649
    [Serializable] sealed class Export
    {
        public string actionKey;
        public Level[] levels;
        public Point[] measurementPoints;
    }
    [Serializable] sealed class Level { public string name, levelId; public Target[] targets, mirrorTargets; }
    [Serializable] sealed class Point { public string part, joint, endJoint; }
    [Serializable] sealed class Target { public string part; public Vector3 displacement; }
#pragma warning restore 0649
    static void Check(bool ok,string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }

    static PoseSnapshot Reference(Quaternion rotation,float size)
    {
        var pose=new PoseSnapshot();
        foreach (Bone bone in Enum.GetValues(typeof(Bone)))
            if (bone < Bone.LastBone) pose.Set(bone, Vector3.zero);
        void Put(Bone b,float x,float y) => pose.Set(b,rotation*(size*new Vector3(x,y,0)));
        Put(Bone.Neck,0,1);
        Put(Bone.Chest,0,.5f);
        Put(Bone.LeftUpperLeg,-.2f,0);
        Put(Bone.RightUpperLeg,.2f,0);
        Put(Bone.LeftLowerLeg,-.2f,-1);
        Put(Bone.RightLowerLeg,.2f,-1);
        Put(Bone.LeftFoot,-.2f,-2);
        Put(Bone.RightFoot,.2f,-2);
        return pose;
    }

    static void Exercise(ThresholdService service,Export doc)
    {
        var key=doc.actionKey;
        var profile=service.GetProfile(key);
        var a=service.CreateSession(key);
        var b=service.CreateSession(key);
        var turn=Quaternion.Euler(25,37,14);
        foreach (var size in new[] { .5f, 1.7f })
        {
            var reference=Reference(turn,size);
            Check(a.CaptureReference(reference) && b.CaptureReference(reference),key+" reference");
            a.Reset();
            Check(!a.IsReady && b.IsReady && a.Evaluate(reference,"simple",profile.Parts[0]).ErrorCode==
                ThresholdError.MissingReference,key+" session isolation");
            Check(!a.CaptureReference(new PoseSnapshot()) && !a.IsReady,key+" empty reference");
            Check(b.Evaluate(reference,"missing",profile.Parts[0]).ErrorCode==ThresholdError.UnknownLevel &&
                b.Evaluate(reference,"simple","not_a_part").ErrorCode==ThresholdError.UnknownPart &&
                b.Evaluate(new PoseSnapshot(),"simple",profile.Parts[0]).ErrorCode==ThresholdError.InvalidPose,
                key+" invalid input");
            var toAvatar=turn*Quaternion.LookRotation(Vector3.up,Vector3.right)*Quaternion.Inverse(profile.SourceBasis);
            foreach (var level in doc.levels)
            foreach (var target in level.targets.Concat(level.mirrorTargets??Array.Empty<Target>()))
            {
                string id=string.IsNullOrEmpty(level.levelId) ? level.name : level.levelId;
                var point=doc.measurementPoints.Single(p=>p.part==target.part);
                Check(profile.Measure(id,target.part,target.displacement,out var exact) && exact==1,key+" endpoint");
                foreach (var f in new[] {-1f,0f,.99f,1.01f})
                {
                    var current=Reference(turn,size);
                    void Move(string name)
                    {
                        var bone=(Bone)Enum.Parse(typeof(Bone),name);
                        reference.TryGet(bone,out var rest);
                        current.Set(bone,rest+toAvatar*(target.displacement*(3f*size*f)));
                    }
                    Move(point.joint);
                    if (!string.IsNullOrEmpty(point.endJoint)) Move(point.endJoint);
                    var result=b.Evaluate(current,id,target.part);
                    Check(result.IsValid && Mathf.Abs(result.Progress-f)<.0002f && result.IsReached==(f>=1),
                        $"{key} {id} {target.part} {f} got {result.Progress}");
                }
            }
        }
    }

    public static void Run()
    {
        var assets=Resources.LoadAll<TextAsset>(ThresholdService.ResourceFolder);
        var service=new ThresholdService(assets.Select(asset=>asset.text));
        Check(assets.Length>0 && assets.Length==service.GetActions().Count,"Registration");
        foreach(var asset in assets)
        {
            var doc=JsonUtility.FromJson<Export>(asset.text);
            Exercise(service,doc);
            Debug.Log("THRESHOLD API PASS "+doc.actionKey);
        }
        string sample=assets[0].text;
        var extra=sample.Replace(JsonUtility.FromJson<Export>(sample).actionKey,"unreleased_threshold_test");
        var isolated=new ThresholdService(assets.Select(a=>a.text).Append(extra));
        Exercise(isolated,JsonUtility.FromJson<Export>(extra));
        Check(!service.HasAction("unreleased_threshold_test"),"Leaked catalog");
        void Reject(string json)
        {
            try { new ThresholdService(new[]{sample,json}); }
            catch(InvalidDataException) { return; }
            throw new Exception("Invalid threshold accepted");
        }
        Reject(sample);
        var unsupported=extra.Replace("VectorProjection","UnknownAlgorithm");
        Reject(unsupported);
        int rejected=0;
        var runtime=new ThresholdService(new[]{sample,extra,extra,unsupported}, onRejected:_=>rejected++);
        Check(rejected==2 && runtime.GetActions().Count==1 &&
            !runtime.HasAction("unreleased_threshold_test"),"Invalid asset affected unrelated actions");
        Debug.Log("THRESHOLD API PASS independent registration, duplicate and unsupported algorithm rejection");
    }
}
