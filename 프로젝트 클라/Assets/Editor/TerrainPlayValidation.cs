using System;
using System.IO;
using System.Linq;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using Object=UnityEngine.Object;

// Batch-only native physics and carving checks, with no lobby or live account.
public static class TerrainPlayValidation
{
    const string Key="Retry.TerrainPlayValidation";
    const string Log="Artifacts/Collapse/play.txt";
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);}
    static void Report(string line)=>File.AppendAllText(Log,line+"\n");
    static int Bursts(CollapseEffects effects,bool includeInactive=false)=>
        effects.GetComponentsInChildren<MeshRenderer>(includeInactive).Count(v=>v.name=="Shattering stone");
    public static void Batch()
    {
        if(!Application.isBatchMode)throw new InvalidOperationException("Batch only");
        Directory.CreateDirectory("Artifacts/Collapse");
        File.WriteAllText(Log,"");
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        SessionState.SetBool(Key,true);
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    static void Register()=>EditorApplication.playModeStateChanged+=Changed;
    static void Changed(PlayModeStateChange state)
    {
        if(!SessionState.GetBool(Key,false))return;
        if(state==PlayModeStateChange.EnteredPlayMode)Test();
        if(state==PlayModeStateChange.EnteredEditMode)
        {
            SessionState.EraseBool(Key);
            EditorApplication.Exit(File.ReadAllText(Log).Contains("PASS play")?0:1);
        }
    }
    static void CheckShore(DungeonGenerator_ChunkMesh g)
    {
        // Move a capsule into a real generated pool and back up the same sloping bed.
        var actor=new GameObject("Shore test");
        var body=actor.AddComponent<CharacterController>();
        body.radius=.36f;body.height=2;body.center=Vector3.up;body.stepOffset=.25f;
        body.skinWidth=.04f;body.minMoveDistance=0;
        int trials=0;
        var perRoom=new int[4];
        foreach(var tile in g.FloorTiles){
            if(g.Lava.Uneven(tile))continue;
            foreach(var d in new[]{Vector3Int.left,Vector3Int.right,Vector3Int.forward,Vector3Int.back}){
                Vector3 start=g.TileToWorldCenter(tile)+Vector3.up*1.09f;
                var destination=tile+d*3;
                if(!g.IsFloorTile(destination)||!g.IsFloorTile(tile+d)||!g.IsFloorTile(tile+d*2))continue;
                int kind=(int)g.Lava.Opening(destination.x,destination.z);
                if(perRoom[kind]>=4)continue;
                if(g.Lava.Ground(g.TileToWorldCenter(destination))>.61f)continue;
                body.enabled=false;actor.transform.position=start;body.enabled=true;
                for(int sign=1;sign>=-1;sign-=2){
                    for(int i=0;i<60;i++)body.Move((Vector3)d*(.05f*sign)-Vector3.up*.037f);
                    for(int i=0;i<10;i++)body.Move(Vector3.down*.03f);
                    bool hot=g.Lava.Touching(actor.transform.position);
                    Check(hot==(sign==1),"Lava contact failed "+actor.transform.position);
                }
                Check(Vector3.Distance(start,actor.transform.position)<.5f,"Bank caught capsule");
                ++trials;perRoom[kind]++;break;
            }
            if(trials==16)break;
        }
        Object.Destroy(actor);
        Check(trials==16,"Missing lava shore samples "+string.Join(", ",perRoom));
        Report("PASS 16 capsule crossings and escape ramps, four per volcanic layout");
    }
    static async void Test()
    {
        try
        {
            foreach(var biome in new[]{DungeonBiome.SnowCave,DungeonBiome.Desert,DungeonBiome.Volcano})
            {
                var root=new GameObject("Terrain validation");
                root.AddComponent<AudioListener>();
                var g=root.AddComponent<DungeonGenerator_ChunkMesh>();
                g.seed=1211;g.generateOnStart=g.randomizeSeedOnGenerate=false;g.biome=biome;
                g.GenerateDungeon();
                var surface=root.AddComponent<NavMeshSurface>();
                surface.collectObjects=CollectObjects.Children;
                surface.BuildNavMesh();
                var baked=surface.navMeshData;
                Check(baked,"no navigation");
                var receiver=root.AddComponent<EnvironmentClient>();
                // This isolated scene delivers packets directly and has no network bootstrap.
                receiver.enabled=false;
                receiver.BeginDungeon(g);
                for(int f=0;f<6;f++)await Awaitable.NextFrameAsync();
                if(g.IsVolcano)CheckShore(g);
                var targets=root.GetComponentsInChildren<BreakableStructure>().GroupBy(s=>s.Type).Select(t=>t.First()).ToArray();
                Check(targets.Length==(g.IsCave?1:2),"missing test targets");
                var fixture=new GameObject("Offline actor fixture");
                fixture.SetActive(false);
                var view=new GameObject("Test camera"){tag="MainCamera"}.AddComponent<Camera>();
                view.cullingMask=0;
                view.transform.SetParent(root.transform);
                var attacker=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/LocalPlayerPrefab.prefab"),fixture.transform);
                foreach(var behaviour in attacker.GetComponentsInChildren<MonoBehaviour>(true))
                    behaviour.enabled=behaviour is Player_Camera_Controller||behaviour is Player_Animation;
                foreach(var collider in attacker.GetComponentsInChildren<Collider>(true))collider.enabled=false;
                var animator=attacker.GetComponent<Animator>();
                var rig=attacker.GetComponent<Player_Camera_Controller>();
                fixture.SetActive(true);
                Check(animator&&rig&&rig.isActiveAndEnabled&&attacker.GetComponent<Player_State>(),"player prefab");
                animator.Rebind();
                animator.Update(0);
                foreach(var s in targets)
                {
                    Vector3 center=s.transform.position;
                    var box=s.GetComponent<BoxCollider>();
                    Vector3 approach=s.Type==3&&box.size.z>box.size.x?Vector3.right:s.transform.forward;
                    Vector3 start=center+approach*2.4f,finish=center-approach*2.4f;
                    bool Floor()=>NavMesh.SamplePosition(center,out _,.33f,NavMesh.AllAreas);
                    Check(!Floor(),"carving missing "+s.Type);
                    Check(Physics.CapsuleCast(start+Vector3.up*.43f,start+Vector3.up*1.55f,.36f,-approach,out var obstacle,
                        4.8f,~0,QueryTriggerInteraction.Ignore)&&obstacle.collider==box,"capsule not stopped");
                    var tile=s.Anchor;
                    var packet=new[]{1,g.seed,s.Type,tile.x,tile.z,s.Strength,0}.SelectMany(BitConverter.GetBytes).ToArray();
                    attacker.transform.position=start;
                    attacker.transform.rotation=Quaternion.LookRotation(-approach);
                    if(s.Type==1)
                    {
                        s.TakeDamage(20,attacker);s.TakeDamage(20,attacker);
                        Check(s.Hits==2&&s.gameObject.activeSelf,$"expected two offline hits, saw {s.Hits}, online={NetworkRuntime.IsOnline}");
                        float speed=animator.speed,timeScale=Time.timeScale;
                        s.TakeDamage(20,attacker);
                        Check(speed>0&&animator.speed==0&&Time.timeScale==timeScale,"hit stop scope");
                        var field=typeof(Player_Camera_Controller).GetField("impactPower",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
                        Check((float)field.GetValue(rig)>.75f,"missing camera impulse");
                        await Awaitable.WaitForSecondsAsync(.12f);
                        Check(animator.speed==speed,"hit stop did not recover");
                        Report("PASS local prefab camera impulse and local animator pause / recovery");
                        Check(root.GetComponentsInChildren<LootContainer>().Count(c=>c.IsAvailable)==1,"offline chest");
                    }
                    else if(s.Type==2)receiver.ReceiveTerrain(packet);
                    else
                    {
                        var p=center+approach*1.035f+Vector3.up*2.55f;
                        byte[] Drop(float dy)=>new[]{2,g.seed,s.Type,tile.x,tile.z,s.Strength,0,31,4}.SelectMany(BitConverter.GetBytes)
                            .Concat(new[]{p.x,p.y,p.z,0f,dy,0f}.SelectMany(BitConverter.GetBytes)).ToArray();
                        receiver.ReceiveTerrain(Drop(float.NaN));
                        Check(s.Hits==0,"malformed vector accepted");
                        receiver.ReceiveTerrain(Drop(-1));
                    }
                    Physics.SyncTransforms();
                    Check(!Physics.CapsuleCast(start+Vector3.up*.43f,start+Vector3.up*1.55f,.36f,-approach,
                        4.8f,~0,QueryTriggerInteraction.Ignore),"blocked after opening "+s.Type);
                    var effects=root.GetComponentInChildren<CollapseEffects>();
                    int active=Bursts(effects);
                    Check(active>0&&active<=5,"missing impact or too many bursts");
                    Check(effects.GetComponentsInChildren<AudioSource>(true).Length==0,"unexpected terrain audio");
                    for(int stage=0;stage<3;stage++)
                        Check(CollapseEffects.PreviewSound(g.IsCave,stage).Length==0,"unexpected preview audio");
                    receiver.ReceiveTerrain(packet);
                    Check(Bursts(effects)==active,"duplicate break effect");
                    for(int f=0;f<6;f++)await Awaitable.NextFrameAsync();
                    Check(Floor()&&surface.navMeshData==baked,"carver did not release "+s.Type);
                    var path=new NavMeshPath();
                    Check(NavMesh.CalculatePath(start,finish,NavMesh.AllAreas,path)&&path.status==NavMeshPathStatus.PathComplete,
                        "no path through "+s.Type);
                    Check(!NavMesh.Raycast(start,finish,out _,NavMesh.AllAreas),"nav path detours "+s.Type);
                    Report($"PASS {biome} type {s.Type} capsule movement, fragments, no terrain audio, carve release, straight path without rebake");
                }
                await Awaitable.WaitForSecondsAsync(3.1f);
                var fx=root.GetComponentInChildren<CollapseEffects>();
                Check(Bursts(fx)==0&&!fx.enabled,"burst pool did not settle");
                Check(fx.GetComponentsInChildren<MeshRenderer>().Length==targets.Length,"persistent rubble count");
                if(!g.IsCave)
                {
                    // Even a simultaneous burst of packets must open every path.
                    var batch=root.GetComponentsInChildren<BreakableStructure>().Take(9).ToArray();
                    Check(batch.Length==9,"not enough simultaneous structures");
                    foreach(var site in batch)
                    {
                        byte[] State(int count,int replay)=>new[]{1,g.seed,site.Type,site.Anchor.x,site.Anchor.z,count,replay}
                            .SelectMany(BitConverter.GetBytes).ToArray();
                        receiver.ReceiveTerrain(State(1,1));
                        Check(site.Hits==1&&!fx.enabled,"snapshot replayed an impact");
                    }
                    foreach(var site in batch)
                    {
                        receiver.ReceiveTerrain(new[]{1,g.seed,site.Type,site.Anchor.x,site.Anchor.z,site.Strength,0}
                            .SelectMany(BitConverter.GetBytes).ToArray());
                        Check(!site.gameObject.activeSelf,"effect limit blocked gameplay");
                    }
                    Check(Bursts(fx,true)==5,"pool limit violated");
                    Check(fx.GetComponentsInChildren<AudioSource>(true).Length==0,"pooled terrain audio");
                    Check(fx.GetComponentsInChildren<Collider>(true).Length==0,"physical debris");
                    Report("PASS nine simultaneous collapses, five pooled bursts, silent snapshots");
                }
                Object.Destroy(fixture);Object.Destroy(root);
                for(int f=0;f<3;f++)await Awaitable.NextFrameAsync();
            }
            Report("PASS play");
        }
        catch(Exception e){Report(e.ToString());Debug.LogException(e);}
        finally{EditorApplication.ExitPlaymode();}
    }
}
