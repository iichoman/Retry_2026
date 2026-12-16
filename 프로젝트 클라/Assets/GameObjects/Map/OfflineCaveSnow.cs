using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEngine;

// Local play has no environment packets. Use the same view with a scaled game clock.
public sealed class OfflineCaveSnow : MonoBehaviour
{
    const float Radius=1.65f;
    const int Damage=22;
    sealed class Site
    {
        public Vector3 point;
        public SnowPropView view;
        public EnvironmentState state;
        public long start;
        public void Phase(int phase,long now,long deadline=0)
        {
            state.state=phase;state.deadline=deadline;
            view.Apply(state,true,now);
        }
    }
    readonly List<Site> sites=new();
    Player_State player;
    float nextSearch;
    static long Now=>(long)(Time.timeAsDouble*1000);

    public static void Populate(DungeonGenerator_ChunkMesh dungeon,Transform parent)
    {
        if(NetworkRuntime.IsOnline||!dungeon.IsCave||dungeon.SnowProps==null)return;
        var group=new GameObject("Offline ice and snow");
        group.transform.SetParent(parent,false);
        group.AddComponent<NavMeshModifier>().ignoreFromBuild=true;
        var manager=group.AddComponent<OfflineCaveSnow>();
        var used=new List<Vector3>();
        Physics.SyncTransforms();
        bool Place(Vector3Int tile,Vector3 forward,int kind)
        {
            if(dungeon.Breakables.ReservedApproach(tile))return false;
            Vector3 p=dungeon.TileToWorldCenter(tile)+Vector3.up;
            bool ice=kind==SnowPropView.Icicle;
            if(used.Exists(v=>(p-v).sqrMagnitude<100))return false;
            int r=ice?2:1;
            for(int x=-r;x<=r;x++)for(int z=-r;z<=r;z++)
                if(!dungeon.IsFloorTile(tile+new Vector3Int(x,0,z)))return false;
            if(Physics.CheckBox(p+Vector3.up,new(ice?1.6f:.66f,.8f,ice?1.6f:.66f),
                Quaternion.identity,LayerMask.GetMask("Wall","Default"),QueryTriggerInteraction.Ignore))return false;
            used.Add(p);
            var go=new GameObject(ice?"Offline icicle":"Offline snowman");
            go.transform.SetParent(group.transform,false);go.transform.position=p;
            var s=new EnvironmentState{kind=kind,id=used.Count,width=ice?2*Radius:1,dx=forward.x,dz=forward.z};
            var site=new Site{point=p,state=s,view=new SnowPropView(dungeon.SnowProps,go.transform,s)};
            manager.sites.Add(site);
            if(!ice)
            {
                var body=go.AddComponent<CapsuleCollider>();
                body.isTrigger=true;body.center=Vector3.up*.97f;body.height=1.94f;body.radius=.47f;
                go.AddComponent<OfflineSnowman>().breakApart=()=>{body.enabled=false;site.Phase(3,Now);};
            }
            return true;
        }
        foreach(var start in dungeon.GetAssignedStartRooms())
        {
            var mid=Vector3Int.FloorToInt(start.bounds.center);mid.y=0;
            foreach(var delta in new[]{new Vector3Int(5,0,4),new(-4,0,5),new(-5,0,-4),new(4,0,-5)})
                if(Place(mid+delta,-((Vector3)delta).normalized,SnowPropView.Snowman))break;
        }
        foreach(var path in dungeon.Corridors)
        {
            foreach(var end in new[]{path.start,path.end})
            {
                var corner=path.corner;corner.y=0;
                var delta=end-corner;delta.y=0;
                int length=Mathf.Abs(delta.x)+Mathf.Abs(delta.z);
                if(length<26)continue;
                var step=delta/length;
                var tile=corner+step*(length/2);
                bool safe=true;
                foreach(var room in dungeon.Rooms)if(room.floorTiles.Contains(tile))safe=false;
                foreach(var start in dungeon.GetAssignedStartRooms())
                    if(tile.x>=start.bounds.xMin-8&&tile.x<start.bounds.xMax+8&&tile.z>=start.bounds.zMin-8&&tile.z<start.bounds.zMax+8)safe=false;
                if(!safe)continue;
                Place(tile,step,SnowPropView.Icicle);
                if(length<44)continue;
                var side=new Vector3Int(-step.z,0,step.x);
                var edge=tile+step*11+side;
                foreach(var room in dungeon.Rooms)if(room.floorTiles.Contains(edge))safe=false;
                if(safe)Place(edge,-side,SnowPropView.Snowman);
            }
        }
    }

    static bool Inside(Vector3 p,Vector3 center)
    {
        Vector3 d=p-center;
        return Mathf.Abs(d.y)<2.5f&&d.x*d.x+d.z*d.z<=Radius*Radius;
    }
    void Update()
    {
        if(NetworkRuntime.IsOnline){gameObject.SetActive(false);return;}
        if(!player&&Time.time>=nextSearch){player=FindFirstObjectByType<Player_State>();nextSearch=Time.time+1;}
        long now=Now;
        for(int i=sites.Count-1;i>=0;i--)
        {
            var site=sites[i];
            if(site.state.state==0)
            {
                if(site.state.kind!=SnowPropView.Icicle||!player||player.IsDead||!Inside(player.transform.position,site.point))continue;
                site.start=now;
                site.Phase(1,now,now+SnowPropView.WarningMs);
            }
            long impact=site.start+SnowPropView.WarningMs+SnowPropView.FallMs;
            if(site.state.state==1&&now>=site.state.deadline)site.Phase(2,now,impact);
            if(site.state.state==2&&now>=impact)
            {
                site.Phase(3,now);
                if(player&&Inside(player.transform.position,site.point))player.TakeDamage(Damage,gameObject);
                foreach(var monster in FindObjectsByType<Monster_State>(FindObjectsSortMode.None))
                    if(Inside(monster.transform.position,site.point))monster.TakeDamage(Damage,gameObject);
            }
            if(!site.view.Render(now))sites.RemoveAt(i);
        }
    }
}

public sealed class OfflineSnowman : MonoBehaviour,IDamageable
{
    internal System.Action breakApart;
    public void TakeDamage(int damage,GameObject attacker)
    {
        if(NetworkRuntime.IsOnline||damage<=0||!attacker||!attacker.GetComponentInParent<Player_State>())return;
        breakApart?.Invoke();breakApart=null;
    }
}
