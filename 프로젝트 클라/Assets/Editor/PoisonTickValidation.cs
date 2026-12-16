using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using UnityEditor;
using UnityEngine;

// Batch-only fixture. Feed wire packets into the normal session handler without connecting.
public static class PoisonTickValidation
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        File.AppendAllText("Artifacts/PoisonTick.txt", "PASS " + message + "\n");
    }

    public static void Batch()
    {
        Directory.CreateDirectory("Artifacts");
        File.WriteAllText("Artifacts/PoisonTick.txt", "");
        var root = new GameObject("Poison tick test");
        int result = 1;
        try
        {
            Check(Marshal.SizeOf<CombatEvent>() == 28 && Marshal.OffsetOf<CombatEvent>("flags").ToInt32() == 24
                && CombatEvent.NoHitReaction == 2, "Combat event wire layout");
            var boot = root.AddComponent<NetworkBootstrap>();
            var id = root.AddComponent<LocalIdentity>();
            id.SetLocalClientId(1);
            var players = root.AddComponent<RemotePlayerRegistry>();
            var monsters = root.AddComponent<RemoteMonsterRegistry>();
            var player = new GameObject("Local");
            player.transform.SetParent(root.transform);
            var hp = player.AddComponent<Player_State>();
            var defense = player.AddComponent<PlayerDefenseController>();
            typeof(Player_State).GetMethod("Awake", Private).Invoke(hp, null);
            typeof(PlayerDefenseController).GetMethod("Awake", Private).Invoke(defense, null);
            typeof(PlayerDefenseController).GetMethod("OnEnable", Private).Invoke(defense, null);
            defense.SetRemotePresentation();
            typeof(NetworkBootstrap).GetProperty("Identity").SetValue(boot, id);
            typeof(NetworkBootstrap).GetProperty("LocalPlayer").SetValue(boot, player);
            typeof(NetworkBootstrap).GetProperty("RemotePlayers").SetValue(boot, players);
            typeof(NetworkBootstrap).GetProperty("RemoteMonsters").SetValue(boot, monsters);
            var receive = typeof(NetworkBootstrap).GetMethod("OnSessionPacket", Private);
            void Send(int target, int after, int flags)
            {
                var hit = new CombatEvent { attackerId = 10, targetId = target, damage = 2, targetHpAfter = after, flags = flags };
                receive.Invoke(boot, new object[] { PacketType.COMBAT_EVENT, PacketIO.StructToBytes(hit) });
            }

            const int poison = CombatEvent.NoHitReaction;
            defense.ApplyRemoteDefense(new PlayerPresentation { action=4, serial=1, duration=2, remaining=2, dx=1 });
            Send(1, 98, poison);
            hp.ApplyABHealth(100, 98);
            Check(hp.CurrentHp == 98 && defense.IsDashing && !hp.IsHit && !hp.TryConsumeHitAnimationRequest(out _),
                "Poison and HP snapshot preserve roll without requesting hit animation");
            defense.ApplyRemoteDefense(new PlayerPresentation { action=5, serial=2, duration=2, remaining=2 });
            Send(1, 96, poison);
            Check(defense.IsParrying && !hp.IsHit, "Poison preserves parry");
            Send(1, 94, CombatEvent.Critical);
            Check(!defense.IsBusy && hp.IsHit && hp.TryConsumeHitAnimationRequest(out _), "Direct hit still interrupts parry");
            Send(1, 92, poison);
            Check(hp.IsHit && !hp.TryConsumeHitAnimationRequest(out _), "Poison neither ends nor retriggers an existing hit");
            hp.NotifyHitAnimationCompleted();

            var effect = player.AddComponent<MummyPoison>();
            typeof(MummyPoison).GetField("remaining", Private).SetValue(effect, 5f);
            typeof(MummyPoison).GetField("tick", Private).SetValue(effect, 1f);
            typeof(MummyPoison).GetMethod("Update", Private).Invoke(effect, null);
            Check(hp.CurrentHp == 90 && !hp.IsHit, "Offline mummy poison deals damage without stun");
            hp.TakeDamage(2, null);
            Check(hp.CurrentHp == 88 && hp.IsHit, "Offline direct hit still reacts");
            Send(1, 0, poison);
            Check(hp.IsDead && !hp.IsHit, "Lethal poison kills player");

            players.RemotePlayerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/RemotePlayerPrefab.prefab");
            players.OnEnterView(new PlayerEnterView { clientId=2, hp=100, maxHp=100 });
            var remote = players.GetActor(2);
            var animator = remote.GetComponentInChildren<Animator>();
            animator.Update(.1f);
            Send(2, 98, poison);
            animator.Update(.1f);
            Check(remote.GetComponent<Player_State>().CurrentHp == 98 && !animator.GetCurrentAnimatorStateInfo(0).IsName("Hit"),
                "Remote poison updates HP without hit animation");
            Send(2, 96, 0);
            animator.Update(.1f);
            Check(animator.GetCurrentAnimatorStateInfo(0).IsName("Hit"), "Remote direct hit still animates");

            monsters.MonsterPrefab = new GameObject("Monster");
            monsters.MonsterPrefab.transform.SetParent(root.transform);
            monsters.MonsterPrefab.AddComponent<Monster_State>();
            monsters.OnEnterView(new MonsterEnterView { monsterId=3, monsterKind=(int)MonsterKind.NORMAL, hp=100, maxHp=100 });
            var monster = monsters.GetActor(3).GetComponent<Monster_State>();
            var flash = monster.gameObject.AddComponent<MonsterHitFlash>();
            typeof(MonsterHitFlash).GetMethod("Awake", Private).Invoke(flash, null);
            Send(-3, 98, poison);
            Check(monster.CurrentHp == 98 && !monster.IsHit && !monster.TryConsumeHitAnimationRequest(out _), "Monster poison updates HP without stun");
            monster.NetworkApplyHp(96);
            Check(monster.IsHit, "Monster direct hit still reacts");
            Send(-3, 0, poison);
            Check(monster.IsDead, "Lethal poison kills monster");
            result = 0;
        }
        catch (Exception error)
        {
            File.AppendAllText("Artifacts/PoisonTick.txt", error + "\n");
            Debug.LogException(error);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
            EditorApplication.Exit(result);
        }
    }
}
