using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Shared chunk buffer. UV0.x selects the surface, UV0.y is exposure to wind / baked crevice light.
// Artist palette values are sRGB bytes, interpreted by DesertSurface.
internal sealed class DesertDrawing
{
    public const int Floor=0, Stone=1, Cliff=2, Sand=3, Enamel=4, Straw=5;
    public static readonly Color32 Limestone=new(238,180,121,255), Honey=new(226,149,91,255),
        Gold=new(252,191,87,255), Blue=new(56,171,161,255), Jade=new(38,135,132,255),
        Red=new(178,87,53,255), Shade=new(160,97,71,255), Ivory=new(255,218,155,255);
    readonly List<Vector3> points=new(),normals=new();
    readonly List<Vector2> uv=new();
    readonly List<Color32> colors=new();
    readonly List<int> indices=new();
    public int Count=>points.Count;
    // Surface extraction for pre-fracturing a relief without a temporary GPU mesh.
    internal void VisitTriangles(System.Action<Vector3,Vector3,Vector3,Color32> visit)
    {
        for(int i=0;i<indices.Count;i+=3)
            visit(points[indices[i]],points[indices[i+1]],points[indices[i+2]],colors[indices[i]]);
    }
    public void Vertex(Vector3 v,Vector3 n,Color32 color,int mode,float light)
    {
        points.Add(v);normals.Add(n);colors.Add(color);uv.Add(new Vector2(mode,light));
    }
    public void Indices(int a,int b,int c,int d)
    {
        indices.Add(a);indices.Add(b);indices.Add(c);
        indices.Add(c);indices.Add(d);indices.Add(a);
    }
    public void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color32 color,int mode=Stone,float light=1)
    {
        int i=Count;
        Vector3 n=Vector3.Cross(b-a,d-a).normalized;
        Vertex(a,n,color,mode,light);Vertex(b,n,color,mode,light);
        Vertex(c,n,color,mode,light);Vertex(d,n,color,mode,light);
        Indices(i,i+1,i+2,i+3);
    }
    public void Tri(Vector3 a,Vector3 b,Vector3 c,Color32 color,int mode=Stone,float light=1)
    {
        int i=Count;
        Vector3 n=Vector3.Cross(b-a,c-a).normalized;
        Vertex(a,n,color,mode,light);Vertex(b,n,color,mode,light);Vertex(c,n,color,mode,light);
        indices.Add(i);indices.Add(i+1);indices.Add(i+2);
    }
    // Clipped corners, chamfered rim. One irregular block, no individual objects or colliders.
    public void Block(Vector3 center,Vector3 size,Color32 color,float bevel=.06f,float angle=0,float slope=0)
    {
        float x=size.x*.5f,z=size.z*.5f,y=size.y*.5f;
        float cut=Mathf.Min(bevel,Mathf.Min(x,z)*.39f,y*.64f);
        float c=Mathf.Cos(angle),s=Mathf.Sin(angle);
        Vector3 At(int j,float inset,float h)
        {
            float ex=x-inset,ez=z-inset,k=cut-inset*.55f;
            int m=j&7;
            float px=(m<2||m>=6?-1:1)*(ex-(m==1||m==2||m==5||m==6?k:0));
            float pz=(m>=4?-1:1)*(ez-(m==0||m==3||m==4||m==7?k:0));
            return center+new Vector3(px*c+pz*s,h+px*slope,pz*c-px*s);
        }
        Vector3 top=center+Vector3.up*y;
        for(int j=0;j<8;j++){
            Vector3 a=At(j,0,-y),b=At(j+1,0,-y),u=At(j,0,y-cut),v=At(j+1,0,y-cut);
            Vector3 p=At(j,cut,y),q=At(j+1,cut,y);
            Quad(a,u,v,b,color); Quad(u,p,q,v,color); Tri(p,q,top,color);
            Tri(b,a,center-Vector3.up*y,color,Stone,.78f);
        }
    }
    public Mesh Finish(string name,bool data=true)
    {
        var mesh=new Mesh{name=name};
        if(Count>65534)mesh.indexFormat=IndexFormat.UInt32;
        mesh.SetVertices(points);
        if(data){mesh.SetNormals(normals);mesh.SetColors(colors);mesh.SetUVs(0,uv);}
        mesh.SetTriangles(indices,0);
        Clear();
        return mesh;
    }
    public void Clear(){points.Clear();normals.Clear();uv.Clear();colors.Clear();indices.Clear();}
}
