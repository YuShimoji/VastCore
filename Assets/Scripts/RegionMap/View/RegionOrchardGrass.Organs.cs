using UnityEngine;

namespace Vastcore.RegionMap
{
    public sealed partial class RegionOrchardGrass
    {
        bool revised;
        bool reinforced;

        // Keep BuildStudy as a reproducible control. Both alternatives share the
        // same root transform, vertex streams, physical units and wind material.
        public static Mesh BuildMeadow(uint seed, bool compact, bool sturdy=false)
        {
            var plant = new RegionOrchardGrass(seed, !compact) { revised = true, reinforced=sturdy };
            if (compact) plant.GrowCrown();
            else plant.GrowFromStudy();
            return plant.Bake(seed);
        }

        // Original section profiles in metres, observed against UC IPM Orchardgrass
        // (W-GM-DGLO-OK.002 collar, FL.001 inflorescence, FL.004 florets and 5 mm bar).
        // No photo pixels. Left and right margins are independent of the keel.
        static readonly Vector3[] Sleeve =
        {
            new(-.78f,-.64f,.22f), new(-1,-.33f,.48f), new(-.94f,.14f,.74f),
            new(-.49f,.52f,.86f), new(0,1,1), new(.42f,.52f,.92f),
            new(.9f,.13f,.69f), new(1,-.26f,.52f), new(.64f,-.78f,.27f)
        };

        // Longitudinal profile: axial fraction, relative half breadth, dorsal curvature.
        static readonly Vector3[] Hull =
        {
            new(0,.05f,0), new(.08f,.48f,.12f), new(.23f,.88f,.35f),
            new(.42f,1,.41f), new(.63f,.84f,.37f), new(.83f,.48f,.19f),
            new(.95f,.14f,.06f), new(1,0,0)
        };

        void Floret(Vector3 a, Vector3 b, Vector3 radial, Color tint)
        {
            Vector3 side = Vector3.Cross(b-a,radial).normalized;
            float width = Range(.00054f,.00106f);
            for (int j=0;j<Hull.Length;j++)
            {
                Vector3 row = Hull[j];
                Vector3 center = Vector3.Lerp(a,b,row.x)+radial*(width*row.z);
                for (int k=-3;k<=3;k++)
                {
                    float s = k/3f;
                    Point(center+width*row.y*(s*side-s*s*radial*.88f),
                        tint*(.76f+.32f*row.x+.18f*s*s),-1,row.x,7,j>0 && k>-3);
                }
            }
        }

        void Raceme(Vector3 foot, Vector3 tip, float yaw, Color tint)
        {
            // A compressed ovoid glomerule: construct the envelope in the local branch
            // frame, then give each embedded spikelet its own alternating floret pair.
            Vector3 axis = (tip-foot).normalized;
            Vector3 sideAxis = Vector3.Cross(axis,Axis(yaw+1.35f)).normalized;
            Vector3 back = Vector3.Cross(sideAxis,axis);
            int count = revised ? random.Next(10,30) : random.Next(19,35);
            float depth = .0041f+.00011f*(count-19);
            for (int i=0;i<count;i++)
            {
                float t = (i+Range(0,.75f))/count;
                float theta = 2.39996f*i+Range(-.36f,.36f);
                if (revised) theta = theta*.79f + yaw;
                float width = depth*Mathf.Sqrt(Mathf.Max(0,4*t*(1-t)))*Range(.73f,1.09f);
                Vector3 outward = sideAxis*Mathf.Cos(theta)+back*(.69f*Mathf.Sin(theta)+.32f);
                Vector3 outwards = outward.normalized;
                Vector3 a = Vector3.Lerp(foot,tip,.60f+.40f*t);
                float length = Range(.0054f,.0086f);
                Vector3 b = tip + axis*((t-.48f)*.012f+.46f*length) + outward*width;
                if (revised) b += axis*Range(-.0022f,.0022f) + sideAxis*.002f*(1-t);
                Vector3 dir = (b-a).normalized;
                Color hue = Color.Lerp(tint,new Color(.43f,.29f,.135f),Range(.02f,.44f));
                Floret(a,b,outwards,hue);
                for (int j=1;j<4;j++)
                {
                    Vector3 side = (j%2==0 ? 1 : -1)*Vector3.Cross(dir,outwards).normalized;
                    Vector3 basePoint = Vector3.Lerp(a,b,j*.16f);
                    Floret(basePoint,basePoint+(b-a)*.61f+side*.00107f,side,hue*1.16f);
                }
            }
        }

