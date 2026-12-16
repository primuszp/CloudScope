using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

internal readonly record struct StonexCourseFix(double Time, double Speed, double Bearing)
{
    public Vector2d? EastNorth { get; init; }
}
internal readonly record struct StonexCourseFit(double Rate, int TrainingBins, int ValidationBins, int SupportingFolds);

/// <summary>Estimate a constant moving-time yaw drift from straight, moving GNSS observations.</summary>
internal static class StonexGnssCourse
{
    private const double MinSpeed = 2; // m/s
    private const double MaxTurnRate = 3 * Math.PI / 180; // rad/s
    private const int BinSeconds = 30;
    private readonly record struct Observation(int Bin, double Time, double Offset);

    internal static StonexCourseFix[] ReadFixes(string survey, CancellationToken token)
    {
        string? path = Directory.EnumerateFiles(survey, "*_Rtk.dfnav").SingleOrDefault();
        if (path == null) return [];
        var fixes = new SortedDictionary<double, StonexCourseFix>();
        (Vector3d Origin, Vector3d East, Vector3d North)? frame = null;
        var rmc = new Regex(@"\$([A-Z]{2}RMC,[^$*\r\n]{1,128})\*([0-9A-Fa-f]{2})");
        foreach (string line in File.ReadLines(path, Encoding.Latin1))
        {
            token.ThrowIfCancellationRequested();
            foreach (Match match in rmc.Matches(line))
            {
                string payload = match.Groups[1].Value;
                int checksum = 0;
                foreach (char c in payload) checksum ^= c;
                if (checksum != Convert.ToInt32(match.Groups[2].Value, 16)) continue;
                var f = payload.Split(',');
                if (f.Length < 10 || f[2] != "A" || f[1].Length < 6 ||
                    !DateTimeOffset.TryParseExact(f[9] + f[1][..6], "ddMMyyHHmmss", CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal, out var stamp) ||
                    !TryNumber(f[7], out double knots) || knots < 0 ||
                    !TryNumber(f[8], out double degrees) || degrees < 0 || degrees > 360) continue;
                double fraction = 0;
                if (f[1].Length > 6 && (f[1][6] != '.' || !TryNumber(f[1][6..], out fraction))) continue;
                double time = stamp.ToUnixTimeSeconds() + fraction;
                fixes[time] = new(time, knots * (1852d / 3600), degrees * Math.PI / 180)
                {
                    EastNorth = LocalPosition(f)
                };
            }
        }
        return fixes.Values.ToArray();

        static bool TryNumber(string s, out double value) =>
            double.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

        // Project WGS84 positions onto a common tangent plane. A missing position must not
        // invalidate an otherwise usable RMC course in the existing heading-only modes.
        Vector2d? LocalPosition(string[] fields)
        {
            if (fields[4] is not ("N" or "S") || fields[6] is not ("E" or "W") ||
                !TryNumber(fields[3], out double lat) || !TryNumber(fields[5], out double lon) ||
                lat > 9000 || lon > 18000 || lat % 100 >= 60 || lon % 100 >= 60) return null;
            static double Radians(double dm) => (Math.Floor(dm / 100) + dm % 100 / 60) * Math.PI / 180;
            var (sl, cl) = Math.SinCos(Radians(lat) * (fields[4] == "S" ? -1 : 1));
            var (so, co) = Math.SinCos(Radians(lon) * (fields[6] == "W" ? -1 : 1));
            const double e2 = .0066943799901413165;
            double radius = 6378137 / Math.Sqrt(1 - e2 * sl * sl);
            Vector3d point = radius * new Vector3d(cl * co, cl * so, (1 - e2) * sl);
            frame ??= (point, new(-so, co, 0), new(-sl * co, -sl * so, cl));
            var (origin, east, north) = frame.Value;
            return new(Vector3d.Dot(point - origin, east), Vector3d.Dot(point - origin, north));
        }
    }

