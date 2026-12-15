using System.Globalization;
using CloudScope.Spatial;
using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

public enum StonexRotorAxis { X, Y, Z }

public sealed record StonexSlamOptions
{
    public double StartSeconds { get; init; }
    public double FrameSeconds { get; init; } = .2;
    internal bool TrajectoryOnly { get; init; }
    internal bool TraceRotations { get; init; }
    internal bool HalveVehicleIcpCorrection { get; init; }
    public bool UseGnssCourse { get; private init; }
    public StonexSlamOptions WithDenseGnssCourse() => this with
    {
        UseVehicleTurn = true, UseGnssCourse = true, FrameSeconds = .1, ReconstructionPacketStride = 1
    };
    public double DurationSeconds { get; init; } = 30;
    public StonexRotorAxis Axis { get; init; } = StonexRotorAxis.Y;
    public bool ReverseRotor { get; init; } = true;
    public float PhaseDegrees { get; init; }
    public double EncoderOffsetSeconds { get; init; }
    public bool UseGyro { get; init; }
    public bool UseMountCalibration { get; init; }
    public bool UseTimedDeskew { get; init; }
    public bool UseTwoPass { get; init; }
    public bool UseVehicle { get; init; }
    public bool UseVehicleTurn { get; init; }
    // Replay the selected Vehicle interval from the last scan to the first.
    public bool ReverseVehicleReplay { get; init; }
    public bool UseSurfaceFusion { get; init; }
    // Level the finished trajectory with the accelerometer vertical at every verified stop.
    public bool UseStopGravity { get; init; }
    // Hold the orientation on the bias-corrected gyro, with the zero-rate offset interpolated between stops.
    public bool UseGyroAttitude { get; init; }
    internal float GyroAttitudeRefinementRadiansPerSecond { get; init; }
    // Estimate the gyro zero-rate offset online from registered rotation and verified stops (random walk).
    public bool UseGyroBiasFilter { get; init; }
    // Random-walk density of the bias filter (rad/s per square-root second); zero keeps the slow default.
    internal double GyroBiasRandomWalk { get; init; }
    // Two passes: the bias filter registers the recording, a batch smoother fits the gyro offset over the whole
    // recording (stops, gravity between stops, LiDAR residuals), and the second pass follows the corrected gyro.
    public bool UseGyroBiasSmoother { get; init; }
    // Let the smoother also use the GNSS RMC course in straight travel as a heading anchor.
    internal bool SmootherUsesGnss { get; init; }
    public bool AdaptiveGnss { get; private init; }
    public bool HybridRegistration { get; private init; }
    public bool AdaptivePlaneWeights { get; private init; }
    public bool JointKeyframes { get; private init; }
    public bool MotionHeight { get; private init; }
    public bool HorizontalFusion { get; private init; }
    public bool LocalFusion { get; private init; }
    public StonexSlamOptions WithLocalFusion() => WithHorizontalFusion() with { LocalFusion = true };
    public StonexSlamOptions WithHorizontalFusion() => WithMotionHeight() with { HorizontalFusion = true };
    public StonexSlamOptions WithMotionHeight() => WithAdaptiveGnss() with { JointKeyframes = true, MotionHeight = true };
    public StonexSlamOptions WithJointKeyframes() => WithAdaptiveGnss(weighted: true) with { JointKeyframes = true };
    public StonexSlamOptions WithAdaptiveGnss(bool hybrid = false, bool weighted = false) => this with
    {
        UseGyroBiasSmoother = true, AdaptiveGnss = true, HybridRegistration = hybrid || weighted,
        AdaptivePlaneWeights = weighted, JointKeyframes = false, MotionHeight = false, HorizontalFusion = false, LocalFusion = false
    };
    // Rotate the finished trajectory as one rigid body so the duration-weighted stop vertical is world up.
    public bool UseGlobalStopLevel { get; init; }
    // Refine a usable point-to-point match against the local map's surfaces.
    internal bool UsePlaneRegistration { get; init; }
    public bool ReadGyro => UseGyro || UseMountCalibration || UseTimedDeskew || UseGyroBiasSmoother || UsesSurveyCalibration;
    public bool UsesVehicleEstimator => UseVehicle || UseVehicleTurn || ReverseVehicleReplay;
    public bool UsesSurveyCalibration => UseTwoPass || UsesVehicleEstimator || UseSurfaceFusion || UseGyroAttitude || UseGyroBiasFilter;
    // Used by the headless attitude-ablation check. A normal reconstruction estimates its own poses.
    internal IReadOnlyList<(double Time, Quaternion Rotation)>? DiagnosticOrientations { get; init; }
    internal StonexBiasObservations PriorBias { get; init; }
    internal int? ReconstructionPacketStride { get; init; }
}

public readonly record struct StonexSlamResult(int Points, int Scans, int StationaryScans, int Loops, float? WorstRms)
{
    public int GyroCoveredScans { get; init; }
    public int GravityBlocks { get; init; }
    public int GravityConstrainedScans { get; init; }
    public int SurfaceRefinedScans { get; init; }
    public int SurfaceScansWithoutPlanes { get; init; }
    public int VehicleRefinedScans { get; init; }
    internal StonexCourseFit CourseFit { get; init; }
    public double GnssDriftDegreesPer1000Seconds => CourseFit.Rate * 180000 / Math.PI;
    public int StopGravityObservations { get; init; }
    public int GlobalLevelObservations { get; init; }
    public double GlobalLevelRadians { get; init; }
    public double BiasObservationSeconds { get; init; }
    public Vector3 BodyGyroBiasRadiansPerSecond { get; init; }
    internal StonexBiasObservations BiasObservations { get; init; }
    // Online gyro-bias filter: accepted / rejected stops and registered motion windows.
    public (int Stops, int RejectedStops, int Windows, int RejectedWindows) BiasFilterUpdates { get; init; }
    internal StonexGyroBiasSchedule? BiasSchedule { get; init; }
    internal StonexAdaptiveFit? AdaptiveFit { get; init; }
    public string? AdaptiveGnssReport => AdaptiveFit?.ToString();
    internal StonexHybridFit? HybridFit { get; init; }
    public string? HybridReport => HybridFit?.ToString();
    internal StonexKeyframeFit? KeyframeFit { get; init; }
    public string? KeyframeReport => KeyframeFit?.ToString();
}

