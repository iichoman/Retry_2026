using UnityEngine;

// All boundaries use the same grid corners as CaveMesher.Segment, including chunk seams.
// Sky is local scenery with no shadows, collision, NavMesh or per-frame camera scripts.
internal sealed partial class CaveMesher
{
    Material ash;
    Drawing skyline;
    const byte Jamb=4;
    const byte Shoulder=1,Gap=2,Spout=3;
    byte[] crag,falls;
    bool Open(int x,int z)=>generator.Lava.Opening(x,z)!=VolcanicRoom.Cave;

    void PrepareCrags()
    {
        crag=new byte[ground.Length];
        falls=new byte[ground.Length];
        for(int z=0;z<=size;z++)for(int x=0;x<=size;x++){
            int k=Index(x,z);
            if(heights[k]==0)continue;
            VolcanicRoom type=VolcanicRoom.Cave;
            bool tunnel=false;
            for(int j=-1;j<=0;j++)for(int i=-1;i<=0;i++){
                if(!ground[k+j*stride+i])continue;
                var adjacent=generator.Lava.Opening(x+i,z+j);
                if(adjacent==VolcanicRoom.Cave)tunnel=true;
                else type=adjacent;
            }
            if(type==VolcanicRoom.Cave)continue;
            irradiance[k].b=255;
            if(tunnel){
                // A high arched section over a tunnel mouth, carried by its two jambs.
                heights[k]=Mathf.Min(roof-.1f,5.55f+.77f*distance[k]+.5f*Noise(new Vector3(x,11,z),.29f));
                if(distance[k]==0)crag[k]=Jamb;
                continue;
            }
            if(distance[k]!=0)continue;
            crag[k]=(byte)type;
            Vector3 p=new(x,1,z);
            float band=Mathf.Clamp01(.46f+.85f*Noise(p,.086f)+.28f*Noise(p,.48f));
            heights[k]=type==VolcanicRoom.Canyon?5.1f+3.2f*band:3.25f+2.45f*band;
            // Reserve a single outlet and its shoulders before building any chunk.
            // Never spill across a causeway, a tunnel, or a neighbouring cliff.
            if(falls[k]!=0 || Roll(x,z,356)>.105f)continue;
            int mask=(ground[k-1-stride]?1:0)|(ground[k-stride]?2:0)|(ground[k]?4:0)|(ground[k-1]?8:0);
            var dir=mask switch{3=>Vector3.back,12=>Vector3.forward,6=>Vector3.right,9=>Vector3.left,_=>Vector3.zero};
            if(dir==Vector3.zero)continue;
            var along=Vector3.Cross(dir,Vector3.up);
            bool clear=true;
            for(int a=-1;a<=1;a++)for(int b=1;b<=2;b++){
                var sample=p+along*(a*.87f)+dir*b;
                if(!Open(Mathf.FloorToInt(sample.x),Mathf.FloorToInt(sample.z))||
                    generator.Lava.Ground(sample+offset)>.70f)clear=false;
            }
            if(!clear)continue;
            int spacing=type==VolcanicRoom.Island?9:6;
            for(int i=-spacing;i<=spacing;i++)for(int j=-spacing;j<=spacing;j++){
                if(x+i<0||z+j<0||x+i>=size||z+j>=size)continue;
                int other=k+i+j*stride;
                if(falls[other]==0||falls[other]==Gap)
                    falls[other]=Mathf.Abs(i)<=1&&Mathf.Abs(j)<=1?Shoulder:Gap;
            }
            falls[k]=Spout;
        }
    }

    // Average the four quadrants at a grid vertex. The two faces of every bend
    // now share both endpoints, even at a right angle or across chunk seams.
    Vector3 Inside(Vector3 p)
    {
        int x=(int)p.x,z=(int)p.z;
        int a=Open(x-1,z-1)?1:0,b=Open(x,z-1)?1:0,c=Open(x,z)?1:0,d=Open(x-1,z)?1:0;
        return new Vector3(b+c-a-d,0,c+d-a-b).normalized;
    }

    // A shared bevel joins the top of the wall to the flared side of the horizon.
    // It continues over tunnels, keeping the mouth of the arch opaque at every angle.
    void OpenRoof(int x,int z,Vector3 sw,Vector3 nw,Vector3 ne,Vector3 se)
    {
        float top=roof+20;
        Vector3 Cap(Vector3 p)=>new(p.x,top,p.z);
        skyline.Quad(Cap(sw),Cap(nw),Cap(ne),Cap(se),Vector3.down);
        void EdgeTo(int dx,int dz,Vector3 u,Vector3 v)
        {
            if(Open(x+dx,z+dz))return;
            Vector3 n=new(-dx,0,-dz);
            Vector3 Over(Vector3 p){
                float tilt=Noise(p,.29f);
                return p+Inside(p)*(.42f+.35f*tilt)+Vector3.up*(.51f+.33f*tilt);
            }
            Vector3 Crest(Vector3 p){
                float tilt=Noise(p,.43f);
                bool wall=crag[Index((int)p.x,(int)p.z)] is >0 and <Jamb;
                return p+Vector3.up*((wall?1.08f:2.32f)+.84f*tilt)+Inside(p)*(.14f+.15f*tilt);
            }
            var a=Over(u);var b=Over(v);var c=Crest(u);var d=Crest(v);
            shell.Quad(u,a,b,v,n+Vector3.down,.5f,.56f,.81f,.81f,.56f);
            shell.Quad(a,c,d,b,n,.5f,.84f,1,1,.84f);
            if(ground[Index(x+dx,z+dz)]){
                // Give openings a solid backing above the vault, including at a concave bend.
                shell.Quad(u,c,d,v,n,.5f,.48f,.81f,.81f,.48f);
            }
            // Keep the curtain exactly on the portal plane. Offsetting it into
            // a rising vault can make the sky intersect the underside of the roof.
            Vector3 Back(Vector3 p){
                byte type=crag[Index((int)p.x,(int)p.z)];
                if(type==0||type==Jamb)return p+Vector3.up*1.09f;
                return p-Inside(p)*.45f+Vector3.up*.46f;
            }
            var left=Back(u);var right=Back(v);
            shell.Quad(c,left,right,d,Vector3.up,.5f);
            skyline.Quad(left,Cap(u),Cap(v),right,n);
        }
        EdgeTo(-1,0,sw,nw);EdgeTo(0,1,nw,ne);
        EdgeTo(1,0,ne,se);EdgeTo(0,-1,se,sw);
    }

