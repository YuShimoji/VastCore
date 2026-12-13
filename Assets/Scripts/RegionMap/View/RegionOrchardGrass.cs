using System.Collections.Generic;
using UnityEngine;

namespace Vastcore.RegionMap
{
    /// <summary>Orchard grass in metres. Local origin is the crown, not the bounding box centre.</summary>
    public sealed partial class RegionOrchardGrass
    {
        readonly List<Vector3> vertices = new();
        readonly List<Vector3> farPositions = new();
        readonly List<Vector2> uv = new();
        readonly List<Color> pigment = new();
        readonly List<int> indices = new();
        readonly System.Random random;
        readonly bool fine;
        static readonly Vector3 Up = Vector3.up;

        RegionOrchardGrass(uint seed, bool detail)
        {
            random = new System.Random(unchecked((int)seed));
            fine = detail;
        }

        float Range(float low, float high) => Mathf.Lerp(low, high, (float)random.NextDouble());
        static Vector3 Axis(float angle) => new(Mathf.Cos(angle), 0, Mathf.Sin(angle));

        void Point(Vector3 p, Color color, float across, float along, int stride, bool join)
        {
            int i = vertices.Count;
            vertices.Add(p);
            farPositions.Add(p);
            pigment.Add(color);
            uv.Add(new Vector2(across, along));
            if (!join) return;
            indices.Add(i-stride-1); indices.Add(i-1); indices.Add(i);
            indices.Add(i-stride-1); indices.Add(i); indices.Add(i-stride);
        }

        // Elliptical sheath, culm or tapered floret. Wrap the seam without splitting its normal.
        void Stem(Vector3 a, Vector3 b, float radius, float endRadius, Color color, float aspect = 1)
        {
            Vector3 axis = (b-a).normalized;
            Vector3 u = Vector3.Cross(axis, Mathf.Abs(axis.y) > .9f ? Vector3.right : Up).normalized;
            Vector3 v = Vector3.Cross(axis, u) * aspect;
            int sides = fine ? 8 : 4;
            int start = vertices.Count;
            for (int j = 0; j < 2; j++)
            for (int i = 0; i < sides; i++)
            {
                float angle = i * 2 * Mathf.PI / sides;
                Vector3 offset = u * Mathf.Cos(angle) + v * Mathf.Sin(angle);
                Point((j == 0 ? a : b) + offset * (j == 0 ? radius : endRadius),
                    color, -1, j, sides, j > 0 && i > 0);
            }
            int last = vertices.Count - 1;
            indices.Add(start+sides-1); indices.Add(last); indices.Add(start+sides);
            indices.Add(start+sides-1); indices.Add(start+sides); indices.Add(start);
        }

        void Leaf(Vector3 root, Vector3 basePoint, float angle, float length, bool dry, float bend, Color color)
        {
            float width = Range(.0018f,.0046f);
            float twist = Range(-1.9f,1.9f);
            float crease = Range(.34f,.81f);
            float pitch = dry ? Range(.33f,1.41f) : Range(.02f,.33f);
            Vector3 p = basePoint;
            int steps = fine ? 32 : 8;
            int half = fine ? 4 : 1;
            // Unroll a clasping sheath into the folded blade without a cap at the ligule.
            for (int i = -5; i <= steps; i++)
            {
                float t = Mathf.Max(0,(float)i / steps);
                float wrap = Mathf.Clamp01(-i*.2f);
                if (i <= 0) p = Vector3.Lerp(basePoint,root,wrap);
                float arc = pitch + bend * t * (.36f + .64f*t) + .11f*Mathf.Sin(9*t+angle);
                float kink = Mathf.SmoothStep(0,1,Mathf.InverseLerp(crease-.065f,crease+.065f,t));
                arc = Mathf.Min(2.94f,arc + (dry ? .52f : .16f)*kink);
                Vector3 dir = Axis(angle + twist*(.47f*t*t + (dry ? .62f : .12f)*kink));
                Vector3 tangent = Up*Mathf.Cos(arc) + dir*Mathf.Sin(arc);
                if (i > 0) p += tangent * (length/steps);
                if (i>0) p.y = Mathf.Max(.002f+.0015f*Mathf.Sin(angle+18*t),p.y);
                Vector3 side = Quaternion.AngleAxis(57.3f*twist*t, tangent) * Vector3.Cross(Up,dir);
                Vector3 normal = Vector3.Cross(tangent,side);
                float w = width * (dry ? .72f+.16f*Mathf.Sin(34*t+angle) : 1) * (.58f+.42f*Mathf.Min(1,t*6)) * (1-Mathf.Pow(t,3.2f));
                Color c = Color.Lerp(color*.43f,color,Mathf.Sqrt(t));
                c = Color.Lerp(c, new Color(.38f,.245f,.092f), Mathf.SmoothStep(0,1,Mathf.InverseLerp(.77f+.14f*Mathf.Sin(angle),1,t)));
                for (int j = -half; j <= half; j++)
                {
                    float s = (float)j/half;
                    float fold = Mathf.Abs(s)*(.74f-.55f*t);
                    Vector3 blade = w*(side*s + normal*fold);
                    Vector3 sheath = .0021f*(side*Mathf.Sin(2.55f*s) + dir*.68f*Mathf.Cos(2.55f*s));
                    Point(p + Vector3.Lerp(blade,sheath,Mathf.Min(1,wrap*2)),c,s*.5f+.5f,t,2*half+1,i>-5 && j > -half);
                }
            }
        }

