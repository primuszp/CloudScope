using System.Globalization;

namespace CloudScope.Loading.Stonex;

internal sealed record StonexCameraTimeline(double[] Times, int Duplicates, int Gaps)
{
    internal static StonexCameraTimeline Read(string path, double lidarTime)
    {
        const double week = 604800, sunday = 315964800;
        var times = new List<double>();
        int repeats = 0, gaps = 0;
        double epoch = 0;
        foreach (string line in File.ReadLines(path))
        {
            if (!double.TryParse(line, NumberStyles.Float, CultureInfo.InvariantCulture, out double t) ||
                !double.IsFinite(t) || t < 0 || t >= week)
                throw new InvalidDataException($"Invalid camera time at {path}, row {times.Count + 1}.");
            // The observed camera week follows UTC. Anchor to the closest week of the first packet.
            if (times.Count == 0) epoch = sunday + week * Math.Round((lidarTime - sunday - t) / week);
            else
            {
                if (epoch + t < times[^1] - week / 2) epoch += week;
                double dt = epoch + t - times[^1];
                if (dt < 0 || dt > week / 2)
                    throw new InvalidDataException($"Disordered camera timestamps at {path}, row {times.Count + 1}.");
                if (dt == 0) repeats++;
                if (dt > .1) gaps++;
            }
            times.Add(epoch + t);
        }
        if (times.Count == 0) throw new InvalidDataException($"Empty camera timeline: {path}.");
        return new(times.ToArray(), repeats, gaps);
    }

    internal int Nearest(double time)
    {
        int i = Array.BinarySearch(Times, time);
        if (i < 0)
        {
            i = ~i;
            if (i == Times.Length || i > 0 && time - Times[i - 1] <= Times[i] - time) i--;
        }
        // Never guess a frame at an ambiguous timestamp or bridge missing frames.
        return Math.Abs(Times[i] - time) > .040 || !IsUnique(i) ? -1 : i;
    }

    internal bool IsUnique(int i) => (i == 0 || Times[i - 1] != Times[i]) &&
        (i + 1 == Times.Length || Times[i + 1] != Times[i]);
}
