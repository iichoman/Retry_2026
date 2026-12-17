using UnityEngine;
using UnityEngine.SceneManagement;

// The gameplay grid is deliberately flat. Only the local camera needs to see the
// irregular cave roof and overhangs. Keep their static shapes out of all gameplay
// queries, CharacterController collision and runtime NavMesh building.
[DisallowMultipleComponent]
public sealed class DungeonCameraGeometry : MonoBehaviour
{
    public static DungeonCameraGeometry Active { get; private set; }
    DungeonGenerator_ChunkMesh dungeon;
    Scene queryScene;
    PhysicsScene geometry;
    GameObject surfaces;

    public void Initialize(DungeonGenerator_ChunkMesh generator)
    {
        dungeon = generator;
        if (!generator.IsCave) return;
        queryScene = SceneManager.CreateScene("Cave camera " + GetInstanceID(),
            new CreateSceneParameters(LocalPhysicsMode.Physics3D));
        geometry = queryScene.GetPhysicsScene();
        surfaces = new GameObject("Cave surfaces");
        SceneManager.MoveGameObjectToScene(surfaces, queryScene);
        surfaces.transform.position = generator.WorldOffset;
    }

    public void AddSurface(Mesh mesh)
    {
        // Share the actual chunk mesh before its CPU data is released.
        surfaces.AddComponent<MeshCollider>().sharedMesh = mesh;
    }

    void OnEnable() => Active = this;
    void OnDisable()
    {
        if (Active == this) Active = null;
    }

    void OnDestroy()
    {
        if (queryScene.IsValid() && queryScene.isLoaded && SceneManager.sceneCount > 1)
            SceneManager.UnloadSceneAsync(queryScene);
    }

    public int Overlaps(Vector3 point, float radius, Collider[] results)
    {
        return surfaces != null && geometry.IsValid()
            ? geometry.OverlapSphere(point, radius, results, ~0, QueryTriggerInteraction.Ignore) : 0;
    }

    public float Sweep(Vector3 origin, Vector3 direction, float radius, float length, float margin)
    {
        float safe = length;
        if (surfaces != null && geometry.IsValid() && geometry.SphereCast(origin,radius,direction,out var hit,length))
            safe = Mathf.Max(0,hit.distance-margin);

        // Independent interior limit for both enclosed maps. Even a missing section
        // or a one-sided triangle at a chunk seam cannot expose the outside.
        Vector3 p = origin - (Vector3)dungeon.WorldOffset;
        if (!dungeon.IsFloorTile(new Vector3Int(Mathf.FloorToInt(p.x),0,Mathf.FloorToInt(p.z)))) return safe;
        if (direction.y > .0001f){
            bool outside=dungeon.IsVolcano&&dungeon.Lava.Opening(Mathf.FloorToInt(p.x),Mathf.FloorToInt(p.z))!=VolcanicRoom.Cave;
            float lid=outside?Mathf.Max(dungeon.RoofHeight,18):dungeon.RoofHeight;
            safe = Mathf.Min(safe,(lid-radius-p.y)/direction.y-margin);
        }
        else if (direction.y < -.0001f)
            safe = Mathf.Min(safe,((dungeon.IsVolcano?LavaField.Bottom:1f)+radius-p.y)/direction.y-margin);
        if (safe <= 0) return 0;

        // Only tiles under this short camera arm can block it. Treat adjoining
        // solids as closed columns so diagonal corner gaps are covered as well.
        Vector3 end = p + direction*safe;
        int x0=Mathf.FloorToInt(Mathf.Min(p.x,end.x)-radius), x1=Mathf.FloorToInt(Mathf.Max(p.x,end.x)+radius);
        int z0=Mathf.FloorToInt(Mathf.Min(p.z,end.z)-radius), z1=Mathf.FloorToInt(Mathf.Max(p.z,end.z)+radius);
        var ray = new Ray(p,direction);
        var column = new Bounds(Vector3.zero, new Vector3(1+2*radius,dungeon.RoofHeight+2,1+2*radius));
        for (int z=z0; z<=z1; z++)
        for (int x=x0; x<=x1; x++)
        {
            if (dungeon.IsFloorTile(new Vector3Int(x,0,z))) continue;
            column.center = new Vector3(x+.5f,dungeon.RoofHeight*.5f,z+.5f);
            if (column.IntersectRay(ray,out float distance) && distance <= safe)
                safe = Mathf.Max(0,distance-margin);
        }
        return safe;
    }
}
