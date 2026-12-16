using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

// A temporary, renderer-only copy. No scene writes, server connection or navigation rebuild.
public sealed class SnowCavePreview : EditorWindow
{
    [SerializeField] int seed = 1211;
    [SerializeField] float roughness = .78f;
    [SerializeField] CaveTheme theme;
    Scene scene;
    Camera view;
    DungeonAtmosphere atmosphere;
    RenderTexture target;
    Texture2D map;
    List<Pose> shots;
    int index;
    bool generating;
    bool showSample=true;
    float sampleTime=.42f;
    DungeonGenerator_ChunkMesh dungeon;
    GameObject sample;
    string status = "시드를 정하고 생성 버튼을 누르세요.";

    [MenuItem("Tools/Retry/Snow Cave Preview")]
    static void Open()
    {
        var window=GetWindow<SnowCavePreview>("설원 동굴");
        window.minSize=new Vector2(480,360);
        window.Show();
    }

    void OnEnable()
    {
        if(!theme)theme=Resources.Load<CaveTheme>("SnowCave");
    }
    void OnDisable()
    {
        EditorApplication.delayCall-=Generate;
        Cleanup();
        generating=false;
    }
    void Cleanup()
    {
        if(view)view.targetTexture=null;
        if(scene.IsValid())EditorSceneManager.ClosePreviewScene(scene);
        if(target){target.Release();DestroyImmediate(target);}
        if(map)DestroyImmediate(map);
        dungeon=null;
        sample=null;
        shots=null;
    }
    void OnGUI()
    {
        using(new EditorGUI.DisabledScope(generating||EditorApplication.isPlayingOrWillChangePlaymode))
        {
            seed=EditorGUILayout.IntField("시드",seed);
            roughness=EditorGUILayout.Slider("암벽 굴곡",roughness,0,1);
            theme=(CaveTheme)EditorGUILayout.ObjectField("동굴 테마",theme,typeof(CaveTheme),false);
            using(new EditorGUILayout.HorizontalScope())
            {
                if(GUILayout.Button("던전 생성",GUILayout.Height(26)))
                {
                    generating=true;
                    status="동굴을 생성하고 있습니다…";
                    EditorApplication.delayCall+=Generate;
                }
                using(new EditorGUI.DisabledScope(shots==null||shots.Count==0))
                {
                    if(GUILayout.Button("이전 위치",GUILayout.Height(26)))Step(-1);
                    if(GUILayout.Button("다음 위치",GUILayout.Height(26)))Step(1);
                }
            }
        }
        using(new EditorGUI.DisabledScope(generating||shots==null||shots.Count==0))
        {
            EditorGUI.BeginChangeCheck();
            showSample=EditorGUILayout.ToggleLeft("고드름과 눈사람 연출 예시 (실제 위치는 서버에서 결정)",showSample);
            if(showSample)sampleTime=EditorGUILayout.Slider("낙하 및 파괴 (초)",sampleTime,0f,2.4f);
            if(EditorGUI.EndChangeCheck()&&shots!=null&&shots.Count>0)Step(0);
        }
        EditorGUILayout.LabelField(status);
        var rect=GUILayoutUtility.GetRect(1,1,GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true));
        if(!target||shots==null||shots.Count==0)return;
        GUI.DrawTexture(rect,target,ScaleMode.ScaleToFit,false);
        float side=Mathf.Min(200,rect.width*.23f,rect.height*.45f);
        Rect mini=new Rect(rect.xMax-side-6,rect.y+6,side,side);
        GUI.DrawTexture(mini,map);
        Vector3 p=shots[index].position;
        EditorGUI.DrawRect(new Rect(mini.center.x+p.x*side/map.width-3,mini.center.y-p.z*side/map.height-3,6,6),Color.yellow);
    }
    internal RenderTexture Image => target;
    internal void Generate()
    {
        Cleanup();
        try
        {
            scene=EditorSceneManager.NewPreviewScene();
            var root=new GameObject("Cave preview");
            SceneManager.MoveGameObjectToScene(root,scene);
            var g=root.AddComponent<DungeonGenerator_ChunkMesh>();
            dungeon=g;
            g.biome=DungeonBiome.SnowCave;g.seed=seed;g.randomizeSeedOnGenerate=false;
            g.caveRoughness=roughness;g.caveTheme=theme;
            g.createWallCollider=g.createFloorCollider=g.createCeilingCollider=false;
            g.GenerateDungeon();
            shots=SnowCaveValidation.Viewpoints(g);
            if(shots.Count==0)throw new InvalidOperationException("미리 볼 수 있는 복도가 없습니다.");
            view=new GameObject("Preview camera").AddComponent<Camera>();
            SceneManager.MoveGameObjectToScene(view.gameObject,scene);
            view.enabled=false;
            view.scene=scene;
            view.overrideSceneCullingMask=EditorSceneManager.GetSceneCullingMask(scene);
            atmosphere=DungeonAtmosphere.Install(g,root.transform,view);
            view.fieldOfView=66;view.nearClipPlane=.06f;view.farClipPlane=128;
            view.clearFlags=CameraClearFlags.SolidColor;
            view.backgroundColor=theme?theme.haze:Color.gray;
            target=new RenderTexture(1280,720,24){hideFlags=HideFlags.HideAndDontSave};
            target.Create();
            view.targetTexture=target;
            map=new Texture2D(g.mapSize,g.mapSize,TextureFormat.RGBA32,false){hideFlags=HideFlags.HideAndDontSave};
            var pixels=new Color32[g.mapSize*g.mapSize];
            Array.Fill(pixels,new Color32(13,24,38,255));
            foreach(var tile in g.FloorTiles)pixels[tile.z*g.mapSize+tile.x]=new Color32(164,213,236,255);
            map.SetPixels32(pixels);map.Apply(false,true);
            index=0;Step(0);
        }
        catch(Exception e){Cleanup();status=e.Message;Debug.LogException(e);}
        finally{generating=false;Repaint();}
    }
    internal void Sample(float seconds)
    {
        showSample=true;sampleTime=seconds;Step(0);
    }
    void ShowSample(Pose shot)
    {
        if(sample)DestroyImmediate(sample);
        if(!showSample)return;
        sample=new GameObject("Snow interaction preview");
        sample.transform.SetParent(dungeon.transform,false);
        var forward=Vector3.ProjectOnPlane(shot.forward,Vector3.up).normalized;
        var right=Vector3.Cross(Vector3.up,forward);
        var eye=shot.position;
        Vector3 Site(float depth,float side)
        {
            var p=eye+forward*depth+right*side;p.y=1;
            if(!dungeon.IsFloorTile(dungeon.WorldToTile(p-Vector3.up)))p-=right*side;
            return p;
        }
        const int impact=SnowPropView.WarningMs+SnowPropView.FallMs;
        int now=Mathf.RoundToInt(sampleTime*1000);
        void Place(Vector3 p,int kind)
        {
            var anchor=new GameObject("Preview prop").transform;
            anchor.SetParent(sample.transform,false);anchor.position=p;
            Vector3 dir=Vector3.ProjectOnPlane(eye-p,Vector3.up).normalized;
            var s=new EnvironmentState{kind=kind,id=1,x=p.x,y=p.y,z=p.z,width=kind==SnowPropView.Icicle?3.3f:1f,dx=dir.x,dz=dir.z};
            var prop=new SnowPropView(dungeon.SnowProps,anchor,s);
            if(now>=impact){s.state=3;prop.Apply(s,true,impact);}
            else if(kind==SnowPropView.Icicle){
                s.state=now<SnowPropView.WarningMs?1:2;
                s.deadline=s.state==1?SnowPropView.WarningMs:impact;
                prop.Apply(s,true,now);
            }
            prop.Render(now);
        }
        Place(Site(3.7f,-1.32f),SnowPropView.Snowman);
        Place(Site(6.15f,.35f),SnowPropView.Icicle);
    }
    void Step(int delta)
    {
        index=(index+delta+shots.Count)%shots.Count;
        var shot=shots[index];
        ShowSample(shot);
        view.transform.SetPositionAndRotation(shot.position,shot.rotation);
        atmosphere.RenderPreview(target);
        status=$"지형 미리보기   ·   위치 {index+1} / {shots.Count}   ·   노란 점이 카메라 위치입니다.";
        Repaint();
    }
}