        void FloweringShoot(Vector3 foot, Vector3 head, float yaw)
        {
            Color culm = new(.19f,.235f,.079f);
            Vector3 joint = Vector3.Lerp(foot,head,.43f)+Axis(yaw)*.013f;
            int stalk = vertices.Count;
            Stem(foot,joint,.00185f,.00145f,culm);
            Stem(joint,head,.00145f,.0003f,culm);
            lod?.Support(stalk,vertices.Count);
            Stem(joint-Up*.002f,joint+Up*.001f,.00164f,.00196f,culm*.84f);
            Stem(joint+Up*.001f,joint+Up*.003f,.00196f,.00142f,culm*1.24f);
            FoldedLeaf(foot,joint,yaw,.144f,1.2f,1.27f,culm);
            int branches = random.Next(6,10);
            float length = Range(.092f,.151f);
            for (int i=0;i<branches;i++)
            {
                float t = (i+Range(0,.54f))/branches;
                float angle = yaw+Range(-1.1f,1.1f)+(i%2)*2.46f;
                Vector3 a = Vector3.Lerp(head,joint,(1-t)*length/(head.y-joint.y));
                Vector3 b = a+Axis(angle)*(.002f+Range(.019f,.042f)*(1-t)*(1-t))+Up*Range(.014f,.026f);
                if (revised) b = a+(b-a)*Range(.61f,1.17f)+Axis(yaw)*.005f;
                Stem(a,b,.00042f,.00019f,culm);
                Raceme(a,b,angle,Color.Lerp(culm,new Color(.45f,.36f,.13f),Range(.18f,.86f)));
            }
            Raceme(head-Up*.025f,head,yaw,culm);
        }

