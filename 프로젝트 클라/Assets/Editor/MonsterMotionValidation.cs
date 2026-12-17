using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

// Batch-only tests on the production prefabs. No socket connection or saved scene.
[InitializeOnLoad]
public static class MonsterMotionValidation
{
    const string Key = "Retry.MonsterMotion";
    const string Folder = "Artifacts/MonsterMotion/";
    const string Report = Folder+"validation.txt";
    static void Log(string value) => File.AppendAllText(Report, value+"\n");
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    static MonsterMotionValidation()
    {
        if (!Application.isBatchMode) return;
        EditorApplication.playModeStateChanged += state =>
        {
            if (state!=PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Key,false)) return;
            SessionState.SetBool(Key,false);
            Play();
        };
    }

    public static void Batch()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Batch only");
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Report,"");
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        EditorSceneManager.playModeStartScene=null;
        SessionState.SetBool(Key,true);
        EditorApplication.EnterPlaymode();
    }

    static async void Play()
    {
        var online=typeof(NetworkRuntime).GetProperty("IsOnline");
        NavMeshDataInstance nav=default;
        try
        {
            Time.captureFramerate=60;
            QualitySettings.vSyncCount=0;
            await Awaitable.NextFrameAsync();
            var sources=new List<NavMeshBuildSource>{ new NavMeshBuildSource{
                shape=NavMeshBuildSourceShape.Box, size=new Vector3(40,.4f,40),
                transform=Matrix4x4.Translate(Vector3.down*.2f)} };
            nav=NavMesh.AddNavMeshData(NavMeshBuilder.BuildNavMeshData(NavMesh.GetSettingsByIndex(0),sources,
                new Bounds(Vector3.zero,new Vector3(45,8,45)),Vector3.zero,Quaternion.identity));
            var registry=new GameObject("Motion test").AddComponent<RemoteMonsterRegistry>();
            registry.MonsterPrefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Monster1.prefab");
            registry.ElitePrefab=Resources.Load<GameObject>("KnightElite");
            registry.BossPrefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/CombatContent/Prefabs/DungeonGuardian.prefab");
            online.SetValue(null,true);
            await Strike(registry,MonsterKind.NORMAL,"Attack",2.63f);
            await Strike(registry,MonsterKind.ELITE,"Attack",1.43f);
            await Strike(registry,MonsterKind.ELITE,"HeavyAttack",1.88f);
            await Strike(registry,MonsterKind.MUMMY,"Attack",2.78f);
            await Charges(registry);
            online.SetValue(null,false);
            await Local(registry.MonsterPrefab);
            await Local(registry.ElitePrefab);
            Log("PASS motion");
            EditorApplication.Exit(0);
        }
        catch(Exception e)
        {
            Log("FAIL "+e);
            Debug.LogException(e);
            EditorApplication.Exit(1);
        }
        finally
        {
            online.SetValue(null,false);
            if (nav.valid) nav.Remove();
        }
    }

    static GameObject Enter(RemoteMonsterRegistry registry, MonsterKind kind)
    {
        registry.OnEnterView(new MonsterEnterView{monsterId=1,monsterKind=(int)kind,posZ=-1,hp=100,maxHp=100});
        var actor=registry.GetActor(1);
        Check(actor.GetComponent<Monster>()?.enabled!=true && actor.GetComponent<NavMeshAgent>()?.enabled!=true,
            kind+" local navigation competes with server");
        var animator=actor.GetComponentInChildren<Animator>();
        animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;
        animator.Rebind();
        animator.Update(0);
        registry.OnMove(new MonsterMove{monsterId=1,aiState=(int)MonsterAiState.CHASE,posZ=-.25f});
        return actor;
    }

    static async Task Strike(RemoteMonsterRegistry registry, MonsterKind kind, string state, float expected)
    {
        var actor=Enter(registry,kind);
        var attack=actor.GetComponent<Monster_Attack>();
        var animator=actor.GetComponentInChildren<Animator>();
        await Awaitable.NextFrameAsync();
        registry.OnMove(new MonsterMove{monsterId=1,aiState=(int)MonsterAiState.ATTACK});
        if (kind==MonsterKind.MUMMY)
            registry.OnMummyBreath(new MummyBreathState{version=1,monsterId=1,serial=1,phase=1,dz=1});
        else if (state=="HeavyAttack")
        {
            long now=ServerClock.NowMs;
            registry.OnKnightTelegraph(new BossTelegraphData{monsterId=1,sequence=1,pattern=4,targetZ=6,radius=6,
                startTimeMs=now,resolveTimeMs=now+1100,endTimeMs=now+1150,serverTimeMs=now});
        }
        else registry.OnMonsterAttack(new MonsterAttackEvent{monsterId=1});
        Check(attack.BlocksPursuit && actor.transform.position.sqrMagnitude<.00001f,kind+" start pose");
        // An early chase snapshot must be retained for recovery, never blended into a swing.
        registry.OnMove(new MonsterMove{monsterId=1,aiState=(int)MonsterAiState.CHASE,posX=1,rotY=90});
        int frame=0;
        bool entered=false;
        while(attack.BlocksPursuit && frame<240)
        {
            if (frame==69 && state=="HeavyAttack")
                registry.OnKnightResolve(new BossResolveData{monsterId=1,sequence=1,pattern=4,radius=6});
            await Awaitable.NextFrameAsync();
            frame++;
            entered |= animator.GetCurrentAnimatorStateInfo(0).IsName(state);
            if (!attack.BlocksPursuit) break;
            Check(actor.transform.position.sqrMagnitude<.00001f && Vector3.Angle(actor.transform.forward,Vector3.forward)<.01f,
                kind+" "+state+" drift frame "+frame+" "+actor.transform.position);
            if (frame>1) Check(animator.GetFloat("Mspeed")<.01f,kind+" walking during attack");
        }
        Check(entered && Mathf.Abs(frame/60f-expected)<.09f,kind+" "+state+" length "+frame+" frames, entered "+entered);
        if(kind==MonsterKind.NORMAL)
        {
            var motion=actor.GetComponent<Monster_Animation>();
            Log($"Goblin planted samples {motion.PlantedSamples}, horizontal travel before {motion.AuthoredSlip:F4} m / after {motion.CorrectedSlip:F4} m");
            Check(motion.PlantedSamples>30 && motion.CorrectedSlip < motion.AuthoredSlip*.8f,"Foot sliding");
        }
        for(int i=0;i<15;i++)await Awaitable.NextFrameAsync();
        Check(actor.transform.position.x>.9f,kind+" stuck after attack");
        Log($"{kind} {state} held through animation exit ({frame/60f:F3}s), chase resumed");
        registry.OnLeaveView(1);
        await Awaitable.NextFrameAsync();
    }

    static async Task Charges(RemoteMonsterRegistry registry)
    {
        var mummy=Enter(registry,MonsterKind.MUMMY);
        var gas=new MummyBreathState{version=1,monsterId=1,serial=2,phase=3,dz=1};
        registry.OnMummyBreath(gas);
        registry.OnMove(new MonsterMove{monsterId=1,aiState=(int)MonsterAiState.ATTACK,posZ=.75f});
        for(int i=0;i<6;i++)await Awaitable.NextFrameAsync();
        Check(mummy.transform.position.sqrMagnitude<.00001f,"Mummy windup drift "+mummy.transform.position);
        gas.phase=4;
        registry.OnMummyBreath(gas);
        for(int i=0;i<10;i++)await Awaitable.NextFrameAsync();
        Check(mummy.transform.position.z>.6f,"Mummy charge lost");
        gas.phase=0;registry.OnMummyBreath(gas);
        registry.OnLeaveView(1);
        await Awaitable.NextFrameAsync();
        var boss=Enter(registry,MonsterKind.BOSS);
        registry.OnMove(new MonsterMove{monsterId=1,aiState=(int)MonsterAiState.ATTACK});
        long now=ServerClock.NowMs;
        registry.OnBossTelegraph(new BossTelegraphData{monsterId=1,sequence=1,pattern=2,targetZ=6,radius=1.65f,
            startTimeMs=now-1400,resolveTimeMs=now,endTimeMs=now+800,serverTimeMs=now});
        registry.OnMove(new MonsterMove{monsterId=1,aiState=(int)MonsterAiState.ATTACK,posZ=2f});
        for(int i=0;i<10;i++)await Awaitable.NextFrameAsync();
        Check(boss.transform.position.z>1.6f,"Boss charge lost");
        registry.OnLeaveView(1);
        await Awaitable.NextFrameAsync();
        Log("Mummy windup planted, mummy and boss charges travelled");
    }

    static async Task Local(GameObject prefab)
    {
        var target=new GameObject("Moving target"){tag="Player"};
        target.transform.position=Vector3.forward*4f;
        var actor=Object.Instantiate(prefab,Vector3.zero,Quaternion.identity);
        var attack=actor.GetComponent<Monster_Attack>();
        var agent=actor.GetComponent<NavMeshAgent>();
        for(int i=0;i<60 && !attack.BlocksPursuit;i++)await Awaitable.NextFrameAsync();
        Check(agent.isOnNavMesh && actor.transform.position.z>.05f,prefab.name+" failed to chase");
        target.transform.position=actor.transform.position+Vector3.forward;
        for(int i=0;i<10 && !attack.IsAttacking;i++)await Awaitable.NextFrameAsync();
        Check(attack.IsAttacking,prefab.name+" no attack");
        target.transform.position=actor.transform.position+Vector3.right*4f;
        int frame=0;
        var initial=actor.transform.position;
        var animator=actor.GetComponentInChildren<Animator>();
        var authored=initial;
        float drift=0, error=0;
        while(attack.BlocksPursuit && frame++<210)
        {
            await Awaitable.NextFrameAsync();
            if (!attack.BlocksPursuit) break;
            Check(agent.isStopped && !agent.hasPath,prefab.name+" resumed path at frame "+frame);
            drift=Mathf.Max(drift,Vector3.ProjectOnPlane(actor.transform.position-initial,Vector3.up).magnitude);
            if (animator.transform==actor.transform && animator.applyRootMotion) authored+=animator.deltaPosition;
            error=Mathf.Max(error,Vector3.ProjectOnPlane(actor.transform.position-authored,Vector3.up).magnitude);
        }
        Check(error<.02f,prefab.name+" extra motion during clip "+error);
        if(prefab.name=="Monster1")Check(drift<.02f,"Local goblin sliding "+drift);
        Check(frame>60 && frame<210,prefab.name+" attack duration "+frame);
        var end=actor.transform.position;
        for(int i=0;i<90;i++)await Awaitable.NextFrameAsync();
        Check(actor.transform.position.x>end.x+.05f,prefab.name+" did not resume");
        Log($"Local {prefab.name} stopped path for {frame} frames, root travel {drift:F3}m, extra motion {error:F4}m, chase resumed");
        Object.Destroy(actor);Object.Destroy(target);
        await Awaitable.NextFrameAsync();
    }
}