    void Rim(int x,int z,Vector3 n,Vector3 side,Vector3 foot)
    {
        bool canyon=crag[Index(x,z)]==(int)VolcanicRoom.Canyon;
        float band=Mathf.Clamp01(.47f+Noise(foot,.128f)+.25f*Noise(foot,.29f));
        float height=mid[9].y-.91f+band*(canyon?6.7f:4.2f)+Roll(x,z,1985)*2.05f;
        float radius=.54f+Roll(x,z,981)*.27f;
        float tilt=Noise(foot,.124f)*1.32f;
        bool bank=generator.Lava.Ground(foot+offset+n*1.24f)<.69f;
        if(crag[Index(x,z)]==Jamb){
            Basalt(foot-n*.57f,Vector3.up*(mid[9].y+2.1f+band*2)+n*.91f,.83f,x,z,shell);
            Basalt(foot-n*.26f+side*.17f,Vector3.up*(3.8f+band*2)+n*.57f,.53f,x+3,z);
            return;
        }
        if(falls[Index(x,z)]==Shoulder)return;
        if(falls[Index(x,z)]==Spout){
            Spillway(x,z,foot,n,side,Mathf.Max(height+.6f,mid[9].y+2.2f));
            return;
        }
        // Embed the base in the solid wall. Larger silhouettes flare out above
        // head height, leaving the physical walking surface free of decorations.
        if(Roll(x,z,618)>.72f && !canyon)return;
        var basePoint=foot-n*(radius*.84f);
        Basalt(basePoint,Vector3.up*height+side*tilt+n*(radius+.38f),radius,x,z,shell);
        if(bank||band>.54f)Basalt(foot-n*.26f+side*.28f,
            Vector3.up*height*(.24f+.42f*Roll(x,z,64))+side*tilt*.41f+n*.39f,radius*.72f,x+1,z);
    }

    // A continuous sheet rolls over two ledges. Its endpoint stays below the
    // interactive lava plane. Rock shoulders are outside the dry paths.
    void Spillway(int x,int z,Vector3 foot,Vector3 n,Vector3 side,float height)
    {
        float width=.39f+.26f*Roll(x,z,27);
        float top=foot.y+height,bench=top*(.42f+.14f*Roll(x,z,319));
        var up=Vector3.up;
        Basalt(foot-n*.44f,up*(height-.06f)+n*.49f,width+.38f,x,z,shell);
        Basalt(foot-n*.28f,up*(bench-.47f)+n*1.03f,width+.38f,x+3,z,shell);
        for(int sign=-1;sign<=1;sign+=2){
            var p=foot+side*(1.32f*sign)-n*.36f;
            float h=height*(1.02f+.19f*Roll(x+sign,z,331));
            Basalt(p,up*h+n*.63f+side*sign*.17f,.81f,x+sign,z,shell);
            Basalt(p+n*.39f+side*sign*.16f,up*(bench-.4f)+n*.65f,.72f,x+sign,z+1,shell);
        }
        Vector3 Point(int step,int lane){
            float u=lane*.5f;
            bool lower=step>10;
            float t=Mathf.Clamp01((step-(lower?11:1))/9f);
            float elevation=lower?Mathf.Lerp(bench,LavaField.Surface-.14f,t):Mathf.Lerp(top,bench,t);
            float d=lower?1.86f+.51f*Mathf.Sqrt(t):1.13f+.33f*Mathf.Sqrt(t);
            if(step==0){d=-.18f;elevation-=.16f;}
            float across=width*u*(lower?1.34f+.72f*Mathf.Pow(t,6):.86f+.3f*t);
            float bend=lower?.15f*Mathf.Sqrt(t):-.14f*(1-t);
            return new Vector3(foot.x,elevation-.054f*u*u,foot.z)+n*(d-.21f*u*u)
                +side*(across+bend+.056f*Mathf.Sin(elevation+u));
        }
        for(int k=0;k<20;k++)for(int j=-2;j<2;j++)
            streams.Quad(Point(k,j),Point(k,j+1),Point(k+1,j+1),Point(k+1,j),n,1);
    }
}
