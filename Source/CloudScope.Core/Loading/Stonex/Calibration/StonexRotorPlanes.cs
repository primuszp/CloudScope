using OpenTK.Mathematics;
using static CloudScope.Loading.Stonex.StonexRotorCalibration;

namespace CloudScope.Loading.Stonex;

/// <summary>Sub-voxel refinement of the two observable rotor angles using local planar patches.</summary>
internal static class StonexRotorPlanes
{
    private readonly record struct Sample(Vector3d Point, Vector3d YawDerivative, Vector3d TiltDerivative);

    internal static (double Yaw, double Tilt) Refine(List<HeadReturn> points, double yaw, double tilt, CancellationToken token)
    {
        const double rad = Math.PI / 180;
        var samples = new Sample[points.Count];
        var next = new int[points.Count];
        var heads = new Dictionary<(int, int, int), int>();
        double u = yaw * rad, v = tilt * rad;
        for (int iteration = 0; iteration < 8; iteration++)
        {
            token.ThrowIfCancellationRequested();
            double width = iteration < 3 ? .55 : .32;
            // Shift cell boundaries between iterations, so points on a grid plane stay useful.
            double shift = .5 + .21 * (iteration % 3 - 1);
            var (sz, cz) = Math.SinCos(u);
            var (sx, cx) = Math.SinCos(v);
            heads.Clear();
            for (int i = 0; i < points.Count; i++)
            {
                var h = points[i];
                double x = cz*h.Head.X - sz*h.Head.Y, y = sz*h.Head.X + cz*h.Head.Y;
                double ry = cx*y - sx*h.Head.Z, rz = sx*y + cx*h.Head.Z;
                var p = Rotate(h, x, ry, rz);
                samples[i] = new(p, Rotate(h, -y, cx*x, sx*x), Rotate(h, 0, -rz, ry));
                var key = ((int)Math.Floor(p.X/width + shift), (int)Math.Floor(p.Y/width + shift),
                    (int)Math.Floor(p.Z/width + shift));
                next[i] = heads.GetValueOrDefault(key, -1);
                heads[key] = i;
            }

            double a = 0, b = 0, c = 0, d = 0, e = 0;
            int patches = 0;
            foreach (int first in heads.Values)
            {
                int count = 0;
                Vector3d mean = default, du = default, dv = default;
                for (int i = first; i >= 0; i = next[i])
                {
                    count++;
                    mean += samples[i].Point;
                    du += samples[i].YawDerivative;
                    dv += samples[i].TiltDerivative;
                }
                if (count < 10) continue;
                mean /= count;
                du /= count;
                dv /= count;
                double xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
                for (int i = first; i >= 0; i = next[i])
                {
                    var q = samples[i].Point - mean;
                    xx += q.X*q.X; xy += q.X*q.Y; xz += q.X*q.Z;
                    yy += q.Y*q.Y; yz += q.Y*q.Z; zz += q.Z*q.Z;
                }
                double trace = xx + yy + zz;
                double minors = xx*yy + xx*zz + yy*zz - xy*xy - xz*xz - yz*yz;
                if (trace < 1e-6 || minors < .055*trace*trace) continue;
                var n = SurfaceReconstruction.SmallestEigenvector(xx, xy, xz, yy, yz, zz);
                double normalEnergy = n.X*n.X*xx + n.Y*n.Y*yy + n.Z*n.Z*zz +
                    2*(n.X*n.Y*xy + n.X*n.Z*xz + n.Y*n.Z*yz);
                if (normalEnergy > .035*trace) continue;
                patches++;
                for (int i = first; i >= 0; i = next[i])
                {
                    double r = Vector3d.Dot(n, samples[i].Point - mean);
                    double j = Vector3d.Dot(n, samples[i].YawDerivative - du);
                    double k = Vector3d.Dot(n, samples[i].TiltDerivative - dv);
                    double w = 1 / (1 + r*r / (.025*.025));
                    a += w*j*j; b += w*j*k; c += w*k*k;
                    d -= w*j*r; e -= w*k*r;
                }
            }
            double det = a*c - b*b;
            if (patches < 12 || det <= 1e-6*(a+c)*(a+c))
                throw new InvalidDataException("Too few independent planar patches for rotor calibration.");
            u += Math.Clamp((c*d-b*e)/det, -.12*rad, .12*rad);
            v += Math.Clamp((a*e-b*d)/det, -.12*rad, .12*rad);
        }
        return (u/rad, v/rad);

        static Vector3d Rotate(HeadReturn h, double x, double y, double z) =>
            new(h.Cos*x - h.Sin*z, y, h.Sin*x + h.Cos*z);
    }
}
