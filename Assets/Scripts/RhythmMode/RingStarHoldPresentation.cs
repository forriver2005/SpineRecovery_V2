using System.Collections.Generic;
using UnityEngine;

/// <summary>Two notes per recorded lift, driven by the existing prescription clock and HIT geometry.</summary>
[DefaultExecutionOrder(400)]
public sealed class RingStarHoldPresentation : MonoBehaviour
{
    public HipThrustTaikoController transport;
    public RecordedActionHoldScoring scoring;
    public RhythmRingLayout paths;
    public Transform noteRoot;
    public Sprite[] notes=new Sprite[4];
    public Sprite sparkle;
    public Material spriteMaterial;
    public SpriteRenderer[] flashes=new SpriteRenderer[4];
    public Transform spin;
    [Min(.001f)]public float tailUnitsPerSecond=.025f;
    public float designJudgementRadius=1.43f;
    public float entrySeconds=.4f;
    public float entryOffset=.16f;
    public IReadOnlyList<RingStarHoldNote> ActiveNotes=>active;
    readonly List<RingStarHoldNote> active=new List<RingStarHoldNote>();
    HipThrustHold30Timeline timeline;
    int next;

    void Start()
    {
        // The existing transport still owns music, haptics, dose and settlement.
        // Its old UI puff belongs to the replaced three-phase artwork.
        foreach(var p in FindObjectsOfType<HipThrustHitParticles>(true))
            if(p.gameObject.scene==gameObject.scene)p.enabled=false;
    }
    void LateUpdate()=>Render();
    public void Render()
    {
        if(!transport.IsRunning||transport.Hold30Timeline==null){Clear();timeline=null;return;}
        if(timeline!=transport.Hold30Timeline){Clear();timeline=transport.Hold30Timeline;next=0;}
        double clock=transport.Elapsed;
        for(int i=active.Count-1;i>=0;i--)
            if(clock>=active[i].HoldEnd){Remove(active[i]);active.RemoveAt(i);}
        while(next<timeline.Repetitions.Length&&clock>=timeline.Repetitions[next].start)
        {
            var rep=timeline.Repetitions[next++];
            if(clock>=rep.lower)continue;
            Spawn(scoring.firstTargets[rep.cycle%scoring.firstTargets.Length],rep);
            if (scoring.secondTargets[rep.cycle%scoring.secondTargets.Length] != scoring.firstTargets[rep.cycle%scoring.firstTargets.Length])
                Spawn(scoring.secondTargets[rep.cycle%scoring.secondTargets.Length],rep);
        }
        foreach(var f in flashes)if(f!=null)f.color=new Color(1,1,1,0);
        bool live=!transport.IsPaused&&transport.RuleScoring.InputFresh;
        foreach(var note in active)
        {
            bool hit=live&&scoring.TryLimbHit(note.Target,out _);
            note.Render(clock,hit);
            if(note.Highlighted&&flashes[(int)note.Target]!=null)flashes[(int)note.Target].color=Color.white;
        }
        if(spin!=null)spin.localRotation=Quaternion.Euler(0,0,(float)(-clock*9));
    }
    void Spawn(RhythmBodyTarget target,HipThrustHold30Timeline.Repetition rep)
    {
        paths.GetRandomPath(target,out var start,out var hit);
        float scale=designJudgementRadius/paths.JudgementRadius;
        var host=new GameObject("Hold note "+target);host.layer=noteRoot.gameObject.layer;host.transform.SetParent(noteRoot,false);
        var note=host.AddComponent<RingStarHoldNote>();
        note.Initialize(target,notes[(int)target],sparkle,spriteMaterial,start*scale,hit*scale,rep.start,rep.top,rep.lower,tailUnitsPerSecond,entrySeconds,entryOffset*scale);
        active.Add(note);
    }
    void Clear()
    {
        foreach(var note in active)if(note!=null)Remove(note);
        active.Clear();next=0;
        foreach(var f in flashes)if(f!=null)f.color=new Color(1,1,1,0);
    }
    void Remove(RingStarHoldNote note){note.gameObject.SetActive(false);Destroy(note.gameObject);}
    void OnDisable(){Clear();timeline=null;}
}