        void FoldedLeaf(Vector3 foot, Vector3 node, float yaw, float length, float angle, float drop, Color tone)
        {
            int bladeStart = vertices.Count;
            float breadth = Range(.0016f,.00372f) * (grass?.Width ?? 1);
            length *= grass?.Height ?? 1;
            drop *= grass?.Bend ?? 1;
            Vector3 outward = Axis(yaw);
            Vector3 right = Vector3.Cross(Up,outward);
            const int cols = 9;
            // The clasping edge opens into a pale collar and a torn, translucent ligule.
            for (int row=0;row<=7;row++)
            {
                float t = row/7f;
                for (int k=0;k<cols;k++)
                {
                    Vector3 s = Sleeve[k];
                    Vector3 center = Vector3.Lerp(foot,node,t);
                    center += Up*(t*t*t*.0018f*s.y);
                    float spread = 1+.26f*t*t*t;
                    Point(center+breadth*(right*s.x*spread+outward*s.y*.61f),
                        Color.Lerp(tone*.83f,new Color(.42f,.37f,.129f),row == 7 ? .24f : 0)*(.8f+.29f*s.z),
                        k/8f,t*.12f,cols,row>0 && k>0);
                }
            }
            int start = vertices.Count-cols;
            Vector3 p = node;
            float twist = Range(-1.55f,1.55f);
            float crease = Range(.32f,.83f);
            for (int i=1;i<=36;i++)
            {
                float t = i/36f;
                float pitch = angle + drop*t*(.42f+.58f*t) + .19f*Mathf.Sin(6*t+yaw);
                pitch = Mathf.Min(2.86f,pitch+.28f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(crease-.05f,crease+.06f,t)));
                Vector3 dir = Axis(yaw+.32f*twist*t*t);
                Vector3 tangent = Up*Mathf.Cos(pitch)+dir*Mathf.Sin(pitch);
                p += tangent*(length/36);
                p.y = Mathf.Max(.0018f,p.y);
                // Side and tangent are orthogonal. Twist in their normal plane in radians.
                Vector3 transverse = Vector3.Cross(Up,dir);
                Vector3 side = transverse*Mathf.Cos(twist*t)+Vector3.Cross(tangent,transverse)*Mathf.Sin(twist*t);
                Vector3 normal = Vector3.Cross(side,tangent);
                float width = breadth*(1.18f-.31f*t)*(1-Mathf.Pow(t,4));
                for (int k=0;k<cols;k++)
                {
                    float s = (k-4)*.25f;
                    float keel = (.88f-.73f*t)*(1-Mathf.Abs(s));
                    Vector3 q = p+width*(side*s+normal*keel);
                    Color c = Color.Lerp(tone,new Color(.42f,.28f,.09f),Mathf.InverseLerp(.9f,1,t));
                    if (revised && q.y<.012f)
                        q.y = Mathf.Max(.0006f,q.y) + .0004f*Mathf.Sin(11*t+yaw);
                    Point(q,c*(.89f+.14f*t),k/8f,.12f+.88f*t,cols,k>0);
                }
            }
            lod?.Blade(bladeStart,vertices.Count,cols);
            // Piecewise linear target. Retain every fourth row, collar and tip exactly.
            // Equal topology permits interpolation without replacing roots or resampling wind.
            // Keep the collar transition intact. Interpolating across its wrapped seam inverts the margins.
            for (int j=5;j<36;j++)
            for (int k=0;k<cols;k++)
            {
                int a = start+(j/4)*4*cols+k;
                int index = start+j*cols+k;
                Vector3 candidate = Vector3.Lerp(vertices[a],vertices[a+4*cols],(j%4)*.25f);
                float weight = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.008f,.046f,vertices[index].y));
                farPositions[index] = Vector3.Lerp(vertices[index],candidate,weight);
            }
            // Seat the ligule on the same curved rim as the sheath. The lip narrows
            // towards its free margin, with irregular tears rather than a planar cap.
            // Preserve two random samples per column, independent of tessellation.
            var curl = new float[cols];
            for (int k=0;k<cols;k++) curl[k] = Range(.62f,1.36f);
            for (int row=0;row<=4;row++)
            for (int k=0;k<cols;k++)
            {
                float t = row*.25f;
                float s = (k-4)*.25f;
                Vector3 rim = vertices[start+k];
                float tear = row==4 ? Range(.47f,1) : .43f;
                float height = (.00042f+.0072f*(1-s*s)*tear)*t;
                if (revised) height *= .36f + .13f*Mathf.Sin(2.8f*s+yaw);
                Vector3 outer = rim + Up*height - outward*(.0014f*curl[k]*t*t)
                    - right*(t*t*breadth*.27f*s);
                Color membrane = revised ? new Color(.23f,.235f,.096f) : new Color(.51f,.46f,.25f);
                Point(outer,Color.Lerp(tone,membrane,t),revised ? -3 : -2,t,cols,row>0 && k>0);
            }
        }

        void RemoveCollapsedFaces()
        {
            // At a pointed blade or floret tip, the final ring converges to one point.
            int write = 0;
            for (int i=0;i<indices.Count;i+=3)
            {
                int a = indices[i], b = indices[i+1], c = indices[i+2];
                if (Vector3.Cross(vertices[b]-vertices[a],vertices[c]-vertices[a]).sqrMagnitude < 4e-28f)
                    continue;
                indices[write++] = a;
                indices[write++] = b;
                indices[write++] = c;
            }
            indices.RemoveRange(write,indices.Count-write);
        }

        // A separate growth habit: many staggered basal fans, no image planes.
        // A folded three-point section rotates about the blade tangent. Fallen
        // leaves lose their fold and bend onto the local soil tangent.
        void Ribbon(Vector3 root, float yaw, float length, float spread, bool dry, Color tint)
        {
            int start=vertices.Count;
            length*=grass?.Height ?? 1;
            float width=Range(.0017f,.0046f)*(grass?.Width ?? 1), turn=Range(-.65f,.65f);
            float fold=Range(.32f,.87f), twist=Range(-1.4f,1.4f);
            float droop=dry ? Range(1.1f,1.8f) : Range(.65f,2.08f);
            droop*=grass?.Bend ?? 1;
            Vector3 p=root;
            const int steps=12;
            for(int j=0;j<=steps;j++)
            {
                float t=j/(float)steps;
                float bend=Mathf.Min(2.92f,spread+droop*t*t+.18f*Mathf.Sin(t*4+yaw));
                Vector3 forward=Axis(yaw+turn*t*t);
                Vector3 tangent=Up*Mathf.Cos(bend)+forward*Mathf.Sin(bend);
                if(j>0) p+=tangent*(length/steps);
                if(p.y<.002f && j>1)
                {
                    p.y=.001f+.0008f*Mathf.Sin(10*t+yaw);
                    tangent=forward;
                }
                Vector3 side=Vector3.Cross(Up,forward);
                side=side*Mathf.Cos(t*twist)+Vector3.Cross(tangent,side)*Mathf.Sin(t*twist);
                Vector3 normal=Vector3.Cross(side,tangent);
                float w=width*(1-t*t*t)*(.72f+.33f*Mathf.Sin(t*Mathf.PI));
                Color pigment=Color.Lerp(tint,new Color(.41f,.28f,.082f),Mathf.SmoothStep(0,1,Mathf.InverseLerp(.82f,1,t)));
                for(int k=-1;k<=1;k++)
                {
                    Vector3 q=p+w*(side*k+normal*(k==0?fold*(1-t):0));
                    if(j>1) q.y=Mathf.Max(.0003f,q.y);
                    Point(q,pigment*(.70f+.4f*t+.06f*k),.5f*(k+1),t,3,j>0 && k>-1);
                }
            }
            lod?.Blade(start,vertices.Count,3);
        }

        void Litter(int count)
        {
            if (grass.HasValue) count=Mathf.RoundToInt(grass.Value.Count(count)*(grass.Value.Dry/.18f));
            for(int i=0;i<count;i++)
            {
                lod?.Shoot();
                float a=Range(0,6.283f);
                Ribbon(Axis(a)*(Range(.008f,.073f)*(grass?.Spread ?? 1))-Up*.004f,a,Range(.07f,.265f),
                    Range(1.03f,1.56f),true,new Color(.30f,.19f,.065f)*Range(.56f,1.15f));
            }
        }

        // Branched panicle with unequal bundles, tapered seed envelopes and
        // small free tips. Avoid the full floret tessellation at field scale.
        void SeedStem(Vector3 root, float yaw, float height, Color tint)
        {
            int stalk=vertices.Count;
            height*=grass?.Height ?? 1;
            Vector3 joint=root+Up*(height*.54f)+Axis(yaw)*.023f;
            Vector3 top=root+Up*height+Axis(yaw)*Range(.045f,.16f);
            float radius=reinforced?1.48f:1f;
            Stem(root,joint,.0021f*radius,.0017f*radius,tint);
            Stem(joint,top,.0017f*radius,.0010f*radius,tint);
            lod?.Support(stalk,vertices.Count);
            Ribbon(joint,yaw+.4f,.17f,.64f,false,tint);
            int count=random.Next(6,11);
            for(int i=0;i<count;i++)
            {
                float t=(i+Range(0,.5f))/count;
                float a=yaw+2.4f*i+Range(-.6f,.6f);
                Vector3 basePoint=Vector3.Lerp(top,joint,.43f*(1-t));
                Vector3 end=basePoint+Up*Range(.012f,.031f)+Axis(a)*(.002f+.046f*(1-t)*(1-t));
                int branch=vertices.Count;
                Stem(basePoint,end,.00072f,.00046f,tint);
                lod?.Support(branch,vertices.Count);
                Color husk=Color.Lerp(tint,new Color(.47f,.33f,.12f),Range(.16f,.81f));
                int seeds=random.Next(9,18);
                for(int k=0;k<seeds;k++)
                {
                    float h=k/(float)seeds;
                    Vector3 dir=Axis(k*2.4f+a);
                    Vector3 start=end-Up*(.011f*(1-h))+dir*.001f;
                    Vector3 tip=start+Up*Range(.006f,.012f)+dir*(.004f*(1-h)+.0007f);
                    Vector3 shoulder=Vector3.Lerp(start,tip,.42f);
                    Stem(start,shoulder,.00029f,.00118f,husk,.6f);
                    Stem(shoulder,tip,.00118f,.00007f,husk*1.14f,.6f);
                }
            }
        }

        void GrowCrown()
        {
            float axis=Range(0,6.28f);
            float height=Range(.74f,1.16f);
            int heads=random.Next(2,6);
            int count=grass?.Tillers ?? 54;
            heads=grass?.Heads(heads,count) ?? heads;
            int fans=(count+5)/6;
            for(int j=0;j<fans;j++)
            {
                float a=axis+j*2.4f;
                Vector3 hub=Axis(a)*(.024f*Mathf.Sqrt(j)*(grass?.Spread ?? 1));
                Color tone=Color.Lerp(new Color(.044f,.081f,.021f),new Color(.155f,.195f,.055f),Range(0,1));
                for(int h=j;h<heads;h+=fans)
                {
                    lod?.Shoot();
                    SeedStem(hub,a+2.4f*(h/fans),height*Range(.49f,.69f),tone);
                }
                for(int i=0;i<6 && j*6+i<count;i++)
                {
                    lod?.Shoot();
                    int start=vertices.Count;
                    float yaw=a+Range(-1.5f,1.5f);
                    Vector3 basePoint=hub+Axis(yaw)*(Range(.002f,.031f)*(grass?.Spread ?? 1))-Up*.008f;
                    Vector3 collar=basePoint+Up*(Range(.035f,.102f)*(grass?.Height ?? 1))+Axis(yaw)*.019f;
                    Stem(basePoint,collar,.0021f,.0013f,tone,.69f);
                    lod?.Support(start,vertices.Count,attached:true);
                    for(int k=0;k<4;k++)
                    {
                        float bearing=yaw+k*2.94f+Range(-.53f,.53f);
                        Ribbon(Vector3.Lerp(basePoint,collar,.19f+.26f*k),bearing,
                            Range(.16f,.46f)*height,Range(.17f,1.15f)-k*.05f,false,tone*Range(.63f,1.16f));
                    }
                }
            }
            Litter(47);
            RemoveCollapsedFaces();
        }

        void GrowFromStudy()
        {
            float yaw = Range(0,6.28f);
            int spikes = random.Next(2,5);
            int count = grass?.Count(38) ?? 38;
            spikes = grass?.Heads(spikes,count) ?? spikes;
            for (int i=0;i<count;i++)
            {
                float bearing = yaw+i%6*2.4f+Range(-.33f,.33f);
                lod?.Shoot();
                Vector3 foot = Axis(bearing)*(Range(.009f,.044f)*(grass?.Spread ?? 1))-Up*.018f;
                Vector3 stem = Up*(Range(.074f,.147f)*(grass?.Height ?? 1))+Axis(bearing)*Range(.006f,.038f);
                Color green = Color.Lerp(new Color(.035f,.073f,.021f),new Color(.172f,.232f,.077f),Range(0,1));
                for (int j=0;j<4;j++)
                {
                    bool dry = j<2 && Range(0,1)<.41f*((grass?.Dry ?? .18f)/.18f);
                    float a = bearing+(j%2)*Mathf.PI+Range(-.46f,.46f);
                    FoldedLeaf(foot,foot+stem*(.34f+.22f*j),a,Range(.15f,.425f),
                        dry?Range(.84f,1.54f):Range(.03f,.43f),dry?Range(1.46f,2.61f):Range(.44f,2.21f),
                        dry?new Color(.33f,.217f,.085f)*Range(.57f,1.28f):green*Range(.82f,1.19f));
                }
                if (i<spikes)
                    FloweringShoot(foot,Up*(Range(.47f,.70f)*(grass?.Height ?? 1))+Axis(bearing)*Range(.075f,.164f),bearing);
            }
            if (revised) Litter(32);
            RemoveCollapsedFaces();
        }
    }
}
