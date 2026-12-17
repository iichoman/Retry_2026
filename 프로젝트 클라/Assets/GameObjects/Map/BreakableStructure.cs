using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using Kind = BreakableLayout.Kind;
using Site = BreakableLayout.Site;

// One smooth blocker over a continuous floor. Navigation is baked on the open
// floor; only a local obstacle is carved, so no rebuild is needed on impact.
public sealed class BreakableStructure : MonoBehaviour, IDamageable
{
    DungeonGenerator_ChunkMesh dungeon;
    Site site;
    MeshRenderer veins;
    Mesh body;
    Vector3 extent;
    CollapseGeometry.Piece[] pieces;
    readonly Vector4[] scars=new Vector4[3];
    static readonly int Damage=Shader.PropertyToID("_Damage"),Impact=Shader.PropertyToID("_Impact");
    public int Hits=>site.hits;
    public int Strength=>site.Strength;
    public Vector3Int Anchor=>new(site.x,0,site.z);
    public int Type=>(int)site.kind;

    internal static MeshRenderer Draw(Transform parent,Mesh mesh,Material material)
    {
        var go=new GameObject(mesh.name){layer=parent.gameObject.layer};
        go.transform.SetParent(parent,false);
        go.AddComponent<MeshFilter>().sharedMesh=mesh;
        var renderer=go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial=material;
        go.AddComponent<NavMeshModifier>().ignoreFromBuild=true;
        return renderer;
    }

    static void Make(DungeonGenerator_ChunkMesh g,Site site,Transform parent,DungeonMasonryResources owner,
        Material surface,Mesh model,Mesh cracks,Vector3 size,Quaternion rotation,uint hash)
    {
        var layout=g.Breakables;
        if(!layout.fissureMaterial)
        {
            var mat=new Material(Resources.Load<Shader>("TerrainFracture")){name="Mineral fractures"};
            mat.SetColor("_Tint",g.IsVolcano?new Color(1f,.31f,.055f):g.IsCave?new Color(.34f,.94f,1f):new Color(1f,.69f,.24f));
            layout.fissureMaterial=mat;
            owner.Own(mat);
            layout.fragments=Fragments();
            owner.Own(layout.fragments);
            layout.effects=CollapseEffects.Install(parent,owner,layout,surface,g.IsCave);
        }
        var root=new GameObject("Fractured "+site.kind){layer=parent.gameObject.layer};
        root.transform.SetParent(parent,false);
        root.transform.localPosition=(Vector3)g.WorldOffset+site.Center;
        root.transform.localRotation=rotation;
        var view=root.AddComponent<BreakableStructure>();
        view.dungeon=g;view.site=site;site.view=view;
        view.extent=size*.5f;
        view.body=model;
        view.pieces=CollapseGeometry.Prepare(layout,site,size.y,hash,owner);
        owner.Own(model);owner.Own(cracks);
        // Keep the small, unique render mesh readable for local chips only.
        if(Application.isPlaying)cracks.UploadMeshData(true);
        Draw(root.transform,model,surface).shadowCastingMode=ShadowCastingMode.TwoSided;
        view.veins=Draw(root.transform,cracks,layout.fissureMaterial);
        view.veins.shadowCastingMode=ShadowCastingMode.Off;
        var center=Vector3.up*(size.y*.5f);
        if(g.createWallCollider)SimplePropCollider.Apply(root,center,size);
        var obstacle=root.AddComponent<NavMeshObstacle>();
        obstacle.shape=NavMeshObstacleShape.Box;
        obstacle.center=center;obstacle.size=size;
        obstacle.carving=true;obstacle.carveOnlyStationary=false;
        root.AddComponent<NavMeshModifier>().ignoreFromBuild=true;
    }

