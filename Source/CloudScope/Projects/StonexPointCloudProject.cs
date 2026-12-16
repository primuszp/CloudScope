using System.Security.Cryptography;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CloudScope.Library;
using CloudScope.Loading.Stonex;
using CloudScope.Store;

namespace CloudScope;

internal static partial class StonexPointCloudProject
{
    internal static string DefaultCacheDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CloudScope", "Stonex");

    internal static string[] FindExports(string directory)
    {
        if (!Directory.Exists(directory))
            throw new DirectoryNotFoundException($"Stonex project directory not found: {directory}");

        string realSlam = Path.Combine(directory, "REAL_SLAM");
        string[] exports = Directory.Exists(realSlam) ? ListExports(realSlam) : [];
        if (exports.Length == 0) exports = ListExports(directory);
        if (exports.Length == 0)
            throw new InvalidDataException(
                $"No LAS/LAZ point cloud was found. {DescribeRawFiles(directory)} " +
                "Process the raw survey in Stonex GOpost or Cube-3d Genesys and open its LAS/LAZ export, " +
                "or use STONEXSLAM to estimate an experimental local map from a supported X200GO recording.");

        var duplicate = exports.GroupBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate != null)
            throw new InvalidDataException($"More than one export exists for '{duplicate.Key}'. Keep one LAS or LAZ per part in the input folder.");