/// <summary>Experimental local LiDAR SLAM for the observed Stonex X200GO raw recording layout.</summary>
public static class StonexSlam
{
    internal const float VoxelSize = 0.18f;
    internal const float GyroRefinementRadiansPerSecond = .00873f;
    internal const double ResolvedAngularRate = .06;
    private const int LocalScans = 8;
    private const int LoopPeriodScans = 5;
    private const int ScansPerMotionCheck = 8;
    private const float StationaryVoxelSize = .12f;
    private const float StationaryRange = 15f;
    internal const float StationaryAngularResolution = StationaryVoxelSize / StationaryRange;

    public static string InspectLidar(string path)
    {
        try
        {
            using var recording = new StonexLidarRecording(path);
            _ = recording.Read(0);
            _ = recording.Read(recording.Count - 1);
            StonexLidarPacket packet = recording.Read(recording.Count / 2);
            int returns = 0, nearest = int.MaxValue, farthest = 0;
            for (int block = 0; block < StonexLidarPacket.Blocks; block++)
            for (int channel = 0; channel < StonexLidarPacket.Channels; channel++)
            {
                int millimetres = packet.DistanceMillimetres(block, channel);
                if (millimetres == 0) continue;
                returns++;
                nearest = Math.Min(nearest, millimetres);
                farthest = Math.Max(farthest, millimetres);
            }
            string ranges = returns == 0 ? "" : $", {nearest / 1000.0:0.###}–{farthest / 1000.0:0.###} m";
            return $"{recording.Count:N0} Hesai v6.1 packets by file length, " +
                $"middle packet {returns}/{StonexLidarPacket.Blocks * StonexLidarPacket.Channels} nonzero ranges{ranges}";
        }
        catch (InvalidDataException ex)
        {
            return ex.Message;
        }
        catch (EndOfStreamException)
        {
            return "Incomplete Stonex LiDAR recording.";
        }
    }

