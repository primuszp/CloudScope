using System.Text.Json;
using NetTopologySuite.Geometries;

namespace CloudScope.Loading.Stonex;

/// <summary>Exclusion polygons in original, unrotated camera coordinates, normalized from the top left.</summary>
internal sealed class StonexVideoMask
{
    internal static string PathIn(string survey) => Path.Combine(survey, "COLOR_CAM", "vehicle-mask.json");

    internal static Dictionary<string, double[][][]> Read(string survey, string? maskResource = null)
    {
        string path = PathIn(survey);
        using var stream = File.Exists(path) ? File.OpenRead(path) :
            (maskResource == null ? null : typeof(StonexVideoMask).Assembly.GetManifestResourceStream(maskResource))
            ?? throw new InvalidDataException("This mounting requires its own COLOR_CAM/vehicle-mask.json.");
        var masks = JsonSerializer.Deserialize<Dictionary<string, double[][][]>>(stream,
            new JsonSerializerOptions { AllowDuplicateProperties = false });
        if (masks?.Count != 2 || !masks.ContainsKey("corcam_1") || !masks.ContainsKey("corcam_2"))
            throw new InvalidDataException("vehicle-mask.json requires corcam_1 and corcam_2.");
        return masks;
    }

    private readonly bool[] _blocked;

    internal StonexVideoMask(double[][][] polygons, int width, int height)
    {
        if (polygons is not { Length: > 0 }) throw new InvalidDataException("Missing camera exclusion polygons.");
        _blocked = new bool[checked(width * height)];
        foreach (var polygon in polygons)
        {
            if (polygon is not { Length: >= 3 } || polygon.Any(p => p is not { Length: 2 } ||
                p.Any(v => !double.IsFinite(v) || v < 0 || v > 1)))
                throw new InvalidDataException("Mask vertices must be normalized [x,y] pairs.");
            var ring = polygon.Select(p => new Coordinate(p[0] * width, p[1] * height)).ToList();
            if (!ring[0].Equals2D(ring[^1])) ring.Add(ring[0]);
            if (ring.Count < 4 || !new Polygon(new LinearRing(ring.ToArray())).IsValid)
                throw new InvalidDataException("Invalid vehicle mask polygon.");
            // Even-odd scanline fill, with a one-pixel guard on all four sides.
            var crossings = new List<double>();
            for (int y = 0; y < height; y++)
            {
                crossings.Clear();
                for (int j = 1; j < ring.Count; j++)
                {
                    var a = ring[j - 1];
                    var b = ring[j];
                    if ((a.Y > y + .5) == (b.Y > y + .5)) continue;
                    crossings.Add(a.X + (b.X - a.X) * ((y + .5 - a.Y) / (b.Y - a.Y)));
                }
                crossings.Sort();
                for (int i = 0; i < crossings.Count; i += 2)
                {
                    int left = Math.Max(0, (int)crossings[i] - 1);
                    int right = Math.Min(width, (int)Math.Ceiling(crossings[i + 1]) + 1);
                    for (int row = Math.Max(0, y - 1); row <= Math.Min(y + 1, height - 1); row++)
                        Array.Fill(_blocked, true, row * width + left, right - left);
                }
            }
        }
        if (!Array.Exists(_blocked, value => value)) throw new InvalidDataException("Empty camera exclusion mask.");
    }

    internal bool Excludes(int pixel) => _blocked[pixel];
}
