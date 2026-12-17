using System.Collections.Generic;
using UnityEngine;
using Kind = BreakableLayout.Kind;
using Site = BreakableLayout.Site;

// Reusable closed polyhedra in structure-local space. Never used for physics queries.
internal static class CollapseGeometry
{
    internal readonly struct Piece
    {
        internal readonly Mesh mesh;
        internal readonly Vector3 center, half;
        internal Piece(Mesh mesh)
        {
            this.mesh=mesh;
            center=mesh.bounds.center;
            half=mesh.bounds.extents;
            var points=mesh.vertices;
            for(int i=0;i<points.Length;i++)points[i]-=center;
            mesh.vertices=points;mesh.RecalculateBounds();
            if(Application.isPlaying)mesh.UploadMeshData(true);
        }
    }

    internal static Piece[] Prepare(BreakableLayout layout,Site site,float height,uint hash,DungeonMasonryResources owner)
    {
        bool turn=site.kind==Kind.Relief&&site.dz>site.dx;
        int variant=site.kind==Kind.Column?(int)((hash&4)*7+hash%7):
            site.kind==Kind.Relief?(int)(hash%4):(int)((hash>>7)%3);
        var key=((int)site.kind,Mathf.RoundToInt(height*100),variant,turn);
        if(layout.patterns.TryGetValue(key,out var cached))return cached;
        var list=new List<Piece>(12);
        void Add(Mesh m){owner.Own(m);list.Add(new Piece(m));}
        if(site.kind==Kind.Column)
        {
            var draw=new DesertDrawing();
            DesertRuins.Column(draw,Vector3.zero,height,hash,()=>Add(draw.Finish("Fallen drum")));
        }
        else
        {
            bool ice=site.kind==Kind.Seal;
            // Voronoi cells are intersections of the solid and the perpendicular
            // bisector half-spaces of all other seeds. Vary depth as well as X/Y.
            int nx=ice?3:4,ny=ice?4:3;
            var size=new Vector3(ice?3.52f:5.96f,ice?Mathf.Min(height,5.25f):height,ice?2f:1.77f);
            Vector3 low=new(-size.x*.5f,0,-size.z*.5f);
            var rng=new System.Random(1703+variant*539);
            float Roll()=>(float)rng.NextDouble();
            var seeds=new List<Vector3>(nx*ny);
            for(int j=0;j<ny;j++)for(int i=0;i<nx;i++)
                seeds.Add(low+Vector3.Scale(size,new Vector3((i+.16f+.68f*Roll())/nx,(j+.14f+.72f*Roll())/ny,.23f+.54f*Roll())));
            var relief=ice?null:ReliefSolids(hash);
            foreach(var seed in seeds)
            {
                Vector3 Shape(Vector3 p)
                {
                    // A narrow seam between adjacent fragments catches light on release.
                    p=Vector3.Lerp(p,seed,.016f);
                    if(ice&&p.z>.92f)p.z+=.055f+.053f*Mathf.Sin(3.2f*p.x+1.4f*p.y)+.046f*Mathf.Cos(4.8f*p.y-p.x);
                    return turn?new Vector3(-p.z,p.y,p.x):p;
                }
                if(!ice)
                {
                    // Clip the original courses and their relief with the same planes.
                    // Each closed block gets its own cap. Raised ornament stays on the surface.
                    var stone=new DesertDrawing();
                    var clipped=new List<List<Vector3>>(48);
                    foreach(var solid in relief)
                    {
                        clipped.Clear();
                        clipped.AddRange(solid.faces);
                        foreach(var other in seeds)
                        {
                            if(clipped.Count==0)break;
                            if(other!=seed)Clip(clipped,(seed+other)*.5f,(other-seed).normalized,solid.closed);
                        }
                        foreach(var face in clipped)
                        for(int i=1;i+1<face.Count;i++)
                        {
                            var a=Shape(face[0]);var b=Shape(face[i]);var c=Shape(face[i+1]);
                            if(Vector3.Cross(b-a,c-a).sqrMagnitude>1e-9f)stone.Tri(a,b,c,solid.color);
                        }
                    }
                    if(stone.Count>0)Add(stone.Finish("Sandstone fracture"));
                    continue;
                }
                var cells=Box(low,low+size);
                foreach(var other in seeds)
                    if(other!=seed)Clip(cells,(seed+other)*.5f,(other-seed).normalized);
                var frost=new CaveMesher.Drawing();
                foreach(var face in cells)
                {
                    for(int i=1;i+1<face.Count;i++)
                    {
                        Vector3 a=Shape(face[0]),b=Shape(face[i]),c=Shape(face[i+1]);
                        Vector3 n=Vector3.Cross(b-a,c-a);
                        if(n.sqrMagnitude<.00000001f)continue;
                        if(Vector3.Dot(n,a-Shape(seed))<0){(b,c)=(c,b);n=-n;}
                        bool cut=Mathf.Abs(face[0].z)<size.z*.5f-.001f||
                            Mathf.Abs(face[i].z)<size.z*.5f-.001f||Mathf.Abs(face[i+1].z)<size.z*.5f-.001f;
                        frost.Tri(a,b,c,n,cut?1:.5f,cut?.14f:0);
                    }
                }
                Add(frost.Build("Ice fracture",true));
            }
        }
        var result=list.ToArray();
        layout.patterns.Add(key,result);
        return result;
    }