    internal static void Seal(DungeonGenerator_ChunkMesh g,Site site,Transform parent,DungeonMasonryResources owner,
        Material surface,float roof)
    {
        var m=new CaveMesher.Drawing();
        // Overlap both jambs and the ceiling. The jagged face uses the cave theme
        // itself, including the existing rock texture, lighting and ice channels.
        float Depth(float x,float y)=>1.055f+.053f*Mathf.Sin(3.2f*x+1.4f*y)+.046f*Mathf.Cos(4.8f*y-x);
        Vector3 Face(float x,float y)=>new(x,y,Depth(x,y));
        Vector3 Vertex(int i,int j)
        {
            uint h=DungeonSetDressing.Hash(g.seed^site.x,i,j);
            float x=(i-4)*.47f+((h&255)/255f-.5f)*.23f;
            float y=j*(roof-.75f)/12-.09f+(((h>>8)&255)/255f-.5f)*.18f;
            return Face(x,y);
        }
        for(int j=0;j<12;j++)for(int i=0;i<8;i++)
        {
            var a=Vertex(i,j);var b=Vertex(i+1,j);var c=Vertex(i+1,j+1);var d=Vertex(i,j+1);
            float tint=j==0?0:.5f;
            m.Quad(a,b,c,d,Vector3.forward,tint,j==0?.35f:.73f,.83f,1,.93f);
            m.Quad(a-Vector3.forward*2,b-Vector3.forward*2,c-Vector3.forward*2,d-Vector3.forward*2,Vector3.back,.5f);
            if(i==0)m.Quad(a,d,d-Vector3.forward*2,a-Vector3.forward*2,Vector3.left,.5f);
            if(i==7)m.Quad(b,c,c-Vector3.forward*2,b-Vector3.forward*2,Vector3.right,.5f);
        }
        for(int i=0;i<12;i++)
        {
            var p=Face(-1.8f+.3f*i,.1f);
            var q=Face(p.x+.3f,.1f);
            Vector3 Bank(Vector3 v)=>new(v.x,.27f+.14f*Mathf.Sin(v.x*4),v.z-.14f);
            m.Quad(Bank(p),Bank(q),q+Vector3.forward*.55f-Vector3.up*.14f,p+Vector3.forward*.55f-Vector3.up*.14f,
                   Vector3.up,0,.66f,.66f,1,1);
        }
        var rifts=new Rifts(DungeonSetDressing.Hash(g.seed,site.x,site.z));
        rifts.Pattern((x,y)=>Face(x*1.17f,y*1.21f+.16f)+Vector3.forward*.082f);
        Make(g,site,parent,owner,surface,m.Build(g.IsVolcano?"Basalt seal":"Frosted seal",true),rifts.Build(),
            new Vector3(3,roof-1,2),Quaternion.LookRotation(new Vector3(-site.dx,0,-site.dz)),
            DungeonSetDressing.Hash(g.seed,site.x,site.z));
    }

    internal static void Ruin(DungeonGenerator_ChunkMesh g,Site site,Transform parent,DungeonMasonryResources owner,
        Material surface,float height,uint hash)
    {
        var m=new DesertDrawing();
        var rifts=new Rifts(hash);
        if(site.kind==Kind.Column)
        {
            DesertRuins.Column(m,Vector3.zero,height,hash);
            for(int i=0;i<4;i++)
            {
                float turn=i*Mathf.PI*.5f;
                rifts.Pattern((x,y)=>{
                    float angle=turn+x*.86f, h=.76f+y*Mathf.Min(.88f,(height-.98f)/2.4f);
                    float radius=h<1.935f?.832f:.791f;
                    return new Vector3(Mathf.Sin(angle)*radius,h,Mathf.Cos(angle)*radius);
                });
            }
        }
        else
        {
            bool turn=site.dz>site.dx;
            DesertRuins.Relief(m,Vector3.zero,turn,hash);
            foreach(int side in new[]{-1,1})
                rifts.Pattern((x,y)=>{
                    float depth=side*(Mathf.Abs(x)<.46f&&y>1.17f?1.025f:.902f);
                    return turn?new Vector3(depth,y+.1f,x*1.46f):new Vector3(x*1.46f,y+.1f,depth);
                });
        }
        Make(g,site,parent,owner,surface,m.Finish("Worn sandstone"),rifts.Build(),
            new Vector3(site.dx*2,height,site.dz*2),Quaternion.identity,hash);
    }

    public void TakeDamage(int damage, GameObject attacker)
    {
        if(NetworkRuntime.IsOnline||damage<=0||!attacker||!attacker.GetComponentInParent<Player_State>())return;
        var attack=attacker.GetComponentInParent<Player_Attack>();
        int amount=attack&&attack.IsGreatswordEquipped?2:1;
        Vector3 contact=attacker.transform.position+Vector3.up*1.18f;
        var hit=new TerrainImpact{point=TryGetComponent<BoxCollider>(out var box)?box.ClosestPoint(contact):contact,
            direction=attacker.transform.forward,style=amount==2?5:0,actor=-1};
        Apply(Mathf.Min(site.Strength,site.hits+amount),false,hit,attacker.GetComponentInParent<Player_State>().gameObject,true);
    }

