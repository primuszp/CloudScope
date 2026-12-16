using OpenTK.Mathematics;
using static CloudScope.Loading.Stonex.StonexSubmaps;

namespace CloudScope.Loading.Stonex;

/// <summary>Coarsest level for short routes that cannot support the long GNSS chord fit.
/// Estimate one horizontal dilation from plane separations, with independent validation.</summary>
internal static class StonexHorizontalScale
{
    internal readonly record struct Fit(double Delta, double All, double Medium, double Long,
        double LossGain, double LongGain, double MeanDelta = 0)
    {
        public override string ToString() => FormattableString.Invariant(
            $"Scale estimates {All * 1e6:F0}/{Medium * 1e6:F0}/{Long * 1e6:F0} ppm, validation gains {LossGain * 100:F2}%/{LongGain * 100:F2}%, limit {Delta * 1e6:F0} ppm, mean applied {MeanDelta * 1e6:F0} ppm.");
    }

    private const double MaxChange = .001;
    private const double MinGain = .005;
    private const double Noise2 = .025 * .025;

    internal static Fit Estimate(StonexSubmaps maps, Vector3d up, CancellationToken token,
        out Vector3d[]? offsets)
    {
        offsets = null;
        var derivative = new double[maps.Matches.Count];
        for (int i = 0; i < derivative.Length; i++)
            derivative[i] = Derivative(maps, maps.Matches[i], up);

        double all = Solve(2), medium = Solve(6), far = Solve(LongBaseline);
        double change = Math.Clamp(new[] { all, medium, far }.Order().ElementAt(1), -MaxChange, MaxChange);
        if (!(all * change > 0 && medium * change > 0 && far * change > 0))
            return new(0, all, medium, far, 0, 0);

        // A global trend need not apply after a bend. Attenuate it in regions
        // where training planes agree less well after the proposed correction.
        var profile = LocalOffsets(maps, derivative, up, change, token, out double mean);
        double gain = Validate(2), longGain = Validate(LongBaseline);
        if (gain < MinGain || longGain < MinGain) return new(0, all, medium, far, gain, longGain);
        offsets = profile;
        return new(change, all, medium, far, gain, longGain, mean);

        double Solve(double minimum)
        {
            double scale = 0;
            for (int pass = 0; pass < 6; pass++)
            {
                token.ThrowIfCancellationRequested();
                double numerator = 0, denominator = 0;
                for (int i = 0; i < derivative.Length; i++)
                {
                    var m = maps.Matches[i];
                    double span = m.To - m.From;
                    if (m.Holdout || span < minimum) continue;
                    double d = derivative[i], r = m.Error + scale * d;
                    double weight = m.SupportWeight * span / (Noise2 + m.FitVariance + r * r);
                    numerator -= weight * d * m.Error;
                    denominator += weight * d * d;
                }
                if (!(denominator > 1e-8)) return 0;
                scale = numerator / denominator;
            }
            return scale;
        }

        double Validate(double minimum)
        {
            int count = 0;
            double loss0 = 0, loss1 = 0, sum0 = 0, sum1 = 0;
            for (int i = 0; i < derivative.Length; i++)
            {
                var m = maps.Matches[i];
                if (!m.Holdout || m.To - m.From < minimum) continue;
                double r = m.Error + Project(maps, m, profile);
                sum0 += m.Error * m.Error;
                sum1 += r * r;
                loss0 += Math.Log(1 + m.Error * m.Error / (Noise2 + m.Variance));
                loss1 += Math.Log(1 + r * r / (Noise2 + m.Variance));
                count++;
            }
            return count >= maps.Centres.Length && sum1 < sum0 && loss0 > 0 ? 1 - loss1 / loss0 : 0;
        }
    }

    private static Vector3d[] LocalOffsets(StonexSubmaps maps, double[] derivative, Vector3d up,
        double change, CancellationToken token, out double mean)
    {
        int n = maps.Centres.Length;
        var before = new double[n - 1];
        var after = new double[n - 1];
        for (int i = 0; i < derivative.Length; i++)
        {
            var m = maps.Matches[i];
            if (m.Holdout) continue;
            int k = Math.Clamp((int)(.5 * (m.From + m.To) / maps.Step), 0, n - 2);
            double r = m.Error + change * derivative[i];
            before[k] += Math.Log(1 + m.Error * m.Error / (Noise2 + m.Variance));
            after[k] += Math.Log(1 + r * r / (Noise2 + m.Variance));
        }
        var offsets = new Vector3d[n];
        double sum = 0;
        for (int i = 0; i < n - 1; i++)
        {
            token.ThrowIfCancellationRequested();
            double a = 0, b = 0;
            for (int j = 0; j < n - 1; j++)
            {
                double d = (i - j) * maps.Step / DirectionSigma;
                double w = Math.Exp(-.5 * d * d);
                a += w * before[j];
                b += w * after[j];
            }
            double local = a > 0 ? change * Math.Clamp((1 - b / a) / MinGain, 0, 1) : 0;
            var step = maps.Centres[i + 1] - maps.Centres[i];
            offsets[i + 1] = offsets[i] + local * (step - Vector3d.Dot(step, up) * up);
            sum += local;
        }
        mean = sum / (n - 1);
        return offsets;
    }

    internal static Vector3d At(StonexSubmaps maps, Vector3d[] values, double distance)
    {
        double u = distance / maps.Step;
        int k = Math.Clamp((int)u, 0, values.Length - 2);
        return Vector3d.Lerp(values[k], values[k + 1], u - k);
    }

    internal static double Project(StonexSubmaps maps, Match m, Vector3d[] offsets) =>
        Vector3d.Dot(At(maps, offsets, m.To) - At(maps, offsets, m.From), m.Normal);

    private static double Derivative(StonexSubmaps maps, Match m, Vector3d up)
    {
        var span = At(maps, maps.Centres, m.To) - At(maps, maps.Centres, m.From);
        return Vector3d.Dot(span - Vector3d.Dot(span, up) * up, m.Normal);
    }
}
