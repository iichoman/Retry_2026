using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Kind = BreakableLayout.Kind;
using Piece = CollapseGeometry.Piece;

// The server opens a clear route immediately. All motion below is cosmetic,
// deterministic and local to the map. No fragments enter the physics broadphase.
public sealed class CollapseEffects : MonoBehaviour
{
    const int MaxBursts=5;
    const float Lifetime=2.95f;
    static readonly int Age=Shader.PropertyToID("_FxAge"),Burst=Shader.PropertyToID("_Burst"),Origin=Shader.PropertyToID("_Origin");
    static readonly int FaceNormal=Shader.PropertyToID("_FaceNormal");
    internal bool Preview { get; private set; }
    Material surface,dust;
    Mesh clouds;
    BreakableLayout layout;
    DungeonMasonryResources owner;
    bool ice;
    readonly List<Effect> pool=new(MaxBursts);
    readonly Dictionary<(Kind,bool),Mesh> rubble=new();
    AudioClip[] clips;
    Effect last;

    sealed class Effect
    {
        internal Transform root;
        internal readonly Transform[] chunks=new Transform[12];
        internal readonly MaterialPropertyBlock properties=new();
        internal MeshRenderer chips,dust;
        internal AudioSource audio;
        internal Piece[] pattern;
        internal float started,impulse;
        internal bool final,drop,column;
        internal Vector3 strike,push;
        internal uint seed;