    // Project a flat server contact onto the actual drum or stone face.
    Vector3 SurfacePoint(Vector3 p,out Vector3 outward)
    {
        p.y=Mathf.Clamp(p.y,.39f,Mathf.Max(.42f,2*extent.y-.42f));
        if(site.kind==Kind.Seal)
        {
            p.x=Mathf.Clamp(p.x,-1.37f,1.37f);
            p.z=1.055f+.053f*Mathf.Sin(3.2f*p.x+1.4f*p.y)+.046f*Mathf.Cos(4.8f*p.y-p.x);
            outward=Vector3.forward;
        }
        else if(site.kind==Kind.Column)
        {
            outward=new Vector3(p.x,0,p.z).normalized;
            if(outward.sqrMagnitude<.1f)outward=Vector3.forward;
            p=outward*(p.y>1.94f?.762f:.795f)+Vector3.up*p.y;
        }
        else
        {
            bool x=Mathf.Abs(p.x)/extent.x>Mathf.Abs(p.z)/extent.z;
            outward=x?Vector3.right*Mathf.Sign(p.x):Vector3.forward*Mathf.Sign(p.z);
            float half=x?extent.x:extent.z;
            p+=outward*(half-(half>1?.026f:.115f)-Vector3.Dot(outward,p));
        }
        return p;
    }

    internal void Apply(int hits,bool snapshot,TerrainImpact blow=default,GameObject player=null,bool offline=false)
    {
        if(hits<=site.hits||hits>site.Strength||dungeon.Breakables.Find(site.x,site.z)!=site)return;
        site.hits=hits;
        bool final=hits==site.Strength;
        var fx=dungeon.Breakables.effects;
        Vector3 raw=blow.actor==0?new Vector3(0,1.15f,1):transform.InverseTransformPoint(blow.point);
        Vector3 p=SurfacePoint(raw,out var outward);
        Vector3 direction=blow.actor==0?-outward:transform.InverseTransformDirection(blow.direction);
        if(!final)
        {
            float radius=(site.kind==Kind.Column?.21f:.285f)+hits*.055f;
            TerrainChip.Cut(body,p,outward,radius,dungeon.IsCave,hits);
            scars[hits-1]=new Vector4(p.x,p.y,p.z,radius);
        }
        bool show=!snapshot&&(Application.isPlaying||fx.Preview);
        if(show&&player&&Vector3.SqrMagnitude(player.transform.position-transform.position)>70*70)show=false;
        if(show)
        {
            fx.Play(this,pieces,site.kind,p,outward,direction,blow,final);
            if(player)
            {
                float distance=Vector3.Distance(transform.TransformPoint(p),player.transform.position);
                bool mine=offline||LocalIdentity.Instance&&LocalIdentity.Instance.LocalClientId==blow.actor;
                float shake=(final?1:blow.Heavy?.52f:.28f)*Mathf.Clamp01((13-distance)/10);
                if(shake>.01f)player.GetComponent<Player_Camera_Controller>()?.TerrainImpact(shake);
                if(mine&&final)player.GetComponent<Player_Animation>()?.TerrainImpactPause(blow.Heavy?.074f:.052f);
            }
        }
        var properties=new MaterialPropertyBlock();
        properties.SetFloat(Damage,hits/(float)site.Strength);
        properties.SetVectorArray("_Scars",scars);
        if(show)properties.SetFloat(Impact,Time.time);
        if(!final){veins.SetPropertyBlock(properties);return;}
        dungeon.OpenTerrain(site);
        fx.LeaveRubble(transform,site.kind,extent);
        gameObject.SetActive(false);
        if(Application.isPlaying&&offline&&!NetworkRuntime.IsOnline&&site.kind==Kind.Seal)
        {
            var prefab=Resources.Load<GameObject>("EContent/ChestGold");
            if(!prefab)return;
            var chest=Instantiate(prefab,transform.parent);
            chest.transform.localPosition=(Vector3)dungeon.WorldOffset+site.Cell(6,0)+new Vector3(.5f,1,.5f);
            chest.transform.localRotation=transform.localRotation;
            SimplePropCollider.Apply(chest,new Vector3(0,.525f,0),new Vector3(1.5f,1.05f,1.1f));
            var loot=chest.GetComponent<LootContainer>()??chest.AddComponent<LootContainer>();
            loot.Clear();loot.TryAdd(Resources.Load<ItemData>("Items/RareGem"),2);
            loot.TryAdd(Resources.Load<ItemData>("Items/GoldCoin"),40);
            loot.SetAvailable(true);
        }
    }

