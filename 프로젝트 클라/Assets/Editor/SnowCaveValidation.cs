using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static class SnowCaveValidation
{
    const string Output="Artifacts/SnowCave";
    const string ScenePath="Assets/Scenes/SampleScene.unity";
    static void Expect(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    static void Report(string text)
    {
        Debug.Log("[SnowCave] "+text);
        File.AppendAllText(Output+"/validation.txt",text+Environment.NewLine);
    }
    static Task Frame()
    {
        var wait=new TaskCompletionSource<bool>();
        EditorApplication.delayCall+=()=>wait.SetResult(true);
        EditorApplication.QueuePlayerLoopUpdate();
        return wait.Task;
    }
    public static async void Batch()
    {
        if(!Application.isBatchMode)throw new InvalidOperationException("Run this validation in batch mode.");
        Directory.CreateDirectory(Output);
        File.WriteAllText(Output+"/validation.txt","");
        try
        {
            var scene=EditorSceneManager.OpenScene(ScenePath);
            var generator=scene.GetRootGameObjects().SelectMany(o=>o.GetComponentsInChildren<DungeonGenerator_ChunkMesh>(true)).First();
            generator.randomizeSeedOnGenerate=false;
            Expect(generator.caveTheme && Resources.Load<Shader>("CaveSurface"),"Missing cave assets");
            var results=new List<string>();
            foreach(var seed in new[]{1211,12345,int.MaxValue,0,7,1})
            foreach(var mode in new[]{DungeonBiome.Stone,DungeonBiome.SnowCave})
            {
                generator.seed=seed; generator.biome=mode;
                generator.GenerateDataForValidation();
                uint h=2166136261u;
                for(int z=0;z<generator.mapSize;z++)for(int x=0;x<generator.mapSize;x++)
                {
                    bool f=generator.IsFloorTile(new Vector3Int(x,0,z)),w=generator.IsWallTile(new Vector3Int(x,1,z));
                    Expect(!f||!w,"Overlapping wall/floor");
                    h=unchecked((h^(f?1u:w?2u:0u))*16777619u);
                }
                string signature=$"{seed} {(int)mode} {generator.FloorTiles.Count} {h}";
                results.Add(signature);
                Report(signature);
            }
            File.WriteAllLines(Output+"/layout.txt",results);
            generator.seed=1211;
            generator.biome=DungeonBiome.SnowCave;
            var watch=System.Diagnostics.Stopwatch.StartNew();
            generator.GenerateDungeon();
            var root=generator.transform.Find("DungeonRoot_ChunkMesh");
            var cave=root.GetComponentsInChildren<MeshFilter>().Where(m=>m.name.StartsWith("Cave")).ToArray();
            Report($"Full generation {watch.ElapsedMilliseconds} ms, {generator.FloorTiles.Count} floor tiles, {cave.Length} cave meshes, {cave.Sum(m=>(long)m.sharedMesh.GetIndexCount(0)/3)} cave triangles");
            Expect(cave.Length>0 && cave.All(m=>m.GetComponent<Collider>()==null&&m.GetComponent<NavMeshModifier>().ignoreFromBuild),"Visual meshes must not affect collision or navigation");
            foreach(var f in cave)
                Expect(f.sharedMesh.vertices.All(v=>float.IsFinite(v.x+v.y+v.z)),"Nonfinite surface");
            var collision=root.GetComponentsInChildren<MeshCollider>();
            Expect(collision.Length>0,"Missing colliders");
            foreach(var m in collision)
                Expect(m.sharedMesh.vertices.All(p=>p.x==Mathf.Floor(p.x)&&p.y==Mathf.Floor(p.y)&&p.z==Mathf.Floor(p.z)),"Non-grid collision");
            var placer=generator.GetComponent<RoomObjectPlacer2>();
            placer.PlaceRoomObjects();
            generator.GetComponent<DungeonRoomPresentation>().Rebuild();
            Physics.SyncTransforms();
            int props=generator.GetComponentsInChildren<DungeonPropObstacle>().Length;
            Report($"Prop obstacles {props}, physics meshes {collision.Length}");
            Expect(props>0,"Missing props");
            var surface=generator.GetComponent<NavMeshSurface>();
            surface.BuildNavMesh();
            Expect(surface.navMeshData!=null,"No baked NavMesh");
            var nav=NavMesh.CalculateTriangulation();
            Report($"Baked NavMesh {nav.indices.Length/3} triangles");
            var camera=new GameObject("Cave validation camera").AddComponent<Camera>();
            camera.enabled=false;
            camera.nearClipPlane=.06f;camera.farClipPlane=128;camera.fieldOfView=68;
            camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=generator.caveTheme.haze;
            await Frame();await Frame();
            var views=Viewpoints(generator);
            for(int i=0;i<Math.Min(views.Count,5);i++)
            {
                var view=views[i];
                camera.transform.SetPositionAndRotation(view.position,view.rotation);
                await Frame();
                CombatContentBuilder.CaptureCamera(camera,Output+"/passage-"+(i+1)+".png");
            }
            Expect(!ShaderUtil.ShaderHasError(Resources.Load<Shader>("CaveSurface")),"Cave shader failed");
            Expect(!ShaderUtil.ShaderHasError(Resources.Load<Shader>("SnowProps")),"Snow props shader failed");
            bool asyncShaders=ShaderUtil.allowAsyncCompilation;
            try
            {
                ShaderUtil.allowAsyncCompilation=false;
                CheckTrapOutlines(generator,camera);
                if(File.Exists("Artifacts/IceObjects.bin"))CheckServerObjects(generator,camera);
            }
            finally{ShaderUtil.allowAsyncCompilation=asyncShaders;}
            CheckOfflineSnow(generator);
            Expect(views.Count>0,"No preview viewpoints");
            int routes=0;
            var exit=generator.ExitRoom;
            var exitCenter=generator.TileToWorld(Vector3Int.FloorToInt(exit.bounds.center));
            exitCenter.y=1;
            Expect(NavMesh.SamplePosition(exitCenter,out var goal,8f,NavMesh.AllAreas),"Missing exit NavMesh");
            foreach(var start in generator.GetAssignedStartRooms())
            {
                if(!NavMesh.SamplePosition(start.teamAnchorPosition,out var from,4f,NavMesh.AllAreas))continue;
                var path=new NavMeshPath();
                if(NavMesh.CalculatePath(from.position,goal.position,NavMesh.AllAreas,path)&&path.status==NavMeshPathStatus.PathComplete)routes++;
            }
            Report($"Start to exit NavMesh paths {routes}/{generator.GetAssignedStartRooms().Count}");
            // The online scene deliberately keeps its offline spawner inactive.
            var spawner=Object.FindFirstObjectByType<MonsterSpawner>(FindObjectsInactive.Include);
            Expect(spawner!=null,"Missing offline spawner");
            spawner.SpawnMonsters();
            var monsters=Object.FindObjectsByType<NavMeshAgent>(FindObjectsSortMode.None);
            Report($"Offline agents {monsters.Length}");
            Expect(monsters.Length>20,"No offline monsters");
            Expect(routes==generator.GetAssignedStartRooms().Count,"Missing start-to-exit routes");
            spawner.ClearSpawnedMonsters();
            surface.RemoveData();
            var meshes=cave.Select(f=>f.sharedMesh).ToArray();
            generator.biome=DungeonBiome.Stone;
            generator.mapSize=176;generator.teamCount=1;generator.bossRoomCount=0;
            generator.targetRoomCount=4;generator.baseRoomSize=24;generator.minLeafSize=32;
            generator.GenerateDungeon();
            Expect(meshes.All(m=>!m)&&root.GetComponentsInChildren<MeshFilter>().Any(m=>m.name=="Stone relief"),"Switch back to stone failed");
            var preview=ScriptableObject.CreateInstance<SnowCavePreview>();
            try
            {
                preview.Generate();
                Expect(preview.Image!=null,"Editor preview failed to render");
                var previous=RenderTexture.active;
                RenderTexture.active=preview.Image;
                var small=new Texture2D(preview.Image.width,preview.Image.height,TextureFormat.RGB24,false);
                small.ReadPixels(new Rect(0,0,small.width,small.height),0,0);
                small.Apply();
                RenderTexture.active=previous;
                File.WriteAllBytes(Output+"/preview.png",small.EncodeToPNG());
                Expect(small.GetPixels32().Take(30000).Select(p=>p.b).Distinct().Count()>4,"Blank preview");
                foreach(var phase in new[]{("fall",.946f),("break",1.244f)}){
                    preview.Sample(phase.Item2);
                    RenderTexture.active=preview.Image;
                    small.ReadPixels(new Rect(0,0,small.width,small.height),0,0);
                    small.Apply();
                    RenderTexture.active=previous;
                    File.WriteAllBytes(Output+"/"+phase.Item1+".png",small.EncodeToPNG());
                }
                Object.DestroyImmediate(small);
            }
            finally{Object.DestroyImmediate(preview);}
            if(File.Exists("Artifacts/SnowCaveTests.txt")){
                var expected=File.ReadLines("Artifacts/SnowCaveTests.txt").Take(results.Count).ToList();
                Expect(expected.Count==results.Count && results.Select((s,i)=>expected[i].StartsWith(s+" ")).All(v=>v),"Server/client layout mismatch");
            }
            Report("PASS generation, objects, navigation, rendering, offline spawn and stone fallback");
            EditorApplication.Exit(0);
        }
        catch(Exception e){Report("FAIL "+e);Debug.LogException(e);EditorApplication.Exit(1);}
    }

    static void CheckTrapOutlines(DungeonGenerator_ChunkMesh g,Camera camera)
    {
        var material=Resources.Load<Material>("TrapOutline");
        Expect(material&&!ShaderUtil.ShaderHasError(material.shader),"Missing or invalid trap outline shader");
        var group=new GameObject("Trap comparison fixture");
        var center=g.GetAssignedStartRooms()[0].teamAnchorPosition;
        center.y=1;
        try
        {
            EnvironmentTrapView Place(int kind,Vector3 offset,float width,float length,int timeLeft)
            {
                var p=center+offset;
                var view=new GameObject("Trap "+kind).AddComponent<EnvironmentTrapView>();
                view.transform.SetParent(group.transform,false);
                var s=new EnvironmentState{version=1,id=kind,kind=kind,state=1,serial=1,
                    x=p.x,y=p.y,z=p.z,width=width,length=length,dz=1,deadline=ServerClock.NowMs+timeLeft};
                view.Apply(s,g.SnowProps);
                var area=view.transform.Find(kind==4?"Visuals/Ice warning":"Visuals/Danger area");
                var ring=area.GetComponent<MeshRenderer>();
                Expect(ring.enabled&&ring.sharedMaterial==material&&!area.GetComponent<Collider>(),"Trap style mismatch "+kind);
                Expect(Mathf.Abs(ring.bounds.size.x-width)<.001f,"Warning width "+kind);
                float back=kind==2?-1.4f:-length*.5f,front=kind==2?length:length*.5f;
                Expect(Mathf.Abs(ring.bounds.min.z-p.z-back)<.001f&&Mathf.Abs(ring.bounds.max.z-p.z-front)<.001f,
                    "Warning endpoints "+kind);
                return view;
            }
            var spikes=Place(1,new(-3.48f,0,0),4,4,420);
            // Match the server's wall socket offset in the comparison shot.
            var plateTile=g.WorldToTile(center+Vector3.back*1.6f);
            plateTile.y=0;
            int wall=1;
            while(wall<40&&g.IsFloorTile(plateTile+Vector3Int.forward*wall))wall++;
            var arrows=Place(2,g.TileToWorldCenter(plateTile)+Vector3.up-center,.8f,wall-.9f,105);
            Place(4,new(3.32f,0,0),3.3f,3.3f,100);
            var actor=new GameObject("Snowman").AddComponent<EnvironmentTrapView>();
            actor.transform.SetParent(group.transform,false);
            actor.Apply(new EnvironmentState{kind=5,x=center.x-2.5f,y=1,z=center.z+3.4f,dz=-1,width=1},g.SnowProps);
            var eye=center+Vector3.back*6.8f;
            eye.y=Mathf.Min(5.65f,g.SnowProps.RoofY(eye)-.42f);
            camera.transform.position=eye;
            camera.transform.LookAt(center+Vector3.up*.42f);
            CombatContentBuilder.CaptureCamera(camera,Output+"/trap-outlines.png");
            foreach(var plate in new[]{spikes,arrows}){
                int kind=plate==spikes?1:2;
                var s=new EnvironmentState{kind=kind,serial=2,state=2,deadline=ServerClock.NowMs+100,dz=1,length=6,width=1};
                plate.Apply(s);
                Expect(!plate.transform.Find("Visuals/Danger area").GetComponent<Renderer>().enabled,"Lingering plate warning");
            }
            Report("PASS shared spike, arrow and ice material, bounds and warning lifetime");
        }
        finally{Object.DestroyImmediate(group);}
    }

    static void CheckOfflineSnow(DungeonGenerator_ChunkMesh g)
    {
        var host=new GameObject("Offline snow fixture");
        try
        {
            OfflineCaveSnow.Populate(g,host.transform);
            var men=host.GetComponentsInChildren<OfflineSnowman>();
            var ice=host.GetComponentsInChildren<Transform>().Count(t=>t.name=="Offline icicle");
            Expect(men.Length>0&&ice>0,"Offline snow layout missing");
            var man=men[0];
            var body=man.GetComponent<Collider>();
            Expect(body.enabled&&body.isTrigger,"Blocking offline decoration");
            man.TakeDamage(10,host);
            Expect(body.enabled,"Non-player broke snowman");
            var actor=new GameObject("Offline actor");
            actor.transform.SetParent(host.transform,false);
            actor.AddComponent<Player_State>();
            man.TakeDamage(10,actor);
            Expect(!body.enabled&&man.transform.Find("Snow clumps")!=null,"Offline snowman attack");
            Report($"Offline ice {ice}, snowmen {men.Length}, offline attack and trigger passed");
        }
        finally{Object.DestroyImmediate(host);}
    }

    static void CheckServerObjects(DungeonGenerator_ChunkMesh g,Camera camera)
    {
        var host=new GameObject("Server snow fixture");
        try {
            var client=host.AddComponent<EnvironmentClient>();
            client.BeginDungeon(g);
            var bytes=File.ReadAllBytes("Artifacts/IceObjects.bin");
            Expect(bytes.Length>0&&bytes.Length%56==0,"Invalid server snapshot size");
            var packet=new byte[56];
            int ice=0,men=0;
            for(int offset=0;offset<bytes.Length;offset+=56)
            {
                Buffer.BlockCopy(bytes,offset,packet,0,56);
                client.Receive(packet);
                var s=PacketIO.BytesToStruct<EnvironmentState>(packet,0);
                var pos=new Vector3(s.x,s.y,s.z);
                var view=host.transform.Find("Trap_"+s.id)?.GetComponent<EnvironmentTrapView>();
                Expect(view!=null&&view.transform.position==pos,"Missing environment object");
                var model=view.GetComponentInChildren<MeshRenderer>();
                Expect(model!=null&&model.sharedMaterial==g.SnowProps.material,"Missing snow mesh");
                Expect(view.GetComponentInChildren<Collider>()==null,"Snow navigation blocker");
                if(s.kind==SnowPropView.Snowman){
                    men++;
                    if(men==1){
                        Vector3 dir=new(s.dx,0,s.dz);
                        camera.transform.SetPositionAndRotation(pos+dir*3.3f+Vector3.up*1.35f,Quaternion.LookRotation(-dir-Vector3.up*.092f));
                        CombatContentBuilder.CaptureCamera(camera,Output+"/snowman.png");
                    }
                }else{
                    ice++;
                    // Tilted side crystals can extend above the center of the main root.
                    float anchor=model.transform.TransformPoint(Vector3.up).y;
                    float roof=g.SnowProps.RoofY(pos);
                    Expect(Mathf.Abs(anchor-roof-.22f)<.015f&&model.bounds.max.y>=roof,
                        $"Floating ice at {pos}, root {anchor}, roof {roof}, bounds {model.bounds}");
                    Expect(model.bounds.min.y-s.y>2.3f,"Icicle inside player");
                    if(ice==1){
                        Vector3 dir=new(s.dx,0,s.dz);
                        camera.transform.SetPositionAndRotation(pos-dir*5+Vector3.up*2.05f,Quaternion.LookRotation(dir));
                        var warning=s;warning.state=1;warning.serial=1;warning.deadline=ServerClock.NowMs+370;
                        view.Apply(warning,g.SnowProps);
                        var ring=view.transform.Find("Visuals/Ice warning");
                        Expect(ring!=null&&ring.childCount==0,"Expected one warning ring");
                        Expect(Mathf.Abs(ring.GetComponent<MeshRenderer>().bounds.size.x-s.width)<.001f,
                            "Warning diameter does not match damage area");
                        CombatContentBuilder.CaptureCamera(camera,Output+"/ice-warning.png");
                    }
                }
                var spent=s;spent.state=3;spent.serial=3;
                view.Apply(spent,g.SnowProps);
                client.Receive(packet);
                Expect(!model.gameObject.activeSelf&&view.GetComponentsInChildren<MeshRenderer>().Count(r=>r.enabled)==1,"Stale snapshot or missing debris");
                if(offset==0){
                    var late=new GameObject("Late join").AddComponent<EnvironmentTrapView>();
                    late.transform.SetParent(host.transform,false);
                    late.Apply(spent,g.SnowProps);
                    Expect(late.GetComponentsInChildren<MeshRenderer>().Length==0,"Late join replayed destruction");
                }
            }
            Expect(ice>0&&men>0,"No cave objects");
            Report($"Server packet replay, ceiling anchors, destruction and stale snapshots passed. Icicles {ice}, snowmen {men}");
        }
        finally{Object.DestroyImmediate(host);}
    }

    internal static List<Pose> Viewpoints(DungeonGenerator_ChunkMesh g)
    {
        var candidates=new List<Pose>();
        foreach(var path in g.Corridors)
        {
            foreach(var pair in new[]{(path.start,path.corner),(path.end,path.corner)})
            {
                Vector3Int a=pair.Item1,b=pair.Item2;a.y=0;b.y=0;
                int length=Mathf.Abs(a.x-b.x)+Mathf.Abs(a.z-b.z);
                if(length<23)continue;
                Vector3Int axis=(a-b)/length;
                var tile=b+axis*10;
                if(!g.IsFloorTile(tile)||g.Rooms.Any(r=>r.floorTiles.Contains(tile)))continue;
                var p=g.TileToWorldCenter(tile)+Vector3.up*2.63f;
                if(candidates.Any(t=>Vector3.Distance(t.position,p)<29))continue;
                candidates.Add(new Pose(p,Quaternion.LookRotation((Vector3)axis+Vector3.up*.064f)));
            }
        }
        return candidates;
    }
}
