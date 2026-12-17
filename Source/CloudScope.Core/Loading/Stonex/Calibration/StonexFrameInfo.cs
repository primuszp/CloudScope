using System.Security.Cryptography;
using System.Text.Json;

namespace CloudScope.Loading.Stonex;

/// <summary>Keep local rotor, nominal and measured-body trajectories from being silently interchanged.</summary>
internal sealed record StonexFrameInfo(string Frame, string CalibrationSha256, string? BeamSha256, string? MountSha256)
{
    internal const string FileName = "stonex-frame.json";

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Fusion { get; init; }

    internal static StonexFrameInfo From(StonexScanSource source, bool automatic)
    {
        string? fingerprint = null;
        if (source.Mount is { } mount)
        {
            // Use the physical parameters, not the file path or a user-editable label.
            var g = mount.Geometry;
            var q = g.HeadAtZero;
            var v = g.RotorAxis;
            var t = g.Offset;
            var u = mount.ImuToBody;
            float[] values = [q.X,q.Y,q.Z,q.W,v.X,v.Y,v.Z,t.X,t.Y,t.Z,u.X,u.Y,u.Z,u.W];
            if (mount.ImuOffsetSeconds != 0) values = [.. values, (float)mount.ImuOffsetSeconds];
            fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(values)));
        }
        return new(automatic ? "local-rotor" : source.FactoryYaml ? "factory-yaml" : fingerprint != null ? "profile" : "nominal",
            source.Calibration.Hash, StonexRotorCalibration.BeamHash(source.Calibration.DirectoryPath), fingerprint);
    }

    internal void Write(string directory) => File.WriteAllText(Path.Combine(directory, FileName),
        JsonSerializer.Serialize(this, StonexDeviceProfile.Json));

    internal void VerifyForVideo(string trajectory)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(trajectory))!;
        string path = Path.Combine(directory, FileName);
        if (!File.Exists(path))
        {
            if (File.Exists(Path.Combine(directory, StonexRotorCalibration.FileName)))
                throw new InvalidDataException("A local Auto trajectory has no verified camera frame.");
            return; // Old, unlabelled CSVs are still supported for reproducible studies.
        }
        var actual = JsonSerializer.Deserialize<StonexFrameInfo>(File.ReadAllText(path), StonexDeviceProfile.Json);
        if (Frame != "profile" || actual != this)
            throw new InvalidDataException("Trajectory frame or instrument calibration does not match the video projection.");
    }
}