    // Dark tapered fissures with a thin luminous core. Additional branches
    // illuminate on successive hits without allocating new meshes.
    sealed class Rifts
    {
        readonly List<Vector3> points=new();
        readonly List<Vector4> data=new();
        readonly List<int> indices=new();
        readonly System.Random random;
        internal Rifts(uint hash)=>random=new System.Random((int)(hash&0x7fffffff));
        float Roll()=>(float)random.NextDouble();
        internal void Pattern(System.Func<float,float,Vector3> face)
        {
            float lean=(Roll()-.5f)*.24f,mirror=Roll()>.5f?1:-1;
            Vector3 At(Vector2 p)=>face(mirror*p.x+(p.y-1.3f)*lean,p.y);
            void Branch(float stage,float radius,params Vector2[] line)
            {
                int start=points.Count;
                bool main=radius>.04f;
                Vector2 prev=line[0];
                for(int i=1;i<line.Length;i++)
                {
                    var a=line[i-1];var b=line[i];
                    var side=Vector2.Perpendicular((b-a).normalized);
                    for(int j=(i==1?0:1);j<=5;j++)
                    {
                        float t=j*.2f,along=(i-1+t)/(line.Length-1);
                        Vector2 p=Vector2.Lerp(a,b,t);
                        if(j!=0&&j!=5)p+=side*((Roll()-.5f)*.085f);
                        float taper=main?Mathf.Sin(along*Mathf.PI):1-along;
                        float width=radius*(.08f+.92f*taper)*(.52f+.69f*Roll());
                        Vector2 v=j==0?side:Vector2.Perpendicular((p-prev).normalized);
                        int n=points.Count;
                        points.Add(At(p-v*width));points.Add(At(p+v*width));
                        data.Add(new Vector4(-1,stage,0,0));data.Add(new Vector4(1,stage,0,0));
                        if(n>start)
                        {
                            indices.Add(n-2);indices.Add(n-1);indices.Add(n);
                            indices.Add(n);indices.Add(n-1);indices.Add(n+1);
                        }
                        prev=p;
                    }
                }
            }
            Branch(0,.042f,new(-.3f,.05f),new(-.12f,.57f),new(-.24f,.92f),new(.08f,1.27f),
                new(-.06f,1.54f),new(.17f,1.94f),new(.06f,2.32f));
            Branch(0,.024f,new(.08f,1.27f),new(.37f,1.46f),new(.52f,1.4f),new(.83f,1.8f));
            Branch(.23f,.028f,new(-.24f,.92f),new(-.47f,1.24f),new(-.66f,1.28f),new(-.88f,1.66f));
            Branch(.46f,.024f,new(-.12f,.57f),new(.18f,.77f),new(.46f,.61f),new(.7f,.24f));
            Branch(.46f,.019f,new(-.06f,1.54f),new(-.26f,1.73f),new(-.57f,2.25f));
            Branch(.23f,.014f,new(.17f,1.94f),new(.35f,2.04f),new(.47f,2.36f));
            Branch(.46f,.014f,new(-.47f,1.24f),new(-.73f,1.13f),new(-.94f,1.15f));
            Branch(0,.016f,new(.37f,1.46f),new(.58f,1.72f),new(.61f,1.97f));
        }
        internal Mesh Build()
        {
            var mesh=new Mesh{name="Mineral veins"};
            mesh.SetVertices(points);mesh.SetUVs(0,data);mesh.SetTriangles(indices,0);
            return mesh;
        }
    }

    static Mesh Fragments()
    {
        var vertices=new List<Vector3>();
        var data=new List<Vector4>();var motion=new List<Vector4>();
        var indices=new List<int>();
        var rng=new System.Random(491);
        float Roll()=>(float)rng.NextDouble();
        for(int i=0;i<66;i++)
        {
            float angle=Roll()*Mathf.PI*2,speed=.65f+Roll()*2.25f,size=.05f+Roll()*.22f;
            Vector3 center=new((Roll()-.5f)*1.8f,.32f+2.95f*Roll(),(Roll()-.5f)*1.6f);
            var velocity=new Vector4(Mathf.Sin(angle)*speed,.42f+Roll()*3,Mathf.Cos(angle)*speed,Roll());
            int start=vertices.Count;
            foreach(var v in new[]{new Vector3(-1,0,-.7f),new Vector3(.78f,0,-.36f),new Vector3(.16f,0,.82f),new Vector3(0,.9f,0)})
            {
                vertices.Add(center+v*size);
                data.Add(new Vector4(center.x,center.y,center.z,-1));
                motion.Add(velocity);
            }
            foreach(int t in new[]{0,1,2,0,1,3,1,2,3,2,0,3})indices.Add(start+t);
        }
        var mesh=new Mesh{name="Shattering stone"};
        mesh.SetVertices(vertices);mesh.SetUVs(0,data);mesh.SetUVs(1,motion);mesh.SetTriangles(indices,0);
        mesh.bounds=new Bounds(Vector3.up*2.5f,new Vector3(14,6,14));
        return mesh;
    }
}
