using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

internal readonly record struct StonexHybridFit(string? Rejection, double HeightRms = 0, double MaxTiltDegrees = 0)
{
    public StonexHybridWeights? Weights { get; init; }
    public override string ToString() => Rejection != null ? $"Hybrid kept AdaptiveGnss ({Rejection})." :
        FormattableString.Invariant($"Hybrid registration: RMS height correction {HeightRms:F3} m, peak tilt correction {MaxTiltDegrees:F3} deg.") +
        (Weights is { } w ? FormattableString.Invariant($" Mean plane weights: height {w.Height.Average():P1}, tilt {w.Tilt.Average():P1}.") : "");
}

/// <summary>Fuse synchronous AdaptiveGnss and two-stage VehicleTurnPlane solutions before
/// rendering the map. Only vertical displacements and swing (no twist about gravity) are transferred.</summary>
internal static class StonexHybridRegistration
{
    internal static StonexHybridFit Refine(StonexPose[] adaptive, StonexPose[] planes, double[] times,
        IReadOnlyList<StonexStationaryBlock> blocks, CancellationToken token, double[]? support = null)
    {
        if (adaptive.Length != planes.Length || adaptive.Length != times.Length || times.Length < 2)
            throw new ArgumentException("Expected simultaneous point and plane poses.");
        token.ThrowIfCancellationRequested();
        for (int i = 1; i < times.Length; i++)
            if (!(times[i] > times[i - 1])) throw new ArgumentException("Scan times must increase.");
        if (!StonexGnssCourse.HasStopCoverage(times, blocks)) return new("insufficient stop coverage");

        // The two local maps have arbitrary initial attitudes. Project each stop's measured
        // vertical through its own pose, then remove the remaining constant relative tilt.
        Vector3d up = default, planeUp = default;
        foreach (var b in blocks)
        {
            if (b.Acceleration.LengthSquared == 0) continue;
            var acceleration = ((Vector3d)b.Acceleration).Normalized();
            var first = Array.BinarySearch(times, b.Start);
            for (int i = first < 0 ? ~first : first; i < times.Length && times[i] <= b.End; i++)
            {
                up += Vector3d.Transform(acceleration, Rotation(adaptive[i]));
                planeUp += Vector3d.Transform(acceleration, Rotation(planes[i]));
            }
        }
        if (up.Length < 1e-6 || planeUp.Length < 1e-6) return new("no shared vertical");
        up.Normalize();
        planeUp.Normalize();
        var east = Vector3d.Cross(Math.Abs(planeUp.Y) < .9 ? Vector3d.UnitY : Vector3d.UnitX, planeUp).Normalized();
        var north = Vector3d.Cross(planeUp, east);
        Vector3d centre = default, planeCentre = default;
        for (int i = 0; i < times.Length; i++)
        {
            centre += (Vector3d)adaptive[i].Position;
            planeCentre += (Vector3d)planes[i].Position;
        }
        centre /= times.Length;
        planeCentre /= times.Length;
        double xx = 0, xy = 0, yy = 0, xz = 0, yz = 0;
        for (int i = 0; i < times.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            Vector3d p = (Vector3d)planes[i].Position - planeCentre;
            double x = Vector3d.Dot(p, east), y = Vector3d.Dot(p, north);
            double z = Vector3d.Dot(p, planeUp) - Vector3d.Dot((Vector3d)adaptive[i].Position - centre, up);
            xx += x * x; xy += x * y; yy += y * y; xz += x * z; yz += y * z;
        }
        // A straight track cannot determine a cross-track tilt. Leave the input intact.
        double det = xx * yy - xy * xy;
        if (det <= 1e-4 * (xx + yy) * (xx + yy)) return new("weak horizontal geometry");
        double sx = (yy * xz - xy * yz) / det, sy = (xx * yz - xy * xz) / det;
        if (sx * sx + sy * sy > .05 * .05) return new("inconsistent vertical frames");
        planeUp = (planeUp - sx * east - sy * north).Normalized();

        var weights = support == null ? null :
            StonexHybridWeights.Estimate(adaptive, planes, times, blocks, up, planeUp, support, token);
        if (weights != null && !weights.Height.Any(w => w > 0)) return new("no supported plane intervals");
        // Remove the arbitrary difference of map origins before applying a variable weight.
        // Subtract the weighted initial offset so the first position is unchanged.
        double centreOffset = Vector3d.Dot(planeCentre - (Vector3d)planes[0].Position, planeUp)
            - Vector3d.Dot(centre - (Vector3d)adaptive[0].Position, up);
        var corrected = new StonexPose[times.Length];
        double sumSquared = 0, maxTilt = 0, previousHeight = 0;
        for (int i = 0; i < times.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            Vector3d position = (Vector3d)adaptive[i].Position;
            var delta = (Vector3d)planes[i].Position - (Vector3d)planes[0].Position;
            double difference = Vector3d.Dot(delta, planeUp) - Vector3d.Dot(position - (Vector3d)adaptive[0].Position, up);
            double height = weights == null ? .5 * difference :
                weights.Height[i] * (difference - centreOffset) + weights.Height[0] * centreOffset;
            if (!double.IsFinite(height) || Math.Abs(height - previousHeight) > StonexSlam.VoxelSize / 2)
                return new("discontinuous height correction");
            previousHeight = height;
            var q = Rotation(adaptive[i]);
            var measured = Vector3d.Transform(planeUp, q * Rotation(planes[i]).Inverted());
            var axis = Vector3d.Cross(measured, up);
            double tilt = (weights?.Tilt[i] ?? .5) * Math.Atan2(axis.Length, Vector3d.Dot(measured, up));
            if (!double.IsFinite(tilt) || tilt > .05) return new("inconsistent inclinations");
            if (tilt > 1e-12) q = (Quaterniond.FromAxisAngle(axis.Normalized(), tilt) * q).Normalized();
            corrected[i] = new((Vector3)(position + height * up), new Quaternion((Vector3)q.Xyz, (float)q.W).Normalized());
            sumSquared += height * height;
            maxTilt = Math.Max(maxTilt, tilt);
        }
        corrected.CopyTo(adaptive, 0);
        return new(null, Math.Sqrt(sumSquared / times.Length), maxTilt * 180 / Math.PI) { Weights = weights };
    }

    private static Quaterniond Rotation(StonexPose pose) =>
        new Quaterniond((Vector3d)pose.Orientation.Xyz, pose.Orientation.W).Normalized();
}
