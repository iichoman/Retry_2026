using System;
using System.IO;
using System.Linq;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

public static class TerrainValidation
{
    const string Path="Artifacts/Collapse/";
    static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
    static void Report(string message)=>File.AppendAllText(Path+"unity.txt",message+"\n");
    static bool movie;
    public static void Movie(){movie=true;Batch();}

    public static void Batch()
    {
        if(!Application.isBatchMode)throw new InvalidOperationException("Batch only");
        Directory.CreateDirectory(Path);
        const int fps=24,frames=108,samplesPerFrame=24000/fps;
        if(movie)Directory.CreateDirectory(Path+"Frames");
        var audio=movie?new float[frames*3*samplesPerFrame]:null;
        File.WriteAllText(Path+"unity.txt","");
        try
        {
            var scene=EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
            var g=scene.GetRootGameObjects().SelectMany(o=>o.GetComponentsInChildren<DungeonGenerator_ChunkMesh>(true)).First();
            g.randomizeSeedOnGenerate=false;
            var output=new System.Collections.Generic.List<string>();
            foreach(int seed in new[]{1211,12345,int.MaxValue,0,7,1})
            foreach(var mode in new[]{DungeonBiome.SnowCave,DungeonBiome.Desert})
            {
                g.biome=mode;g.seed=seed;
                g.GenerateDataForValidation();
                output.AddRange(g.TerrainForValidation());
            }
            File.WriteAllLines(Path+"sites.txt",output);
            string server="Artifacts/DesertLayoutTests.txt.terrain";
            if(File.Exists(server))
            {
                var seeds=output.Select(line=>line.Split(' ')[0]).ToHashSet();
                var serverRows=File.ReadLines(server).Where(line=>seeds.Contains(line.Split(' ')[0])).ToHashSet();
                Check(output.Count==serverRows.Count&&serverRows.SetEquals(output),"Server/client sites differ");
                Report($"PASS {output.Count} matching structures in 12 layouts");
            }
            Check(!ShaderUtil.ShaderHasError(Resources.Load<Shader>("TerrainFracture")),"Fracture shader");
            Check(!ShaderUtil.ShaderHasError(Resources.Load<Shader>("CollapseDust")),"Powder shader");
            var client=new GameObject("Simulated terrain receiver").AddComponent<EnvironmentClient>();
            foreach(var biome in new[]{DungeonBiome.SnowCave,DungeonBiome.Desert})
            {
                g.seed=1211;g.biome=biome;g.GenerateDungeon();
                client.BeginDungeon(g);
                var root=g.transform.Find("DungeonRoot_ChunkMesh");
                var sites=root.GetComponentsInChildren<BreakableStructure>();
                var effects=root.GetComponentInChildren<CollapseEffects>();
                effects.BeginPreview();
                Physics.SyncTransforms();
                var before=root.GetComponentsInChildren<MeshCollider>().Select(c=>c.sharedMesh).ToArray();
                long Faces(string name)=>before.Where(m=>m.name.StartsWith(name)).Sum(m=>(long)m.GetIndexCount(0)/3);
                long floor=Faces(g.IsCave?"SnowGround":"DesertGround");
                Check(floor>0&&floor<g.FloorTiles.Count,"no floor simplification");
                Report($"{biome} {sites.Length} sites, floor triangles {2*g.FloorTiles.Count} -> {floor}, walls {Faces(g.IsCave?"CaveCollision":"DesertCollision")}");
                var camera=new GameObject("Inspection camera").AddComponent<Camera>();
                camera.enabled=false;camera.nearClipPlane=.055f;camera.farClipPlane=250;camera.fieldOfView=64;
                camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=g.IsCave?Color.gray:Color.cyan;
                var atmosphere=DungeonAtmosphere.Install(g,root,camera);
                var target=new RenderTexture(960,540,24);
                target.Create();camera.targetTexture=target;
                void Shot(string name)
                {
                    atmosphere.RenderPreview(target);
                    var previous=RenderTexture.active;
                    RenderTexture.active=target;
                    var tex=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
                    tex.ReadPixels(new Rect(0,0,target.width,target.height),0,0);tex.Apply();
                    if(name.StartsWith("Frames/"))File.WriteAllBytes(Path+name+".jpg",tex.EncodeToJPG(96));
                    else File.WriteAllBytes(Path+name+".png",tex.EncodeToPNG());
                    RenderTexture.active=previous;
                    Object.DestroyImmediate(tex);
                }
                int shown=0;
                foreach(var s in sites)
                {
                    var box=s.GetComponent<BoxCollider>();
                    var nav=s.GetComponent<NavMeshObstacle>();
                    Check(box&&box.enabled&&nav&&nav.carving,"missing box/carver");
                    var tile=s.Anchor;
                    var center=s.transform.position;
                    var t=g.WorldToTile(center);t.y=0;
                    Check(!g.IsFloorTile(t),"opened early");
                    bool capture=(shown&(1<<s.Type))==0 && (s.Type!=2||box.size.y>6);
                    Vector3 front=s.Type==1?s.transform.forward:box.size.z>box.size.x?Vector3.right:Vector3.forward;
                    Vector3 side=Vector3.Cross(Vector3.up,front);
                    void Sequence(int stage,int first,int length)
                    {
                        if(!movie)return;
                        int start=(s.Type-1)*frames+first;
                        if(stage>=0)
                        {
                            var sound=CollapseEffects.PreviewSound(g.IsCave,stage);
                            for(int i=0;i<sound.Length;i++)audio[start*samplesPerFrame+i]+=sound[i]*(stage==2?.82f:.49f);
                        }
                        var pos=camera.transform.position;
                        var rot=camera.transform.rotation;
                        for(int i=0;i<length;i++)
                        {
                            float age=i/(float)fps;
                            if(stage>=0)effects.SamplePreview(age);
                            float t=(first+i)/(float)frames;
                            camera.transform.position=pos+(side*.33f-front*.25f)*(t-.5f);
                            camera.transform.LookAt(center+Vector3.up*(s.Type==2?3.36f-1.78f*Mathf.SmoothStep(0,1,Mathf.Clamp01((t-.38f)*2.6f)):1.65f));
                            var shotPos=camera.transform.position;
                            var shotRot=camera.transform.rotation;
                            Player_Camera_Controller.SampleTerrainImpact(ref shotPos,ref shotRot,age,stage<0?0:stage==2?.75f:.24f);
                            camera.transform.SetPositionAndRotation(shotPos,shotRot);
                            Shot($"Frames/{start+i:D4}");
                        }
                        camera.transform.SetPositionAndRotation(pos,rot);
                    }
                    if(capture)
                    {
                        shown|=1<<s.Type;
                        camera.transform.position=center+front*(s.Type==1?4.95f:s.Type==2?7.64f:6.85f)+Vector3.up*2.04f+side*(s.Type==1?.05f:s.Type==2?1.95f:1.48f);
                        camera.transform.LookAt(center+Vector3.up*(s.Type==2?3.36f:1.65f));
                        Shot("Before"+s.Type);
                        Sequence(-1,0,12);
                    }
                    byte[] Packet(int hits,int snapshot=0,int other=0)
                    {
                        var p=center+front*1.035f+side*(hits==1?-.26f:.24f)+Vector3.up*(hits==1?1.14f:1.48f);
                        bool drop=s.Type==3&&hits==s.Strength;
                        if(drop)p.y=center.y+2.55f;
                        var dir=drop?Vector3.down:(-front+side*.28f).normalized;
                        var data=new[]{2,g.seed+other,s.Type,tile.x,tile.z,hits,snapshot,31,drop?4:0}.SelectMany(BitConverter.GetBytes);
                        return data.Concat(new[]{p.x,p.y,p.z,dir.x,dir.y,dir.z}.SelectMany(BitConverter.GetBytes)).ToArray();
                    }
                    client.ReceiveTerrain(Packet(s.Strength,0,1));client.ReceiveTerrain(Packet(s.Strength+1));
                    Check(s.Hits==0,"foreign state");
                    int verts=s.GetComponentInChildren<MeshFilter>().sharedMesh.vertexCount;
                    client.ReceiveTerrain(Packet(1,capture?0:1));
                    if(capture){Sequence(0,12,13);effects.SamplePreview(.18f);Shot("Hit"+s.Type);}
                    client.ReceiveTerrain(Packet(2,capture?0:1));client.ReceiveTerrain(Packet(1));
                    Check(s.Hits==2&&box.gameObject.activeSelf,"stale update");
                    if(capture)
                    {
                        Check(s.GetComponentInChildren<MeshFilter>().sharedMesh.vertexCount>verts,"no local chipping");
                        Sequence(1,25,13);
                        effects.SamplePreview(1.3f);Shot("Damaged"+s.Type);
                    }
                    int count=g.FloorTiles.Count;
                    client.ReceiveTerrain(Packet(s.Strength,capture?0:1));client.ReceiveTerrain(Packet(s.Strength));
                    Check(!s.gameObject.activeSelf&&g.IsFloorTile(t)&&!g.IsWallTile(t),"logical collision");
                    Check(g.FloorTiles.Count-count==(s.Type==1?47:s.Type==2?4:12),"wrong footprint "+(g.FloorTiles.Count-count));
                    Physics.SyncTransforms();
                    Check(Physics.Raycast(center+Vector3.up*.84f,Vector3.down,out var hit,1.15f,~0,QueryTriggerInteraction.Ignore)&&
                        Mathf.Abs(hit.point.y-1)<.02f,"missing floor "+s.Anchor);
                    Check(!Physics.CheckSphere(center+Vector3.up,.33f,~0,QueryTriggerInteraction.Ignore),"residual collider "+s.Anchor);
                    if(capture)
                    {
                        RemoteLootRegistry loot=null;
                        if(g.IsCave)
                        {
                            var chest=center-s.transform.forward*4.5f;
                            loot=new GameObject("Chest receiver").AddComponent<RemoteLootRegistry>();
                            loot.OnSpawn(new LootSpawnData {lootId=1,sourceMonsterId=-810000,posX=chest.x,posY=chest.y,posZ=chest.z,entries=new ItemStack[8]});
                        }
                        effects.SamplePreview(.39f);Shot("Break"+s.Type);
                        var parts=effects.GetComponentsInChildren<MeshFilter>().Where(m=>m.name.EndsWith("fracture")||m.name=="Fallen drum").ToArray();
                        Check(parts.Length>=3&&parts.Length<=12&&parts.All(x=>x.sharedMesh.vertexCount>=9),"missing solid pieces");
                        Report($"PASS {s.Type} fragments {parts.Length}, no collider on debris");
                        Check(effects.GetComponentsInChildren<Collider>(true).Length==0,"blocking shards");
                        effects.SamplePreview(.74f);Shot("Impact"+s.Type);
                        Sequence(2,38,frames-38);
                        effects.SamplePreview(3.1f);Shot("Open"+s.Type);
                        if(loot)
                        {
                            Object.DestroyImmediate(loot.transform.GetChild(0).gameObject);
                            Object.DestroyImmediate(loot.gameObject);
                        }
                    }
                }
                Check(shown==(g.IsCave?2:12),"missing target types");
                Check(before.SequenceEqual(root.GetComponentsInChildren<MeshCollider>().Select(c=>c.sharedMesh)),"recooked static colliders");
                Report("PASS solid, damaged, packet replay, opened, support and static mesh reuse "+biome);
                camera.targetTexture=null;target.Release();Object.DestroyImmediate(target);Object.DestroyImmediate(camera.gameObject);
            }
            Check(!ShaderUtil.ShaderHasError(Resources.Load<Shader>("TerrainFracture")),"Shader compile");
            Check(!ShaderUtil.ShaderHasError(Resources.Load<Shader>("CollapseDust")),"Dust shader compile");
            g.biome=DungeonBiome.Stone;g.GenerateDataForValidation();
            Check(!g.TerrainForValidation().Any(),"stone map changed");
            if(movie)
            {
                using var track=new BinaryWriter(File.Create(Path+"Collapse.f32"));
                foreach(float sample in audio)track.Write(sample);
            }
            Report("PASS terrain validation");
            EditorApplication.Exit(0);
        }
        catch(Exception error){Report(error.ToString());Debug.LogException(error);EditorApplication.Exit(1);}
    }
}
