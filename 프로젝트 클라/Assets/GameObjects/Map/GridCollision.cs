using System;
using System.Collections.Generic;
using UnityEngine;

// Physics uses the flat server grid. Render shading, snow banks and sand relief
// stay in the render meshes. A rectangle never bridges an unwalkable sample.
internal sealed class GridCollision
{
    readonly int size;
    readonly Func<int,int,bool> open;
    readonly bool[] visited;
    readonly List<Vector3> vertices = new();
    readonly List<int> triangles = new();
    readonly DungeonMasonryResources owner;
    readonly Vector3 offset;
    int x0,x1,z0,z1;

    internal GridCollision(int chunkSize, Func<int,int,bool> isOpen, DungeonMasonryResources resources, Vector3 offset)
    {
        size=chunkSize;open=isOpen;owner=resources;this.offset=offset;
        visited=new bool[size*size];
    }

    internal void Chunk(int x,int z,int limit)
    {
        x0=x;z0=z;x1=Math.Min(x+size,limit);z1=Math.Min(z+size,limit);
    }

    void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        int i=vertices.Count;
        vertices.Add(a);vertices.Add(b);vertices.Add(c);vertices.Add(d);
        triangles.Add(i);triangles.Add(i+1);triangles.Add(i+2);
        triangles.Add(i);triangles.Add(i+2);triangles.Add(i+3);
    }

    int Index(int x,int z)=>(z-z0)*size+x-x0;
    bool Free(int x,int z)=>!visited[Index(x,z)]&&open(x,z);
    internal void Plane(Transform parent,string name,float y,bool ceiling=false,LavaField lava=null)
    {
        Array.Clear(visited,0,visited.Length);
        // Preserve broad merged planes everywhere except the shoreline. The two
        // triangles here match the renderer and the server's barycentric sampler.
        if(lava!=null)
        {
            Vector3 Point(int x,int z)=>new(x,lava.Height(x,z),z);
            for(int z=z0;z<z1;z++)for(int x=x0;x<x1;x++)
                if(open(x,z)&&lava.Uneven(new Vector3Int(x,0,z))){
                    visited[Index(x,z)]=true;
                    Quad(Point(x,z),Point(x,z+1),Point(x+1,z+1),Point(x+1,z));
                }
        }
        for(int z=z0;z<z1;z++)for(int x=x0;x<x1;x++)
        {
            if(!Free(x,z))continue;
            int right=x+1,back=z+1;
            while(right<x1&&Free(right,z))right++;
            while(back<z1)
            {
                int i=x;
                while(i<right&&Free(i,back))i++;
                if(i!=right)break;
                back++;
            }
            for(int j=z;j<back;j++)for(int i=x;i<right;i++)visited[Index(i,j)]=true;
            Vector3 a=new(x,y,z),b=new(x,y,back),c=new(right,y,back),d=new(right,y,z);
            if(ceiling)Quad(a,d,c,b);else Quad(a,b,c,d);
        }
        Publish(parent,name);
    }

    internal void Walls(Transform parent,string name,float height,float bottom=1)
    {
        var up=Vector3.up*(height-bottom);
        // Only merge consecutive, equally oriented exposed edges within this chunk.
        for(int side=-1;side<=1;side+=2)
        {
            for(int x=x0;x<x1;x++)for(int z=z0;z<z1;)
            {
                if(!open(x,z)||open(x+side,z)){z++;continue;}
                int a=z++,edge=x+(side>0?1:0);
                while(z<z1&&open(x,z)&&!open(x+side,z))z++;
                Vector3 p=new(edge,bottom,a),q=new(edge,bottom,z);
                if(side<0)Quad(p,p+up,q+up,q);else Quad(q,q+up,p+up,p);
            }
            for(int z=z0;z<z1;z++)for(int x=x0;x<x1;)
            {
                if(!open(x,z)||open(x,z+side)){x++;continue;}
                int a=x++,edge=z+(side>0?1:0);
                while(x<x1&&open(x,z)&&!open(x,z+side))x++;
                Vector3 p=new(a,bottom,edge),q=new(x,bottom,edge);
                if(side<0)Quad(q,q+up,p+up,p);else Quad(p,p+up,q+up,q);
            }
        }
        Publish(parent,name);
    }

    void Publish(Transform parent,string name)
    {
        if(vertices.Count==0)return;
        var mesh=new Mesh{name=name};
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles,0);
        owner.Own(mesh);
        var go=new GameObject(name){layer=parent.gameObject.layer};
        go.transform.SetParent(parent,false);
        go.transform.localPosition=offset;
        go.AddComponent<MeshCollider>().sharedMesh=mesh;
        triangles.Clear();vertices.Clear();
    }
}
