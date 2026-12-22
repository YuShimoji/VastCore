using UnityEngine;

namespace Vastcore.RegionMap
{
    // Opaque botanical geometry. A field has three resolutions of the same
    // tillers, not an alpha-blended wheat photograph.
    public sealed partial class RegionOrchardGrass
    {
        public static float PatchDensity(float east,float south,float wet,float slope,uint seed)
        {
            float islands=RegionNoise.Fbm(east*.43f,south*.43f,3,seed+501);
            float gaps=RegionNoise.Fbm(east*1.63f,south*1.63f,2,seed+92);
            return Mathf.Clamp01(.48f+1.22f*islands+.66f*gaps+.5f*(wet-.44f)-.4f*slope);
        }

        public static Mesh BuildWheat(uint seed,int lod) => BuildWheat(seed,lod,false);

        internal static Mesh BuildWheat(uint seed,int lod,bool coverageStudy)
        {
            var wheat=new RegionOrchardGrass(seed,false);
            wheat.Cereal(seed,lod,coverageStudy);
            var mesh=wheat.Bake(seed);
            mesh.name="Ripe wheat "+seed+" L"+lod;
            mesh.bounds=new Bounds(Up*.5f,new Vector3(1.2f,1.35f,1.2f));
            return mesh;
        }

        // Same hash sequence at each resolution for height, lean and grain maturity.
        void Cereal(uint seed,int lod,bool coverageStudy)
        {
            float maturity=Range(.48f,1);
            float height=Range(.67f,.84f);
            Color straw=Color.Lerp(new Color(.23f,.226f,.055f),new Color(.53f,.322f,.077f),maturity);
            Color grain=Color.Lerp(new Color(.42f,.31f,.064f),new Color(.79f,.48f,.121f),maturity);
            // Diagnostic pigment only. Identical geometry, winding, light and depth tests.
            if(coverageStudy)
            {
                straw=Color.cyan;
                grain=Color.magenta;
            }
            for(int j=0;j<5;j++)
            {
                float yaw=j*2.4f+RegionNoise.Hash01(j,1,seed)*.82f;
                float weight=RegionNoise.Hash01(j,2,seed);
                float h=height*(.85f+.2f*RegionNoise.Hash01(j,3,seed));
                var dir=Axis(yaw);
                var root=dir*(.01f*j)-Up*.023f;
                var node=root+Up*(h*.63f)+dir*(.009f*j);
                var neck=root+Up*h+dir*(.03f+.093f*weight);
                var axis=(Up+dir*(.23f+.87f*weight*maturity)).normalized;
                var tip=neck+axis*(.091f+.024f*weight);
                var side=Vector3.Cross(axis,dir).normalized;
                var rim=Vector3.Cross(side,axis);
                var gold=grain*(.82f+.24f*weight);
                if(lod>=2)
                {
                    if(j>=3) break;
                    Flat(root,neck,dir,.022f,straw*.71f);
                    Flat(neck,tip,dir,.024f,gold);
                    continue;
                }
                if(lod==0)
                {
                    Stem(root,node,.0036f,.0027f,straw*.78f);
                    Stem(node,neck,.0029f,.0022f,straw);
                    Stem(node-Up*.005f,node+Up*.006f,.0038f,.0032f,straw*.71f);
                    Stem(neck,tip,.0028f,.0017f,straw);
                    int pairs=8+(int)(weight*3);
                    for(int k=0;k<pairs*2;k++)
                    {
                        float t=(float)k/(pairs*2);
                        var seat=Vector3.Lerp(neck,tip,t);
                        var outwards=side*((k&1)==0?1:-1);
                        float breadth=.0067f*(.62f+.45f*Mathf.Sin(t*3.14f));
                        for(int l=-1;l<=1;l++)
                        {
                            var split=outwards*breadth+rim*(breadth*l*.67f);
                            var belly=seat+axis*.007f+split*.84f;
                            var point=seat+axis*.016f+split;
                            var tone=gold*(.84f+.10f*l+.18f*t);
                            Stem(seat,belly,.0014f,.0035f,tone,.76f);
                            Stem(belly,point,.0035f,.00065f,tone*1.13f,.76f);
                            if(l==0) Stem(point,point+axis*(.022f+.023f*t)+split*.92f,.00054f,.00009f,gold*1.2f);
                        }
                    }
                }
                else
                {
                    Flat(root,neck,side,.0064f,straw);
                    var mid=Vector3.Lerp(neck,tip,.45f);
                    Stem(neck,mid,.0065f,.013f,gold*.86f);
                    Stem(mid,tip+axis*.021f,.013f,.002f,gold);
                }
                // Folded flag leaf, arched blade and dry basal leaf.
                for(int l=0;l<(lod==0?4:2);l++)
                {
                    var start=Vector3.Lerp(root,node,.95f-.255f*l);
                    var forward=Axis(yaw+3.04f*l);
                    var cross=Vector3.Cross(Up,forward);
                    int steps=lod==0?7:3;
                    for(int k=0;k<=steps;k++)
                    {
                        float t=(float)k/steps;
                        var c=start+forward*(.205f*t)+Up*(.23f*t-(.22f+.046f*l)*t*t);
                        float w=.012f*(1-t*t);
                        var color=straw*(.75f+.17f*t-.085f*l);
                        for(int u=0;u<3;u++)
                        {
                            var p=c+cross*((u-1)*w)+Up*((u==1?-.28f:.07f)*w);
                            Point(p,color,u*.5f,t,3,k>0&&u>0);
                        }
                    }
                }
            }
        }