        var optimized = exports.Where(path => Path.GetFileName(path).StartsWith("optimised_", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (optimized.Length == 0) return exports;

        var groups = optimized.GroupBy(path =>
        {
            string name = Path.GetFileNameWithoutExtension(path);
            Match split = SplitExport().Match(name);
            return split.Success ? split.Groups["run"].Value : name;
        }, StringComparer.OrdinalIgnoreCase).ToArray();
        if (groups.Length != 1)
            throw new InvalidDataException("More than one Stonex result was found. Open a folder containing one result set.");

        var parts = groups[0].Select(path => (Path: path, Match: SplitExport().Match(Path.GetFileNameWithoutExtension(path))))
            .Where(part => part.Match.Success).ToArray();
        if (parts.Length == 0) return optimized;

        var ordered = parts.Select(part => (
            part.Path,
            Total: int.Parse(part.Match.Groups["total"].Value, System.Globalization.CultureInfo.InvariantCulture),
            Number: int.Parse(part.Match.Groups["part"].Value, System.Globalization.CultureInfo.InvariantCulture)))
            .OrderBy(part => part.Number).ToArray();

        if (ordered.Where((part, i) => part.Total != ordered.Length || part.Number != i + 1).Any())
            throw new InvalidDataException($"Incomplete Stonex result '{groups[0].Key}'. Copy all numbered LAS/LAZ parts before opening it.");
        return ordered.Select(part => part.Path).ToArray();
    }

    private static string[] ListExports(string directory) => Directory.EnumerateFiles(directory)
        .Where(path => Path.GetExtension(path).Equals(".las", StringComparison.OrdinalIgnoreCase) ||
            Path.GetExtension(path).Equals(".laz", StringComparison.OrdinalIgnoreCase))
        .Order(StringComparer.OrdinalIgnoreCase).ToArray();

    internal static string DescribeRawFiles(string directory)
    {
        string description = Path.Combine(directory, "Description_File.txt");
        string? device = File.Exists(description) ? File.ReadLines(description)
            .Select(line => line.Split(':', 2))
            .FirstOrDefault(fields => fields.Length == 2 && fields[0].Trim().Equals("Device Name", StringComparison.OrdinalIgnoreCase))?[1].Trim() : null;
        string[] extensions = [".fmlidar", ".fmimr", ".fmraster", ".fmnav", ".dfnav", ".fmcompb"];
        var raw = new DirectoryInfo(directory).EnumerateFiles().ToLookup(file => file.Extension, StringComparer.OrdinalIgnoreCase);
        var entries = extensions.Select(extension =>
        {
            var files = raw[extension].ToArray();
            if (files.Length == 0) return $"{extension}: missing";
            string sample = extension switch
            {
                ".fmlidar" => ", " + string.Join(", ", files.Select(file => $"{file.Name}: {StonexSlam.InspectLidar(file.FullName)}")),
                ".dfnav" => ", " + string.Join(", ", files.Select(file => $"{file.Name}: {InspectGnssFixes(file.FullName)}")),
                _ => ""
            };
            return $"{extension}: {files.Length} file(s), {files.Sum(file => file.Length):N0} bytes{sample}";
        });
        return $"Stonex {device ?? "survey"} files: {string.Join("; ", entries)}. " +
            $"SLAM calibration: {(File.Exists(Path.Combine(directory, "slam_calib.yaml")) ? "present" : "missing")}. " +
            StonexVideo.Inspect(directory);
    }

    private static string InspectGnssFixes(string path)
    {
        using var file = File.OpenRead(path);
        Span<byte> header = stackalloc byte[1024];
        if (file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) != header.Length ||
            !header.StartsWith("feimarobotics-slam-rtk\0"u8) || !header[50..].StartsWith("feima-nav-rtk\0"u8))
            return "Unrecognized navigation header";

        using var reader = new StreamReader(file, Encoding.ASCII, detectEncodingFromByteOrderMarks: false);
        int accepted = 0, single = 0, fixedRtk = 0, floatRtk = 0, rejected = 0;
        while (reader.ReadLine() is { } line)
        {
            if (line.Length < 7 || line[0] != '$' || !line.AsSpan(3).StartsWith("GGA,")) continue;
            int star = line.IndexOf('*');
            int sum = 0;
            for (int i = 1; i < star; i++) sum ^= line[i];
            string[] fields = line.Split(',');
            if (star < 7 || star != line.Length - 3 ||
                !byte.TryParse(line.AsSpan(star + 1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var checksum) ||
                sum != checksum || fields.Length < 8 || fields[6] is not [>= '0' and <= '9'])
            {
                rejected++;
                continue;
            }
            accepted++;
            switch (fields[6])
            {
                case "1": single++; break;
                case "4": fixedRtk++; break;
                case "5": floatRtk++; break;
            }
        }
        return $"GGA epochs {accepted}, single {single}, RTK fixed {fixedRtk}, RTK float {floatRtk}, " +
            $"other {accepted - single - fixedRtk - floatRtk}, invalid {rejected}";
    }

    internal static PointTileStore OpenOrBuildStore(string source, string cacheDirectory,
        IProgress<PointTileBuildProgress> progress, CancellationToken cancellation)
    {
        var file = new FileInfo(source);
        using var lease = file.Open(FileMode.Open, FileAccess.Read, FileShare.Read);
        long size = lease.Length;
        DateTime lastWrite = file.LastWriteTimeUtc;
        string identity = FormattableString.Invariant($"v1\n{file.FullName}\n{size}\n{lastWrite.Ticks}");
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        string destination = Path.Combine(cacheDirectory, key + ".cctiles");
        string index = Path.Combine(destination, PointTileStore.IndexFileName);
        if (!File.Exists(index))
        {
            using (var reader = new LasReader(source))
                if (reader.PointCount == 0)
                    throw new InvalidDataException($"Stonex export has no points: {file.Name}");

            try
            {
                PointTileStoreBuilder.Build(source, destination,
                    PointTileBuildOptions.Default with { ChunkTargetPoints = 2_000_000, WriteSourceIndices = true },
                    progress, cancellation);
            }
            catch (IOException) when (File.Exists(index))
            {
                // A concurrent import of the same source completed the store first.
            }
        }
        cancellation.ThrowIfCancellationRequested();
        return PointTileStore.Open(destination);
    }

    [GeneratedRegex(@"^(?<run>optimised_\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}_\d+)_(?<total>\d{1,9})_(?<part>\d{1,9})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SplitExport();
}
