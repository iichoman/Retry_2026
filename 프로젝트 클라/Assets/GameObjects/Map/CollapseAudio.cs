using UnityEngine;

// Three short mono clips per theme, shared by all spatial emitters in this map.
// Noise transients, resonant stone/ice partials and delayed ground contacts.
internal static class CollapseAudio
{
    // Terrain impacts and collapses only. Leave the rest of the game mix untouched.
    internal static readonly bool Enabled=false;

    internal static AudioClip Synthesize(bool ice,int level)
    {
        const int hz=24000;
        bool crash=level==2;
        var samples=new float[(int)(hz*(crash?2.12f:.74f))];
        var rng=new System.Random(9852+level+(ice?32:0));
        float Roll()=>(float)rng.NextDouble();
        void Strike(float delay,float length,float pitch,float gain,bool ring)
        {
            float lo=0,mid=0,prev=0;
            int start=(int)(delay*hz);
            int count=Mathf.Min((int)(length*hz),samples.Length-start);
            for(int n=0;n<count;n++)
            {
                float t=n/(float)hz,u=n/(float)count;
                float w=Roll()*2-1;
                lo+=.037f*(w-lo);mid+=.34f*(w-mid);
                float noise=ring?(w-prev)*.19f+(mid-lo)*.65f:lo*2.65f+mid*.21f;
                float phase=t*pitch*6.283185f*(1-.051f*u);
                float body=Mathf.Sin(phase)+.37f*Mathf.Sin(phase*1.751f)+.24f*Mathf.Sin(phase*2.321f);
                float envelope=Mathf.Min(1,n*.029f)*(1-u)*(1-u);
                samples[start+n]+=gain*envelope*(noise*(1-u)+body*(ring?.26f:.42f));
                prev=w;
            }
        }
        Strike(0,.16f,ice?410:145,.68f,true);
        Strike(.008f,.19f,ice?148:93,.42f,false);
        for(int i=0;i<(crash?14:4+level*2);i++)
            Strike(.014f+Roll()*(crash?.49f:.15f),.08f+Roll()*.37f,
                (ice?1450:480)*(1+Roll()*1.7f),.13f+Roll()*.13f,true);
        if(crash)
        {
            Strike(.052f,1.42f,ice?68:52,.39f,false);
            for(int i=0;i<9;i++)
                Strike(.16f+.077f*i+Roll()*.09f,.31f+Roll()*.49f,64+Roll()*135,.19f+Roll()*.19f,false);
            for(int i=0;i<24;i++)
                Strike(.44f+Roll()*1.39f,.069f+Roll()*.15f,(ice?1220:345)*(.69f+Roll()),.18f-i*.004f,true);
        }
        for(int i=0;i<samples.Length;i++)samples[i]=samples[i]/(1+Mathf.Abs(samples[i]));
        var clip=AudioClip.Create((ice?"Ice ":"Stone ")+level,samples.Length,1,hz,false);
        clip.SetData(samples,0);
        return clip;
    }
}
