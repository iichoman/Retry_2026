using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using Object=UnityEngine.Object;

public static class TwinRealmsValidation
{
    const string Path="Artifacts/TwinRealms/";
    static readonly DungeonBiome[] Biomes={DungeonBiome.Castle,DungeonBiome.Volcano};
    static void Check(bool pass,string message){if(!pass)throw new InvalidOperationException(message);}
    static void Log(string line){File.AppendAllText(Path+"unity.txt",line+Environment.NewLine);Debug.Log(line);}
    static Task Frame()
    {
        var t=new TaskCompletionSource<bool>();
        EditorApplication.delayCall+=()=>t.SetResult(true);EditorApplication.QueuePlayerLoopUpdate();return t.Task;
    }
    public static void Batch()=>Run(false);
    public static void Preview()=>Run(true);
    static async void Run(bool previewOnly)
    {
        if(!Application.isBatchMode)throw new InvalidOperationException("Batch only");
        Directory.CreateDirectory(Path);
        File.WriteAllText(Path+"unity.txt","");
        try{
            var scene=EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
            await Frame();
            var dungeon=scene.GetRootGameObjects().SelectMany(o=>o.GetComponentsInChildren<DungeonGenerator_ChunkMesh>(true)).First();
            dungeon.generateOnStart=dungeon.randomizeSeedOnGenerate=false;
            foreach(var biome in Biomes){
                Capture(biome);
                await Frame();
            }
            foreach(string name in new[]{"CaveSurface","HighChapel","MoltenRiver","VolcanoHorizon","ChapelShaft","DungeonAir"}){
                var shader=Resources.Load<Shader>(name);
                Check(shader!=null&&shader.isSupported&&!ShaderUtil.ShaderHasError(shader),name+" shader");
            }
            if(!previewOnly){
                Parity(dungeon);
                foreach(var biome in Biomes){
                    dungeon.biome=biome;dungeon.seed=1211;
                    Gameplay(dungeon);
                    await Frame();
                }
            }
            Log("PASS");EditorApplication.Exit(0);
        }catch(Exception ex){Log(ex.ToString());Debug.LogException(ex);EditorApplication.Exit(1);}
    }

