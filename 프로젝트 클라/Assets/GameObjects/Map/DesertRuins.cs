using UnityEngine;
using static DesertDrawing;

// Geometry is emitted directly into a chunk. The colored inlays hug the taper of each drum.
internal static class DesertRuins
{
    const int Sides=16;
    static readonly Vector3 Up=Vector3.up;
    static Vector3 Rad(float i,float radius)
    {
        float a=i*(Mathf.PI*2/Sides);
        return new Vector3(Mathf.Cos(a)*radius,0,Mathf.Sin(a)*radius);
    }
    static void Drum(DesertDrawing m,Vector3 p,float low,float high,float bottom,float top,
        Color32 color,int mode=Stone,bool cap=false,float tilt=0)
    {
        for(int i=0;i<Sides;i++){
            Vector3 a=Rad(i,bottom),b=Rad(i+1,bottom),c=Rad(i+1,top),d=Rad(i,top);
            Vector3 x=p+c+Up*(high+tilt*c.x),y=p+d+Up*(high+tilt*d.x);
            if(tilt!=0){
                float Jag(int j)=>((j*13+5)%7-3)*.065f;
                x.y+=Jag((i+1)%Sides);
                y.y+=Jag(i);
            }
            m.Quad(p+a+Up*low,y,x,p+b+Up*low,color,mode);
            if(cap)m.Tri(y,x,p+Up*high,color,mode);
        }
    }
    static void LotusBand(DesertDrawing m,Vector3 p,float low,float high,float bottom,float top)
    {
        Drum(m,p,low,high,bottom,top,Jade,Enamel);
        for(int i=0;i<Sides;i+=2){
            Vector3 Point(float u,float v) => p+Up*Mathf.Lerp(low,high,v)
                +Rad(i+u,Mathf.Lerp(bottom,top,v)+.021f);
            for(int side=-1;side<=1;side+=2){
                var a=Point(1,.05f);var b=Point(1+side*.91f,.29f);
                var c=Point(1+side*.56f,.64f);var d=Point(1,.96f);
                m.Quad(a,b,c,Point(1,.53f),Gold,Enamel);
                m.Tri(Point(1,.53f),c,d,Gold,Enamel);
                m.Tri(Point(1,.09f)+Rad(i+1,.029f),Point(1+side*.55f,.31f)+Rad(i+1,.029f),
                    Point(1,.69f)+Rad(i+1,.029f),Blue,Enamel);
            }
        }
    }
    public static void Column(DesertDrawing m,Vector3 p,float height,uint h,System.Action split=null)
    {
        // The intact mesh and loose drums use the identical inlays, taper and spacing.
        void Cut(float bottom,float top,float r0,float r1)
        {
            if(split==null)return;
            for(int i=0;i<Sides;i++){
                var lo=p+Up*bottom;var hi=p+Up*top;
                if(r0>0)m.Tri(lo,lo+Rad(i,r0),lo+Rad(i+1,r0),Shade);
                if(r1>0)m.Tri(hi,hi+Rad(i+1,r1),hi+Rad(i,r1),Honey);
            }
            split();
        }
        Color32 shaft=(h&4)==0?new Color32(232,164,106,255):Limestone;
        m.Block(p+Up*.17f,new Vector3(2.12f,.48f,2.12f),Honey,.083f);
        Cut(0,0,0,0);
        Drum(m,p,.4f,.56f,1.02f,.96f,Limestone);
        Drum(m,p,.555f,.76f,.96f,.82f,Honey);
        Cut(.4f,.76f,1.02f,.82f);
        if(height<2.5f){
            Drum(m,p,.75f,height,.81f,.77f,shaft,Stone,true,(h%7-3f)*.18f);
            Cut(.75f,0,.81f,0);
            return;
        }
        Drum(m,p,.734f,.89f,.82f,.81f,Gold,Enamel);
        LotusBand(m,p,.88f,1.82f,.8f,.77f);
        Drum(m,p,1.80f,1.95f,.81f,.79f,Gold,Enamel);
        Cut(.734f,1.95f,.82f,.79f);
        bool broken=height<5.8f;
        float stem=broken?height:height-1.45f;
        int segments=Mathf.Max(1,Mathf.RoundToInt((stem-1.94f)/1.28f));
        for(int n=0;n<segments;n++){
            float start=Mathf.Lerp(1.94f,stem,(float)n/segments);
            float end=Mathf.Lerp(1.94f,stem,(n+1f)/segments);
            float r=.775f-.065f*n/segments;
            bool last=broken&&n+1==segments;
            Drum(m,p,start-.019f,start+.027f,r-.004f,r,Shade);
            Drum(m,p,start+.023f,end,r,r-.018f,shaft,Stone,last,last?((h%7)-3.5f)*.28f:0);
            Cut(start-.019f,end,r-.004f,last?0:r-.018f);
        }
        if(broken)return;
        Drum(m,p,stem-.027f,stem+.12f,.72f,.81f,Gold,Enamel);
        Drum(m,p,stem+.12f,stem+.32f,.81f,.8f,Blue,Enamel);
        LotusBand(m,p,stem+.305f,stem+1.1f,.792f,1.16f);
        Cut(stem-.027f,stem+1.1f,.72f,1.16f);
        Drum(m,p,stem+1.085f,stem+1.29f,1.2f,1.21f,Gold,Enamel,true);
        m.Block(p+Up*(height-.06f),new Vector3(2.35f,.31f,2.35f),shaft);
        Cut(stem+1.085f,0,1.2f,0);
    }

