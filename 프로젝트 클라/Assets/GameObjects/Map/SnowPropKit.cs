using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;

// One set of shared meshes per generated cave. Break effects also use a single draw per object.
public sealed class SnowPropKit
{
    public readonly Material material;
    internal readonly Mesh snowman, icicle, powder, shards;
    readonly float[] heights;
    readonly int stride, pad;
    readonly Vector3 origin;

    internal SnowPropKit(DungeonMasonryResources owner, float[] heights, int stride, int pad, Vector3 origin)
    {
        this.heights=heights; this.stride=stride; this.pad=pad; this.origin=origin;
        material=new Material(Resources.Load<Shader>("SnowProps")){ name="Cave snow and ice" };
        owner.Own(material);
        var shapes=new Shapes();
        shapes.Snowman();
        snowman=shapes.Finish(owner,"Snowman");
        shapes.Icicle();
        icicle=shapes.Finish(owner,"Hanging ice");
        shapes.Burst(false);
        powder=shapes.Finish(owner,"Snow clumps",true);
        shapes.Burst(true);
        shards=shapes.Finish(owner,"Crystal shards",true);
    }

    // The collision lid is flat. Interpolate the same two triangles used by CaveMesher.Tile.
    public float RoofY(Vector3 world)
    {
        Vector3 p=world-origin;
        int x=FloorToInt(p.x), z=FloorToInt(p.z);
        if(x<0||z<0||x>=stride-2*pad-1||z>=stride-2*pad-1)return world.y+5;
        int k=(z+pad)*stride+pad+x;
        float u=p.x-x,v=p.z-z,h=heights[k];
        return origin.y+h+(heights[k+stride+1]-h)*Min(u,v)
            +(v>u?(heights[k+stride]-h)*(v-u):(heights[k+1]-h)*(u-v));
    }

    const int Snow=0xF4FCFF, Frost=0xC9E9FF, Coal=0x21243A, Bark=0x713D27;
    enum FinishType { Shadow, Ice, Fabric }

    sealed class Shapes
    {
        readonly List<Vector3> vertices=new();
        readonly List<int> indices=new();
        readonly List<Color> colors=new();
        readonly List<Vector4> pivots=new(), velocities=new();
        Vector4 pivot, velocity;
        readonly bool linear=QualitySettings.activeColorSpace==ColorSpace.Linear;
        public Mesh Finish(DungeonMasonryResources owner,string name,bool burst=false)
        {
            var mesh=new Mesh{name=name};
            mesh.SetVertices(vertices);mesh.SetTriangles(indices,0);mesh.SetColors(colors);
            mesh.SetUVs(0,pivots);mesh.SetUVs(1,velocities);mesh.RecalculateNormals();
            if(burst)mesh.bounds=new Bounds(Vector3.up*1.6f,new Vector3(8,5,8));
            owner.Own(mesh);
            vertices.Clear();indices.Clear();colors.Clear();pivots.Clear();velocities.Clear();
            pivot=velocity=Vector4.zero;
            return mesh;
        }