    static void Capture(DungeonBiome biome)
    {
        var window=ScriptableObject.CreateInstance<DesertPreview>();
        var previous=RenderTexture.active;
        try{
            window.Generate(biome,1211);
            Check(window.Image&&window.Count>3,"Empty "+biome+" preview "+window.Label);
            var tex=new Texture2D(window.Image.width,window.Image.height,TextureFormat.RGB24,false);
            var grid=new Texture2D(1280,180*((window.Count+3)/4),TextureFormat.RGB24,false);
            var thumb=RenderTexture.GetTemporary(320,180,0);
            try{
                for(int i=0;i<window.Count;i++){
                    window.ShowAt(i);RenderTexture.active=window.Image;
                    tex.ReadPixels(new Rect(0,0,tex.width,tex.height),0,0);tex.Apply();
                    File.WriteAllBytes(Path+biome+i+".png",tex.EncodeToPNG());
                    Graphics.Blit(window.Image,thumb);RenderTexture.active=thumb;
                    grid.ReadPixels(new Rect(0,0,320,180),320*(i%4),grid.height-180*(i/4+1));
                    RenderTexture.active=previous;
                }
                grid.Apply();File.WriteAllBytes(Path+biome+".png",grid.EncodeToPNG());
                Log(biome+" "+window.Count+" views");
            }finally{
                RenderTexture.active=previous;
                Object.DestroyImmediate(tex);Object.DestroyImmediate(grid);RenderTexture.ReleaseTemporary(thumb);
            }
        }finally{Object.DestroyImmediate(window);}
    }
    static void Parity(DungeonGenerator_ChunkMesh g)
    {
        var rows=File.ReadAllLines(Path+"LayoutTests.txt");
        var sites=File.ReadAllLines(Path+"LayoutTests.txt.terrain").ToLookup(s=>int.Parse(s.Split(' ')[0]));
        int count=0;
        foreach(var line in rows.Take(24)){
            string[] row=line.Split(' ');
            g.seed=int.Parse(row[0]);g.biome=(DungeonBiome)int.Parse(row[1]);g.GenerateDataForValidation();
            uint hash=2166136261u,skyHash=2166136261u;
            for(int z=0;z<g.mapSize;z++)for(int x=0;x<g.mapSize;x++){
                bool f=g.IsFloorTile(new Vector3Int(x,0,z)),w=g.IsWallTile(new Vector3Int(x,1,z));
                Check(!f||!w,"Wall on floor");hash=unchecked((hash^(f?1u:w?2u:0u))*16777619u);
                if(g.IsVolcano){
                    bool sky=f&&!g.IsCeilingTile(new Vector3Int(x,g.mapHeight,z));
                    Check(sky==(g.Lava.Opening(x,z)!=VolcanicRoom.Cave),"Incorrect roof");
                    skyHash=unchecked((skyHash^(sky?1u:0u))*16777619u);
                }
            }
            Check(hash==uint.Parse(row[3])&&g.FloorTiles.Count==int.Parse(row[2]),$"Layout mismatch {line} client {g.FloorTiles.Count} {hash}");
            if(g.IsVolcano){
                Check(g.TerrainForValidation().SequenceEqual(sites[g.seed]),"Secrets mismatch "+line);
                Check(g.Lava.Signature()==uint.Parse(row[9]),"Lava height mismatch "+line+" client "+g.Lava.Signature());
                Check(skyHash==uint.Parse(row[10]),"Open sky mismatch "+line);
                for(int i=0;i<4;i++)Check(g.Rooms.Count(r=>r.type==RoomType.Normal&&(int)r.volcanic==i)==int.Parse(row[12+i]),"Variant count");
            }
            ++count;
        }
        Check(count==24,"Missing server samples");Log(count+" C++/C# maps matched");
    }
    static void Gameplay(DungeonGenerator_ChunkMesh g)
    {
        var sw=System.Diagnostics.Stopwatch.StartNew();
        g.GenerateDungeon();
        var root=g.transform.Find("DungeonRoot_ChunkMesh");
        var meshes=root.GetComponentsInChildren<MeshFilter>();
        Log($"{g.biome} {sw.ElapsedMilliseconds} ms / {meshes.Length} renderers / {meshes.Sum(f=>(long)f.sharedMesh.GetIndexCount(0)/3)} triangles");
        Check(g.SnowProps==null,"Unexpected snow");
        Check(root.GetComponentsInChildren<BreakableStructure>().Length==g.TerrainForValidation().Count(),"Breakables");
        Check(meshes.Any(m=>m.name.StartsWith(g.IsVolcano?"Lava_":"Clerestory_")),"Missing visuals");
        g.GetComponent<RoomObjectPlacer2>().PlaceRoomObjects();g.GetComponent<DungeonRoomPresentation>().Rebuild();
        Physics.SyncTransforms();
        if(g.IsVolcano){
            Check(meshes.Any(m=>m.name.StartsWith("CalderaSky_")),"Missing open sky");
            int outside=0,inside=0;
            foreach(var t in g.FloorTiles){
                bool sky=g.Lava.Opening(t.x,t.z)!=VolcanicRoom.Cave;
                if(sky?outside>=512:inside>=512)continue;
                var start=g.TileToWorldCenter(t)+Vector3.up*3;
                bool lid=Physics.RaycastAll(start,Vector3.up,12f,~0,QueryTriggerInteraction.Ignore)
                    .Any(h=>h.collider.name.StartsWith("CaveLid"));
                Check(lid!=sky,"Unexpected roof collider "+t);
                if(sky)outside++;else inside++;
                if(outside==512&&inside==512)break;
            }
            Check(outside==512&&inside==512,"Roof samples missing");
            Log($"{outside} open and {inside} enclosed ceiling probes matched");
            int checks=0;
            foreach(var tile in g.FloorTiles){
                if(!g.Lava.Hazard(tile))continue;
                var p=g.TileToWorld(tile)+new Vector3(.34f,1.42f,.73f);
                if(!Physics.Raycast(p,Vector3.down,out var hit,2,~0,QueryTriggerInteraction.Ignore)||!hit.collider.name.StartsWith("BasaltGround"))continue;
                Check(Mathf.Abs(hit.point.y-g.Lava.Ground(p))<.002f,"Wrong bed height");
                if(++checks>=512)break;
            }
            Check(checks>=128,"Too few bed samples");Log(checks+" bed collision samples matched");
        }
        var surface=g.GetComponent<NavMeshSurface>();surface.BuildNavMesh();
        var goal=g.TileToWorld(Vector3Int.FloorToInt(g.ExitRoom.bounds.center));goal.y=1;
        Check(NavMesh.SamplePosition(goal,out var end,6f,NavMesh.AllAreas),"No exit");
        if(g.IsVolcano){
            int area=NavMesh.GetAreaFromName("Lava");
            Check(area>0 && NavMesh.GetAreaCost(area)>20,"Incorrect NavMesh cost");
            Check(NavMesh.CalculateTriangulation().areas.Any(a=>a==area),"Missing lava area");
        }
        int routes=0;
        foreach(var start in g.GetAssignedStartRooms()){
            if(!NavMesh.SamplePosition(start.teamAnchorPosition,out var from,4f,NavMesh.AllAreas))continue;
            var path=new NavMeshPath();
            if(NavMesh.CalculatePath(from.position,end.position,NavMesh.AllAreas,path)&&path.status==NavMeshPathStatus.PathComplete)routes++;
        }
        Log($"{g.biome} {routes} routes to exit");Check(routes==g.GetAssignedStartRooms().Count(),"Missing NavMesh route");
        surface.RemoveData();
    }
}
