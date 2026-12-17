using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

internal static class DungeonWayfindingView
{
    public const string RootName = "Wayfinding";
    private const float Face = -.14f;
    private const float CeilingGap = .12f;
    private const float PlaqueTop = .805f;
    private static readonly Color Iron = new(.12f, .125f, .13f);
    private static readonly Color Recess = new(.027f, .033f, .043f);
    private static readonly Vector2[] Outline =
    {
        new(-.69f, .73f), new(.69f, .73f), new(.94f, .49f), new(.94f, -.38f),
        new(.59f, -.68f), new(0, -.78f), new(-.59f, -.68f), new(-.94f, -.38f), new(-.94f, .49f)
    };

    public static void Build(DungeonGenerator_ChunkMesh generator, Transform parent, float floorY, List<Object> assets)
    {
        float centerY = generator.mapHeight - PlaqueTop - CeilingGap;
        if (generator.IsCave) centerY = Mathf.Min(centerY, 3.95f);
        if (generator.IsCastle) centerY = 5.6f;
        if (generator.IsDesert) centerY = 3.85f;
        if (centerY - floorY < 2.35f) return;

        var markers = DungeonWayfindingLayout.FindMarkers(generator);
        var shader = Resources.Load<Shader>("DungeonWayfinding");
        if (markers.Count == 0 || shader == null) return;

        var root = new GameObject(RootName).transform;
        root.SetParent(parent, false);
        var material = new Material(shader) { name = "Dungeon Wayfinding" };
        assets.Add(material);
        var plaques = new Dictionary<RoomType, Mesh>();

        foreach (var marker in markers)
        {
            var type = marker.Destination.type;
            if (!plaques.TryGetValue(type, out var mesh))
            {
                mesh = CreatePlaque(type, generator.IsDesert ? -centerY : generator.RoofHeight - centerY);
                plaques.Add(type, mesh);
                assets.Add(mesh);
            }

            Vector3 at=marker.Center(generator);
            if(generator.IsDesert)
            {
                // Grounded signposts belong on the shoulder of a trail.
                Vector3 across=Vector3.Cross(Vector3.up,marker.Direction);
                bool found=false;
                for(int i=1;i<=18&&!found;i++)for(int side=-1;side<=1;side+=2)
                {
                    var edge=at+across*(side*i);
                    var tile=generator.WorldToTile(edge);tile.y=0;
                    if(generator.IsFloorTile(tile))continue;
                    at=edge-across*(side*.58f);found=true;break;
                }
                if(!found)continue;
            }
            var plaque = new GameObject($"{type} direction to room {marker.Destination.id}");
            plaque.transform.SetParent(root, false);
            // The emblem faces the decision point. The blank back does not signal a room in reverse.
            plaque.transform.SetPositionAndRotation(at + Vector3.up * centerY,
                Quaternion.LookRotation(marker.Direction));
            plaque.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = plaque.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
    }

    private static Mesh CreatePlaque(RoomType type, float ceilingAbove)
    {
        Color accent = type switch
        {
            RoomType.Exit => new Color(.21f, .88f, .95f),
            RoomType.Reward => new Color(1f, .73f, .25f),
            _ => new Color(1f, .36f, .27f)
        };
        var drawing = new PlaqueMesh();
        drawing.Polygon(Outline, 1f, .13f, Iron * .57f);
        for (int i = 0; i < Outline.Length; i++)
        {
            Vector2 a = Outline[i], b = Outline[(i + 1) % Outline.Length];
            Color side = Iron * (i < 3 ? .9f : .65f);
            drawing.Quad(new(a.x, a.y, Face), new(b.x, b.y, Face), new(b.x, b.y, .13f), new(a.x, a.y, .13f), side);
        }

        drawing.Polygon(Outline, 1f, Face, Iron);
        drawing.Polygon(Outline, .89f, Face - .003f, accent * .48f);
        drawing.Polygon(Outline, .793f, Face - .006f, Recess);
        foreach (int side in new[] { -1, 1 })
        {
            float x = side * .56f;
            if(ceilingAbove<0)
            {
                drawing.Rect(x,ceilingAbove*.5f,.15f,-ceilingAbove,0f,new Color(.47f,.26f,.12f));
                drawing.Rect(x,-.94f,.19f,.12f,Face,accent);
                continue;
            }
            drawing.Rect(x, .69f, .15f, .23f, Face - .01f, Iron * 1.6f);
            drawing.Rect(x, (ceilingAbove + .78f) * .5f, .054f, ceilingAbove - .78f, 0f, Iron);
            drawing.Rect(x, ceilingAbove - .02f, .26f, .12f, 0f, Iron);
        }
        switch (type)
        {
            case RoomType.Exit: DrawPortal(drawing, accent); break;
            case RoomType.Reward: DrawChest(drawing, accent); break;
            default: DrawSkull(drawing, accent); break;
        }
        return drawing.Build();
    }

    private static void DrawPortal(PlaqueMesh drawing, Color color)
    {
        drawing.Oval(.36f, .49f, Face - .014f, color * .36f);
        drawing.Oval(.28f, .43f, Face - .017f, color);
        drawing.Oval(.191f, .34f, Face - .020f, new Color(.045f, .27f, .36f));
        drawing.Rect(0, -.49f, .72f, .065f, Face - .02f, color * .68f);
    }

    private static void DrawChest(PlaqueMesh drawing, Color color)
    {
        Vector2[] lid =
        {
            new(-.49f, .05f), new(-.49f, .20f), new(-.34f, .34f), new(.34f, .34f),
            new(.49f, .20f), new(.49f, .05f)
        };
        drawing.Rect(0, -.16f, .98f, .38f, Face - .014f, color * .69f);
        drawing.Polygon(lid, 1f, Face - .016f, color);
        drawing.Rect(0, .015f, .98f, .065f, Face - .019f, Recess);
        drawing.Rect(0, -.065f, .20f, .22f, Face - .022f, color);
        drawing.Rect(0, -.085f, .056f, .078f, Face - .025f, Recess);
    }

    private static void DrawSkull(PlaqueMesh drawing, Color color)
    {
        Vector2[] skull =
        {
            new(0, .43f), new(.31f, .37f), new(.43f, .18f), new(.41f, -.12f),
            new(.24f, -.25f), new(.20f, -.42f), new(-.20f, -.42f), new(-.24f, -.25f),
            new(-.41f, -.12f), new(-.43f, .18f), new(-.31f, .37f)
        };
        drawing.Polygon(skull, 1f, Face - .015f, color);
        foreach (int side in new[] { -1, 1 })
        {
            drawing.Triangle(new(side * .09f, .025f), new(side * .33f, .13f), new(side * .24f, -.11f),
                Face - .02f, Recess);
            drawing.Rect(side * .09f, -.382f, .038f, .078f, Face - .02f, Recess);
        }
        drawing.Triangle(new(0, -.10f), new(-.067f, -.235f), new(.067f, -.235f), Face - .02f, Recess);
    }

    private sealed class PlaqueMesh
    {
        private readonly List<Vector3> vertices = new();
        private readonly List<Color> colors = new();
        private readonly List<int> triangles = new();

        public void Rect(float x, float y, float width, float height, float z, Color color)
        {
            var half = new Vector2(width, height) * .5f;
            Quad(new(x - half.x, y - half.y, z), new(x - half.x, y + half.y, z),
                new(x + half.x, y + half.y, z), new(x + half.x, y - half.y, z), color);
        }

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color)
        {
            AddTriangle(a, b, c, color);
            AddTriangle(a, c, d, color);
        }

        public void Polygon(Vector2[] outline, float scale, float z, Color color)
        {
            Vector2 center = Vector2.zero;
            foreach (var point in outline) center += point;
            center *= scale / outline.Length;
            for (int i = 0; i < outline.Length; i++)
                Triangle(center, outline[i] * scale, outline[(i + 1) % outline.Length] * scale, z, color);
        }

        public void Oval(float width, float height, float z, Color color)
        {
            const int segments = 28;
            for (int i = 0; i < segments; i++)
            {
                float a = i * (Mathf.PI * 2 / segments), b = (i + 1) * (Mathf.PI * 2 / segments);
                Triangle(Vector2.zero, new(Mathf.Cos(a) * width, Mathf.Sin(a) * height),
                    new(Mathf.Cos(b) * width, Mathf.Sin(b) * height), z, color);
            }
        }

        public void Triangle(Vector2 a, Vector2 b, Vector2 c, float z, Color color) =>
            AddTriangle(new(a.x, a.y, z), new(b.x, b.y, z), new(c.x, c.y, z), color);

        private void AddTriangle(Vector3 a, Vector3 b, Vector3 c, Color color)
        {
            int index = vertices.Count;
            vertices.Add(a);
            vertices.Add(b);
            vertices.Add(c);
            colors.Add(color);
            colors.Add(color);
            colors.Add(color);
            triangles.Add(index);
            triangles.Add(index + 1);
            triangles.Add(index + 2);
        }

        public Mesh Build()
        {
            var mesh = new Mesh { name = "Hanging Wayfinding Emblem" };
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