    static List<List<Vector3>> Box(Vector3 lo,Vector3 hi)
    {
        Vector3 V(int bits)=>new((bits&1)==0?lo.x:hi.x,(bits&2)==0?lo.y:hi.y,(bits&4)==0?lo.z:hi.z);
        List<Vector3> Side(int a,int b,int c,int d)=>new(){V(a),V(b),V(c),V(d)};
        return new(){Side(0,1,3,2),Side(4,5,7,6),Side(0,1,5,4),Side(2,3,7,6),Side(0,2,6,4),Side(1,3,7,5)};
    }

    static List<(List<List<Vector3>> faces,Color32 color,bool closed)> ReliefSolids(uint hash)
    {
        var result=new List<(List<List<Vector3>>,Color32,bool)>();
        var draw=new DesertDrawing();
        DesertRuins.Relief(draw,Vector3.zero,false,hash,closed=>{
            var faces=new List<List<Vector3>>();
            Color32 color=default;
            draw.VisitTriangles((a,b,c,tint)=>{
                color=tint;
                var face=new List<Vector3>{a,b,c};
                if(closed)faces.Add(face);
                else result.Add((new List<List<Vector3>>{face},color,false));
            });
            if(closed)result.Add((faces,color,true));
            draw.Clear();
        });
        return result;
    }

    static void Clip(List<List<Vector3>> faces,Vector3 midpoint,Vector3 normal,bool capped=true)
    {
        List<Vector3> rim=null;
        for(int f=faces.Count-1;f>=0;--f)
        {
            var polygon=faces[f];
            int count=0;
            foreach(var v in polygon)if(Vector3.Dot(v-midpoint,normal)<=0)count++;
            if(count==polygon.Count)continue;
            if(count==0){faces.RemoveAt(f);continue;}
            var keep=new List<Vector3>(polygon.Count+1);
            var prev=polygon[polygon.Count-1];
            float da=Vector3.Dot(prev-midpoint,normal);
            foreach(var cur in polygon)
            {
                float db=Vector3.Dot(cur-midpoint,normal);
                if((da<=0)!=(db<=0))
                {
                    var p=Vector3.LerpUnclamped(prev,cur,da/(da-db));
                    keep.Add(p);
                    if(capped)
                    {
                        rim??=new List<Vector3>();
                        bool added=false;
                        foreach(var v in rim)if((p-v).sqrMagnitude<1e-9f){added=true;break;}
                        if(!added)rim.Add(p);
                    }
                }
                if(db<=0)keep.Add(cur);
                prev=cur;da=db;
            }
            if(keep.Count<3)faces.RemoveAt(f);else faces[f]=keep;
        }
        if(rim==null||rim.Count<3)return;
        Vector3 center=Vector3.zero;
        foreach(var v in rim)center+=v;
        center/=rim.Count;
        var u=Vector3.Cross(normal,Mathf.Abs(normal.y)>.91f?Vector3.right:Vector3.up).normalized;
        var w=Vector3.Cross(normal,u);
        float Angle(Vector3 p)=>Mathf.Atan2(Vector3.Dot(p-center,w),Vector3.Dot(p-center,u));
        rim.Sort((a,b)=>Angle(a).CompareTo(Angle(b)));
        faces.Add(rim);
    }
}