    public static StonexSlamResult Reconstruct(string rawDirectory, string outputDirectory, StonexSlamOptions options,
        IProgress<int>? progress = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.UseGyroBiasSmoother) return ReconstructSmoothed(rawDirectory, outputDirectory, options, progress, cancellation);
        if (options.SmootherUsesGnss || options.AdaptiveGnss) throw new ArgumentException("GNSS course anchoring belongs to the gyro-bias smoother.", nameof(options));
        return ReconstructCore(rawDirectory, outputDirectory, options, progress, cancellation, null);
    }

    private static StonexSlamResult ReconstructSmoothed(string rawDirectory, string outputDirectory, StonexSlamOptions options,
        IProgress<int>? progress, CancellationToken cancellation)
    {
        if (options.UsesSurveyCalibration || options.DiagnosticOrientations != null || options.ReverseVehicleReplay ||
            options.UseStopGravity || options.UseGlobalStopLevel || options.UseGnssCourse || options.GyroBiasRandomWalk > 0)
            throw new ArgumentException("The gyro-bias smoother runs its own bias-filter pass; select no other estimator.", nameof(options));
        string output = Path.TrimEndingDirectorySeparator(Path.GetFullPath(outputDirectory));
        if (File.Exists(output) || Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
            throw new IOException("Choose a new or empty Stonex SLAM output directory.");
        IReadOnlyList<StonexSmootherScan>? firstPass = null;
        StonexPose[]? planeTrack = null;
        (StonexPose[] Track, double[] Times)? dense = null;
        StonexKeyframeFit? keyframeFit = null;
        StonexHybridFit? hybridFit = null;
        int firstEnd = options.JointKeyframes ? 15 : options.HybridRegistration ? 25 : 45;
        int finalPassStart = firstEnd;
        IReadOnlyList<StonexStationaryBlock> blocks = [];
        var first = options with
        {
            UseGyroBiasSmoother = false, SmootherUsesGnss = false, UseMountCalibration = true,
            UseGyroBiasFilter = true, TrajectoryOnly = true
        };
        DirectoryInfo scratch = Directory.CreateTempSubdirectory("stonex-bias-pass-");
        try
        {
            ReconstructCore(rawDirectory, Path.Combine(scratch.FullName, "pass1"), first,
                new Progress<int>(p => progress?.Report(p * firstEnd / 100)), cancellation,
                (scans, stops) => { firstPass = scans; blocks = stops; });
            if (options.HybridRegistration && firstPass is { Count: >= 2 } &&
                StonexGnssCourse.HasStopCoverage(firstPass.Select(s => s.End).ToArray(), blocks))
            {
                var planeOptions = options with
                {
                    UseGyroBiasSmoother = false, UseVehicleTurn = true, UsePlaneRegistration = true, TrajectoryOnly = true
                };
                int planeEnd = options.JointKeyframes ? 40 : 70;
                var planeResult = ReconstructCore(rawDirectory, Path.Combine(scratch.FullName, "planes"), planeOptions,
                    new Progress<int>(p => progress?.Report(firstEnd + p * (planeEnd - firstEnd) / 100)), cancellation,
                    (scans, _) =>
                    {
                        if (scans.Count != firstPass.Count || scans.Where((s, i) => s.End != firstPass[i].End).Any())
                            throw new InvalidDataException("Hybrid passes must share scan times.");
                        planeTrack = scans.Select(ToPose).ToArray();
                    });
                finalPassStart = planeEnd;
                if (planeResult.SurfaceRefinedScans == 0)
                {
                    planeTrack = null;
                    hybridFit = new("no usable plane matches");
                }
            }
            if (options.JointKeyframes && firstPass is { Count: >= 2 })
            {
                int start = finalPassStart;
                var denseOptions = options.WithDenseGnssCourse() with
                {
                    UseGyroBiasSmoother = false, TrajectoryOnly = true
                };
                ReconstructCore(rawDirectory, Path.Combine(scratch.FullName, "dense"), denseOptions,
                    new Progress<int>(p => progress?.Report(start + p * (80 - start) / 100)), cancellation,
                    (scans, _) => dense = (scans.Select(ToPose).ToArray(), scans.Select(s => s.End).ToArray()));
                finalPassStart = 80;
            }
        }
        finally
        {
            scratch.Delete(recursive: true);
        }
        if (firstPass == null || blocks.Count == 0)
            throw new InvalidDataException("The gyro-bias smoother needs at least one verified stop in the recording.");
        var fixes = options.SmootherUsesGnss || options.AdaptiveGnss ? StonexGnssCourse.ReadFixes(rawDirectory, cancellation) : [];
        Func<StonexPose[], StonexAdaptiveFit>? refine = null;
        StonexPlaneSupport? planeSupport = null;
        bool useCourse = options.SmootherUsesGnss;
        if (options.AdaptiveGnss)
        {
            var times = firstPass.Select(s => s.End).ToArray();
            if (options.AdaptivePlaneWeights && planeTrack != null)
                planeSupport = new StonexPlaneSupport(planeTrack, times, blocks);
            var poses = firstPass.Select(ToPose).ToArray();
            var support = StonexAdaptiveCourse.Assess(poses, times, blocks, fixes, cancellation);
            useCourse = support.Accepted;
            refine = track =>
            {
                var fit = StonexAdaptiveCourse.Refine(track, times, blocks, fixes, support, cancellation);
                if (options.HybridRegistration)
                    hybridFit ??= planeTrack == null ? new("insufficient stop coverage") :
                        StonexHybridRegistration.Refine(track, planeTrack, times, blocks, cancellation, planeSupport?.Complete());
                if (dense is { } other)
                    keyframeFit = StonexJointKeyframes.Refine(track, times, other.Track, other.Times, blocks, cancellation,
                        options.MotionHeight ? rawDirectory : null, options.HorizontalFusion ? fixes : null,
                        localMode: options.LocalFusion ? StonexLocalMode.Full : StonexLocalMode.Off);
                return fit;
            };
        }
        var schedule = StonexGyroBiasSmoother.Solve(firstPass, blocks, useCourse ? fixes : null, cancellation);
        var second = options with
        {
            UseGyroBiasSmoother = false, SmootherUsesGnss = false, UseMountCalibration = true,
            DiagnosticOrientations = schedule.Integrate(firstPass)
        };
        var result = ReconstructCore(rawDirectory, output, second,
            new Progress<int>(p => progress?.Report(finalPassStart + p * (100 - finalPassStart) / 100)),
            cancellation, null, refine, planeSupport);
        hybridFit?.Weights?.Write(Path.Combine(output, "hybrid_weights.csv"), cancellation);
        keyframeFit?.Horizontal?.Local?.Write(Path.Combine(output, "local_weights.csv"), cancellation);
        using (var writer = new StreamWriter(Path.Combine(output, "gyro_bias_schedule.csv")))
        {
            writer.WriteLine("unix_time_utc,bx_rad_s,by_rad_s,bz_rad_s");
            for (int k = 0; k < schedule.Knots.Length; k++)
            {
                var b = schedule.Bias[k];
                writer.WriteLine(FormattableString.Invariant($"{schedule.Knots[k]:F6},{b.X:R},{b.Y:R},{b.Z:R}"));
            }
        }
        return result with { GravityBlocks = blocks.Count, BiasSchedule = schedule, HybridFit = hybridFit, KeyframeFit = keyframeFit };

        static StonexPose ToPose(StonexSmootherScan s) =>
            new((Vector3)s.Position, new Quaternion((Vector3)s.Orientation.Xyz, (float)s.Orientation.W));
    }

    private static StonexSlamResult ReconstructCore(string rawDirectory, string outputDirectory, StonexSlamOptions options,
        IProgress<int>? progress, CancellationToken cancellation,
        Action<IReadOnlyList<StonexSmootherScan>, IReadOnlyList<StonexStationaryBlock>>? capture,
        Func<StonexPose[], StonexAdaptiveFit>? refine = null, StonexPlaneSupport? planeSupport = null)
    {
        if (!double.IsFinite(options.StartSeconds) || options.StartSeconds < 0 ||
            !double.IsFinite(options.DurationSeconds) || options.DurationSeconds < 0 ||
            !double.IsFinite(options.EncoderOffsetSeconds) || !float.IsFinite(options.PhaseDegrees))
            throw new ArgumentException("Stonex SLAM requires finite calibration and nonnegative times.", nameof(options));
        cancellation.ThrowIfCancellationRequested();
        if ((options.UsesVehicleEstimator ? 1 : 0) + (options.UseSurfaceFusion ? 1 : 0) + (options.UseGyroAttitude ? 1 : 0) +
            (options.UseGyroBiasFilter ? 1 : 0) > 1)
            throw new ArgumentException("Select one Stonex rotation estimator: Vehicle, Surface, GyroAttitude or GyroBiasFilter.", nameof(options));
        if (options.UseGyroBiasFilter && options.ReverseVehicleReplay)
            throw new ArgumentException("The gyro-bias filter requires forward replay.", nameof(options));
        if (options.UseStopGravity && (!options.UsesSurveyCalibration || options.ReverseVehicleReplay))
            throw new ArgumentException("Stop gravity levelling requires a forward survey-calibrated replay.", nameof(options));
        if (options.UseGlobalStopLevel && (!options.UsesSurveyCalibration || options.ReverseVehicleReplay))
            throw new ArgumentException("Global stop levelling requires a forward survey-calibrated replay.", nameof(options));
        if (options.GyroBiasRandomWalk < 0 || !double.IsFinite(options.GyroBiasRandomWalk) ||
            options.GyroBiasRandomWalk > 0 && !options.UseGyroBiasFilter)
            throw new ArgumentException("A bias random walk applies only to the gyro-bias filter.", nameof(options));
        if (options.UseGnssCourse && (!options.UseVehicleTurn || options.ReverseVehicleReplay))
            throw new ArgumentException("GNSS course refinement requires forward VehicleTurn replay.", nameof(options));
        string output = Path.TrimEndingDirectorySeparator(Path.GetFullPath(outputDirectory));
        if (File.Exists(output) || Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
            throw new IOException("Choose a new or empty Stonex SLAM output directory.");

        var scans = new List<LocatedScan>();
        var constraints = new List<StonexConstraint>();
        float? worstRms = null;
        int stationaryScans = 0;
        int gyroCoveredScans = 0;
        var source = new StonexScanSource(rawDirectory, options);
        bool reverse = options.ReverseVehicleReplay;
        if (options.TraceRotations && (!options.UseVehicleTurn || reverse))
            throw new ArgumentException("Rotation tracing requires forward VehicleTurn replay.");
        List<(bool Stationary, Quaternion? Prediction)>? rotationTrace = options.TraceRotations ? [] : null;
        Stack<(StonexScan Scan, bool Stationary)>? reverseScans = reverse ? new() : null;
        bool bufferWholeSurvey = reverse && options.StartSeconds == 0 && options.DurationSeconds == 0 &&
            options.ReconstructionPacketStride == null;
        StonexGravityProfile? gravity = null;
        if (options.UsesSurveyCalibration)
        {
            if (options.UseTimedDeskew || options.DiagnosticOrientations != null || options.PriorBias.Seconds > 0)
                throw new ArgumentException("Survey-calibrated modes use their own gyro bias and scan orientations.");
            var samples = new List<StonexInertialScan>();
            ReadClassified(source, options with { StartSeconds = 0, DurationSeconds = 0 }, (scan, stationary) =>
            {
                Quaternion? delta = scan.GyroDelta is { } raw ? source.Mount!.BodyDelta(raw) : null;
                samples.Add(new(scan.Start, scan.End, delta, scan.BodyAcceleration, stationary));
                if (bufferWholeSurvey) reverseScans!.Push((scan, stationary));
            }, p => progress?.Report(p * 30 / 80), cancellation, readAcceleration: true);
            gravity = StonexGravityProfile.Build(samples, StationaryAngularResolution, cancellation);
        }
        var gyroBias = new StonexGyroBias(StationaryAngularResolution, gravity?.Bias ?? options.PriorBias);
        var biasFilter = options.UseGyroBiasFilter && gravity is { StopBias.Count: > 0 }
            ? new StonexGyroBiasFilter(gravity.StopBias[0].Rate, 1e-4, gravity.Blocks,
                options.GyroBiasRandomWalk > 0 ? options.GyroBiasRandomWalk : StonexGyroBiasFilter.RandomWalk) : null;
        Vector3 localUp = Vector3.Zero;
        float initialUpUncertainty = 0;
        int gravitySegment = -1;
        int gravityConstrained = 0, surfaceRefined = 0, surfaceWithoutPlanes = 0;
        List<StonexVehicleGyroStep?>? vehicleGyroSteps = options.UsesVehicleEstimator && gravity is { Blocks.Count: > 0 } ? [] : null;
        var localMap = source.Mount == null ? null : new LocalMap();
        if (reverseScans != null)
        {
            int startProgress = bufferWholeSurvey ? 30 : 40;
            if (!bufferWholeSurvey)
                ReadClassified(source, options, (scan, stationary) => reverseScans.Push((scan, stationary)),
                    p => progress?.Report(30 + p / 8), cancellation);
            int total = reverseScans.Count;
            while (reverseScans.TryPop(out var item))
            {
                AddScan(item.Scan, item.Stationary);
                if (reverseScans.Count % 16 == 0)
                    progress?.Report(80 - (80 - startProgress) * reverseScans.Count / total);
            }
        }
        else
            ReadClassified(source, options, AddScan, p => progress?.Report(options.UsesSurveyCalibration ? 30 + p * 50 / 80 : p), cancellation);
        if (scans.Count < 2) throw new InvalidDataException("The recording interval did not produce enough scans for odometry.");
        if (options.ReadGyro && gyroCoveredScans == 0)
            throw new InvalidDataException("No complete scan has synchronized I2000 gyro coverage. Check the survey and interval or select Lidar mode.");

        if (options.DiagnosticOrientations is { } controls && (controls.Count != scans.Count || constraints.Count != 0))
            throw new InvalidDataException("Attitude diagnostic requires one orientation per scan and no pose-graph loop adjustments.");
        StonexPose[] trajectory = scans.Select(scan => scan.Pose).ToArray();
        Vector3d? bodyUp = null;
        if (options.UseVehicleTurn && gravity is { Blocks.Count: > 0 })
        {
            Vector3d force = Vector3d.Zero;
            foreach (var block in gravity.Blocks)
                force += (Vector3d)block.Acceleration * (block.End - block.Start);
            if (force.Length > 1e-8) bodyUp = force.Normalized();
        }
        int vehicleRefined = vehicleGyroSteps == null ? 0 : StonexVehicleTrajectory.Refine(
            trajectory, vehicleGyroSteps, cancellation, bodyUp, options.HalveVehicleIcpCorrection);
        var courseFit = options.UseGnssCourse && gravity is { Blocks.Count: > 0 }
            ? StonexGnssCourse.Refine(trajectory, scans.Select(scan => scan.End).ToArray(), gravity.Blocks,
                StonexGnssCourse.ReadFixes(rawDirectory, cancellation), cancellation)
            : default;
        StonexPoseGraph.Optimize(trajectory, constraints, cancellation);
        var adaptiveFit = refine?.Invoke(trajectory);
        int stopGravity = options.UseStopGravity && gravity is { Blocks.Count: > 0 }
            ? StonexStopGravity.Level(trajectory, scans.Select(scan => scan.End).ToArray(), gravity.Blocks, cancellation)
            : 0;
        double globalTilt = 0;
        int globalLevel = options.UseGlobalStopLevel && gravity is { Blocks.Count: > 0 }
            ? StonexStopGravity.LevelGlobally(trajectory, scans.Select(scan => scan.End).ToArray(), gravity.Blocks, cancellation, out globalTilt)
            : 0;
        if (reverse)
        {
            scans.Reverse();
            Array.Reverse(trajectory);
            var first = trajectory[0];
            for (int i = 0; i < trajectory.Length; i++) trajectory[i] = trajectory[i].RelativeTo(first);
        }
        if (capture != null)
        {
            if (reverse) throw new InvalidOperationException("Smoother capture requires forward replay.");
            capture(scans.Select((scan, i) => new StonexSmootherScan(scan.Start, scan.End,
                scan.GyroDelta is { } raw ? source.Mount!.BodyDeltaPrecise(raw) : null,
                ToDouble(trajectory[i].Orientation), (Vector3d)trajectory[i].Position)).ToArray(),
                gravity?.Blocks ?? []);
        }
        progress?.Report(85);
        var map = new Dictionary<Voxel, (Vector3 Position, byte Reflectivity)>();
        for (int i = 0; !options.TrajectoryOnly && i < scans.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            foreach (StonexSample point in scans[i].Points)
            {
                Vector3 world = trajectory[i].Transform(point.Position);
                map.TryAdd(Voxel.Of(world, VoxelSize), (world, point.Reflectivity));
            }
        }

        var builder = new PointCloudBuilder();
        foreach (var point in map.Values)
        {
            cancellation.ThrowIfCancellationRequested();
            builder.Add(point.Position.X, point.Position.Y, point.Position.Z, 0, 0, 0, (ushort)(point.Reflectivity * 257));
        }
        var dataset = options.TrajectoryOnly ? null : builder.Build(cancellation).ToDataset();
        WriteOutput(output, dataset, scans, trajectory, options.ReadGyro, reverse, gravity?.Blocks, rotationTrace, cancellation);
        progress?.Report(100);
        return new(builder.Count, scans.Count, stationaryScans, constraints.Count, worstRms)
        {
            GyroCoveredScans = gyroCoveredScans,
            GravityBlocks = gravity?.Blocks.Count ?? 0,
            GravityConstrainedScans = gravityConstrained,
            VehicleRefinedScans = vehicleRefined,
            CourseFit = courseFit,
            AdaptiveFit = adaptiveFit,
            StopGravityObservations = stopGravity,
            GlobalLevelObservations = globalLevel,
            GlobalLevelRadians = globalTilt,
            SurfaceRefinedScans = surfaceRefined,
            SurfaceScansWithoutPlanes = surfaceWithoutPlanes,
            BiasObservationSeconds = gyroBias.ObservationSeconds,
            BiasObservations = gyroBias.Observations,
            BodyGyroBiasRadiansPerSecond = biasFilter?.Rate ?? gyroBias.Rate,
            BiasFilterUpdates = biasFilter is null ? default :
                (biasFilter.AcceptedStops, biasFilter.RejectedStops, biasFilter.AcceptedWindows, biasFilter.RejectedWindows)
        };

        void AddScan(StonexScan scan, bool stationary)
        {
            cancellation.ThrowIfCancellationRequested();
            planeSupport?.Observe(scan);
            if (stationary) stationaryScans++;
            if (scan.GyroAngle.HasValue) gyroCoveredScans++;
            StonexPose pose = StonexPose.Identity;
            StonexPose delta = StonexPose.Identity;
            if (scans.Count > 0) pose = scans[^1].Pose;
            if (!stationary && scans.Count > 1) delta = pose.RelativeTo(scans[^2].Pose);
            // The angle of a relative rotation is invariant under a change of mounting axes.
            // Allow 15% scale uncertainty and 0.2 degrees of timing and registration slack.
            StonexRotationBound? bound = scan.GyroAngle is { } angle && scans.Count > 0 &&
                Math.Abs(reverse ? scan.End - scans[^1].Start : scan.Start - scans[^1].End) < .0001
                ? new(pose.Orientation, angle * 1.15f + .0035f) : null;
            StonexPose deskew = delta;
            var rotations = stationary ? null : scan.Rotations;
            Quaternion? bodyDelta = scan.GyroDelta is { } gyro ? source.Mount?.BodyDelta(gyro) : null;
            Quaternion? synchronizedBodyStep = null;
            if (gravity == null || gravity.Blocks.Count == 0)
                gyroBias.Observe(reverse ? -scan.End : scan.Start, reverse ? -scan.Start : scan.End,
                    stationary ? bodyDelta : null);
            Quaternion previousOrientation = pose.Orientation;
            biasFilter?.Advance(scan.End - scan.Start, scan.Start);
            Vector3 BiasRate() => biasFilter?.Rate ?? (options.UseGyroAttitude && gravity is { StopBias.Count: > 0 }
                ? gravity.BiasAt((scan.Start + scan.End) / 2) : gyroBias.Rate);
            if (!stationary && bodyDelta is { } measured)
            {
                Vector3 rate = BiasRate();
                if (rate != Vector3.Zero)
                {
                    double seconds = scan.End - scan.Start;
                    if (rotations != null) rotations = rotations.RemoveBias(rate, seconds, out measured);
                    else measured = (measured * StonexGyroBias.Correction(rate, seconds)).Normalized();
                }
                // Invert the bias-corrected physical rotation, including its order of composition.
                if (reverse) measured = measured.Inverted();
                deskew = delta with { Orientation = measured };
                if (bound.HasValue)
                {
                    synchronizedBodyStep = measured;
                    delta = deskew;
                    // Let ICP refine the IMU prediction within 0.10 degrees per 0.2-second scan.
                    bound = new((pose.Orientation * measured).Normalized(), GyroRefinementRadiansPerSecond * (float)(scan.End - scan.Start));
                }
            }
            else if (stationary && (biasFilter != null || options.UseGyroAttitude && gravity is { StopBias.Count: > 0 }) &&
                bound.HasValue && bodyDelta is { } still)
            {
                // A slow turn while standing still is real rotation; the position is held.
                double seconds = scan.End - scan.Start;
                Quaternion turned = (still * StonexGyroBias.Correction(BiasRate(), seconds)).Normalized();
                pose = pose with { Orientation = (pose.Orientation * turned).Normalized() };
            }
            else if (bound is { } deskewBound)
            {
                delta = delta with { Orientation = new StonexRotationBound(Quaternion.Identity, deskewBound.Radians).Apply(delta.Orientation) };
                deskew = delta;
            }
            if (gravity != null && gravity.TryGet(reverse ? scan.Start : scan.End, out Vector3 up, out int segment, out float uncertainty))
            {
                if (segment != gravitySegment)
                {
                    localUp = Vector3.Transform(up, pose.Then(delta).Orientation);
                    initialUpUncertainty = uncertainty;
                    gravitySegment = segment;
                }
                if (!stationary && scans.Count > 0 && bound is { } gyroBound)
                {
                    bound = gyroBound with
                    {
                        BodyUp = up,
                        LocalUp = localUp,
                        TransportUncertainty = initialUpUncertainty + uncertainty
                    };
                    gravityConstrained++;
                }
            }
            // The gyro carries the orientation through motion; the LiDAR registers only the position.
            if (options.UseGyroAttitude && synchronizedBodyStep.HasValue && bound is { } gyroAttitude)
                bound = new(gyroAttitude.Origin, options.GyroAttitudeRefinementRadiansPerSecond * (float)(scan.End - scan.Start));
            if (options.DiagnosticOrientations is { } orientations)
            {
                if (scans.Count >= orientations.Count || Math.Abs(orientations[scans.Count].Time - scan.End) > .000002)
                    throw new InvalidDataException("Attitude diagnostic timestamps differ from the raw scan ends.");
                Quaternion fixedOrientation = orientations[scans.Count].Rotation;
                bound = new(fixedOrientation, 0);
                if (stationary || scans.Count == 0) pose = pose with { Orientation = fixedOrientation };
            }
            StonexSample[] points = Downsample(scan, deskew, rotations, reverse);
            if (points.Length < 30)
                throw new InvalidDataException("A Stonex scan has too few distinct points for odometry.");
            float travelled = scans.Count > 0 ? scans[^1].Distance : 0;
            if (stationary || scans.Count == 0) biasFilter?.BreakWindow();
            if (!stationary && scans.Count > 0)
            {
                var index = localMap?.GetIndex(pose.Position, cancellation) ?? RecentIndex(scans, cancellation);
                Vector3[] localPoints = points.Select(point => point.Position).ToArray();
                float radius = .65f;
                bool parallelSearch = options.ReconstructionPacketStride == 1;
                StonexAlignment fit = Register(localPoints, index, pose.Then(delta), radius, bound, parallelSearch);
                if (!Usable(fit))
                {
                    if (localMap != null) index = localMap.GetIndex(pose.Position, cancellation, refresh: true);
                    radius = 1.2f;
                    fit = Register(localPoints, index, pose, radius, bound, parallelSearch);
                }
                if (!Usable(fit))
                    throw new InvalidDataException($"Stonex odometry lost tracking near scan {scans.Count + 1:N0} (overlap {fit.Overlap:P0}, RMS {fit.Rms:0.000} m).");
                if (options.UseSurfaceFusion && gyroBias.ObservationSeconds > 0 && synchronizedBodyStep.HasValue && bound is { } gyroPrior)
                {
                    var candidate = StonexSurfaceRegistration.Refine(localPoints, index, fit, radius, gyroPrior, cancellation, out int planes);
                    if (candidate is { } surface && Usable(surface))
                    {
                        fit = surface;
                        surfaceRefined++;
                        if (planes == 0) surfaceWithoutPlanes++;
                    }
                }
                travelled += (fit.Pose.Position - pose.Position).Length;
                pose = fit.Pose;
                if (biasFilter != null && synchronizedBodyStep.HasValue && bodyDelta is { } rawStep)
                    biasFilter.ObserveMotion(rawStep, (previousOrientation.Inverted() * pose.Orientation).Normalized(), scan.End - scan.Start);
                else biasFilter?.BreakWindow();
                worstRms = Math.Max(worstRms ?? 0, fit.Rms);
                if (scans.Count % LoopPeriodScans == 0)
                    DetectLoop(localPoints, pose, travelled);
            }

            bool retainPoints = !options.TrajectoryOnly || localMap == null || scans.Count % LoopPeriodScans == 0;
            rotationTrace?.Add((stationary, synchronizedBodyStep.HasValue ? bound?.Origin : null));
            scans.Add(new(scan.Start, scan.End, pose, retainPoints ? points : [], travelled, scan.GyroDelta));
            vehicleGyroSteps?.Add(synchronizedBodyStep is { } measuredStep
                ? new StonexVehicleGyroStep(measuredStep, scan.End - scan.Start) : null);
            localMap?.Add(pose, points);
        }

        StonexAlignment Register(Vector3[] points, PointSpatialIndex index, StonexPose initial, float radius,
            StonexRotationBound? bound, bool parallelSearch)
        {
            var fit = StonexRegistration.Align(points, index, initial, radius, cancellation, bound, parallelSearch);
            if (!options.UsePlaneRegistration || !Usable(fit)) return fit;
            // Point-to-point matching fixes the position along featureless corridors; the surfaces then refine it.
            var surface = StonexRegistration.AlignPlanes(points, index, fit.Pose, radius, cancellation, bound);
            if (!Usable(surface)) return fit;
            surfaceRefined++;
            return surface;
        }

        void DetectLoop(Vector3[] points, StonexPose pose, float travelled)
        {
            var candidates = Enumerable.Range(0, scans.Count / LoopPeriodScans)
                .Select(index => index * LoopPeriodScans)
                .Where(index => travelled - scans[index].Distance >= 12)
                .Select(index => (Index: index, Separation: (pose.Position - scans[index].Pose.Position).LengthSquared))
                .Where(candidate => candidate.Separation <= 9)
                .OrderBy(candidate => candidate.Separation).Take(3);
            foreach (var candidate in candidates)
            {
                LocatedScan previous = scans[candidate.Index];
                Vector3[] priorPoints = previous.Points.Select(point => previous.Pose.Transform(point.Position)).ToArray();
                var index = new PointSpatialIndex(priorPoints, cancellation: cancellation);
                StonexAlignment fit = StonexRegistration.Align(points, index, pose, 0.7f, cancellation);
                if (fit.Overlap < 0.55f || fit.Rms > 0.24f) continue;
                constraints.Add(new(candidate.Index, scans.Count, fit.Pose.RelativeTo(previous.Pose), 5));
                break;
            }
        }
    }

    private static void ReadClassified(StonexScanSource source, StonexSlamOptions options, Action<StonexScan, bool> addScan,
        Action<int> progress, CancellationToken cancellation, bool readAcceleration = false)
    {
        int windowSize = readAcceleration ? ScansPerMotionCheck : Math.Max(1, (int)Math.Round(1.6 / options.FrameSeconds));
        var window = new List<StonexScan>(windowSize);
        StonexScan[]? pendingFirst = null;
        Vector3[]? previousGeometry = null;
        bool lastWindowWasStationary = false;
        bool previousWindowRotated = false;
        source.Read(options, scan =>
        {
            window.Add(scan);
            if (window.Count == windowSize) ProcessWindow();
        }, progress, cancellation, readAcceleration);
        if (window.Count > 0) ProcessWindow();
        if (pendingFirst != null)
            foreach (StonexScan scan in pendingFirst) addScan(scan, false);

        void ProcessWindow()
        {
            // Detect rotation faster than the stationary I2000 noise floor (radians per second).
            bool rotated = window.Any(scan => scan.GyroAngle > ResolvedAngularRate * (scan.End - scan.Start)) ||
                (source.Mount != null && HasResolvedRotation(window));
            Vector3[] geometry = rotated ? [] : StationaryGeometry(window);
            if (previousGeometry == null)
            {
                pendingFirst = window.ToArray();
            }
            else
            {
                bool fullWindow = window.Count == windowSize;
                bool stationary = !rotated && !previousWindowRotated && (fullWindow || lastWindowWasStationary) && SimilarWithoutMotion(geometry, previousGeometry) &&
                    (!fullWindow || SimilarWithoutMotion(previousGeometry, geometry));
                if (pendingFirst != null)
                {
                    foreach (StonexScan scan in pendingFirst) addScan(scan, stationary);
                    pendingFirst = null;
                }
                foreach (StonexScan scan in window) addScan(scan, stationary);
                lastWindowWasStationary = stationary;
            }
            previousGeometry = geometry;
            previousWindowRotated = rotated;
            window.Clear();
        }

        bool SimilarWithoutMotion(Vector3[] from, Vector3[] to)
        {
            if (Math.Min(from.Length, to.Length) < 300) return false;
            var index = new PointSpatialIndex(to, cancellation: cancellation);
            int matched = 0;
            foreach (Vector3 point in from)
                if (index.TryNearest(point, .25f, out _)) matched++;
            return matched >= from.Length * 0.66;
        }
    }

    private static bool Usable(StonexAlignment fit) => fit.Overlap >= 0.22f && fit.Rms <= 0.45f;

    private static PointSpatialIndex RecentIndex(List<LocatedScan> scans, CancellationToken cancellation)
    {
        var local = new Dictionary<Voxel, Vector3>();
        for (int i = Math.Max(0, scans.Count - LocalScans); i < scans.Count; i++)
            AddPoints(local, scans[i].Pose, scans[i].Points);
        return new PointSpatialIndex(local.Values.ToArray(), cancellation: cancellation);
    }

    private static void AddPoints(Dictionary<Voxel, Vector3> local, StonexPose pose, StonexSample[] points)
    {
        foreach (StonexSample point in points)
        {
            Vector3 world = pose.Transform(point.Position);
            local.TryAdd(Voxel.Of(world, VoxelSize), world);
        }
    }

    internal static bool HasResolvedRotation(IReadOnlyList<StonexScan> window)
    {
        Quaterniond orientation = Quaterniond.Identity;
        double lastEnd = double.NaN;
        foreach (StonexScan scan in window)
        {
            if (scan.GyroDelta is not { } delta)
            {
                lastEnd = double.NaN;
                continue;
            }
            if (double.IsNaN(lastEnd) || Math.Abs(scan.Start - lastEnd) > .0001)
                orientation = Quaterniond.Identity;
            orientation = (orientation * delta).Normalized();
            lastEnd = scan.End;
            // The chord at the far edge of the stationary cloud exceeds one voxel.
            if (2 * StationaryRange * orientation.Xyz.Length > StationaryVoxelSize) return true;
        }
        return false;
    }

    private static Vector3[] StationaryGeometry(List<StonexScan> window)
    {
        var voxels = new Dictionary<Voxel, Vector3>();
        foreach (StonexScan scan in window)
        foreach (StonexSample point in scan.MotionPoints ?? scan.Points)
        {
            float range = point.Position.LengthSquared;
            if (range >= 4 && range <= StationaryRange * StationaryRange)
                voxels.TryAdd(Voxel.Of(point.Position, StationaryVoxelSize), point.Position);
        }
        return voxels.Values.ToArray();
    }

    internal static StonexSample[] Downsample(StonexScan scan, StonexPose delta, StonexScanRotations? rotations, bool reverse)
    {
        var voxels = new Dictionary<Voxel, StonexSample>();
        StonexPose backwards = StonexPose.Identity.RelativeTo(delta);
        foreach (StonexSample point in scan.Points)
        {
            double fromAnchor = reverse ? point.Time - scan.Start : scan.End - point.Time;
            float fraction = (float)Math.Clamp(fromAnchor / (scan.End - scan.Start), 0, 1);
            Vector3 position = rotations == null
                ? StonexPose.Interpolate(StonexPose.Identity, backwards, fraction).Transform(point.Position)
                : Vector3.Transform(point.Position, rotations.AtFraction(1 - fraction)) + fraction * backwards.Position;
            voxels.TryAdd(Voxel.Of(position, VoxelSize), point with { Position = position });
        }
        return voxels.Values.ToArray();
    }

    private static void WriteOutput(string output, PointCloudDataset? data, List<LocatedScan> scans, StonexPose[] trajectory,
        bool writeGyro, bool reverse, IReadOnlyList<StonexStationaryBlock>? blocks,
        List<(bool Stationary, Quaternion? Prediction)>? rotationTrace, CancellationToken cancellation)
    {
        string parent = Path.GetDirectoryName(output) ?? throw new IOException("Choose a directory below a volume root.");
        Directory.CreateDirectory(parent);
        string staging = Path.Combine(parent, $".cloudscope-slam-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        try
        {
            if (data != null)
            {
                using FileStream map = File.Create(Path.Combine(staging, "map.ply"));
                PointCloudExporter.Write(map, data, PointCloudExportFormat.PlyBinary, cancellation: cancellation);
            }
            using (var poses = new StreamWriter(Path.Combine(staging, "trajectory.csv")))
            {
                poses.WriteLine("unix_time_utc,x_m,y_m,z_m,qx,qy,qz,qw");
                for (int i = 0; i < scans.Count; i++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    Vector3 p = trajectory[i].Position;
                    Quaternion q = trajectory[i].Orientation;
                    poses.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"{(reverse ? scans[i].Start : scans[i].End):F6},{p.X:R},{p.Y:R},{p.Z:R},{q.X:R},{q.Y:R},{q.Z:R},{q.W:R}"));
                }
            }
            if (rotationTrace != null)
            {
                using var trace = new StreamWriter(Path.Combine(staging, "rotation_trace.csv"));
                trace.WriteLine("start_unix_time_utc,end_unix_time_utc,stationary,pred_qx,pred_qy,pred_qz,pred_qw,icp_qx,icp_qy,icp_qz,icp_qw");
                for (int i = 0; i < scans.Count; i++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var scan = scans[i];
                    var (stationary, prediction) = rotationTrace[i];
                    // Prediction starts at the preceding accepted ICP pose. Scan.Pose
                    // precedes vehicle refinement and pose graph optimization.
                    string predicted = prediction is { } p
                        ? FormattableString.Invariant($"{p.X:R},{p.Y:R},{p.Z:R},{p.W:R}") : ",,,";
                    var q = scan.Pose.Orientation;
                    trace.WriteLine(FormattableString.Invariant($"{scan.Start:F6},{scan.End:F6},{(stationary ? 1 : 0)},{predicted},{q.X:R},{q.Y:R},{q.Z:R},{q.W:R}"));
                }
            }
            if (blocks != null)
            {
                using var observations = new StreamWriter(Path.Combine(staging, "stationary_imu.csv"));
                observations.WriteLine("start_unix_time_utc,end_unix_time_utc,body_ax_m_s2,body_ay_m_s2,body_az_m_s2,body_wx_rad_s,body_wy_rad_s,body_wz_rad_s");
                foreach (var block in blocks)
                {
                    cancellation.ThrowIfCancellationRequested();
                    Vector3 a = block.Acceleration, w = block.GyroRate;
                    observations.WriteLine(FormattableString.Invariant($"{block.Start:F6},{block.End:F6},{a.X:R},{a.Y:R},{a.Z:R},{w.X:R},{w.Y:R},{w.Z:R}"));
                }
            }
            if (writeGyro)
            {
                using var gyro = new StreamWriter(Path.Combine(staging, "gyro_deltas.csv"));
                gyro.WriteLine("start_unix_time_utc,end_unix_time_utc,imu_dqx,imu_dqy,imu_dqz,imu_dqw");
                foreach (LocatedScan scan in scans)
                {
                    cancellation.ThrowIfCancellationRequested();
                    gyro.Write(string.Create(CultureInfo.InvariantCulture, $"{scan.Start:F6},{scan.End:F6}"));
                    gyro.WriteLine(scan.GyroDelta is { } q
                        ? string.Create(CultureInfo.InvariantCulture, $",{q.X:R},{q.Y:R},{q.Z:R},{q.W:R}") : ",,,,");
                }
            }
            cancellation.ThrowIfCancellationRequested();
            if (Directory.Exists(output)) Directory.Delete(output);
            Directory.Move(staging, output);
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
    }

    private static Quaterniond ToDouble(Quaternion q) => new(q.X, q.Y, q.Z, q.W);

    private sealed record LocatedScan(double Start, double End, StonexPose Pose, StonexSample[] Points, float Distance, Quaterniond? GyroDelta);

    internal sealed class LocalMap
    {
        private readonly Dictionary<Voxel, Vector3> _points = new();
        private PointSpatialIndex? _index;
        private Vector3 _indexCenter;
        private int _scanCount, _indexedScanCount;

        public void Add(StonexPose pose, StonexSample[] scan)
        {
            AddPoints(_points, pose, scan);
            _scanCount++;
        }

        public PointSpatialIndex GetIndex(Vector3 position, CancellationToken cancellation, bool refresh = false)
        {
            cancellation.ThrowIfCancellationRequested();
            if (_index != null && (position - _indexCenter).LengthSquared < 1 &&
                (_scanCount == _indexedScanCount || (!refresh && _scanCount >= LocalScans && _scanCount - _indexedScanCount < 4)))
                return _index;
            // Retain the first observation of each voxel while it is within sensor range.
            foreach (var entry in _points)
                if ((entry.Value - position).LengthSquared > StonexScanSource.MaximumRange * StonexScanSource.MaximumRange)
                    _points.Remove(entry.Key);
            _index = new PointSpatialIndex(_points.Values.ToArray(), cancellation: cancellation);
            _indexCenter = position;
            _indexedScanCount = _scanCount;
            return _index;
        }
    }

    private readonly record struct Voxel(int X, int Y, int Z)
    {
        public static Voxel Of(Vector3 point, float size) =>
            new((int)MathF.Floor(point.X / size), (int)MathF.Floor(point.Y / size), (int)MathF.Floor(point.Z / size));
    }
}