        internal void Sample(float age)
        {
            if(age>=Lifetime||(!final&&age>1.26f))
            {
                root.gameObject.SetActive(false);
                return;
            }
            properties.SetFloat(Age,age);
            chips.SetPropertyBlock(properties);
            dust.SetPropertyBlock(properties);
            if(!final)return;
            for(int i=0;i<pattern.Length;i++)
            {
                var part=pattern[i];
                var t=chunks[i];
                float style=(DungeonSetDressing.Hash((int)seed,i,19)&1023)/1023f;
                Vector3 p=part.center;
                float y=Mathf.Max(0,p.y-.28f);
                float delay=drop?.012f*(8-Mathf.Min(y,8)):
                    column?Mathf.Min(.235f,.032f*y):Mathf.Min(.15f,(p-strike).magnitude*.034f);
                float dt=Mathf.Max(0,age-.028f-delay);
                // Adjacent drums start leaning as a unit, then separate under gravity.
                float sign=column?(i%2==0?1:-1):Mathf.Sign(p.x-strike.x+.04f);
                var radial=new Vector3(p.x-strike.x,0,p.z-strike.z);
                if(radial.sqrMagnitude<.03f)radial=Vector3.right*sign;
                radial.Normalize();
                var drift=column?new Vector3(push.z,0,-push.x)*sign:radial;
                if(drift.sqrMagnitude<.01f)drift=Vector3.right*sign;
                var lateral=Vector3.ProjectOnPlane(push,Vector3.up);
                Vector3 v=(lateral*(column?.9f+y*.26f:.94f)+drift*(1.03f+style*1.42f))*impulse;
                if(drop)v=radial*(2.34f+1.65f*style);
                // A downward strike crushes the stack first. Side hits send it away from the attacker.
                float lift=drop?-3.5f:column?.34f+.49f*style:.64f+style*1.39f;
                float gravity=drop?22f:16.7f;
                float support=part.half.y;
                float startHeight=Mathf.Max(.01f,p.y-support);
                float impact=(lift+Mathf.Sqrt(lift*lift+2*gravity*startHeight))/gravity;
                float groundTime=Mathf.Max(0,dt-impact);
                float fly=Mathf.Min(dt,impact);
                float angleTime=fly+(.20f-.20f*Mathf.Exp(-groundTime*5));
                Vector3 axis=Vector3.Cross(Vector3.up,v.normalized)+new Vector3(.16f*sign,.19f-.41f*style,.09f);
                var spin=Quaternion.AngleAxis((column?63+style*61:93+style*153)*angleTime,axis.normalized);
                float decay=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.055f,.57f+style*.27f,groundTime));
                float scale=1-.59f*decay;
                // Approximate support of the rotated bounds. The second bounce dissipates rapidly.
                var n=Quaternion.Inverse(spin)*Vector3.up;
                float baseY=(Mathf.Abs(n.x)*part.half.x+Mathf.Abs(n.y)*part.half.y+Mathf.Abs(n.z)*part.half.z)*scale;
                float bounce=Mathf.Min(2.6f,(impact*gravity-lift)*.22f);
                float hop=Mathf.Max(0,bounce*groundTime-gravity*.5f*groundTime*groundTime);
                float fall=p.y+lift*fly-.5f*gravity*fly*fly;
                p.y=Mathf.Max(baseY,fall*(1-decay))+hop-decay*(baseY*2+.17f);
                p+=v*(fly+.24f*(1-Mathf.Exp(-groundTime*4.1f)));
                t.SetLocalPositionAndRotation(p,spin);
                t.localScale=Vector3.one*scale;
                if(t.gameObject.activeSelf!=(decay<.999f))t.gameObject.SetActive(decay<.999f);
            }
        }
    }

    internal static CollapseEffects Install(Transform parent,DungeonMasonryResources owner,BreakableLayout layout,Material surface,bool ice)
    {
        var go=new GameObject("Collapse effects"){layer=parent.gameObject.layer};
        go.transform.SetParent(parent,false);
        var fx=go.AddComponent<CollapseEffects>();
        fx.layout=layout;fx.owner=owner;fx.ice=ice;fx.surface=surface;
        fx.dust=new Material(Resources.Load<Shader>("CollapseDust")){name="Suspended powder"};
        fx.dust.SetColor("_Tint",surface.HasProperty("_Volcanic")&&surface.GetFloat("_Volcanic")>.5f?new Color(.51f,.41f,.38f,.71f):ice?new Color(.72f,.88f,1,.60f):new Color(.96f,.68f,.41f,.88f));
        owner.Own(fx.dust);
        fx.clouds=Clouds();owner.Own(fx.clouds);
        if(CollapseAudio.Enabled&&Application.isPlaying)
        {
            fx.clips=new AudioClip[3];
            for(int i=0;i<fx.clips.Length;i++)fx.clips[i]=CollapseAudio.Synthesize(ice,i);
        }
        fx.enabled=false;
        return fx;
    }

    Effect Acquire(bool final)
    {
        Effect e=null;
        foreach(var item in pool)if(!item.root.gameObject.activeSelf){e=item;break;}
        if(e==null&&pool.Count>=MaxBursts)
        {
            foreach(var item in pool)
                if((final||!item.final)&&(e==null||item.started<e.started))e=item;
            if(e==null)return null; // Never evict a major collapse for a minor chip.
        }
        if(e==null)
        {
            var root=new GameObject("Fracture burst");
            root.transform.SetParent(transform,false);
            e=new Effect{root=root.transform};
            e.chips=BreakableStructure.Draw(e.root,layout.fragments,layout.fissureMaterial);
            e.dust=BreakableStructure.Draw(e.root,clouds,dust);
            e.chips.shadowCastingMode=e.dust.shadowCastingMode=ShadowCastingMode.Off;
            if(clips!=null)
            {
                e.audio=root.AddComponent<AudioSource>();
                e.audio.playOnAwake=false;e.audio.spatialBlend=1;e.audio.dopplerLevel=0;
                e.audio.minDistance=3;e.audio.maxDistance=34;
                e.audio.rolloffMode=AudioRolloffMode.Linear;
            }
            pool.Add(e);
        }
        e.root.gameObject.SetActive(true);
        return e;
    }

    internal void Play(BreakableStructure source,Piece[] pieces,Kind kind,Vector3 point,Vector3 normal,
        Vector3 direction,TerrainImpact blow,bool final)
    {
        var e=Acquire(final);
        if(e==null)return;
        e.started=Time.time;e.final=final;e.column=kind==Kind.Column;e.drop=blow.Drop;
        e.seed=DungeonSetDressing.Hash(917,source.Anchor.x,source.Anchor.z);
        e.root.SetPositionAndRotation(source.transform.position,source.transform.rotation);
        e.strike=point;e.pattern=pieces;
        e.push=direction.normalized;e.impulse=blow.Heavy?1.24f:1;
        var spray=final?direction*e.impulse:normal*1.22f;
        e.properties.SetVector(Burst,new Vector4(spray.x,spray.y,spray.z,final?1:0));
        e.properties.SetVector(Origin,point);
        e.properties.SetVector(FaceNormal,normal);
        for(int i=0;i<e.chunks.Length;i++)
        {
            bool visible=final&&i<pieces.Length;
            if(visible)
            {
                if(!e.chunks[i])
                {
                    var draw=BreakableStructure.Draw(e.root,pieces[i].mesh,surface);
                    draw.shadowCastingMode=ShadowCastingMode.TwoSided;
                    e.chunks[i]=draw.transform;
                }
                else e.chunks[i].GetComponent<MeshFilter>().sharedMesh=pieces[i].mesh;
            }
            if(e.chunks[i])e.chunks[i].gameObject.SetActive(visible);
        }
        if(e.audio)
        {
            e.audio.Stop();
            e.audio.clip=clips[final?2:source.Hits>1?1:0];
            e.audio.pitch=.93f+(e.seed%15)*.01f-(blow.Heavy?.11f:0);
            e.audio.volume=final?.82f:.49f;e.audio.Play();
        }
        last=e;e.Sample(0);
        enabled=Application.isPlaying;
    }

    internal void LeaveRubble(Transform anchor,Kind kind,Vector3 extent)
    {
        var key=(kind,extent.z>extent.x);
        if(!rubble.TryGetValue(key,out var mesh))
        {
            var r=new System.Random(311+(int)kind);
            float Roll()=>(float)r.NextDouble();
            var snow=new CaveMesher.Drawing();
            var sand=new DesertDrawing();
            for(int i=0;i<25;i++)
            {
                int side=(i&1)==0?-1:1;
                float angle=Roll()*6.28318f;
                var p=new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle))*(.75f+.63f*Roll());
                if(kind==Kind.Seal)p=new Vector3(side*(1.04f+.44f*Roll()),0,Roll()*2.43f-1.33f);
                if(kind==Kind.Relief)
                {
                    p=new Vector3(side*(1.76f+Roll()*1.12f),0,Roll()*2.43f-1.33f);
                    if(extent.z>extent.x)p=new Vector3(p.z,0,p.x);
                }
                float w=.079f+Roll()*.258f,h=w*(.32f+Roll()*.78f);
                if(ice)
                {
                    var tip=p+new Vector3(.08f*side,h*1.56f,-.067f);
                    for(int j=0;j<5;j++)
                    {
                        Vector3 V(int n)=>p+new Vector3(Mathf.Cos(n*1.256637f)*w,-.052f,Mathf.Sin(n*1.256637f)*w);
                        var a=V(j);var b=V(j+1);
                        snow.Tri(a,b,tip,a+b-p*2+Vector3.up*.58f,i%3==0?1:.5f,.045f);
                    }
                }
                else if(i%6==0)
                    sand.Block(p+Vector3.up*h*.24f,new Vector3(w*2,h,w*1.35f),i%4==0?DesertDrawing.Jade:DesertDrawing.Honey,.036f,angle,.21f);
                else DesertRuins.Outcrop(sand,p,Vector3.right*w,Vector3.forward*w*.79f,h,(uint)r.Next());
            }
            mesh=ice?snow.Build("Broken ice",true):sand.Finish("Temple rubble");
            owner.Own(mesh);rubble.Add(key,mesh);
        }
        var debris=BreakableStructure.Draw(transform,mesh,surface);
        debris.transform.SetPositionAndRotation(anchor.position,anchor.rotation);
    }

    static Mesh Clouds()
    {
        var v=new List<Vector3>();var seeds=new List<Vector4>();var tris=new List<int>();
        var r=new System.Random(2003);
        for(int i=0;i<22;i++)
        {
            var data=new Vector4(i*2.39996f,(float)r.NextDouble(),i/22f,(float)r.NextDouble());
            int start=v.Count;
            for(int j=0;j<4;j++){v.Add(new Vector3(j<2?-1:1,j==0||j==3?-1:1,0));seeds.Add(data);}
            foreach(int t in new[]{0,1,2,2,3,0})tris.Add(start+t);
        }
        var mesh=new Mesh{name="Stone dust"};
        mesh.SetVertices(v);mesh.SetUVs(0,seeds);mesh.SetTriangles(tris,0);
        mesh.bounds=new Bounds(Vector3.up*2,new Vector3(15,12,15));return mesh;
    }
    void Update()
    {
        bool any=false;
        foreach(var e in pool)if(e.root.gameObject.activeSelf){e.Sample(Time.time-e.started);any=true;}
        enabled=any;
    }
    void OnDestroy()
    {
        if(clips==null)return;
        foreach(var clip in clips)if(clip)Destroy(clip);
    }
#if UNITY_EDITOR
    public static float[] PreviewSound(bool ice,int stage)
    {
        if(!CollapseAudio.Enabled)return System.Array.Empty<float>();
        var clip=CollapseAudio.Synthesize(ice,stage);
        float[] samples=new float[clip.samples];
        clip.GetData(samples,0);
        DestroyImmediate(clip);
        return samples;
    }
    public void BeginPreview(){if(!Application.isPlaying)Preview=true;}
    public void SamplePreview(float age)
    {
        if(!Preview)return;
        foreach(var e in pool)if(e!=last)e.root.gameObject.SetActive(false);
        last?.Sample(age);
    }
#endif
}
