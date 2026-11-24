using CloudScope.Spatial;
using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

internal readonly record struct StonexPose(Vector3 Position, Quaternion Orientation)
{
    public static StonexPose Identity => new(Vector3.Zero, Quaternion.Identity);
    public Vector3 Transform(Vector3 local) => Position + Vector3.Transform(local, Orientation);
    public StonexPose Then(StonexPose local) => new(Transform(local.Position), (Orientation * local.Orientation).Normalized());
    public StonexPose RelativeTo(StonexPose origin)
    {
        Quaternion inverse = origin.Orientation.Inverted();
        return new(Vector3.Transform(Position - origin.Position, inverse), (inverse * Orientation).Normalized());
    }

    public static StonexPose Interpolate(StonexPose a, StonexPose b, float fraction) =>
        new(Vector3.Lerp(a.Position, b.Position, fraction), Quaternion.Slerp(a.Orientation, b.Orientation, fraction));
}

internal readonly record struct StonexAlignment(StonexPose Pose, float Overlap, float Rms);

internal readonly record struct StonexRotationBound(Quaternion Origin, float Radians)
{
    public Quaternion Apply(Quaternion candidate)
    {
        float dot = Math.Clamp(MathF.Abs(Vector3.Dot(Origin.Xyz, candidate.Xyz) + Origin.W * candidate.W), 0, 1);
        float angle = 2 * MathF.Acos(dot);
        return angle > Radians ? Quaternion.Slerp(Origin, candidate, Radians / angle).Normalized() : candidate;
    }
}

internal static class StonexRegistration
{
    // The translation and the incremental rotation are anchored at the scanner,
    // so a long trajectory never makes the normal equations depend on world origin.
    public static StonexAlignment Align(Vector3[] scan, PointSpatialIndex map, StonexPose initial, float radius,
        CancellationToken cancellation, StonexRotationBound? bound = null)
    {
        StonexPose pose = initial with { Orientation = bound?.Apply(initial.Orientation) ?? initial.Orientation };
        Span<double> equations = stackalloc double[42];
        Span<double> step = stackalloc double[6];
        Span<double> row = stackalloc double[6];
        int matches = 0;
        double squared = 0;
        for (int iteration = 0; iteration < 16; iteration++)
        {
            cancellation.ThrowIfCancellationRequested();
            equations.Clear();
            matches = 0;
            squared = 0;
            foreach (Vector3 point in scan)
            {
                Vector3 p = Vector3.Transform(point, pose.Orientation);
                Vector3 world = p + pose.Position;
                if (!map.TryNearest(world, radius, out Vector3 closest)) continue;

                Vector3 residual = closest - world;
                float distance = residual.Length;
                double weight = 1 / (1 + distance * distance / (radius * radius * 0.16));
                row[0] = 1; row[1] = 0; row[2] = 0; row[3] = 0; row[4] = p.Z; row[5] = -p.Y;
                Accumulate(equations, row, residual.X, weight);
                row[0] = 0; row[1] = 1; row[2] = 0; row[3] = -p.Z; row[4] = 0; row[5] = p.X;
                Accumulate(equations, row, residual.Y, weight);
                row[0] = 0; row[1] = 0; row[2] = 1; row[3] = p.Y; row[4] = -p.X; row[5] = 0;
                Accumulate(equations, row, residual.Z, weight);
                matches++;
                squared += distance * distance;
            }

            if (matches < 20 || !Solve(equations, step)) return new(initial, 0, float.PositiveInfinity);
            Vector3 shift = new((float)step[0], (float)step[1], (float)step[2]);
            Vector3 rotation = new((float)step[3], (float)step[4], (float)step[5]);
            float angle = rotation.Length;
            if (shift.LengthSquared < 1e-8f && angle < 1e-4f) break;
            Quaternion delta = angle > 0 ? Quaternion.FromAxisAngle(rotation / angle, angle) : Quaternion.Identity;
            Quaternion orientation = (delta * pose.Orientation).Normalized();
            pose = new(pose.Position + shift, bound?.Apply(orientation) ?? orientation);
        }
        return new(pose, (float)matches / scan.Length, (float)Math.Sqrt(squared / matches));
    }

    private static void Accumulate(Span<double> equations, ReadOnlySpan<double> row, double residual, double weight)
    {
        for (int i = 0; i < row.Length; i++)
        {
            double value = row[i] * weight;
            for (int j = i; j < row.Length; j++)
                equations[i * 7 + j] += value * row[j];
            equations[i * 7 + 6] += value * residual;
        }
    }

    private static bool Solve(Span<double> equations, Span<double> result)
    {
        for (int i = 0; i < 6; i++)
            for (int j = 0; j < i; j++)
                equations[i * 7 + j] = equations[j * 7 + i];
        for (int col = 0; col < 6; col++)
        {
            int pivot = col;
            for (int row = col + 1; row < 6; row++)
                if (Math.Abs(equations[row * 7 + col]) > Math.Abs(equations[pivot * 7 + col])) pivot = row;
            if (Math.Abs(equations[pivot * 7 + col]) < 1e-8) return false;
            for (int j = col; j < 7; j++)
                (equations[pivot * 7 + j], equations[col * 7 + j]) = (equations[col * 7 + j], equations[pivot * 7 + j]);
            for (int row = col + 1; row < 6; row++)
            {
                double factor = equations[row * 7 + col] / equations[col * 7 + col];
                for (int j = col + 1; j < 7; j++)
                    equations[row * 7 + j] -= factor * equations[col * 7 + j];
            }
        }
        for (int i = 5; i >= 0; i--)
        {
            double value = equations[i * 7 + 6];
            for (int j = i + 1; j < 6; j++)
                value -= equations[i * 7 + j] * result[j];
            result[i] = value / equations[i * 7 + i];
        }
        return true;
    }
}