    internal static StonexCourseFit Refine(StonexPose[] poses, double[] times,
        IReadOnlyList<StonexStationaryBlock> blocks, IReadOnlyList<StonexCourseFix> fixes, CancellationToken token)
    {
        if (poses.Length != times.Length) throw new ArgumentException("Expected one time per pose.");
        if (poses.Length < 2 || fixes.Count < 3 || FirstStopUp(poses, times, blocks) is not { } up) return default;
        Vector3d east = (Math.Abs(up.Y) < .9 ? Vector3d.Cross(Vector3d.UnitY, up) : Vector3d.Cross(up, Vector3d.UnitX)).Normalized();
        Vector3d north = Vector3d.Cross(up, east);
        var active = new double[times.Length];
        for (int i = 1; i < times.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var p = poses[i - 1];
            bool held = poses[i].Position == p.Position && (poses[i].Orientation == p.Orientation ||
                poses[i].Orientation == new Quaternion(-p.Orientation.Xyz, -p.Orientation.W));
            active[i] = active[i - 1] + (held ? 0 : times[i] - times[i - 1]);
        }
        var course = new List<Observation>();
        for (int i = 1; i < fixes.Count - 1; i++)
        {
            token.ThrowIfCancellationRequested();
            var fix = fixes[i];
            if (fixes[i - 1].Time < times[0] + 1 || fixes[i + 1].Time > times[^1] - 1 ||
                !Steady(fixes[i - 1], fix) || !Steady(fix, fixes[i + 1])) continue;
            Vector3d delta = At(fix.Time + 1) - At(fix.Time - 1);
            double x = Vector3d.Dot(delta, east), y = Vector3d.Dot(delta, north);
            if (x * x + y * y < 4 * MinSpeed * MinSpeed) continue;
            course.Add(new((int)((fix.Time - times[0]) / BinSeconds), fix.Time,
                Wrap(Math.Atan2(y, x) - (Math.PI / 2 - fix.Bearing))));
        }
        var training = new List<Observation>();
        var validation = new List<Observation>();
        double split = (times[0] + times[^1]) / 2;
        foreach (var group in course.GroupBy(o => o.Bin))
        {
            var rows = group.ToArray();
            if (rows.Length < 3) continue;
            double t = Median(rows.Select(o => o.Time));
            var (i, f) = Interval(times, t);
            double centre = CircularCentre(rows);
            var observation = new Observation(group.Key, active[i] + f * (active[i + 1] - active[i]),
                Wrap(centre + Median(rows.Select(o => Wrap(o.Offset - centre)))));
            double start = times[0] + BinSeconds * group.Key;
            if (start + BinSeconds + 2 <= split) training.Add(observation);
            if (start - 2 >= split) validation.Add(observation);
        }
        var (rate, support) = ValidatedRate(training, validation, token);
        if (rate != 0) Reproject(poses, up, i => -rate * active[i], token);
        return new(rate, training.Count, validation.Count, support);

        Vector3d At(double t)
        {
            var (i, f) = Interval(times, t);
            return Vector3d.Lerp((Vector3d)poses[i].Position, (Vector3d)poses[i + 1].Position, f);
        }
    }

    private static (double Rate, int Support) ValidatedRate(List<Observation> training, List<Observation> validation,
        CancellationToken token)
    {
        if (training.Count < 3 || validation.Count < 3) return default;
        double rate = FitIfBetter(training, validation, token);
        if (rate == 0) return default;
        // A short cluster of biased GNSS fixes should not determine the drift sign.
        // Drop one contiguous third of the training bins and score on the same later interval.
        int support = 0;
        for (int fold = 0; fold < 3; fold++)
        {
            int first = (fold * training.Count + 2) / 3, end = ((fold + 1) * training.Count + 2) / 3;
            var reduced = training.Take(first).Concat(training.Skip(end)).ToList();
            if (reduced.Count >= 3 && Math.Sign(FitIfBetter(reduced, validation, token)) == Math.Sign(rate)) support++;
        }
        if (support < 2) return (0, support);
        // Once the later interval confirms the drift, include its longer time baseline in the estimate.
        var all = training.Concat(validation).ToArray();
        double refit = FitSlope(all, CircularCentre(all), token);
        return (Math.Sign(refit) == Math.Sign(rate) ? refit : 0, support);
    }

    private static double FitIfBetter(List<Observation> training, List<Observation> validation, CancellationToken token)
    {
        double centre = CircularCentre(training);
        double rate = FitSlope(training, centre, token);
        if (rate == 0) return 0;
        double offset = Median(training.Select(o => Wrap(o.Offset - centre) - rate * o.Time));
        double constant = Median(training.Select(o => Wrap(o.Offset - centre)));
        double driftError = Median(validation.Select(o => Math.Abs(Wrap(o.Offset - centre - offset - rate * o.Time))));
        double fixedError = Median(validation.Select(o => Math.Abs(Wrap(o.Offset - centre - constant))));
        return driftError < fixedError ? rate : 0;
    }

