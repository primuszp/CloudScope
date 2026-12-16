using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

internal static partial class StonexRigCalibration
{
    internal readonly record struct Rig(Quaterniond Rotation, Vector3d Arm, double Shift);
    private readonly record struct Sample(Vector3d World, Vector3d Head, Vector3d Rotated, Quaterniond Turn,
        Vector3d Speed, double Time);

    // Per-strip nuisance parameters: chord velocity, gravity (including nearly constant accelerometer
    // bias). Shared parameters: IMU-to-local rotation, IMU-to-laser vector in local axes, clock shift.
    private const int Local = 6, Total = 13;
    private sealed class Equations
    {
        internal readonly double[,] H = new double[Total, Total + 1];
        internal int Patches;
        internal double Error, Weight;

        internal void Add(ReadOnlySpan<double> row, double weight)
        {
            for (int i = 0; i < Total; i++)
            {
                double w = row[i] * weight;
                for (int j = i; j <= Total; j++) H[i,j] += w * row[j];
            }
            Weight += weight;
            Error += weight * row[Total] * row[Total];
        }

        // Symmetric elimination stores the local conditional solution in the first six rows.
        internal bool Reduce(int start, int end)
        {
            for (int i = start; i < end; i++)
            {
                double d = H[i,i];
                if (!(d > 1e-10)) return false;
                for (int k = i+1; k <= Total; k++) H[i,k] /= d;
                for (int j = i+1; j < Total; j++)
                for (int k = j; k <= Total; k++) H[j,k] -= H[i,j] * d * H[i,k];
            }
            return true;
        }

        internal void Back(double[] x, int start, int end)
        {
            for (int i = end-1; i >= start; i--)
            {
                x[i] = H[i,Total];
                for (int j = i+1; j < Total; j++) x[i] -= H[i,j] * x[j];
            }
        }
    }

    private static Sample[] Project(Strip strip, Rig rig)
    {
        var samples = new Sample[strip.Hits.Length];
        var q = rig.Rotation;
        var inv = q.Inverted();
        var a = strip.At(rig.Shift);
        var b = strip.At(Duration + rig.Shift);
        var chord = (b.Position - a.Position) / Duration;
        var chordRate = (b.Velocity - a.Velocity) / Duration;
        for (int i = 0; i < samples.Length; i++)
        {
            var (t, point) = strip.Hits[i];
            var knot = strip.At(t + rig.Shift);
            var turn = q * knot.Rotation * inv;
            var head = point + rig.Arm;
            var rotated = Vector3d.Transform(head, turn) + Vector3d.Transform(knot.Position - a.Position - t * chord, q);
            var world = rotated - rig.Arm + t * strip.Velocity + (.5 * t * (t - Duration)) * strip.Gravity;
            var speed = Vector3d.Transform(Vector3d.Cross(Vector3d.Transform(knot.Rate, q), head), turn)
                + Vector3d.Transform(knot.Velocity - a.Velocity - t * chordRate, q);
            samples[i] = new(world, head, rotated, turn, speed, t);
        }
        return samples;
    }

    private static Equations Accumulate(Strip strip, Rig rig, int iteration)
    {
        var result = new Equations();
        var points = Project(strip, rig);
        double width = iteration < 3 ? .85 : .55;
        double shift = .5 + .21 * (iteration % 3 - 1);
        var heads = new Dictionary<(int,int,int),int>();
        int[] next = new int[points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            var p = points[i].World;
            var key = ((int)Math.Floor(p.X/width+shift),(int)Math.Floor(p.Y/width+shift),(int)Math.Floor(p.Z/width+shift));
            next[i] = heads.GetValueOrDefault(key,-1);
            heads[key] = i;
        }
        Span<double> mean = stackalloc double[Total+1];
        Span<double> row = stackalloc double[Total+1];
        foreach (int first in heads.Values)
        {
            int count = 0;
            Vector3d centre = default;
            double lo = Duration, hi = 0;
            for (int i = first; i >= 0; i = next[i])
            {
                count++;
                centre += points[i].World;
                lo = Math.Min(lo, points[i].Time);
                hi = Math.Max(hi, points[i].Time);
            }
            if (count < 12 || hi-lo < .06) continue;
            centre /= count;
            double xx=0, xy=0, xz=0, yy=0, yz=0, zz=0;
            for (int i = first; i >= 0; i = next[i])
            {
                var p = points[i].World - centre;
                xx += p.X*p.X; xy += p.X*p.Y; xz += p.X*p.Z;
                yy += p.Y*p.Y; yz += p.Y*p.Z; zz += p.Z*p.Z;
            }
            double trace = xx+yy+zz;
            if (trace < 1e-6 || xx*yy+xx*zz+yy*zz-xy*xy-xz*xz-yz*yz < .045*trace*trace) continue;
            Vector3d n = SurfaceReconstruction.SmallestEigenvector(xx,xy,xz,yy,yz,zz);
            double energy = n.X*n.X*xx+n.Y*n.Y*yy+n.Z*n.Z*zz+2*(n.X*n.Y*xy+n.X*n.Z*xz+n.Y*n.Z*yz);
            if (energy > .025*trace || energy > .0025*count) continue;
            double weight = 1 / (1 + energy / (.0004 * count));
            mean.Clear();
            double sum = 0;
            // Online centred normal equations eliminate the unknown plane intercept.
            for (int i = first; i >= 0; i = next[i])
            {
                ref readonly var s = ref points[i];
                double residual = Vector3d.Dot(n, centre - s.World);
                double w = weight / (1 + residual*residual / .0009);
                double t = s.Time;
                var m = Vector3d.Transform(n, s.Turn.Inverted());
                Set(row, 0, t * n);
                Set(row, 3, (.5*t*(t-Duration)) * n);
                Set(row, 6, Vector3d.Cross(s.Rotated, n) - Vector3d.Cross(s.Head, m));
                Set(row, 9, m - n);
                row[12] = Vector3d.Dot(n, s.Speed);
                row[13] = residual;
                for (int j = 0; j <= Total; j++)
                {
                    row[j] -= mean[j];
                    mean[j] += row[j] * (w / (sum + w));
                }
                if (sum > 0) result.Add(row, w * sum / (sum+w));
                sum += w;
            }
            result.Patches++;
        }
        return result;

        static void Set(Span<double> row, int i, Vector3d d)
        {
            row[i] = d.X;
            row[i+1] = d.Y;
            row[i+2] = d.Z;
        }
    }
}
