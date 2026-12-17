using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using Object=UnityEngine.Object;

public static class DesertValidation
{
    const string Folder="Artifacts/Desert";
    static void Report(string text){File.AppendAllText(Folder+"/validation.txt",text+"\n");Debug.Log(text);}
    static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    static Task Frame()
    {
        var wait=new TaskCompletionSource<bool>();
        EditorApplication.delayCall+=()=>wait.SetResult(true);
        EditorApplication.QueuePlayerLoopUpdate();
        return wait.Task;
    }
    public static async void Batch()
    {
        if(!Application.isBatchMode)throw new InvalidOperationException("Batch mode only");
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Folder+"/validation.txt","");
        try{
            var scene=EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
            await Frame();
            var g=scene.GetRootGameObjects().SelectMany(o=>o.GetComponentsInChildren<DungeonGenerator_ChunkMesh>(true)).First();
            g.randomizeSeedOnGenerate=false;
            Check(!ShaderUtil.ShaderHasError(Resources.Load<Shader>("DesertSurface"))&&!ShaderUtil.ShaderHasError(Resources.Load<Shader>("DesertSky")),"Shaders");
            int sz=Marshal.SizeOf<SessionAssignData>();
            var packet=new byte[sz+4];packet[sz]=2;
            Check(sz==28&&NetworkBootstrap.SessionBiome(packet,123)==DungeonBiome.Desert&&
                NetworkBootstrap.SessionBiome(new byte[sz],123)==DungeonBiome.Stone&&
                NetworkBootstrap.SessionBiome(new byte[sz],-1)==DungeonBiome.SnowCave,"Session wire format");
            var preview=ScriptableObject.CreateInstance<DesertPreview>();
            try{
                preview.Generate();
                Check(preview.Image&&preview.Count>1,"Empty preview");
                var previous=RenderTexture.active;
                var tex=new Texture2D(preview.Image.width,preview.Image.height,TextureFormat.RGB24,false);
                var grid=new Texture2D(1280,180*((preview.Count+3)/4),TextureFormat.RGB24,false);
                var thumb=RenderTexture.GetTemporary(320,180,0);
                for(int i=0;i<preview.Count;i++){
                    preview.ShowAt(i);
                    RenderTexture.active=preview.Image;
                    tex.ReadPixels(new Rect(0,0,tex.width,tex.height),0,0);
                    tex.Apply();
                    Check(tex.GetPixels32().Take(30000).Select(p=>p.g).Distinct().Count()>5,"Blank view "+i);
                    File.WriteAllBytes(Folder+"/view"+i+".png",tex.EncodeToPNG());
                    Graphics.Blit(preview.Image,thumb);
                    RenderTexture.active=thumb;
                    grid.ReadPixels(new Rect(0,0,320,180),320*(i%4),grid.height-180*(i/4+1));
                    RenderTexture.active=previous;
                }
                grid.Apply();File.WriteAllBytes(Folder+"/views.png",grid.EncodeToPNG());
                Object.DestroyImmediate(grid);Object.DestroyImmediate(tex);RenderTexture.ReleaseTemporary(thumb);
                Report("Preview positions: "+preview.Count);
            }finally{Object.DestroyImmediate(preview);}
            await Frame();
            var expected=File.ReadAllLines("Artifacts/DesertLayoutTests.txt");
            foreach(int seed in new[]{1211,12345,int.MaxValue,0,7,1})foreach(DungeonBiome biome in new[]{DungeonBiome.Stone,DungeonBiome.SnowCave,DungeonBiome.Desert}){
                g.biome=biome;g.seed=seed;g.GenerateDataForValidation();
                uint hash=2166136261u;
                for(int z=0;z<g.mapSize;z++)for(int x=0;x<g.mapSize;x++){
                    bool f=g.IsFloorTile(new Vector3Int(x,0,z)),w=g.IsWallTile(new Vector3Int(x,1,z));
                    Check(!f||!w,"Floor overlaps wall");
                    hash=unchecked((hash^(f?1u:w?2u:0u))*16777619u);
                }
                string key=$"{seed} {(int)biome} {g.FloorTiles.Count} {hash} ";
                Check(expected.Any(s=>s.StartsWith(key,StringComparison.Ordinal)),"Server mismatch "+key);
                Check((g.CeilingTiles.Count==0)==g.IsDesert,"Ceiling mismatch");
                Report(key+"OK"+(g.IsDesert?$"  joined patios {g.OpenCourtyardLinks}, tower {g.DesertObelisk}":""));
            }
            g.biome=DungeonBiome.Desert;g.seed=1211;
            var timer=System.Diagnostics.Stopwatch.StartNew();
            g.GenerateDungeon();
            var root=g.transform.Find("DungeonRoot_ChunkMesh");
            var filters=root.GetComponentsInChildren<MeshFilter>();
            Report($"Built {filters.Length} meshes, {filters.Sum(f=>(long)f.sharedMesh.GetIndexCount(0)/3)} triangles in {timer.ElapsedMilliseconds} ms");
            Check(filters.Where(f=>!f.name.StartsWith("DesertFloor")).All(f=>f.GetComponent<Collider>()==null&&f.GetComponent<NavMeshModifier>().ignoreFromBuild),"Detail affects collision");
            Check(root.GetComponentsInChildren<MeshCollider>().Any(f=>f.name.StartsWith("DesertCollision")),"Missing wall collision");
            g.GetComponent<RoomObjectPlacer2>().PlaceRoomObjects();
            g.GetComponent<DungeonRoomPresentation>().Rebuild();
            Physics.SyncTransforms();
            var surface=g.GetComponent<NavMeshSurface>();surface.BuildNavMesh();
            var goal=g.TileToWorld(Vector3Int.FloorToInt(g.ExitRoom.bounds.center));goal.y=1;
            Check(NavMesh.SamplePosition(goal,out var destination,5f,NavMesh.AllAreas),"Exit not walkable");
            int routes=0;
            foreach(var start in g.GetAssignedStartRooms()){
                if(!NavMesh.SamplePosition(start.teamAnchorPosition,out var from,4f,NavMesh.AllAreas))continue;
                var path=new NavMeshPath();
                if(NavMesh.CalculatePath(from.position,destination.position,NavMesh.AllAreas,path)&&path.status==NavMeshPathStatus.PathComplete)routes++;
            }
            Report($"Start to exit routes {routes}/{g.GetAssignedStartRooms().Count}");
            Check(routes==g.GetAssignedStartRooms().Count,"NavMesh disconnected");
            var spawner=Object.FindFirstObjectByType<MonsterSpawner>(FindObjectsInactive.Include);
            spawner.SpawnMonsters();
            int agents=Object.FindObjectsByType<NavMeshAgent>(FindObjectsSortMode.None).Length;
            Report($"Offline agents {agents}");Check(agents>20,"No enemies");
            spawner.ClearSpawnedMonsters();
            Report("PASS desert");EditorApplication.Exit(0);
        }catch(Exception e){Report(e.ToString());Debug.LogException(e);EditorApplication.Exit(1);}
    }
}
