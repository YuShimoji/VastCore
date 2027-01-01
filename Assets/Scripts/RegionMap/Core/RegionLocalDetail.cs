using System;
using System.Globalization;

namespace Vastcore.RegionMap
{
    // Diagnostic only. Select after visibility, admission and species choice.
    public readonly struct RegionLocalDetail
    {
        public static readonly RegionLocalDetail Active = FromArguments(Environment.GetCommandLineArgs());
        public readonly double East, South, Radius;
        public bool Enabled => Radius > 0;

        private RegionLocalDetail(double east, double south, double radius)
        {
            if (!(east >= 0 && east <= 256000 && south >= 0 && south <= 256000 && radius > 0 && radius <= 64))
                throw new ArgumentOutOfRangeException(nameof(radius), "Expected world east,south,radius (0 < radius <= 64 m)");
            East=east; South=south; Radius=radius;
        }

        public static RegionLocalDetail FromArguments(string[] args)
        {
            int i=Array.IndexOf(args,"-localDetail");
            if(i<0) return default;
            if(i+1>=args.Length || i!=Array.LastIndexOf(args,"-localDetail")) throw new ArgumentException("One -localDetail required");
            string[] p=args[i+1].Split(',');
            if(p.Length!=3) throw new FormatException("Expected east,south,radius");
            double Read(int index) => double.Parse(p[index], NumberStyles.Float, CultureInfo.InvariantCulture);
            return new RegionLocalDetail(Read(0),Read(1),Read(2));
        }

        public int Select(double east, double south, int requested)
        {
            double x=east-East,z=south-South;
            return Enabled && x*x+z*z<=Radius*Radius ? 0 : requested;
        }
    }
}