        void Glume(Vector3 a, Vector3 b, Color tone)
        {
            Vector3 axis = (b-a).normalized;
            Vector3 side = Vector3.Cross(axis,Vector3.right).normalized;
            Vector3 ridge = Vector3.Cross(axis,side);
            int rows = fine ? 7 : 3;
            int cols = fine ? 6 : 2;
            for (int j=0;j<=rows;j++)
            {
                float t = (float)j/rows;
                float width = .00165f*Mathf.Sin(Mathf.PI*t)*(.99f-.36f*t);
                for (int i=0;i<=cols;i++)
                {
                    float s = 2f*i/cols-1;
                    Vector3 offset = side*s + ridge*(.94f-1.48f*s*s);
                    Point(Vector3.Lerp(a,b,t)+width*offset,tone*(.72f+.55f*t),-1,t,cols+1,j>0 && i>0);
                }
            }
        }

        void Panicle(Vector3 foot, Vector3 top, float angle)
        {
            Color straw = new(.42f,.34f,.105f);
            Stem(foot,top,.00155f,.0004f,straw);
            for (int k=0; k<11; k++)
            {
                float t = (k+Range(0,.62f))/11f;
                Vector3 node = Vector3.Lerp(top-Up*.135f,top,t);
                node = Vector3.Lerp(foot,top,1-(top.y-node.y)/(top.y-foot.y));
                Vector3 dir = Axis(angle + k*2.52f);
                Vector3 tip = node + dir*(.026f*(1-t)*(1-t)+.003f) + Up*Range(.009f,.022f);
                Stem(node,tip,.00055f,.00028f,straw);
                for (int n=0; n<28; n++)
                {
                    Vector3 a = Vector3.Lerp(node,tip,Range(.59f,1));
                    Vector3 b = a+(Up+dir*Range(.1f,1)+Axis(n*2.4f)*.72f).normalized*Range(.005f,.009f);
                    Color husk = Color.Lerp(straw,new Color(.114f,.145f,.047f),Range(0,1));
                    Glume(a,b,husk);
                    if (!fine) continue;
                    for (int j=1; j<=3; j++)
                    {
                        Vector3 start = Vector3.Lerp(a,b,j*.16f);
                        Vector3 end = start+(b-a)*.61f + Axis(j*3.14f+angle+n)*.00155f;
                        Glume(start,end,husk*(.86f+.14f*j));
                        Stem(end,end+(end-start)*.29f,.000105f,.000012f,husk);
                    }
                }
            }
        }

        public static Mesh Build(uint seed, bool detail = true)
        {
            var plant = new RegionOrchardGrass(seed,detail);
            plant.Grow();
            return plant.Bake(seed);
        }

        public static Mesh BuildStudy(uint seed)
        {
            var plant = new RegionOrchardGrass(seed,true);
            plant.GrowFromStudy();
            return plant.Bake(seed);
        }

        Mesh Bake(uint seed)
        {
            var mesh = new Mesh { name = "Dactylis " + seed, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(vertices);
            mesh.SetColors(pigment);
            mesh.SetUVs(0,uv);
            mesh.SetUVs(1,farPositions);
            mesh.SetTriangles(indices,0);
            mesh.RecalculateNormals();
            mesh.bounds = new Bounds(Up*.35f,new Vector3(1.4f,1,1.4f));
            return mesh;
        }

        void Grow()
        {
            float yaw = Range(0,6.28f);
            int count = random.Next(32,48);
            int flowering = random.Next(2,5);
            for (int k=0; k<count; k++)
            {
                // Daughter shoots share the plane of their parent fan.
                float fan = yaw + (k%5)*2.4f;
                float angle = fan + Range(-.64f,.64f);
                float r = Range(.16f,1);
                Vector3 root = Axis(fan)*(.043f*r) + Axis(angle+1.57f)*Range(-.014f,.014f);
                Vector3 collar = root + Up*Range(.048f,.138f) + Axis(angle)*(.043f*r);
                Color green = Color.Lerp(new Color(.039f,.072f,.024f), new Color(.186f,.241f,.064f), Range(0,1));
                if (k < flowering) Stem(root-Up*.019f,collar,.002f,.00155f,green,.48f);
                int leaves = random.Next(3,6);
                for (int i=0;i<leaves;i++)
                {
                    bool dry = i<2 && Range(0,1)<.42f;
                    float a = angle + .49f*Mathf.Sin(yaw-angle) + (i%2)*Mathf.PI + Range(-.32f,.32f);
                    float at = (i+.45f)/leaves;
                    Vector3 joint = Vector3.Lerp(root,collar,at);
                    Color tone = dry ? new Color(.34f,.245f,.123f)*Range(.42f,1.26f) : green*Range(.68f,1.24f);
                    Leaf(root-Up*.015f,joint,a,Range(.18f,.47f)*(1-.18f*r),dry,
                        dry ? Range(1.15f,3.2f) : Range(.32f,2.76f)*(.4f+r*.69f),tone);
                }
                if (k%2 == 0)
                    Leaf(root-Up*.009f,root+Up*.012f,yaw+Range(-1.5f,1.5f),Range(.085f,.235f),
                        true,Range(2.3f,3.7f),new Color(.25f,.161f,.061f)*Range(.42f,1.2f));
                if (k < flowering)
                {
                    Vector3 top = collar + Up*Range(.39f,.57f) + Axis(angle)*Range(.055f,.175f);
                    Leaf(collar,Vector3.Lerp(collar,top,.4f),angle,.156f,false,1.52f,green);
                    Panicle(collar,top,angle);
                }
            }
        }
    }
}
