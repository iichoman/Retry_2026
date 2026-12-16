using System.Collections.Generic;
using UnityEngine;

// Compact server contact. Input positions never decide if a structure is broken.
internal struct TerrainImpact
{
    internal int actor,style;
    internal Vector3 point,direction;
    internal bool Drop=>style==4;
    internal bool Heavy=>style==5||Drop;

    internal static bool Read(byte[] bytes,Vector3 center,out TerrainImpact hit)
    {
        hit=default;
        if(bytes.Length!=60)return false;
        float F(int n)=>System.BitConverter.ToSingle(bytes,4*n);
        hit.actor=System.BitConverter.ToInt32(bytes,28);
        hit.style=System.BitConverter.ToInt32(bytes,32);
        hit.point=new Vector3(F(9),F(10),F(11));
        hit.direction=new Vector3(F(12),F(13),F(14));
        return hit.actor>0&&hit.style>=0&&hit.style<=5&&
               (hit.point-center).sqrMagnitude<25&&Mathf.Abs(hit.direction.sqrMagnitude-1)<.01f;
    }
}

// Clip only triangles intersecting the strike footprint. The inner faces recede
// and expose fresh fracture material. The navigation/physics box never changes here.
internal static class TerrainChip
{
    struct Vertex
    {
        internal Vector3 p;
        internal Color32 color;
        internal Vector2 uv;
        internal static Vertex Mix(Vertex a,Vertex b,float t)=>new Vertex{
            p=Vector3.LerpUnclamped(a.p,b.p,t),color=Color32.Lerp(a.color,b.color,t),uv=Vector2.LerpUnclamped(a.uv,b.uv,t)};
    }
    internal static void Cut(Mesh mesh,Vector3 center,Vector3 normal,float radius,bool ice,int stage)
    {
        var src=mesh.vertices;var colors=mesh.colors32;var uv=mesh.uv;var tris=mesh.triangles;
        var positions=new List<Vector3>(src.Length+256);
        var tints=new List<Color32>(src.Length+256);
        var coords=new List<Vector2>(src.Length+256);
        var indices=new List<int>(tris.Length+512);
        var side=Vector3.Cross(Vector3.up,normal).normalized;
        Vector3[] planes=new Vector3[7];
        for(int i=0;i<7;i++)
        {
            float a=(i+stage*.31f)*2*Mathf.PI/7;
            planes[i]=(Mathf.Cos(a)*side+Mathf.Sin(a)*Vector3.up)*(1.07f+.22f*Mathf.Sin(i*2.42f+stage));
        }
        Vertex Read(int i)=>new(){p=src[i],color=colors[i],uv=ice?Vector2.zero:uv[i]};
        void Write(Vertex v){positions.Add(v.p);tints.Add(v.color);if(!ice)coords.Add(v.uv);}
        void Face(List<Vertex> poly)
        {
            if(poly.Count<3)return;
            int start=positions.Count;
            foreach(var v in poly)Write(v);
            for(int i=1;i+1<poly.Count;i++){indices.Add(start);indices.Add(start+i);indices.Add(start+i+1);}
        }
        Vertex Recess(Vertex v)
        {
            float r=0;
            foreach(var n in planes)r=Mathf.Max(r,Vector3.Dot(n,v.p-center)/radius);
            float f=Mathf.Clamp01(1-r);
            v.p-=normal*(radius*.68f*f);
            if(ice)v.color=new Color(.79f+.2f*f,.27f+.5f*r,.04f+.28f*f,1);
            else{
                v.color=Color32.Lerp(DesertDrawing.Honey,DesertDrawing.Shade,f);
                v.uv=new Vector2(DesertDrawing.Stone,.78f-.41f*f);
            }
            return v;
        }
        var poly=new List<Vertex>(12);var inside=new List<Vertex>(12);var outside=new List<Vertex>(12);
        for(int t=0;t<tris.Length;t+=3)
        {
            poly.Clear();poly.Add(Read(tris[t]));poly.Add(Read(tris[t+1]));poly.Add(Read(tris[t+2]));
            var bounds=new Bounds(poly[0].p,Vector3.zero);bounds.Encapsulate(poly[1].p);bounds.Encapsulate(poly[2].p);
            if(bounds.SqrDistance(center)>radius*radius*2.25f||
               Vector3.Dot(bounds.center-center,normal)<-.56f){Face(poly);continue;}
            foreach(var n in planes)
            {
                inside.Clear();outside.Clear();
                var a=poly[poly.Count-1];float da=Vector3.Dot(a.p-center,n)-radius;
                foreach(var b in poly)
                {
                    float db=Vector3.Dot(b.p-center,n)-radius;
                    if((da<=0)!=(db<=0))
                    {
                        var intersect=Vertex.Mix(a,b,da/(da-db));
                        inside.Add(intersect);outside.Add(intersect);
                    }
                    (db<=0?inside:outside).Add(b);a=b;da=db;
                }
                Face(outside);
                (inside,poly)=(poly,inside);
                if(poly.Count<3)break;
            }
            if(poly.Count<3)continue;
            Vector3 sum=Vector3.zero;
            foreach(var v in poly)sum+=v.p;
            int baseId=positions.Count;
            Write(Recess(new Vertex{p=sum/poly.Count}));
            foreach(var v in poly)Write(Recess(v));
            for(int i=0;i<poly.Count;i++){
                indices.Add(baseId);indices.Add(baseId+i+1);indices.Add(baseId+(i+1)%poly.Count+1);
            }
        }
        mesh.Clear();
        if(positions.Count>65534)mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(positions);mesh.SetColors(tints);
        if(!ice)mesh.SetUVs(0,coords);
        mesh.SetTriangles(indices,0);mesh.RecalculateNormals();
    }
}
