using UnityEngine;

namespace Vastcore.RegionMap
{
    public sealed partial class RegionOrchardGrass
    {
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
            int count = random.Next(19,35);
            float depth = .0041f+.00011f*(count-19);
            for (int i=0;i<count;i++)
            {
                float t = (i+Range(0,.75f))/count;
                float theta = 2.39996f*i+Range(-.36f,.36f);
                float width = depth*Mathf.Sqrt(Mathf.Max(0,4*t*(1-t)))*Range(.73f,1.09f);
                Vector3 outward = sideAxis*Mathf.Cos(theta)+back*(.69f*Mathf.Sin(theta)+.32f);
                Vector3 outwards = outward.normalized;
                Vector3 a = Vector3.Lerp(foot,tip,.60f+.40f*t);
                float length = Range(.0054f,.0086f);
                Vector3 b = tip + axis*((t-.48f)*.012f+.46f*length) + outward*width;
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
            Stem(foot,joint,.00185f,.00145f,culm);
            Stem(joint,head,.00145f,.0003f,culm);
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
                Stem(a,b,.00042f,.00019f,culm);
                Raceme(a,b,angle,Color.Lerp(culm,new Color(.45f,.36f,.13f),Range(.18f,.86f)));
            }
            Raceme(head-Up*.025f,head,yaw,culm);
        }

        void FoldedLeaf(Vector3 foot, Vector3 node, float yaw, float length, float angle, float drop, Color tone)
        {
            float breadth = Range(.0016f,.00372f);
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
                    Point(q,c*(.89f+.14f*t),k/8f,.12f+.88f*t,cols,k>0);
                }
            }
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
                Vector3 outer = rim + Up*height - outward*(.0014f*curl[k]*t*t)
                    - right*(t*t*breadth*.27f*s);
                Point(outer,Color.Lerp(tone,new Color(.51f,.46f,.25f),t),-2,t,cols,row>0 && k>0);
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

        void GrowFromStudy()
        {
            float yaw = Range(0,6.28f);
            int spikes = random.Next(2,5);
            for (int i=0;i<38;i++)
            {
                float bearing = yaw+i%6*2.4f+Range(-.33f,.33f);
                Vector3 foot = Axis(bearing)*Range(.009f,.044f)-Up*.018f;
                Vector3 stem = Up*Range(.074f,.147f)+Axis(bearing)*Range(.006f,.038f);
                Color green = Color.Lerp(new Color(.035f,.073f,.021f),new Color(.172f,.232f,.077f),Range(0,1));
                for (int j=0;j<4;j++)
                {
                    bool dry = j<2 && Range(0,1)<.41f;
                    float a = bearing+(j%2)*Mathf.PI+Range(-.46f,.46f);
                    FoldedLeaf(foot,foot+stem*(.34f+.22f*j),a,Range(.15f,.425f),
                        dry?Range(.84f,1.54f):Range(.03f,.43f),dry?Range(1.46f,2.61f):Range(.44f,2.21f),
                        dry?new Color(.33f,.217f,.085f)*Range(.57f,1.28f):green*Range(.82f,1.19f));
                }
                if (i<spikes)
                    FloweringShoot(foot,Up*Range(.47f,.70f)+Axis(bearing)*Range(.075f,.164f),bearing);
            }
            RemoveCollapsedFaces();
        }
    }
}
