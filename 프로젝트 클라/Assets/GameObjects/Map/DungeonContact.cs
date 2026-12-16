using System.Collections.Generic;
using UnityEngine;

// Batch soft shadows for all nearby players and monsters, including remote actors.
// The shadows follow the surface normal and fade as the feet leave the floor.
public sealed class DungeonContact
{
    struct Caster { public Transform root; public Monster_State monster; }
    static readonly List<Caster> actors = new();
    public static void Register(Transform root, Monster_State monster = null)
    {
        actors.Add(new Caster { root = root, monster = monster });
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Reset() => actors.Clear();

    readonly Mesh mesh;
    readonly List<Vector3> vertices = new(128);
    readonly List<Vector2> uv = new(128);
    readonly List<Color32> colors = new(128);
    readonly List<int> indices = new(192);
    readonly int groundMask = LayerMask.GetMask("Wall", "Default");

    public DungeonContact(Mesh target)
    {
        mesh = target;
        mesh.MarkDynamic();
    }

    internal static void OfflineLava(LavaField field,UnityEngine.SceneManagement.Scene scene)
    {
        for(int i=actors.Count-1;i>=0;i--){
            var a=actors[i];
            if(!a.root || !a.root.gameObject.activeInHierarchy || a.root.gameObject.scene!=scene || !field.Touching(a.root.position))continue;
            if(a.monster)a.monster.TakeDamage(8,null);
            else if(a.root.TryGetComponent<Player_State>(out var player))player.TakeOfflineDamage(8,null,false);
        }
    }

    public void Draw(Camera camera)
    {
        var eye = camera.transform.position;
        var facing = camera.transform.forward;
        vertices.Clear(); colors.Clear(); uv.Clear(); indices.Clear();
        for (int i = actors.Count - 1; i >= 0; i--)
        {
            var actor = actors[i];
            var root = actor.root;
            if (root == null) { actors.RemoveAt(i); continue; }
            if (!root.gameObject.activeInHierarchy || root.gameObject.scene != camera.gameObject.scene) continue;
            var delta = root.position - eye;
            if (delta.sqrMagnitude > 24*24 || Vector3.Dot(delta, facing) < -1) continue;
            if (!Physics.Raycast(root.position + Vector3.up * .42f, Vector3.down, out var hit,
                    1.15f, groundMask, QueryTriggerInteraction.Ignore) || hit.normal.y < .67f || hit.transform.IsChildOf(root)) continue;
            float opacity = Mathf.InverseLerp(1.08f,.48f,hit.distance) * Mathf.InverseLerp(576,260,delta.sqrMagnitude);
            var monster = actor.monster;
            float width = monster == null ? .61f : monster.IsNetworkBoss || monster.Type == MonsterType.Boss ? 1.63f :
                monster.Type == MonsterType.Elite ? .83f : .57f;
            Vector3 origin = hit.point + hit.normal * .024f;
            var x = Vector3.Cross(hit.normal, root.forward).normalized * width;
            var z = Vector3.Cross(x, hit.normal) * .75f;
            var color = new Color32(4,5,10,(byte)(opacity*103));
            int v = vertices.Count;
            vertices.Add(origin-x-z); vertices.Add(origin-x+z); vertices.Add(origin+x+z); vertices.Add(origin+x-z);
            uv.Add(new Vector2(-1,-1)); uv.Add(new Vector2(-1,1)); uv.Add(Vector2.one); uv.Add(new Vector2(1,-1));
            for (int j=0; j<4; j++) colors.Add(color);
            indices.Add(v); indices.Add(v+1); indices.Add(v+2);
            indices.Add(v); indices.Add(v+2); indices.Add(v+3);
        }
        mesh.Clear();
        if (vertices.Count == 0) return;
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uv);
        mesh.SetColors(colors);
        mesh.SetTriangles(indices,0);
    }
}