        int Vertex(Vector3 p,int rgb,FinishType style)
        {
            Color color=new Color32((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,255);
            if(linear)color=color.linear;
            color.a=style switch{FinishType.Shadow=>0f,FinishType.Ice=>.6f,_=>1f};
            vertices.Add(p);colors.Add(color);pivots.Add(pivot);velocities.Add(velocity);
            return vertices.Count-1;
        }
        void Face(int a,int b,int c){indices.Add(a);indices.Add(b);indices.Add(c);}
        void Triangle(Vector3 a,Vector3 b,Vector3 c,int color,FinishType style)
        {
            Face(Vertex(a,color,style),Vertex(b,color,style),Vertex(c,color,style));
        }
        static Vector3 Radial(int i,int sides)
        {
            float a=2*PI*i/sides;
            return new Vector3(Cos(a),0,Sin(a));
        }
        void Join(int start,int count)
        {
            for(int i=0;i<count;i++){
                int a=start+i,b=start+(i+1)%count;
                Face(a,a+count,b);Face(b,a+count,b+count);
            }
        }
        void Ball(Vector3 center,Vector3 radius,int rgb,int sides=12,int rows=8)
        {
            for(int r=0;r<=rows;r++){
                int start=vertices.Count;
                float a=PI*(r/(float)rows-.5f);
                for(int i=0;i<sides;i++){
                    Vector3 unit=Radial(i,sides)*Max(.001f,Cos(a))+Vector3.up*Sin(a);
                    Vertex(center+Vector3.Scale(radius,unit),rgb,FinishType.Fabric);
                }
                if(r>0)Join(start-sides,sides);
            }
        }
        void Taper(Vector3 a,Vector3 b,float r,float tip,int color,int sides=10)
        {
            int start=vertices.Count;
            Quaternion q=Quaternion.FromToRotation(Vector3.up,(b-a).normalized);
            for(int i=0;i<sides;i++)Vertex(a+q*Radial(i,sides)*r,color,FinishType.Fabric);
            for(int i=0;i<sides;i++)Vertex(b+q*Radial(i,sides)*tip,color,FinishType.Fabric);
            Join(start,sides);
            int cap=Vertex(b,color,FinishType.Fabric),bottom=Vertex(a,color,FinishType.Fabric);
            for(int i=0;i<sides;i++){
                int j=(i+1)%sides;
                Face(cap,start+sides+j,start+sides+i);Face(bottom,start+i,start+j);
            }
        }
        public void Snowman()
        {
            Ring(0,.6f,.012f,0x0D2848,FinishType.Shadow);
            Ball(new(0,.39f,0),new(.535f,.477f,.522f),Frost,20,12);
            Ball(new(0,.99f,0),new(.414f,.39f,.4f),Snow,18,11);
            Ball(new(0,1.508f,0),new(.344f,.33f,.339f),Snow,18,12);
            foreach(int sign in new[]{-1,1}){
                Ball(new(sign*.127f,1.55f,.31f),Vector3.one*.036f,Coal,9,6);
                var arm=new Vector3(.34f*sign,.99f,0);
                var hand=new Vector3(.714f*sign,1.21f+.04f*sign,.025f);
                Taper(arm,hand,.036f,.019f,Bark,7);
                Taper(Vector3.Lerp(arm,hand,.65f),hand+new Vector3(-.112f*sign,.061f,0),.02f,.012f,Bark,6);
            }
        }

        // Hard-sided crystal with a dark core and alternating bright facets.
        void Crystal(Vector3 tip,Vector3 shoulder,Vector3 root,float radius)
        {
            int[] palette={0x48BDFA,0xACF7FF,0x298CDE,0x67DEFF,0x388AD8,0xBDFBFF,0x428BD9};
            var q=Quaternion.FromToRotation(Vector3.up,(root-tip).normalized);
            for(int i=0;i<7;i++){
                Vector3 a=q*Radial(i,7)*radius,b=q*Radial(i+1,7)*radius;
                var l=shoulder+a;var r=shoulder+b;
                Triangle(tip,l,r,palette[i],FinishType.Ice);
                Triangle(l,root+a*.77f,r,palette[(i+2)%7],FinishType.Ice);
                Triangle(r,root+a*.77f,root+b*.77f,palette[(i+2)%7],FinishType.Ice);
                Triangle(root,root+b*.77f,root+a*.77f,0xCBFFFF,FinishType.Ice);
            }
        }
        public void Icicle()
        {
            Crystal(Vector3.zero,new(.03f,.697f,0),Vector3.up,.36f);
            for(int i=0;i<5;i++){
                Vector3 d=Radial(i,5);
                Crystal(d*.33f+Vector3.up*(.26f+.12f*(i%3)),d*.345f+Vector3.up*.78f,d*.24f+Vector3.up,.147f);
            }
        }
        void Ring(float r1,float r2,float y,int color,FinishType mode)
        {
            int start=vertices.Count;
            for(int i=0;i<64;i++)Vertex(Vector3.up*y+Radial(i,64)*r1,color,mode);
            for(int i=0;i<64;i++)Vertex(Vector3.up*y+Radial(i,64)*r2,color,mode);
            Join(start,64);
        }
        public void Burst(bool ice)
        {
            var rng=new System.Random(ice?137:351);
            float Next()=>(float)rng.NextDouble();
            void Piece(Vector3 center,float radius,Vector3 speed)
            {
                pivot=new(center.x,center.y,center.z,radius);
                velocity=new(speed.x,speed.y,speed.z,Next()*18-9);
            }
            for(int i=0;i<62;i++){
                Vector3 d=Radial(i*17,62);
                float r=(i<20?.07f:.017f)*(1+Next()*1.25f);
                Vector3 p=Vector3.up*(ice?.18f+Next()*.71f:.36f+Next()*1.29f)+d*Next()*.35f;
                Piece(p,r,d*(1.15f+Next()*2.4f)+Vector3.up*(.5f+Next()*4.25f));
                if(ice&&i<34)Crystal(p-d*r,p+Vector3.up*r,p+d*1.3f*r+Vector3.up*r,r*.66f);
                else Ball(p,new(r,r*.89f,r*.95f),i%3==0?Frost:Snow,6,4);
            }
        }
    }
}
