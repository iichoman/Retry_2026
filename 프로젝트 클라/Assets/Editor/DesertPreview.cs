using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

// Interactive, isolated replica of the actual generator. Never changes the open scene or session.
public sealed class DesertPreview : EditorWindow
{
    [SerializeField] int seed=1211;
    [SerializeField] DungeonBiome biome=DungeonBiome.Desert;
    string ThemeName=>RoomMaps.Label((RoomMap)biome);
    internal DungeonGenerator_ChunkMesh Dungeon=>dungeon;
    internal bool LegacyVolcanoStudy;
    Scene scene;
    Camera view;
    DungeonAtmosphere atmosphere;
    RenderTexture target;
    Texture2D map;
    DungeonGenerator_ChunkMesh dungeon;
    readonly List<(string name, Pose pose)> shots=new();
    int index;
    Vector3 eye;
    float yaw,pitch;
    bool busy;
    string status="시드를 선택하고 사막 생성 버튼을 누르세요.";
    internal RenderTexture Image=>target;
    internal int Count=>shots.Count;
    internal string Label=>status;

    [MenuItem("Tools/Retry/Desert Ruins Preview")]
    static void Open()=>Explore(DungeonBiome.Desert);
    [MenuItem("Tools/Retry/Volcano Preview")]
    static void Volcano()=>Explore(DungeonBiome.Volcano);
    [MenuItem("Tools/Retry/Cloud Castle Preview")]
    static void Castle()=>Explore(DungeonBiome.Castle);
    static void Explore(DungeonBiome biome)
    {
        var window=GetWindow<DesertPreview>();
        if(window.biome!=biome)window.Cleanup();
        window.biome=biome;
        window.titleContent=new GUIContent(window.ThemeName);
        window.minSize=new Vector2(545,375);
        window.Show();
        if(!window.target&&!window.busy&&!EditorApplication.isPlayingOrWillChangePlaymode)window.Schedule();
    }
    void Schedule()
    {
        busy=true;status=ThemeName+" 생성 중…";
        EditorApplication.delayCall+=Generate;
    }
    void OnDisable(){EditorApplication.delayCall-=Generate;Cleanup();busy=false;}
    void Cleanup()
    {
        if(view)view.targetTexture=null;
        if(scene.IsValid())EditorSceneManager.ClosePreviewScene(scene);
        if(target){target.Release();DestroyImmediate(target);}
        if(map)DestroyImmediate(map);
        view=null;target=null;dungeon=null;map=null;shots.Clear();
    }
    void OnGUI()
    {
        using(new EditorGUI.DisabledScope(busy||EditorApplication.isPlayingOrWillChangePlaymode)){
            using(new EditorGUILayout.HorizontalScope()){
                GUILayout.Label("시드",GUILayout.Width(34));
                seed=EditorGUILayout.IntField(seed,GUILayout.MaxWidth(124));
                if(GUILayout.Button(ThemeName+" 생성",GUILayout.Height(25)))Schedule();
                if(GUILayout.Button("새 시드",GUILayout.Height(25))){seed=new System.Random().Next();Schedule();}
                using(new EditorGUI.DisabledScope(shots.Count==0)){
                    if(GUILayout.Button("이전 위치",GUILayout.Height(25)))ShowAt(index-1);
                    if(GUILayout.Button("다음 위치",GUILayout.Height(25)))ShowAt(index+1);
                    if(GUILayout.Button(biome==DungeonBiome.Desert?"전경":"시작점",GUILayout.Height(25)))ShowAt(shots.Count-1);
                }
            }
        }
        EditorGUILayout.LabelField(status);
        var rect=GUILayoutUtility.GetRect(1,1,GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true));
        if(!target||!dungeon)return;
        GUI.DrawTexture(rect,target,ScaleMode.ScaleToFit,false);
        float side=Mathf.Min(222,rect.width*.249f,rect.height*.52f);
        var mini=new Rect(rect.xMax-side-8,rect.y+8,side,side);
        GUI.DrawTexture(mini,map);
        var a=eye-(Vector3)dungeon.WorldOffset;
        var pos=new Vector2(mini.x+a.x*side/map.width,mini.yMax-a.z*side/map.height);
        EditorGUI.DrawRect(new Rect(pos.x-3,pos.y-3,6,6),Color.yellow);
        var ev=Event.current;
        if(!busy&&rect.Contains(ev.mousePosition)){
            if(ev.type==EventType.MouseDown&&ev.button==0&&mini.Contains(ev.mousePosition)){
                var point=ev.mousePosition-mini.position;
                int x=(int)(point.x*map.width/side),z=(int)((side-point.y)*map.height/side);
                var tile=dungeon.FloorTiles.OrderBy(t=>(t.x-x)*(t.x-x)+(t.z-z)*(t.z-z)).First();
                eye=dungeon.TileToWorldCenter(tile)+Vector3.up*2.85f;pitch=-3;
                status=$"시드 {dungeon.seed}    ·    자유 탐색    ·    타일 {tile.x}, {tile.z}";
                Render();ev.Use();
            }else if(ev.type==EventType.MouseDrag&&ev.button==0){
                yaw+=ev.delta.x*.24f;pitch=Mathf.Clamp(pitch+ev.delta.y*.24f,-74,87);Render();ev.Use();
            }else if(ev.type==EventType.ScrollWheel){
                eye.y=Mathf.Clamp(eye.y+ev.delta.y*.44f,2.2f,82);Render();ev.Use();
            }
        }
        EditorGUILayout.LabelField("미니맵 클릭으로 이동    ·    드래그로 회전    ·    휠로 높이 조절    ·    청록색은 탈출 지점");
    }
    internal void Generate(DungeonBiome kind,int mapSeed)
    {
        biome=kind;seed=mapSeed;Generate();
    }
    internal void Generate()
    {
        Cleanup();
        try{
            scene=EditorSceneManager.NewPreviewScene();
            var root=new GameObject(ThemeName+" preview");
            SceneManager.MoveGameObjectToScene(root,scene);
            dungeon=root.AddComponent<DungeonGenerator_ChunkMesh>();
            dungeon.biome=biome;dungeon.seed=seed;
            dungeon.LegacyVolcanoStudy=LegacyVolcanoStudy;
            dungeon.generateOnStart=dungeon.randomizeSeedOnGenerate=false;
            dungeon.createFloorCollider=dungeon.createWallCollider=dungeon.createCeilingCollider=false;
            dungeon.GenerateDungeon();
            view=new GameObject("Desert explorer").AddComponent<Camera>();
            SceneManager.MoveGameObjectToScene(view.gameObject,scene);
            view.enabled=false;view.scene=scene;
            view.overrideSceneCullingMask=EditorSceneManager.GetSceneCullingMask(scene);
            view.GetUniversalAdditionalCameraData().renderShadows=true;
            atmosphere=DungeonAtmosphere.Install(dungeon,root.transform,view);
            view.nearClipPlane=.08f;view.farClipPlane=480;view.fieldOfView=62;
            view.clearFlags=CameraClearFlags.SolidColor;view.backgroundColor=new Color(.55f,.76f,.83f);
            target=new RenderTexture(1440,810,24){hideFlags=HideFlags.HideAndDontSave};
            target.Create();view.targetTexture=target;
            int size=dungeon.mapSize;
            map=new Texture2D(size,size,TextureFormat.RGBA32,false){hideFlags=HideFlags.HideAndDontSave};
            var pixels=new Color32[size*size];
            Array.Fill(pixels,new Color32(56,41,40,255));
            foreach(var t in dungeon.FloorTiles)pixels[t.z*size+t.x]=dungeon.IsVolcano && dungeon.Lava.Hazard(t)?new Color32(255,84,16,255):
                dungeon.IsDesert?new Color32(235,185,125,255):new Color32(167,186,211,255);
            if(dungeon.ExitRoom!=null)foreach(var t in dungeon.ExitRoom.floorTiles)pixels[t.z*size+t.x]=new Color32(58,207,198,255);
            map.SetPixels32(pixels);map.Apply(false,true);
            FindViews();
            ShowAt(0);
        }catch(Exception error){Cleanup();status=error.Message;Debug.LogException(error);}
        finally{busy=false;Repaint();}
    }

    void FindViews()
    {
        Vector3 Center(BoundsInt b)=>dungeon.TileToWorld(new Vector3Int(b.xMin+b.size.x/2,0,b.zMin+b.size.z/2));
        void Add(string name,Vector3 p,float yaw,float pitch){
            var t=dungeon.WorldToTile(p);t.y=0;
            if(dungeon.IsFloorTile(t))shots.Add((name,new Pose(p,Quaternion.Euler(pitch,yaw,0))));
        }
        if(dungeon.IsCastle||dungeon.IsVolcano){
            // Choose viewpoints from generated floor cells, never fixed world coordinates.
            var halls=dungeon.Rooms.Where(r=>r.type==RoomType.Normal).OrderByDescending(r=>r.floorTiles.Count);
            if(dungeon.IsCastle){
                foreach(var r in halls.Take(9)){
                    var b=r.bounds;
                    bool z=b.size.z>=b.size.x;
                    var pos=Center(b)+Vector3.up*3.04f;
                    float distance=Mathf.Min(12,Mathf.Max(b.size.x,b.size.z)*.39f);
                    var forward=z?Vector3.forward:Vector3.left;
                    float yaw=z?0:-90;
                    Add("대성당 중앙 통로",pos-forward*distance,yaw,-11);
                    Add("채광 회랑",pos-forward*(distance*.52f),yaw+37,-13);
                }
            }else{
                foreach(var variant in new[]{VolcanicRoom.Caldera,VolcanicRoom.Canyon,VolcanicRoom.Island})
                foreach(var r in halls.Where(r=>r.volcanic==variant).Take(4)){
                    var b=r.bounds;
                    string label=variant==VolcanicRoom.Caldera?"분화구":variant==VolcanicRoom.Island?"용암 섬":"현무암 협곡";
                    var center=new Vector3Int(b.xMin+b.size.x/2,0,b.zMin+b.size.z/2);
                    var toward=r.floorTiles.Where(t=>dungeon.Lava.Hazard(t)).OrderBy(t=>t.x).ThenBy(t=>t.z).ToList();
                    var focus=center;
                    if(variant==VolcanicRoom.Caldera && toward.Count>0)
                        focus=new Vector3Int((int)toward.Average(t=>t.x),0,(int)toward.Average(t=>t.z));
                    var dir=variant==VolcanicRoom.Canyon?(b.size.x>b.size.z?Vector3.right:Vector3.forward):((Vector3)(focus-center)).normalized;
                    if(dir.sqrMagnitude<.01f)dir=Vector3.forward;
                    var from=(Vector3)center-dir*(Mathf.Max(b.size.x,b.size.z)*.31f);
                    bool Clear(Vector3Int t){
                        if(dungeon.Lava.Uneven(t,1))return false;
                        for(int a=-1;a<=1;a++)for(int j=-1;j<=1;j++)
                            if(!dungeon.IsFloorTile(t+new Vector3Int(a,0,j)))return false;
                        return true;
                    }
                    var dry=r.floorTiles.Where(Clear).OrderBy(t=>t.x).ThenBy(t=>t.z).ToList();
                    if(dry.Count==0)continue;
                    var t0=dry.OrderBy(t=>((Vector3)t-from).sqrMagnitude).First();
                    float yaw=Vector3.SignedAngle(Vector3.forward,focus==t0?dir:(Vector3)(focus-t0),Vector3.up);
                    Add(label+" 진입로",dungeon.TileToWorldCenter(t0)+Vector3.up*2.88f,yaw,-8);
                    var middle=dry.OrderBy(t=>(t-center).sqrMagnitude).First();
                    Add(label+" 중앙",dungeon.TileToWorldCenter(middle)+Vector3.up*2.9f,yaw+29,-9);
                    var doors=r.doorwayFloorTiles.Where(Clear).OrderByDescending(t=>(t-focus).sqrMagnitude)
                        .ThenBy(t=>t.x).ThenBy(t=>t.z).Take(1);
                    foreach(var door in doors){
                        var aim=(center-door);
                        var back=door-Vector3Int.RoundToInt(((Vector3)aim).normalized*4f);
                        if(!Clear(back))back=door;
                        Add(label+" 동굴 출구",dungeon.TileToWorldCenter(back)+Vector3.up*2.82f,
                            Vector3.SignedAngle(Vector3.forward,center-back,Vector3.up),-5);
                    }
                    if(variant==VolcanicRoom.Island && dungeon.Lava.Opening(middle.x,middle.z)==variant)
                        Add(label+" 전경",dungeon.TileToWorldCenter(middle)+Vector3.up*23,0,84);
                }
                foreach(var r in halls.Where(r=>r.volcanic==VolcanicRoom.Cave).Take(4)){
                    var wet=r.floorTiles.Where(t=>dungeon.Lava.Centimetres(t.x,t.z)>35).ToList();
                    if(wet.Count<10)continue;
                    var bank=wet.OrderBy(t=>t.z).ThenBy(t=>t.x).First();
                    var candidate=r.floorTiles.Where(t=>!dungeon.Lava.Uneven(t,1))
                        .OrderBy(t=>Mathf.Abs((t-bank).sqrMagnitude-86)).ThenBy(t=>t.x).ThenBy(t=>t.z);
                    foreach(var t in candidate.Take(40)){
                        Vector3 dir=bank-t;
                        bool sight=true;
                        for(int i=1;i<18;i++){
                            var s=Vector3Int.RoundToInt((Vector3)t+dir*(i/18f));
                            if(!r.floorTiles.Contains(s)){sight=false;break;}
                        }
                        if(!sight)continue;
                        float yaw=Vector3.SignedAngle(Vector3.forward,dir,Vector3.up);
                        var eye=dungeon.TileToWorldCenter(t)+Vector3.up*2.78f;
                        Add("용암 지대",eye,yaw+18,4);
                        Add("주상절리",eye,yaw-26,1);break;
                    }
                }
                foreach(var site in dungeon.SecretApproaches().Take(2)){
                    var dir=site.facing;
                    var t=site.tile;
                    Add("비밀방 입구",dungeon.TileToWorldCenter(t)+Vector3.up*2.68f,Vector3.SignedAngle(Vector3.forward,dir,Vector3.up),-4);
                }
            }
            foreach(var start in dungeon.GetAssignedStartRooms().Take(1))
                Add("시작 지점",Center(start.bounds)+new Vector3(0,2.85f,-3),6,-4);
            return;
        }
        var courts=dungeon.Rooms.Where(r=>r.type==RoomType.Normal&&r.bounds.size.z>=r.bounds.size.x)
            .OrderByDescending(r=>r.bounds.size.z).ToArray();
        foreach(var r in courts){
            var h=DungeonSetDressing.Hash(dungeon.seed^0x54555251,r.bounds.xMin,r.bounds.zMin);
            if((h&16)==0)continue;
            Add("햇살이 드는 안뜰",Center(r.bounds)+new Vector3(-2.2f,2.68f,-3.9f),2,-3);
        }
        if(dungeon.DesertObelisk is Vector3 tower){
            var candidates=dungeon.Rooms.Select(r=>Center(r.bounds)).Concat(dungeon.GetAssignedStartRooms().Select(s=>Center(s.bounds)));
            foreach(var pos in candidates.Where(p=>(tower-p).magnitude>44&&(tower-p).magnitude<147)
                .OrderBy(p=>Mathf.Abs(Vector3.SignedAngle(Vector3.forward,tower-p,Vector3.up)-22)).Take(5)){
                float angle=Vector3.SignedAngle(Vector3.forward,tower-pos,Vector3.up);
                var orientation=Quaternion.Euler(0,angle-18,0);
                Add("태양신전 진입로",pos+orientation*new Vector3(-2.3f,2.82f,-4.8f),angle-18,-5);
                Add("멀리 보이는 태양의 탑",pos+new Vector3(.4f,2.9f,-1.7f),angle-17,-6);
            }
            var exitCenter=Center(dungeon.ExitRoom.bounds);
            var approach=exitCenter+(exitCenter-tower).normalized*9;
            Add("태양의 탑",approach+Vector3.up*3,Vector3.SignedAngle(Vector3.forward,tower-approach,Vector3.up),-22);
        }
        foreach(var r in dungeon.Rooms.Where(r=>r.type!=RoomType.Normal))
            Add(r.type==RoomType.Boss?"보스 제단":r.type==RoomType.Exit?"탈출 광장":"보물 신전",
                Center(r.bounds)+new Vector3(.2f,3.2f,-9),-28,-5);
        foreach(var r in courts.Take(5))Add("열주 회랑",Center(r.bounds)+new Vector3(2.3f,2.8f,-12),-9,-3);
        foreach(var start in dungeon.GetAssignedStartRooms().Take(4))
            Add("시작 지점",Center(start.bounds)+new Vector3(0,2.85f,-3),6,-1);
        var centralCourt=dungeon.Rooms.OrderBy(r=>Center(r.bounds).sqrMagnitude).First();
        Add("유적 전경",Center(centralCourt.bounds)+Vector3.up*41,26,38);
    }
    internal void ShowAt(int i)
    {
        if(shots.Count==0)return;
        index=(i+shots.Count)%shots.Count;
        var shot=shots[index];eye=shot.pose.position;
        yaw=shot.pose.rotation.eulerAngles.y;pitch=Mathf.DeltaAngle(0,shot.pose.rotation.eulerAngles.x);
        status=$"시드 {dungeon.seed}    ·    {shot.name}    ·    위치 {index+1} / {shots.Count}    ·    방 {dungeon.Rooms.Count}개";
        Render();
    }
    void Render()
    {
        view.transform.SetPositionAndRotation(eye,Quaternion.Euler(pitch,yaw,0));
        atmosphere.RenderPreview(target);
        Repaint();
    }
}
