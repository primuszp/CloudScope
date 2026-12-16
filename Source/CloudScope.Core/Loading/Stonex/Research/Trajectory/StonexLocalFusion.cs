using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

internal sealed record StonexLocalGeometry(double[] Distance, double Step, Vector3d[] Primary, Vector3d[] HalfOffsets);

internal sealed record StonexLocalFit(double Step, Vector2d[] Shares, Vector3d[] Corrections, Vector3d[] Tangents)
{
    public override string ToString() => FormattableString.Invariant(
        $"Local dense shares along {Shares.Min(p => p.X):P1} to {Shares.Max(p => p.X):P1}, across {Shares.Min(p => p.Y):P1} to {Shares.Max(p => p.Y):P1}.");

    public void Write(string file, CancellationToken token)
    {
        using var writer = new StreamWriter(File.Open(file, FileMode.CreateNew, FileAccess.Write));
        writer.WriteLine("distance_m,dense_along,dense_across,local_dx_m,local_dy_m,local_dz_m");
        for (int k = 0; k < Shares.Length; k++)
        {
            token.ThrowIfCancellationRequested();
            var d = Corrections[k];
            writer.WriteLine(FormattableString.Invariant($"{k * Step:R},{Shares[k].X:R},{Shares[k].Y:R},{d.X:R},{d.Y:R},{d.Z:R}"));
        }
    }
}

/// <summary>Estimate deviations from the global mix separately along and across the road.
/// GNSS only selects weights. The correction itself comes from the two odometry tracks.</summary>
internal static class StonexLocalFusion
{
    internal static StonexLocalFit? Estimate(StonexLocalGeometry geometry,
        IReadOnlyList<StonexHorizontalFusion.Window> rows, Vector2d[] residuals, Vector3d east, Vector3d north,
        double share, double scaleDelta, CancellationToken token)
    {
        Vector2d Project(Vector3d p) => new(Vector3d.Dot(p, east), Vector3d.Dot(p, north));
        static Vector2d Across(Vector2d p) => new(-p.Y, p.X);
        const double spatialSigma = 50; // metres
        var (_, step, positions, halfOffsets) = geometry;
        int n = positions.Length;
        var directions = new Vector2d[n];
        Vector2d mean = default;
        for (int k = 0; k < n; k++)
        {
            int l = Math.Max(k - 1, 0), r = Math.Min(k + 1, n - 1);
            directions[k] = Project(positions[r] - positions[l]) / ((r - l) * step);
            mean += Project(halfOffsets[k]);
        }
        mean /= n;
        directions = Smooth(directions, spatialSigma / step, token);
        for (int k = 0; k < n; k++)
            directions[k] = directions[k].Length > .25 ? directions[k].Normalized() : Vector2d.Zero;

        // Remove slow offsets over one three-minute cycle. Use local covariance
        // over half a cycle to regress the GNSS residual on the odometry difference.
        var differences = rows.Select(r => (1 + scaleDelta) * r.Difference).ToArray();
        var trend = Smooth(differences, 6, token);
        var bias = Smooth(residuals, 6, token);
        var numerator = new Vector2d[rows.Count];
        var denominator = new Vector2d[rows.Count];
        for (int j = 0; j < rows.Count; j++)
        {
            Vector2d dir = At(rows[j].Distance, directions);
            Vector2d Components(Vector2d p) => new(Vector2d.Dot(p, dir), Vector2d.Dot(p, Across(dir)));
            var d = Components(differences[j] - trend[j]);
            var e = Components(residuals[j] - bias[j]);
            double w = 1 / Math.Max(1, residuals[j].Length);
            numerator[j] = w * new Vector2d(d.X * e.X, d.Y * e.Y);
            denominator[j] = w * new Vector2d(d.X * d.X, d.Y * d.Y);
        }
        numerator = Smooth(numerator, 3, token);
        denominator = Smooth(denominator, 3, token);
        // Half a metre of isotropic horizontal uncertainty, split over two axes.
        const double prior = .5 * .5 / 2;
        var changes = new Vector2d[rows.Count];
        for (int j = 0; j < rows.Count; j++)
            changes[j] = new(numerator[j].X / (denominator[j].X + prior), numerator[j].Y / (denominator[j].Y + prior));

        // Interpolate by distance so repeated scans at rest get one correction.
        var shares = new Vector2d[n];
        var offsets = new Vector2d[n];
        int left = 0;
        for (int k = 0; k < n; k++)
        {
            double s = k * step;
            while (left + 1 < rows.Count && rows[left + 1].Distance <= s) left++;
            var change = changes[left];
            if (left + 1 < rows.Count && s > rows[left].Distance)
                change = Vector2d.Lerp(changes[left], changes[left + 1],
                    (s - rows[left].Distance) / (rows[left + 1].Distance - rows[left].Distance));
            var dir = directions[k];
            if (dir == Vector2d.Zero) change = default;
            var weight = new Vector2d(Math.Clamp(share + change.X, 0, 1), Math.Clamp(share + change.Y, 0, 1));
            shares[k] = weight;
            var d = 2 * (Project(halfOffsets[k]) - mean);
            offsets[k] = (weight.X - share) * Vector2d.Dot(d, dir) * dir +
                (weight.Y - share) * Vector2d.Dot(d, Across(dir)) * Across(dir);
        }
        offsets = Smooth(offsets, spatialSigma / step, token);
        var result = new Vector3d[n];
        for (int k = 1; k < n; k++)
        {
            var d = offsets[k] - offsets[0];
            result[k] = d.X * east + d.Y * north;
            if (!((result[k] - result[k - 1]).Length < .01 * step)) return null;
        }
        return new(step, shares, result, directions.Select(d => d.X * east + d.Y * north).ToArray());

        Vector2d At(double s, Vector2d[] values)
        {
            double u = Math.Clamp(s / step, 0, n - 1);
            int k = Math.Min((int)u, n - 2);
            return Vector2d.Lerp(values[k], values[k + 1], u - k);
        }
    }

    private static Vector2d[] Smooth(Vector2d[] data, double sigma, CancellationToken token)
    {
        int radius = (int)Math.Round(4 * sigma);
        var weights = Enumerable.Range(0, radius + 1).Select(k => Math.Exp(-.5 * k * k / (sigma * sigma))).ToArray();
        double total = 2 * weights.Sum() - 1;
        var values = new Vector2d[data.Length];
        for (int i = 0; i < data.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            Vector2d sum = data[i];
            for (int j = 1; j <= radius; j++)
                sum += weights[j] * (data[Math.Max(0, i - j)] + data[Math.Min(data.Length - 1, i + j)]);
            values[i] = sum / total;
        }
        return values;
    }
}