    public static void Lintel(DesertDrawing m,Vector3 p,Vector3 q)
    {
        bool across=p.x!=q.x;
        Vector3 Scale(float x,float y,float z)=>across?new Vector3(x,y,z):new Vector3(z,y,x);
        Vector3 middle=(p+q)*.5f;
        m.Block(middle+Up*.43f,Scale(10.1f,.76f,1.72f),Limestone,.085f);
        m.Block(middle+Up*.86f,Scale(10.26f,.17f,1.84f),Blue,.025f);
        m.Block(middle+Up*1.03f,Scale(10.4f,.19f,1.98f),Honey,.045f);
    }

    static void SunSeal(DesertDrawing m,Vector3 p,Vector3 right,Vector3 normal)
    {
        Vector3 InPlane(float a)=>right*Mathf.Cos(a)+Up*Mathf.Sin(a);
        for(int i=0;i<24;i++){
            float a=i*Mathf.PI/12,b=(i+1)*Mathf.PI/12;
            m.Tri(p+normal*.115f,p+InPlane(a)*.49f,p+InPlane(b)*.49f,Ivory);
            if((i&1)==0){
                Vector3 unit=InPlane(a),tangent=InPlane(a+Mathf.PI*.5f);
                Vector3 tip=p+unit*((i%4)==0?1.21f:.92f),basePoint=p+unit*.56f;
                    m.Tri(basePoint+tangent*.105f,tip,basePoint+normal*.16f,Ivory);
                    m.Tri(basePoint+normal*.16f,tip,basePoint-tangent*.105f,Shade);
            }
        }
        foreach(int side in new[]{-1,1}){
            var v=p+right*side*1.43f-Up*.9f;
            for(int i=-1;i<=1;i++){
                var t=v+right*i*.37f+Up*(i==0?1.45f:1f);
                var b=(v+t)*.5f;
                m.Tri(v,b+right*.14f,t+normal*.09f,Gold);
                m.Tri(v,t+normal*.09f,b-right*.14f,Honey);
            }
        }
    }
    public static void Relief(DesertDrawing m,Vector3 p,bool turn,uint hash,System.Action<bool> split=null)
    {
        Vector3 right=turn?Vector3.forward:Vector3.right;
        Vector3 forward=turn?Vector3.right:Vector3.forward;
        Vector3 Size(float x,float y,float z)=>turn?new Vector3(z,y,x):new Vector3(x,y,z);
        int sign=(hash&1)==0?-1:1;
        float height=2.85f+(hash%4)*.22f;
        m.Block(p+Up*(height*.5f-.06f),Size(4.24f,height+.12f,1.74f),Limestone,.14f);
        split?.Invoke(true);
        for(int k=-1;k<=1;k+=2){
            int rows=k==sign?5:3;
            for(int i=0;i<rows;i++){
                m.Block(p+right*(k*2.545f)+Up*(.38f+i*.78f),
                    Size(.94f,.805f,1.9f-.07f*(i%3)),i%2==0?Honey:Limestone,.09f,.03f*i);
                split?.Invoke(true);
            }
            SunSeal(m,p+forward*k*.881f+Up*(height*.5f),right,forward*k);
            split?.Invoke(false);
        }
        m.Block(p+Up*(height+.13f),Size(4.36f,.29f,1.91f),Honey,.055f);
        split?.Invoke(true);
        m.Block(p+Up*.17f,Size(4.46f,.42f,1.92f),Honey,.065f);
        split?.Invoke(true);
        m.Block(p+right*sign*1.03f+Up*(height+.51f),Size(1.98f,.53f,1.71f),Limestone,.09f,.03f,.075f);
        split?.Invoke(true);
    }