        void Flat(Vector3 a,Vector3 b,Vector3 across,float width,Color color)
        {
            Point(a-across*width,color,0,0,2,false);
            Point(a+across*width,color,1,0,2,false);
            Point(b-across*width*.62f,color,0,1,2,false);
            Point(b+across*width*.62f,color,1,1,2,true);
        }

        public static Mesh BuildUnderstory(uint seed,bool low,bool tall)
        {
            var patch=new RegionOrchardGrass(seed,false);
            patch.Understory(low,tall);
            return patch.Bake(seed);
        }

        void Understory(bool low,bool tall)
        {
            int original=tall ? 76 : low ? 25 : 104;
            int count=grass?.Count(original) ?? original;
            int heads=grass?.Heads(tall ? 4 : 0,count) ?? (tall ? 4 : 0);
            float dry=grass?.Dry ?? .18f;
            float bend=grass?.Bend ?? 1;
            for(int j=0;j<count;j++)
            {
                lod?.Shoot();
                int start=vertices.Count;
                float a=Range(0,6.28f);
                var pos=Axis(a)*(Mathf.Sqrt(Range(0,1))*(tall?.11f:.166f)*(grass?.Spread ?? 1))-Up*.013f;
                var dir=Axis(a+Range(-1.4f,1.4f));
                var across=Vector3.Cross(Up,dir);
                float height=Range(.09f,.208f)*(tall?1.83f:1);
                bool faded=dry==.18f ? j%8==0 : (j*.618034f)%1<dry;
                height*=grass?.Height ?? 1;
                if(faded) height*=1-(dry-.18f)*.5f;
                var tip=pos+Up*height+dir*(height*Range(.29f,.94f)*bend);
                var mid=Vector3.Lerp(pos,tip,.57f)+Up*height*.2f-dir*height*.115f*bend;
                Color hue=Color.Lerp(new Color(.04f,.075f,.015f),new Color(.205f,.24f,.06f),Range(0,1));
                if(faded) hue=new Color(.25f,.15f,.054f);
                float width=(low?.012f:.004f)*(grass?.Width ?? 1);
                if(low) Flat(pos,tip,across,width,hue);
                else
                {
                    Flat(pos,mid,across,width,hue*.8f);
                    Flat(mid,tip,across,width*.62f,hue);
                }
                lod?.Blade(start,vertices.Count,2);
                if(j<heads)
                {
                    int stalk=vertices.Count;
                    var head=pos+Up*(height+.29f*(grass?.Height ?? 1))+dir*.13f;
                    Flat(pos,head,across,.003f,hue);
                    for(int b=0;b<5;b++)
                        Flat(head-Up*.05f,head+Up*.018f+Axis(b*2.4f)*.021f,across,.004f,hue*1.45f);
                    lod?.Head(stalk);
                }
            }
        }
    }
}
