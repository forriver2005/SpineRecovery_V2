using UnityEngine;

/// <summary>Deforms the delivered note's tail while retaining its original head size and UVs.</summary>
public sealed class RingStarHoldNote : MonoBehaviour
{
    public RhythmBodyTarget Target { get; private set; }
    public float TailLength { get; private set; }
    public bool Highlighted { get; private set; }
    public int ParticleCount => particles!=null?particles.particleCount:0;
    public Vector3 Spawn { get; private set; }
    public Vector3 Hit { get; private set; }
    public double HoldStart { get; private set; }
    public double HoldEnd { get; private set; }
    double start;
    Vector3 entry,entryVelocity;
    float entrySeconds;
    float unitsPerSecond,headRadius;
    Vector2[] original;
    Vector3[] vertices;
    Color[] colors;
    Mesh mesh;
    Material material;
    ParticleSystem particles;
    Material particleMaterial;
    const int Grid=30;

    public void Initialize(RhythmBodyTarget target,Sprite sprite,Sprite sparkle,Material shaderMaterial,
        Vector3 spawn,Vector3 hit,double approachStart,double holdStart,double holdEnd,float speed,float entryDuration,float entryOffset)
    {
        Target=target;Spawn=spawn;Hit=hit;start=approachStart;HoldStart=holdStart;HoldEnd=holdEnd;unitsPerSecond=speed;
        var direction=(spawn-hit).normalized;
        entry=hit+direction*entryOffset;entrySeconds=entryDuration;entryVelocity=entryDuration>0?(hit-entry)/entryDuration:Vector3.zero;
        transform.localRotation=Quaternion.Euler(0,0,Mathf.Atan2(direction.y,direction.x)*Mathf.Rad2Deg);
        // The supplied four PNGs are reflections of one note. Align their outward
        // tail with +X; all later length changes leave the round musical head intact.
        bool left=target==RhythmBodyTarget.LeftHand||target==RhythmBodyTarget.LeftFoot;
        bool upper=target==RhythmBodyTarget.LeftHand||target==RhythmBodyTarget.RightHand;
        Vector2 head=new Vector2(left?.84f:.16f,upper?.23f:.77f);
        Vector2 axis=new Vector2(left?-1:1,upper?1:-1).normalized;
        Vector2 cross=new Vector2(-axis.y,axis.x);
        float scale=.44f;headRadius=.38f*scale;
        original=new Vector2[(Grid+1)*(Grid+1)];vertices=new Vector3[original.Length];colors=new Color[original.Length];
        var uv=new Vector2[original.Length];var indices=new int[Grid*Grid*6];
        for(int y=0;y<=Grid;y++)for(int x=0;x<=Grid;x++)
        {
            int i=y*(Grid+1)+x;Vector2 t=new Vector2(x/(float)Grid,y/(float)Grid);
            Vector2 p=Vector2.Scale(t-head,sprite.rect.size)/sprite.pixelsPerUnit*scale;
            original[i]=new Vector2(Vector2.Dot(p,axis),Vector2.Dot(p,cross));
            uv[i]=new Vector2((sprite.rect.x+t.x*sprite.rect.width)/sprite.texture.width,(sprite.rect.y+t.y*sprite.rect.height)/sprite.texture.height);
            if(x<Grid&&y<Grid){int k=(y*Grid+x)*6;indices[k]=i;indices[k+1]=i+Grid+1;indices[k+2]=i+1;indices[k+3]=i+1;indices[k+4]=i+Grid+1;indices[k+5]=i+Grid+2;}
        }
        mesh=new Mesh{name="RingStar variable hold tail"};mesh.MarkDynamic();mesh.vertices=vertices;mesh.uv=uv;mesh.triangles=indices;
        gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
        var renderer=gameObject.AddComponent<MeshRenderer>();material=new Material(shaderMaterial){mainTexture=sprite.texture};renderer.sharedMaterial=material;renderer.sortingOrder=35;
        var fx=new GameObject("HIT tail particles");fx.layer=gameObject.layer;fx.transform.SetParent(transform,false);
        particles=fx.AddComponent<ParticleSystem>();particles.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
        var main=particles.main;main.playOnAwake=false;main.loop=true;main.simulationSpace=ParticleSystemSimulationSpace.Local;main.startLifetime=.35f;main.startSpeed=0;main.startSize=new ParticleSystem.MinMaxCurve(.03f,.07f);main.maxParticles=80;
        main.startColor=Color.white;
        var emission=particles.emission;emission.rateOverTime=60;
        var velocity=particles.velocityOverLifetime;velocity.enabled=true;velocity.space=ParticleSystemSimulationSpace.Local;velocity.x=new ParticleSystem.MinMaxCurve(-.15f,.15f);velocity.y=new ParticleSystem.MinMaxCurve(-.15f,.15f);
        var size=particles.sizeOverLifetime;size.enabled=true;size.size=new ParticleSystem.MinMaxCurve(1,AnimationCurve.EaseInOut(0,1,1,0));
        var shape=particles.shape;shape.shapeType=ParticleSystemShapeType.Box;shape.scale=new Vector3(1,.10f,.01f);
        particleMaterial=new Material(shaderMaterial){mainTexture=sparkle.texture};
        var pr=particles.GetComponent<ParticleSystemRenderer>();pr.sharedMaterial=particleMaterial;pr.sortingOrder=40;
        Render(approachStart,false);
    }

    public void Render(double clock,bool hit)
    {
        float u=HoldStart<=start?1:Mathf.Clamp01((float)((clock-start)/(HoldStart-start)));
        // Same stationary-start/arrival easing and radial path as the repetition notes.
        transform.localPosition=clock<HoldStart
            ?RhythmNoteView.EvaluateHermite(Spawn,Vector3.zero,entry,entryVelocity,(float)(HoldStart-start),u)
            :RhythmNoteView.EvaluateHermite(entry,entryVelocity,Hit,Vector3.zero,entrySeconds,entrySeconds>0?(float)((clock-HoldStart)/entrySeconds):1);
        double remaining=clock<HoldStart?HoldEnd-HoldStart:System.Math.Max(0,HoldEnd-clock);
        TailLength=(float)remaining*unitsPerSecond;
        Highlighted=hit&&clock>=HoldStart&&clock<HoldEnd;
        float max=0;foreach(var p in original)max=Mathf.Max(max,p.x);
        float fade=clock>=HoldEnd?0:Mathf.Clamp01((float)(clock-start)/.2f);
        for(int i=0;i<vertices.Length;i++)
        {
            var p=original[i];float t=Mathf.InverseLerp(headRadius,max,p.x);
            float x=p.x>headRadius?headRadius+t*TailLength:p.x;
            vertices[i]=new Vector3(x,p.y,0);
            float brightness=p.x>headRadius?(Highlighted?1f:.32f):.95f;
            colors[i]=new Color(brightness,brightness,brightness,fade);
        }
        mesh.vertices=vertices;mesh.colors=colors;mesh.RecalculateBounds();
        var shape=particles.shape;shape.scale=new Vector3(Mathf.Max(.001f,TailLength),.10f,.01f);shape.position=new Vector3(headRadius+TailLength*.5f,0,0);
        if(Highlighted){if(!particles.isPlaying)particles.Play();}
        else particles.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
    }
    void OnDisable(){Highlighted=false;if(particles!=null)particles.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);}
    void OnDestroy(){if(mesh!=null)Destroy(mesh);if(material!=null)Destroy(material);if(particleMaterial!=null)Destroy(particleMaterial);}
}