    // Split rock into irregular layers. Small fragments share the same silhouette, fewer rings.
    public static void Outcrop(DesertDrawing m,Vector3 p,Vector3 right,Vector3 forward,float height,uint h)
    {
        bool small=height<1;
        int count=small?6:9;
        float lean=((h>>5)%17-8f)*.021f;
        Vector3 Point(int k,float y,float r)
        {
            float t=(k%count)*6.283185f/count+h%17;
            float wobble=Mathf.Sin(t*2+h%51)*.063f+Mathf.Cos(t*3+h%29)*.081f;
            return p+(right*Mathf.Cos(t)+forward*Mathf.Sin(t))*r*(.96f+wobble)
                +Vector3.up*(height*(y+wobble*.44f+lean*Mathf.Sin(t)))+right*lean*y;
        }
        Color32 body=small?Limestone:(h&1)==0?Honey:new Color32(213,130,78,255);
        for(int j=0;j<count;j++){
            Vector3 a=Point(j,-.28f,1),b=Point(j+1,-.28f,1);
            void Layer(float t,float radius,Color32 tint){
                Vector3 c=Point(j+1,t,radius),d=Point(j,t,radius);
                m.Quad(a,b,c,d,tint);
                a=d;b=c;
            }
            if(!small){
                Layer(.42f,.99f,body);Layer(.47f,.88f,Honey);Layer(.5f,.91f,Shade);Layer(.57f,.94f,body);
            }
            Layer(.86f,.8f,body);Layer(1,.64f,small?Limestone:Honey);
            m.Tri(a,b,p+Vector3.up*height*1.05f,Limestone);
        }
    }
    public static void Obelisk(DesertDrawing m,Vector3 p)
    {
        m.Block(p+Up*.45f,new Vector3(2.2f,1,2.2f),Honey);
        for(int side=0;side<4;side++){
            var n=Rad(side*4,1);
            var t=Rad(side*4+4,1);
            Vector3 a=p+Up*.9f+n*.97f,b=p+Up*20+n*.51f;
            m.Quad(a-t*.97f,b-t*.51f,b+t*.51f,a+t*.97f,Limestone);
            m.Quad(a-t*.18f+n*.01f,b-t*.1f+n*.01f,b+t*.1f+n*.01f,a+t*.18f+n*.01f,Blue,Enamel);
            m.Tri(b-t*.53f,p+Up*21.6f,b+t*.53f,Gold,Enamel);
        }
        Crown(m,p+Up*24,Vector3.right,Vector3.forward);
    }
    // Solid ring with raised facets, visible above the courts from a distance.
    public static void Crown(DesertDrawing m,Vector3 p,Vector3 right,Vector3 forward)
    {
        Vector3 Ray(int i)=>right*Mathf.Cos(i*Mathf.PI/20)+Up*Mathf.Sin(i*Mathf.PI/20);
        for(int i=0;i<40;i++){
            var a=Ray(i);var b=Ray(i+1);
            for(int s=-1;s<=1;s+=2){
                var off=forward*.27f*s;
                m.Quad(p+a*1.78f+off,p+b*1.78f+off,p+b*2.36f+off,p+a*2.36f+off,Gold,Enamel);
                if(i%5==0){
                    var tip=p+a*3.62f;
                    m.Tri(p+Ray(i-1)*2.34f,tip,p+a*2.34f+off,Ivory,Enamel);
                    m.Tri(p+a*2.34f+off,tip,p+b*2.34f,Honey,Enamel);
                }
            }
            var f=forward*.27f;
            foreach(float r in new[]{1.78f,2.36f})m.Quad(p+a*r-f,p+b*r-f,p+b*r+f,p+a*r+f,Honey,Enamel);
        }
    }
}