    private static double FitSlope(IEnumerable<Observation> observations, double centre, CancellationToken token)
    {
        var rows = observations.Select(o => o with { Offset = Wrap(o.Offset - centre) }).ToArray();
        // Bound pairwise Theil-Sen work on long recordings while preserving both ends.
        var knots = rows.Length <= 128 ? rows : Enumerable.Range(0, 128).Select(i => rows[(int)((long)i * (rows.Length - 1) / 127)]).ToArray();
        var slopes = new List<double>();
        for (int i = 0; i < knots.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            for (int j = 0; j < i; j++)
                if (knots[i].Time > knots[j].Time)
                    slopes.Add((knots[i].Offset - knots[j].Offset) / (knots[i].Time - knots[j].Time));
        }
        return slopes.Count == 0 ? 0 : Median(slopes);
    }

    internal static void Reproject(StonexPose[] poses, Vector3d up, Func<int, double> yaw, CancellationToken token)
    {
        var previous = poses[0];
        var position = (Vector3d)previous.Position;
        Quaterniond previousQ = ToDouble(previous.Orientation), previousCorrected = previousQ;
        for (int i = 1; i < poses.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var original = poses[i];
            Quaterniond q = ToDouble(original.Orientation);
            Quaterniond corrected = (Quaterniond.FromAxisAngle(up, yaw(i)) * q).Normalized();
            var mid = Quaterniond.Slerp(previousQ, q, .5);
            var newMid = Quaterniond.Slerp(previousCorrected, corrected, .5);
            position += Vector3d.Transform((Vector3d)original.Position - (Vector3d)previous.Position, newMid * mid.Inverted());
            poses[i] = new((Vector3)position, new Quaternion((Vector3)corrected.Xyz, (float)corrected.W));
            previous = original;
            previousQ = q;
            previousCorrected = corrected;
        }
    }

    // Large gaps leave the gyro bias and the local vertical poorly constrained.
    internal static bool HasStopCoverage(double[] times, IReadOnlyList<StonexStationaryBlock> blocks)
    {
        double previous = times[0], gap = 0;
        foreach (var block in blocks)
        {
            if (block.End < times[0] || block.Start > times[^1]) continue;
            gap = Math.Max(gap, block.Start - previous);
            previous = block.End;
        }
        return Math.Max(gap, times[^1] - previous) <= (times[^1] - times[0]) / 2;
    }

    internal static Vector3d? FirstStopUp(StonexPose[] poses, double[] times, IReadOnlyList<StonexStationaryBlock> blocks)
    {
        for (int i = 0; i < blocks.Count;)
        {
            double start = blocks[i].Start, end;
            Vector3d force = default;
            do
            {
                var block = blocks[i++];
                end = block.End;
                if (block.Acceleration.LengthSquared > 0)
                    force += ((Vector3d)block.Acceleration).Normalized() * (end - block.Start);
            } while (i < blocks.Count && blocks[i].Start - end <= .0001);
            double epoch = (start + end) / 2;
            if (epoch < times[0] || epoch > times[^1] || force.LengthSquared < 1e-12) continue;
            var (k, f) = Interval(times, epoch);
            var q = Quaterniond.Slerp(ToDouble(poses[k].Orientation), ToDouble(poses[k + 1].Orientation), f);
            return Vector3d.Transform(force.Normalized(), q).Normalized();
        }
        return null;
    }

    internal static (int Index, double Fraction) Interval(double[] times, double t)
    {
        int right = Array.BinarySearch(times, t);
        right = Math.Clamp(right < 0 ? ~right : right, 1, times.Length - 1);
        return (right - 1, (t - times[right - 1]) / (times[right] - times[right - 1]));
    }

    private static bool Steady(StonexCourseFix a, StonexCourseFix b) =>
        b.Time > a.Time && b.Time - a.Time <= 2 && a.Speed >= MinSpeed && b.Speed >= MinSpeed &&
        Math.Abs(Wrap(b.Bearing - a.Bearing)) <= MaxTurnRate * (b.Time - a.Time);
    private static double Wrap(double angle) => Math.IEEERemainder(angle, 2 * Math.PI);
    private static double CircularCentre(IEnumerable<Observation> rows) =>
        Math.Atan2(rows.Sum(o => Math.Sin(o.Offset)), rows.Sum(o => Math.Cos(o.Offset)));
    private static Quaterniond ToDouble(Quaternion q) => new Quaterniond((Vector3d)q.Xyz, q.W).Normalized();
    internal static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        return (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
    }
}
