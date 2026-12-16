using System.Globalization;
using CloudScope.Spatial;
using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

public static partial class StonexSlam
{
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
        StonexSubmapFit? submapFit = null;
        StonexIntraScan? motion = null;
        string? clockReport = null;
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
                        localMode: options.LateralConstraint ? StonexLocalMode.Lateral :
                            options.PoseFusion ? StonexLocalMode.Pose :
                            options.LocalFusion ? StonexLocalMode.Full : StonexLocalMode.Off);
                if (options.SubmapRegistration && keyframeFit is { Rejection: null })
                {
                    var sampling = options with { UseMountCalibration = true, FrameSeconds = .1, ReconstructionPacketStride = 1 };
                    var maps = StonexSubmaps.Build(track, times, blocks, options.LongRangeRegistration, options.PlaneConfidence,
                        options.ContinuousGnss ? rawDirectory : null,
                        observe => new StonexScanSource(rawDirectory, sampling).Read(sampling, observe,
                            null, cancellation, readGyro: false), cancellation, out motion);
                    if (motion != null)
                        clockReport = maps.ClockReport(options.MultiScaleGnss) + " ";
                    submapFit = StonexSubmapSolver.Refine(maps, track, times, blocks, cancellation,
                        options.MultiScaleGnss, options.DeformGnss, options.RobustGnss, options.StrainGnss);
                }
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
            cancellation, null, refine, planeSupport, () => motion);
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
        return result with { GravityBlocks = blocks.Count, BiasSchedule = schedule, HybridFit = hybridFit,
            KeyframeFit = keyframeFit, SubmapReport = submapFit.HasValue ? clockReport + submapFit.Value : null };

        static StonexPose ToPose(StonexSmootherScan s) =>
            new((Vector3)s.Position, new Quaternion((Vector3)s.Orientation.Xyz, (float)s.Orientation.W));
    }
}
