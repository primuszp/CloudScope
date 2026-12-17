using System.Buffers.Binary;
using System.Globalization;
using CloudScope;
using CloudScope.Commands;
using CloudScope.Loading;
using CloudScope.Loading.Stonex;
using CloudScope.Spatial;
using CloudScope.Ui;
using OpenTK.Mathematics;

internal static class StonexSlamChecks
{
    // Replays the same core reconstruction used by STONEXSLAM for reference comparisons.
    public static void Replay(string survey, string output, string start, string duration, string mode,
        string? orientationFile, (string Start, string Duration)? warmup, bool traceRotations = false)
    {
        var options = mode.ToUpperInvariant() switch
        {
            // Levelled output for georeferencing: one rigid turn onto the mean stop vertical.
            "VEHICLETURNLEVEL" => new StonexSlamOptions { UseVehicleTurn = true, UseGlobalStopLevel = true },
            "VEHICLETURNPLANE" => new StonexSlamOptions { UseVehicleTurn = true, UsePlaneRegistration = true },
            "GOPOSTPLANE" => new StonexSlamOptions
            {
                UseMountCalibration = true, UseGyroBiasFilter = true, UseGlobalStopLevel = true,
                GyroBiasRandomWalk = 7e-4, UsePlaneRegistration = true
            },
            "GYROATTITUDE" => new StonexSlamOptions { UseMountCalibration = true, UseGyroAttitude = true },
            "GYROBIASFILTER" => new StonexSlamOptions { UseMountCalibration = true, UseGyroBiasFilter = true },
            "GYROSMOOTHED" => new StonexSlamOptions { UseGyroBiasSmoother = true },
            "GYROSMOOTHEDGNSS" => new StonexSlamOptions { UseGyroBiasSmoother = true, SmootherUsesGnss = true },
            // Vendor-engine stages observed in black-box runs: stop-calibrated start, LiDAR-led attitude with a
            // bias that follows a step within seconds, and one rigid levelling to the mean stop vertical.
            "GOPOST" or "GOPOSTSLOW" or "GOPOSTFAST" => new StonexSlamOptions
            {
                UseMountCalibration = true, UseGyroBiasFilter = true, UseGlobalStopLevel = true,
                GyroBiasRandomWalk = mode.ToUpperInvariant() switch { "GOPOSTSLOW" => 2e-4, "GOPOSTFAST" => 2e-3, _ => 7e-4 }
            },
            "GYROATTITUDE10" or "GYROATTITUDE30" => new StonexSlamOptions
            {
                UseMountCalibration = true, UseGyroAttitude = true,
                GyroAttitudeRefinementRadiansPerSecond = StonexSlam.GyroRefinementRadiansPerSecond * (mode.EndsWith("10") ? .1f : .3f)
            },
            "VEHICLETURNDENSE" or "VEHICLETURNDENSEHALF" => new StonexSlamOptions
            {
                UseVehicleTurn = true, FrameSeconds = .1, ReconstructionPacketStride = 1, TrajectoryOnly = true,
                HalveVehicleIcpCorrection = mode.Equals("VehicleTurnDenseHalf", StringComparison.OrdinalIgnoreCase)
            },
            "VEHICLETURNGRAVITY" => new StonexSlamOptions { UseVehicleTurn = true, UseStopGravity = true },
            "DENSEVEHICLE" or "DENSEVEHICLEFIXEDMOTION" => new StonexSlamOptions { UseVehicle = true, ReconstructionPacketStride = 5 },
            "DENSEREVERSEVEHICLE" => new StonexSlamOptions { ReverseVehicleReplay = true, ReconstructionPacketStride = 5 },
            "VEHICLETURNDENSEGNSS" => StonexSlamMode.Find(mode).Options with { TrajectoryOnly = true },
            _ => StonexSlamMode.Find(mode).Options
        };
        options = options with
        {
            TraceRotations = traceRotations,
            StartSeconds = double.Parse(start, NumberStyles.Float, CultureInfo.InvariantCulture),
            DurationSeconds = double.Parse(duration, NumberStyles.Float, CultureInfo.InvariantCulture)
        };
        if (!double.IsFinite(options.StartSeconds) || options.StartSeconds < 0 ||
            !double.IsFinite(options.DurationSeconds) || options.DurationSeconds < 0)
            throw new ArgumentException("Replay start and duration must be finite and nonnegative.");
        if (options.UsesSurveyCalibration && (warmup.HasValue || orientationFile != null))
            throw new ArgumentException($"{mode} uses its own survey calibration. Use --stonex-replay for this mode.");
        if (orientationFile != null)
        {
            options = options with { DiagnosticOrientations = ReadOrientations(orientationFile) };
            output = Path.Combine(output, "attitude-diagnostic");
            Console.WriteLine($"Fixed-orientation diagnostic output in {output}");
        }
        if (warmup is { } earlier)
        {
            var prefix = options with
            {
                StartSeconds = double.Parse(earlier.Start, NumberStyles.Float, CultureInfo.InvariantCulture),
                DurationSeconds = double.Parse(earlier.Duration, NumberStyles.Float, CultureInfo.InvariantCulture)
            };
            if (prefix.DurationSeconds <= 0 ||
                prefix.StartSeconds + prefix.DurationSeconds > options.StartSeconds)
                throw new ArgumentException("The gyro warm-up must finish before the target interval.");
            var prior = StonexSlam.Reconstruct(survey, Path.Combine(output, "warmup"), prefix);
            if (prior.BiasObservationSeconds <= 0)
                throw new InvalidDataException("The earlier interval had no accepted stationary gyro observations.");
            options = options with { PriorBias = prior.BiasObservations };
            output = Path.Combine(output, "bias-diagnostic");
            Vector3 rate = prior.BodyGyroBiasRadiansPerSecond * (180f / MathF.PI);
            Console.WriteLine(FormattableString.Invariant(
                $"Initial body gyro bias (deg/s) {rate.X:F6} {rate.Y:F6} {rate.Z:F6} from {prior.BiasObservationSeconds:F1} s."));
        }
        var result = StonexSlam.Reconstruct(survey, output, options);
        if (options.UseGnssCourse) ReportCourse(result.CourseFit);
        if (result.AdaptiveGnssReport is { } report) Console.WriteLine(report);
        if (result.HybridReport is { } hybrid) Console.WriteLine(hybrid);
        if (result.KeyframeReport is { } joint) Console.WriteLine(joint);
        if (result.SubmapReport is { } submaps) Console.WriteLine(submaps);
        if (options.UseSurfaceFusion) Console.WriteLine($"Surface refined {result.SurfaceRefinedScans} scans, {result.SurfaceScansWithoutPlanes} without planar support.");
        if (options.UsesVehicleEstimator) Console.WriteLine($"{mode} applied gyro refinement on {result.VehicleRefinedScans} scans.");
        if (options.UseGyroBiasFilter)
        {
            var u = result.BiasFilterUpdates;
            Vector3 b = result.BodyGyroBiasRadiansPerSecond * 1000;
            Console.WriteLine(FormattableString.Invariant(
                $"Gyro-bias filter: {u.Stops} stops ({u.RejectedStops} rejected), {u.Windows} motion windows ({u.RejectedWindows} rejected); final bias {b.X:F4} {b.Y:F4} {b.Z:F4} mrad/s."));
        }
        if (result.BiasSchedule is { } schedule)
        {
            static string Range(IEnumerable<double> v) => FormattableString.Invariant($"[{v.Min() * 1000:+0.000;-0.000},{v.Max() * 1000:+0.000;-0.000}]");
            var a = schedule.AccelerometerBias;
            Console.WriteLine(FormattableString.Invariant(
                $"Gyro-bias smoother: {schedule.Knots.Length} knots, {schedule.Stops} stops, {schedule.LidarScans} LiDAR scans, {schedule.CourseSamples} course samples, {schedule.Iterations} iterations; gravity mismatch median {schedule.GravityMedian:F4} max {schedule.GravityMax:F4} m/s^2; accelerometer bias {a.X:F4} {a.Y:F4} {a.Z:F4} m/s^2; course offset {schedule.CourseOffset * 180 / Math.PI:F2} deg, residual median {schedule.CourseMedianDegrees:F2} deg."));
            Console.WriteLine("Bias mrad/s min/max: " + string.Join(" ", Enumerable.Range(0, 3).Select(k => Range(schedule.Bias.Select(b => k == 0 ? b.X : k == 1 ? b.Y : b.Z)))));
        }
        if (result.CalibrationReport != null) Console.WriteLine(result.CalibrationReport);
        if (options.UseStopGravity) Console.WriteLine($"Stop gravity levelling used {result.StopGravityObservations} pose observations.");
        if (options.UseGlobalStopLevel) Console.WriteLine(FormattableString.Invariant(
            $"Global stop levelling used {result.GlobalLevelObservations} pose observations and turned the map by {result.GlobalLevelRadians * 180 / Math.PI:F4} deg."));
        if (options.UsesSurveyCalibration) Console.WriteLine($"Survey calibration used {result.GravityBlocks} stationary gravity blocks and constrained {result.GravityConstrainedScans} scans.");
        Console.WriteLine(FormattableString.Invariant(
            $"{result.Scans} poses, {result.Points} points, {result.Loops} loop constraints, {result.GyroCoveredScans} gyro-covered scans, {result.BiasObservationSeconds:F1} s of bias observations."));
    }

    private static void ReportCourse(StonexCourseFit fit) => Console.WriteLine(FormattableString.Invariant(
        $"Applied GNSS course drift {fit.Rate * 180000 / Math.PI:F6} deg/1000 moving seconds; {fit.TrainingBins} training, {fit.ValidationBins} validation windows, {fit.SupportingFolds} supporting omissions."));

    private const string TrajectoryHeader = "unix_time_utc,x_m,y_m,z_m,qx,qy,qz,qw";

    private static IEnumerable<double[]> Rows(string file, string header)
    {
        using var reader = File.OpenText(file);
        if (reader.ReadLine() != header) throw new InvalidDataException($"Unexpected header in {file}");
        while (reader.ReadLine() is { } line)
        {
            var row = line.Split(',').Select(s => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();
            if (row.Length != 8 || !row.All(double.IsFinite)) throw new InvalidDataException($"Invalid row in {file}");
            yield return row;
        }
    }

    private static (StonexPose[] Poses, double[] Times) ReadTrack(string path)
    {
        var poses = new List<StonexPose>();
        var times = new List<double>();
        foreach (var r in Rows(path, TrajectoryHeader))
        {
            var q = new Quaternion((float)r[4], (float)r[5], (float)r[6], (float)r[7]);
            if (Math.Abs(q.LengthSquared-1) > .0001 || times.Count > 0 && r[0] <= times[^1])
                throw new InvalidDataException("Invalid trajectory quaternion or timestamp.");
            times.Add(r[0]);
            poses.Add(new(new((float)r[1], (float)r[2], (float)r[3]), q));
        }
        if (poses.Count < 2) throw new InvalidDataException("Expected at least two poses.");
        return (poses.ToArray(), times.ToArray());
    }

    internal static void FactoryGnss(string survey, string replay, string output, bool useGnss)
    {
        var source = new StonexScanSource(survey, StonexSlamMode.Find("FactoryYaml").Options);
        var frame = System.Text.Json.JsonSerializer.Deserialize<StonexFrameInfo>(
            File.ReadAllText(Path.Combine(replay, StonexFrameInfo.FileName)), StonexDeviceProfile.Json);
        if (frame != StonexFrameInfo.From(source, false))
            throw new InvalidDataException("Expected a matching FactoryYaml trajectory and beam calibration.");
        var (poses, times) = ReadTrack(Path.Combine(replay, "trajectory.csv"));
        Console.WriteLine(StonexFactoryGnss.Refine(survey, source.Mount!, poses, times, default, useGnss));
        WriteTrack(output, poses, times);
    }

    private static void WriteTrack(string output, StonexPose[] track, double[] times)
    {
        using var writer = new StreamWriter(File.Open(output, FileMode.CreateNew));
        writer.WriteLine(TrajectoryHeader);
        for (int i = 0; i < track.Length; i++)
        {
            var (p,q) = track[i];
            writer.WriteLine(FormattableString.Invariant($"{times[i]:F6},{p.X:R},{p.Y:R},{p.Z:R},{q.X:R},{q.Y:R},{q.Z:R},{q.W:R}"));
        }
    }

    private static void ReadReturns(string returns, Action<StonexScan> observe)
    {
        using var reader = new BinaryReader(new BufferedStream(File.OpenRead(returns), 1 << 20));
        if (!reader.ReadBytes(8).AsSpan().SequenceEqual("X200XYZI"u8)) throw new InvalidDataException("Expected X200XYZI returns.");
        var buffer = Array.Empty<byte>();
        while (reader.BaseStream.Position < reader.BaseStream.Length)
        {
            double start = reader.ReadDouble(), end = reader.ReadDouble();
            int count = reader.ReadInt32();
            if (!double.IsFinite(start) || !double.IsFinite(end) || !(end > start) || end - start > .101)
                throw new InvalidDataException("Expected 100 ms LiDAR blocks.");
            if (count < 1 || count > 1000000) throw new InvalidDataException("Invalid return count.");
            int bytes = 17 * count;
            if (buffer.Length < bytes) buffer = new byte[bytes];
            reader.BaseStream.ReadExactly(buffer.AsSpan(0, bytes));
            int n = Math.Min(StonexSubmaps.MaxPoints, count);
            var points = new StonexSample[n];
            for (int i = 0; i < n; i++)
            {
                int j = 17 * StonexSubmaps.SampleIndex(i, count);
                points[i] = new(new(BitConverter.ToSingle(buffer, j), BitConverter.ToSingle(buffer, j + 4),
                    BitConverter.ToSingle(buffer, j + 8)), buffer[j + 16], start + BitConverter.ToSingle(buffer, j + 12));
            }
            observe(new(start, end, points, null));
        }
    }

    internal static void Submap(string trajectory, string returns, string stationary, string output,
        bool longRange, bool splits, bool planeConfidence, string? survey = null, bool multiScale = false,
        bool deform = false, bool shifted = false, bool robust = false, bool strain = false)
    {
        var (track, times) = ReadTrack(trajectory);
        var stops = ReadStops(stationary);
        var maps = StonexSubmaps.Build(track, times, stops, longRange, planeConfidence, survey,
            observe => ReadReturns(returns, observe), default, out var motion);
        if (motion != null) Console.WriteLine(maps.ClockReport(multiScale));
        var original = splits ? track.ToArray() : null;
        var fit = StonexSubmapSolver.Refine(maps, track, times, stops, default, multiScale, deform, robust, strain);
        if (motion == null) WriteTrack(output, track, times);
        else
        {
            WriteTrack(output + ".anchors.csv", track, times);
            motion.Write(output, track, times, default);
        }
        Console.WriteLine(fit);
        if (original == null) return;

        // Keep validation observations fixed. Drop one spatial group from training
        // at a time and always solve from the same uncorrected trajectory.
        var reduced = new StonexSubmaps(original, times, longRange, planeConfidence, motion);
        for (int group = 0; group < 10; group++)
        {
            reduced.Matches.Clear();
            foreach (var m in maps.Matches)
            {
                var p = shifted ? m.Centre + new Vector3d(.5, .5, .5) : m.Centre;
                uint hash = StonexSubmaps.SpatialHash((int)Math.Floor(p.X), (int)Math.Floor(p.Y), (int)Math.Floor(p.Z));
                if (m.Holdout || hash / 5 % 10 != group) reduced.Matches.Add(m);
            }
            var candidate = original.ToArray();
            var split = StonexSubmapSolver.Refine(reduced, candidate, times, stops, default, multiScale, deform, robust, strain);
            string file = output + $".omit-{group}.csv";
            if (motion == null) WriteTrack(file, candidate, times);
            else motion.Write(file, candidate, times, default);
            Console.WriteLine($"Omit {group}: {split}");
        }
    }

    public static void JointKeyframes(string primary, string dense, string output, string? stationary = null,
        string? motionSurvey = null, bool fusion = false, bool allowScale = true, StonexLocalMode localMode = StonexLocalMode.Off)
    {
        var (track, times) = ReadTrack(primary);
        var (other, epochs) = ReadTrack(dense);
        var fixes = fusion && motionSurvey != null ? StonexGnssCourse.ReadFixes(motionSurvey, default) : null;
        var fit = StonexJointKeyframes.Refine(track, times, other, epochs, stationary == null ? null : ReadStops(stationary),
            default, motionSurvey, fixes, allowScale, localMode);
        if (fit.Rejection != null) throw new InvalidDataException(fit.ToString());
        WriteTrack(output, track, times);
        fit.Horizontal?.Local?.Write(output + ".weights.csv", default);
        Console.WriteLine(fit);
    }

    private static List<StonexStationaryBlock> ReadStops(string path)
    {
        var blocks = new List<StonexStationaryBlock>();
        foreach (var r in Rows(path,
                     "start_unix_time_utc,end_unix_time_utc,body_ax_m_s2,body_ay_m_s2,body_az_m_s2,body_wx_rad_s,body_wy_rad_s,body_wz_rad_s"))
        {
            if (r[1] <= r[0] || blocks.Count > 0 && r[0] < blocks[^1].End-.0001)
                throw new InvalidDataException("Invalid stationary block interval.");
            blocks.Add(new(r[0], r[1], new((float)r[2], (float)r[3], (float)r[4]), new((float)r[5], (float)r[6], (float)r[7])));
        }
        return blocks;
    }

    public static void RefineSavedCourse(string? survey, string replay, string output,
        (string Gravity, string Gnss)? smoothed = null, (string Adaptive, string Plane)? hybridInput = null,
        bool measureSupport = false, string? supportCsv = null)
    {
        var (track, stamps) = ReadTrack(Path.Combine(replay, "trajectory.csv"));
        var blocks = ReadStops(Path.Combine(replay, "stationary_imu.csv"));
        if (measureSupport)
        {
            ArgumentNullException.ThrowIfNull(survey);
            var support = new StonexPlaneSupport(track, stamps, blocks);
            var options = new StonexSlamOptions { UseMountCalibration = true, DurationSeconds = 0 };
            new StonexScanSource(survey, options).Read(options, support.Observe, null, default, readGyro: false);
            var scores = support.Complete();
            using var file = new StreamWriter(File.Open(output, FileMode.CreateNew));
            file.WriteLine("unix_time_utc,plane_support");
            for (int i = 0; i < stamps.Length; i++)
                file.WriteLine(FormattableString.Invariant($"{stamps[i]:F6},{scores[i]:R}"));
            Console.WriteLine(FormattableString.Invariant($"{scores.Length} scans, mean support {scores.Average():F2}."));
            return;
        }
        if (hybridInput is { } hybrid)
        {
            LoadMatchingTrack(hybrid.Plane);
            var planes = track;
            LoadMatchingTrack(hybrid.Adaptive);
            double[]? scores = null;
            if (supportCsv != null)
            {
                using var input = File.OpenText(supportCsv);
                if (input.ReadLine() != "unix_time_utc,plane_support") throw new InvalidDataException("Expected plane support CSV.");
                scores = new double[track.Length];
                for (int i = 0; i < stamps.Length; i++)
                {
                    if (input.ReadLine()?.Split(',') is not [var time, var value] ||
                        double.Parse(time, CultureInfo.InvariantCulture) != stamps[i])
                        throw new InvalidDataException("Plane support timestamps must match the trajectory.");
                    scores[i] = double.Parse(value, CultureInfo.InvariantCulture);
                }
                if (input.ReadLine() != null) throw new InvalidDataException("Trailing plane support rows.");
            }
            var hybridFit = StonexHybridRegistration.Refine(track, planes, stamps, blocks, default, scores);
            Console.WriteLine(hybridFit);
            hybridFit.Weights?.Write(output + ".weights.csv", default);
        }
        else if (survey == null) throw new ArgumentNullException(nameof(survey));
        else if (smoothed is { } paths)
        {
            var fixes = StonexGnssCourse.ReadFixes(survey, default);
            var support = StonexAdaptiveCourse.Assess(track, stamps, blocks, fixes, default);
            var chosen = support.Accepted ? paths.Gnss : paths.Gravity;
            LoadMatchingTrack(Path.Combine(chosen, "trajectory.csv"));
            Console.WriteLine(StonexAdaptiveCourse.Refine(track, stamps, blocks, fixes, support, default));
        }
        else ReportCourse(StonexGnssCourse.Refine(track, stamps, blocks, StonexGnssCourse.ReadFixes(survey, default), default));

        void LoadMatchingTrack(string path)
        {
            var (loaded, epochs) = ReadTrack(path);
            if (!stamps.SequenceEqual(epochs)) throw new InvalidDataException("Replay scan times must match.");
            track = loaded;
        }
        WriteTrack(output, track, stamps);
    }

    /// <summary>Adjusts a saved trajectory onto surveyed ground targets, optionally holding one target out.</summary>
    public static void AdjustSavedControl(string trajectory, string stationary, string observations, string output,
        string exclude, string walk)
    {
        static IEnumerable<string[]> Rows(string file, string header)
        {
            using var reader = File.OpenText(file);
            if (reader.ReadLine() != header) throw new InvalidDataException($"Unexpected header in {file}");
            while (reader.ReadLine() is { } line) yield return line.Split(',');
        }
        static double D(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

        var times = new List<double>();
        var poses = new List<StonexPose>();
        foreach (var r in Rows(trajectory, "unix_time_utc,x_m,y_m,z_m,qx,qy,qz,qw"))
        {
            times.Add(D(r[0]));
            poses.Add(new(new((float)D(r[1]), (float)D(r[2]), (float)D(r[3])),
                new Quaternion((float)D(r[4]), (float)D(r[5]), (float)D(r[6]), (float)D(r[7])).Normalized()));
        }
        var blocks = Rows(stationary, "start_unix_time_utc,end_unix_time_utc,body_ax_m_s2,body_ay_m_s2,body_az_m_s2,body_wx_rad_s,body_wy_rad_s,body_wz_rad_s")
            .Select(r => new StonexStationaryBlock(D(r[0]), D(r[1]), new((float)D(r[2]), (float)D(r[3]), (float)D(r[4])),
                new((float)D(r[5]), (float)D(r[6]), (float)D(r[7])))).ToList();
        var all = Rows(observations, "id,unix_time_utc,body_x_m,body_y_m,body_z_m,survey_e_m,survey_n_m,survey_h_m")
            .Select(r => new StonexControlObservation(r[0], D(r[1]), new(D(r[2]), D(r[3]), D(r[4])), new(D(r[5]), D(r[6]), D(r[7]))))
            .ToList();
        if (exclude != "-" && all.All(t => t.Id != exclude)) throw new ArgumentException($"Unknown target {exclude}.");
        var used = all.Where(t => t.Id != exclude).ToList();
        var track = poses.ToArray();
        // walk is "auto", "rotation" or "rotation,length" in rad^2/s and 1/s.
        double[] walks;
        if (walk == "auto")
        {
            var (chosen, rms) = StonexControlPoints.CrossValidate(track, times, used, blocks);
            walks = [chosen.Rotation, chosen.Length];
            walk = FormattableString.Invariant($"{chosen.Rotation:G3},{chosen.Length:G3} (leave-one-out 3D RMS {rms:F3} m)");
        }
        else walks = walk.Split(',').Select(D).ToArray();
        var fit = StonexControlPoints.Adjust(track, times, used, blocks, walks[0], walks.Length > 1 ? walks[1] : 0);
        using (var writer = new StreamWriter(File.Open(output, FileMode.CreateNew)))
        {
            writer.WriteLine("unix_time_utc,x_m,y_m,z_m,qx,qy,qz,qw");
            for (int i = 0; i < track.Length; i++)
            {
                var (pos, q) = track[i];
                writer.WriteLine(FormattableString.Invariant($"{times[i]:F6},{pos.X:R},{pos.Y:R},{pos.Z:R},{q.X:R},{q.Y:R},{q.Z:R},{q.W:R}"));
            }
        }
        // The similarity maps map coordinates into the survey frame: s * R * x + t.
        var m = fit.Rotation;
        File.WriteAllLines(output + ".fit.csv", ["scale,r11,r12,r13,r21,r22,r23,r31,r32,r33,tx,ty,tz", string.Join(",",
            new[] { fit.Scale, m.M11, m.M12, m.M13, m.M21, m.M22, m.M23, m.M31, m.M32, m.M33,
                fit.Translation.X, fit.Translation.Y, fit.Translation.Z }.Select(v => v.ToString("R", CultureInfo.InvariantCulture)))]);
        Console.WriteLine(FormattableString.Invariant($"Survey yaw {fit.Yaw * 180 / Math.PI:F4} deg, scale {(fit.Scale - 1) * 1e6:F0} ppm, accelerometer bias {fit.AccelerometerBias.X:F3} {fit.AccelerometerBias.Y:F3} {fit.AccelerometerBias.Z:F3} m/s^2, {used.Count} targets, walk {walk}"));
        foreach (var t in all)
        {
            var e = fit.ToSurvey(StonexControlPoints.Locate(track, times, t.Time, t.Body)) - t.Surveyed;
            Console.WriteLine(FormattableString.Invariant(
                $"{(t.Id == exclude ? "held" : "used")} {t.Id}: dE {e.X:F3} dN {e.Y:F3} dH {e.Z:F3} m"));
        }
    }

    private static List<(double, Quaternion)> ReadOrientations(string path)
    {
        using var reader = File.OpenText(path);
        if (reader.ReadLine() != "unix_time_utc,qx,qy,qz,qw")
            throw new InvalidDataException("Expected a timestamped attitude diagnostic CSV.");
        var rows = new List<(double, Quaternion)>();
        double previous = double.NegativeInfinity;
        while (reader.ReadLine() is { } line)
        {
            double[] v = line.Split(',').Select(s => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();
            if (v.Length != 5 || !v.All(double.IsFinite) || v[0] <= previous)
                throw new InvalidDataException("Invalid diagnostic timestamp or quaternion.");
            Quaternion q = new((float)v[1], (float)v[2], (float)v[3], (float)v[4]);
            if (Math.Abs(q.LengthSquared - 1) > .0001f || rows.Count == 0 && q.Xyz.Length > .00001f)
                throw new InvalidDataException("Diagnostic orientations must be unit quaternions relative to the first scan.");
            rows.Add((v[0], q.Normalized()));
            previous = v[0];
        }
        return rows;
    }

    public static void Run(Action<string, bool, string> check)
    {
        var encoder = new EncoderSample(0, 2047);
        double wrapped = encoder.AngleAt(new EncoderSample(.001, 0), .0005, 2048);
        check("Stonex rotor interpolation crosses the tick wrap along the short arc",
            Math.Abs(wrapped - 2047.5 * (2 * Math.PI / 2048)) < 1e-10, "");

        CheckStationaryRotation(check);
        CheckGyroBias(check);
        CheckGravityProfile(check);
        CheckGyroBiasFilter(check);
        CheckGyroBiasSmoother(check);
        CheckVehicleTrajectory(check);
        CheckGnssCourse(check);
        CheckAdaptiveGnss(check);
        CheckStopGravity(check);
        CheckControlPoints(check);
        CheckReverseDeskew(check);
        CheckLocalMap(check);
        CheckConstrainedRegistration(check);
        CheckPlaneRegistration(check);
        CheckHybridRegistration(check);
        CheckAdaptivePlaneWeights(check);
        CheckJointKeyframes(check);
        CheckMotionHeight(check);
        CheckHorizontalFusion(check);
        CheckLocalFusion(check);
        CheckPoseFusion(check);
        CheckLateralConstraint(check);
        CheckSubmaps(check);
        CheckContinuousMotion(check);
        CheckMultiScale(check);
        CheckRobustHorizontal(check);
        CheckLocalStrain(check);
        CheckSurfaceRegistration(check);

        // These independent samples come from held-out laser echoes and poses of SLAM_PRJ_002.
        var mount = StonexDeviceProfile.Registered.Single(x => x.Serial == "X200GO2601217").Mount;
        Vector3 body = mount.Project(new(-14.390874f, 2.582684f, -2.683417f), 3.784927f);
        check("Calibrated head and encoder geometry recover a matched LAS return in body coordinates",
            (body - new Vector3(-.365090f, -10.982891f, 10.135977f)).Length < .10f, body.ToString());
        Quaternion turn = mount.BodyDelta(new(.40449570, .04209724, .52639558, .74667178));
        Quaternion referenceTurn = new(.23391024f, -.02869735f, -.62086606f, .74765487f);
        Quaternion difference = referenceTurn.Inverted() * turn;
        check("Calibrated gyro preserves the axis and sign of the held-out turn",
            2 * Math.Atan2(difference.Xyz.Length, Math.Abs(difference.W)) < Math.PI / 180, turn.ToString());

        var random = new Random(163);
        Vector3[] points = Enumerable.Range(0, 180).Select(_ =>
            new Vector3(random.NextSingle() * 8, random.NextSingle() * 6, random.NextSingle() * 5)).ToArray();
        var expected = new StonexPose(new Vector3(.15f, -.11f, .03f), Quaternion.FromAxisAngle(new Vector3(1, 2, 3).Normalized(), .05f));
        var reference = new PointSpatialIndex(points.Select(expected.Transform).ToArray());
        StonexAlignment fit = StonexRegistration.Align(points, reference, StonexPose.Identity, .7f, default);
        check("Stonex registration estimates a known six-degree rigid motion",
            (fit.Pose.Position - expected.Position).Length < .001f &&
            (fit.Pose.Transform(new Vector3(1, 2, 3)) - expected.Transform(new Vector3(1, 2, 3))).Length < .001f &&
            fit.Overlap > .99f && fit.Rms < .001f, fit.ToString());

        var graph = Enumerable.Range(0, 8).Select(i =>
            new StonexPose(new Vector3(i == 7 ? .8f : i, 0, 0), Quaternion.Identity)).ToArray();
        StonexPoseGraph.Optimize(graph, [new(0, 7, StonexPose.Identity, 5)], default);
        check("A loop constraint closes drift with the first pose fixed",
            graph[0] == StonexPose.Identity && graph[^1].Position.Length < .05f && graph[4].Position.X < 4, "");

        string directory = Path.Combine(Path.GetTempPath(), $"cloudscope-stonex-slam-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            WriteCapture(directory);
            CheckMotionSampling(directory, check);
            using (var recording = new StonexLidarRecording(Path.Combine(directory, "scan.fmlidar")))
            {
                StonexLidarPacket packet = recording.Read(210);
                double unix = new DateTimeOffset(2026, 7, 7, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
                check("Hesai packet decoding preserves subsecond UTC time, sequence, return mode and firing time",
                    Math.Abs(packet.UnixTime - (unix + .210)) < 1e-6 && packet.Sequence == 210 &&
                    packet.Echoes == 3 && Math.Abs(packet.FiringOffsetSeconds(0, 0) + .000044) < 1e-10, "");
            }
            using var viewer = new ViewerController(640, 480, new HeadlessBackend());
            viewer.Load();
            var commands = new ViewerCommandDispatcher(viewer);
            var messages = new List<string>();
            viewer.BackgroundMessage += messages.Add;
            string output = Path.Combine(directory, "results");
            foreach (string mode in new[] { "Calibrated", "Timed", "TwoPass", "Vehicle", "VehicleTurn", "VehicleTurnDenseGnss", "ReverseVehicle", "Surface" })
            {
                messages.Clear();
                string rejectedOutput = output + "-" + mode;
                commands.Execute($"STONEXSLAM \"{directory}\" \"{rejectedOutput}\" 0 1 {mode}");
                viewer.ProcessingCompletion.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
                viewer.UpdateFrame(1f / 60, new ViewerKeyboardState());
                check($"{mode} selects the instrument profile and refuses a mismatched sensor before publishing",
                    !Directory.Exists(rejectedOutput) && messages.Any(m => m.Contains("No measured mounting profile")), string.Join("\n", messages));
            }
            CommandResult result = commands.Execute($"STONEXSLAM \"{directory}\" \"{output}\" 0 0");
            viewer.ProcessingCompletion.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
            viewer.UpdateFrame(1f / 60, new ViewerKeyboardState());
            string map = Path.Combine(output, "map.ply");
            check("The STONEXSLAM command reconstructs raw sensor captures into a readable PLY and pose CSV",
                result.Status == CommandStatus.Ended && File.Exists(map) && PlyPointCloudLoader.Load(map).LoadedCount > 100 &&
                File.ReadLines(Path.Combine(output, "trajectory.csv")).Count() >= 4, string.Join("\n", messages));

            CheckGyro(directory, check);
            CheckFactoryGnss(directory, check);
            result = commands.Execute($"STONEXSLAM \"{directory}\" \"{output}-gyro\" 0 0 Gyro");
            viewer.ProcessingCompletion.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
            viewer.UpdateFrame(1f / 60, new ViewerKeyboardState());
            check("Gyro mode reconstructs with synchronized gyro coverage",
                result.Status == CommandStatus.Ended && messages.Any(m => m.Contains("Gyro coverage 15/15 scans")) &&
                File.ReadAllLines(Path.Combine(output + "-gyro", "gyro_deltas.csv")).Length == 16, string.Join("\n", messages));
            File.WriteAllBytes(Path.Combine(directory, "scan.fmimr"), [1, 2]);
            result = commands.Execute($"STONEXSLAM \"{directory}\" \"{output}-lidar\" 0 0 Lidar");
            viewer.ProcessingCompletion.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
            viewer.UpdateFrame(1f / 60, new ViewerKeyboardState());
            check("Explicit Lidar reconstructs even with an unreadable optional IMU",
                result.Status == CommandStatus.Ended && File.Exists(Path.Combine(output + "-lidar", "map.ply")), result.Message);

            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            string abandoned = Path.Combine(directory, "cancelled");
            bool interrupted = false;
            try { StonexSlam.Reconstruct(directory, abandoned, new(), cancellation: cancelled.Token); }
            catch (OperationCanceledException) { interrupted = true; }
            check("Cancelled Stonex reconstruction publishes no output", interrupted && !Directory.Exists(abandoned), "");
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static void CheckFactoryGnss(string directory, Action<string, bool, string> check)
    {
        StonexPose[] original =
        [
            new(new(3, 5, 1), Quaternion.Identity),
            new(new(5, 5, 1), Quaternion.Identity),
            new(new(5, 5, 1), Quaternion.Identity),
            new(new(6, 5, 1), Quaternion.Identity)
        ];
        var turn = Quaternion.FromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
        var result = StonexFactoryGnss.Transport(original,
            [(0, Quaternion.Identity), (1, turn), (2, turn), (3, turn)]);
        check("FactoryGnss rotates body steps at their midpoint and keeps held positions and origin",
            result[0] == original[0] && (result[1].Position - new Vector3(3 + MathF.Sqrt(2), 5 + MathF.Sqrt(2), 1)).Length < 1e-5 &&
            result[1].Position == result[2].Position && (result[3].Position - result[2].Position - Vector3.UnitY).Length < 1e-5, "");

        string yaml = Path.Combine(directory, "slam_calib.yaml");
        string previous = File.ReadAllText(yaml);
        try
        {
            File.AppendAllText(yaml, "    sn: X200GO-TEST\n    pcl2imuR: [0,0,0,1]\n    pcl2imuT: [0,0,0.12]\n");
            string output = Path.Combine(directory, "factory-fusion");
            var options = StonexSlamMode.Find("FactoryGnss").Options;
            var replay = StonexSlam.Reconstruct(directory, output, options);
            check("FactoryGnss runs on unseen X200GO calibration and reports insufficient stationary coverage",
                replay.CalibrationReport?.Contains("Kept FactoryYaml") == true && File.Exists(Path.Combine(output, "map.ply")),
                replay.CalibrationReport ?? "");
            bool rejected = false;
            string repeat = Path.Combine(directory, "twice.csv");
            try { FactoryGnss(directory, output, repeat, true); }
            catch (InvalidDataException) { rejected = true; }
            check("A FactoryGnss replay cannot be used as fresh FactoryYaml odometry", rejected && !File.Exists(repeat), "");
        }
        finally { File.WriteAllText(yaml, previous); }
    }

    private static void CheckMotionSampling(string directory, Action<string, bool, string> check)
    {
        var options = new StonexSlamOptions { DurationSeconds = 1 };
        var sparse = new List<StonexScan>();
        var dense = new List<StonexScan>();
        var source = new StonexScanSource(directory, options);
        source.Read(options, sparse.Add, null, default);
        source.Read(options with { ReconstructionPacketStride = 5 }, dense.Add, null, default);
        check("Denser Stonex mapping preserves the time, order and values of the original motion samples",
            sparse.Count > 0 && sparse.Count == dense.Count && sparse.Zip(dense).All(pair =>
                pair.First.Start == pair.Second.Start && pair.First.End == pair.Second.End &&
                pair.Second.Points.Length > pair.First.Points.Length &&
                pair.Second.MotionPoints is { } motion && motion.SequenceEqual(pair.First.Points)), "");
    }

    private static void CheckGnssCourse(Action<string, bool, string> check)
    {
        var directory = Directory.CreateTempSubdirectory("cloudscope-rmc-");
        try
        {
            string data = "GNRMC,120000.50,A,4730,N,01600,E,10.0,90,070726,,,A";
            static string Valid(string payload) => "$" + payload + $"*{payload.Aggregate(0, (v, c) => v ^ c):X2}";
            File.WriteAllText(Path.Combine(directory.FullName, "test_Rtk.dfnav"),
                "prefix" + Valid(data) + "\r\n" + Valid(data) + "\r\n" +
                Valid(data).Replace("120000", "120001") + "\r\n" + Valid(data.Replace("120000.50,A,", "120002.50,V,")));
            var read = StonexGnssCourse.ReadFixes(directory.FullName, default);
            check("Stonex RMC decoding checks validity, time, speed, bearing and duplicate epochs",
                read.Length == 1 && read[0].Time == new DateTimeOffset(2026, 7, 7, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds()+.5 &&
                Math.Abs(read[0].Speed-10*1852d/3600) < 1e-10 && Math.Abs(read[0].Bearing-Math.PI/2) < 1e-10, "");
            File.AppendAllText(Path.Combine(directory.FullName, "test_Rtk.dfnav"),
                "\r\n" + Valid(data.Replace("120000", "120001").Replace("01600", "01600.001")) +
                "\r\n" + Valid(data.Replace("120000", "120002").Replace("4730", "4760")));
            var positions = StonexGnssCourse.ReadFixes(directory.FullName, default);
            check("RMC east/north uses minutes and rejects an invalid latitude without losing course",
                positions.Length == 3 && positions[0].EastNorth == Vector2d.Zero &&
                positions[1].EastNorth is { X: > 1.24 and < 1.27, Y: > -.001 and < .001 } &&
                positions[2].EastNorth == null, "");
        }
        finally { directory.Delete(recursive: true); }

        // Constant-speed eastward travel, ten seconds at rest, and a known yaw drift while moving.
        const double drift = .00008;
        var times = Enumerable.Range(0, 901).Select(i => (double)i).ToArray();
        var poses = new StonexPose[times.Length];
        var fixes = new StonexCourseFix[times.Length];
        poses[0] = StonexPose.Identity;
        int moving = 0;
        for (int i = 1; i < times.Length; i++)
        {
            bool held = i > 450 && i <= 460;
            if (!held) moving++;
            var q = Quaternion.FromAxisAngle(Vector3.UnitZ, (float)(drift*moving));
            var mid = Quaternion.Slerp(poses[i-1].Orientation, q, .5f);
            poses[i] = new(poses[i-1].Position + (held ? Vector3.Zero : Vector3.Transform(3*Vector3.UnitX, mid)), q);
            fixes[i] = new(i, held ? 0 : 3, Math.PI/2);
        }
        StonexStationaryBlock[] stops = [new(450,460,Vector3.UnitZ*9.81f,Vector3.Zero)];
        var rejected = poses.ToArray();
        // Reverse the apparent GNSS drift on the validation half.
        var inconsistent = fixes.Select(f => f.Time > 460 ? f with { Bearing = Math.PI/2-drift*2*(f.Time-10) } : f).ToArray();
        var rejectedFit = StonexGnssCourse.Refine(rejected, times, stops, inconsistent, default);
        check("GNSS course rejects drift unsupported by later fixes and preserves every pose",
            rejectedFit.Rate == 0 && rejected.SequenceEqual(poses), "");
        var increasing = fixes.Select(f => f.Time > 460
            ? f with { Bearing = f.Bearing + .5 * drift * (f.Time - 460) } : f).ToArray();
        var refit = StonexGnssCourse.Refine(poses.ToArray(), times, stops, increasing, default);
        check("GNSS course includes later fixes when estimating a confirmed drift",
            refit.SupportingFolds >= 2 && refit.Rate > 1.1 * drift && refit.Rate < 1.4 * drift, refit.ToString());
        var fit = StonexGnssCourse.Refine(poses, times, stops, fixes, default);
        check("GNSS course recovers moving-time yaw drift and holds position throughout a stop",
            Math.Abs(fit.Rate-drift) < 1e-6 && fit.SupportingFolds >= 2 &&
            poses[460] == poses[450] && (poses[^1].Position-3*moving*Vector3.UnitX).Length < .2, fit.ToString());
    }

    private static void CheckAdaptiveGnss(Action<string, bool, string> check)
    {
        var times = Enumerable.Range(0, 1201).Select(i => (double)i).ToArray();
        var truth = times.Select(t => new StonexPose(new((float)(3 * t), 0, 0), Quaternion.Identity)).ToArray();
        var poses = truth.ToArray();
        StonexGnssCourse.Reproject(poses, Vector3d.UnitZ, i => i * .000024, default);
        StonexStationaryBlock[] blocks = [new(0, 5, Vector3.UnitZ, default), new(598, 603, Vector3.UnitZ, default),
            new(1195, 1200, Vector3.UnitZ, default)];
        var fixes = times.Select(t => new StonexCourseFix(t, 3, 0)
            { EastNorth = new Vector2d(300, 3 * t - 120) }).ToArray();
        var noEvidence = StonexHorizontalFusion.SmoothedYawShare(truth, poses, times, Vector3d.UnitZ, [], default);
        var tie = StonexHorizontalFusion.SmoothedYawShare(truth, truth, times, Vector3d.UnitZ, fixes, default);
        var measured = StonexHorizontalFusion.SmoothedYawShare(truth, poses, times, Vector3d.UnitZ, fixes, default);
        check("FactoryGnss retains inertial yaw unless held-out GNSS positions support a change",
            noEvidence == (0, 1d) && tie.Share == 1 && measured.Share == 0 && measured.Windows == 40,
            $"{noEvidence}, {tie}, {measured}");
        var support = StonexAdaptiveCourse.Assess(poses, times, blocks, fixes, default);
        var track = poses.ToArray();
        var fit = StonexAdaptiveCourse.Refine(track, times, blocks, fixes, support, default);
        check("Adaptive course removes slow yaw drift and preserves the local origin and step lengths",
            support.Accepted && fit.Votes == 3 && fit.AppliedDegrees > 1 && track[0] == poses[0] &&
            Math.Abs(track[^1].Position.Y) < Math.Abs(poses[^1].Position.Y) * .25 &&
            Enumerable.Range(1, track.Length - 1).All(i => Math.Abs((track[i].Position - track[i-1].Position).Length - 3) < .001),
            fit.ToString());
        var missing = StonexAdaptiveCourse.Assess(poses, times, blocks, [], default);
        var slow = StonexAdaptiveCourse.Assess(poses, times, blocks,
            fixes.Select(f => f with { Speed = .5 }).ToArray(), default);
        var sparse = StonexAdaptiveCourse.Assess(poses, times, [blocks[0], blocks[^1]], fixes, default);
        var jump = fixes.Select(f => f.Time > 600 ? f with { Bearing = f.Bearing + .4 } : f).ToArray();
        var conflict = StonexAdaptiveCourse.Assess(poses, times, blocks, jump, default);
        track = poses.ToArray();
        StonexAdaptiveCourse.Refine(track, times, blocks, fixes, sparse, default);
        check("Adaptive course rejects missing bearings, gaps in stop coverage and conflicting later bearings",
            !missing.Accepted && !slow.Accepted && !sparse.Accepted && !conflict.Accepted && track.SequenceEqual(poses), "");
        var wrapped = fixes.Select(f => f with { Bearing = 1.5 * Math.PI + .01 - f.Time * .000024 }).ToArray();
        check("Adaptive course treats the two sides of the bearing wrap as neighbours",
            StonexAdaptiveCourse.Assess(poses, times, blocks, wrapped, default).Accepted, "");
        var clean = truth.ToArray();
        var unchanged = StonexAdaptiveCourse.Refine(clean, times, blocks, fixes, support, default);
        var noPosition = StonexAdaptiveCourse.Refine(track, times, blocks,
            fixes.Select(f => f with { EastNorth = null }).ToArray(), support, default);
        check("Adaptive course leaves exact motion and bearing-only tracks unchanged",
            unchanged.AppliedDegrees == 0 && clean.SequenceEqual(truth) &&
            noPosition.PositionWindows == 0 && track.SequenceEqual(poses), unchanged.ToString());
        var badMinute = fixes.Select(f => f.Time is >= 300 and < 360
            ? f with { EastNorth = f.EastNorth + new Vector2d(12, 0) } : f).ToArray();
        var isolated = StonexAdaptiveCourse.Refine(clean, times, blocks, badMinute, support, default);
        check("One displaced minute of GNSS positions cannot bend an otherwise straight track",
            isolated.AppliedDegrees == 0 && clean.SequenceEqual(truth), isolated.ToString());
    }

    private static void CheckVehicleTrajectory(Action<string, bool, string> check)
    {
        Vector3 axis = new Vector3(1, 0, 1).Normalized();
        Quaternion roll = Quaternion.FromAxisAngle(axis, .02f);
        Quaternion turning = Quaternion.FromAxisAngle(Vector3.UnitY, .035f);
        Quaternion halfRoll = Quaternion.FromAxisAngle(axis, .01f);
        Vector3 innovation = Vector3.UnitY * .035f + axis * .012f;
        var poses = new StonexPose[61];
        var gyro = new StonexVehicleGyroStep?[poses.Length];
        var expected = new StonexPose[poses.Length];
        var expectedTurn = new StonexPose[poses.Length];
        var expectedHalf = new StonexPose[poses.Length];
        poses[0] = expected[0] = expectedTurn[0] = new(new Vector3(7, 3, -11), Quaternion.FromAxisAngle(Vector3.UnitZ, 1));
        expectedHalf[0] = poses[0];
        for (int i = 1; i < poses.Length; i++)
        {
            // Reverse halfway, and omit one gyro measurement during the turn.
            Vector3 translation = i < 30 ? axis : -axis;
            Quaternion observed = halfRoll * Quaternion.FromAxisAngle(innovation.Normalized(), innovation.Length) * halfRoll;
            double seconds = i % 2 == 0 ? .2 : .1;
            if (i != 17) gyro[i] = new(i % 2 == 0 ? roll : new Quaternion(-roll.Xyz, -roll.W), seconds);
            Quaternion corrected = gyro[i].HasValue ? halfRoll * turning * halfRoll : observed;
            poses[i] = poses[i - 1].Then(MidpointStep(translation, observed));
            expected[i] = expected[i - 1].Then(MidpointStep(translation, corrected));
            double rateRatio = .02 / seconds / StonexSlam.ResolvedAngularRate;
            var heading = Quaternion.FromAxisAngle(Vector3.UnitY, (float)(.035 / (1 + rateRatio * rateRatio)));
            var turnStep = gyro[i].HasValue ? halfRoll * heading * halfRoll : observed;
            expectedTurn[i] = expectedTurn[i - 1].Then(MidpointStep(translation, turnStep));
            Quaternion half = gyro[i].HasValue ? Quaternion.Slerp(roll, turnStep, .5f) : observed;
            expectedHalf[i] = expectedHalf[i - 1].Then(MidpointStep(translation, half));
        }
        var reverse = poses.Reverse().ToArray();
        StonexVehicleGyroStep?[] reverseGyro = [null, .. gyro.Skip(1).Reverse()
            .Select(s => s is { } step ? step with { Rotation = step.Rotation.Inverted() } : (StonexVehicleGyroStep?)null)];
        var shortRun = poses[..12];
        var mixed = Enumerable.Range(0, 61).Select(i => new StonexPose(
            new Vector3((i + 1) / 2, i / 2, 0), Quaternion.Identity)).ToArray();
        var originalMixed = mixed.ToArray();
        var turnPoses = poses.ToArray();
        var halfPoses = poses.ToArray();
        StonexVehicleTrajectory.Refine(halfPoses, gyro, default, Vector3d.UnitY, halveIcpCorrection: true);
        check("Half correction follows the midpoint between gyro and VehicleTurn, retaining body displacements",
            halfPoses.Zip(expectedHalf).All(pair => (pair.First.Position - pair.Second.Position).Length < .0002f &&
                (pair.First.Orientation.Inverted() * pair.Second.Orientation).Xyz.Length < .00002f), "");
        StonexVehicleTrajectory.Refine(turnPoses, gyro, default, Vector3d.UnitY);
        check("VehicleTurn weights heading by angular rate, retains reverse travel and skips missing gyro steps",
            turnPoses.Zip(expectedTurn).All(pair => (pair.First.Position - pair.Second.Position).Length < .0002f &&
                (pair.First.Orientation.Inverted() * pair.Second.Orientation).Xyz.Length < .00002f), "");
        int refined = StonexVehicleTrajectory.Refine(poses, gyro, default);
        check("Vehicle preserves measured roll, transverse turns and unobserved steps while reversing",
            refined == poses.Length - 2 && poses.Zip(expected).All(pair =>
                (pair.First.Position - pair.Second.Position).Length < .0002f &&
                (pair.First.Orientation.Inverted() * pair.Second.Orientation).Xyz.Length < .00002f), $"refined {refined}");
        StonexVehicleTrajectory.Refine(reverse, reverseGyro, default);
        var end = reverse[^1];
        check("Vehicle refinement gives reciprocal poses for the same odometry and inverted gyro steps",
            poses.Select((pose, i) => (Forward: pose.RelativeTo(poses[0]), Reverse: reverse[^(i + 1)].RelativeTo(end)))
                .All(p => (p.Forward.Position - p.Reverse.Position).Length < .0002f &&
                    (p.Forward.Orientation.Inverted() * p.Reverse.Orientation).Xyz.Length < .00002f), "");
        check("Sparse and multidirectional travel keep the original odometry",
            StonexVehicleTrajectory.Refine(shortRun, gyro[..12], default) == 0 &&
            StonexVehicleTrajectory.Refine(mixed, gyro, default) == 0 && mixed.SequenceEqual(originalMixed), "");

        static StonexPose MidpointStep(Vector3 displacement, Quaternion step) =>
            new(Vector3.Transform(displacement, Quaternion.Slerp(Quaternion.Identity, step, .5f)), step);
    }

    private static void CheckStopGravity(Action<string, bool, string> check)
    {
        // A level drive whose estimate rolls 0.01 degrees per 0.2 s scan. Three stops
        // measure the true body up vector (+Z), the first one before any drift.
        const int count = 200;
        var times = Enumerable.Range(0, count).Select(i => i * .2).ToArray();
        var heading = Quaternion.FromAxisAngle(Vector3.UnitZ, .3f);
        var poses = new StonexPose[count];
        bool Stopped(double t) => t <= 4 || t is >= 20 and <= 24 || t >= 35.6;
        float drift = 0;
        for (int i = 0; i < count; i++)
        {
            // Registration holds the attitude while the vehicle stands, so roll accrues only in motion.
            if (i > 0 && !Stopped(times[i])) drift += .01f;
            var roll = Quaternion.FromAxisAngle(Vector3.UnitX, MathHelper.DegreesToRadians(drift));
            poses[i] = new(new Vector3(i * .5f, 0, 0), (roll * heading).Normalized());
        }
        // Positions follow the drifting estimate: each body step is half a metre forward.
        for (int i = 1; i < count; i++)
            poses[i] = poses[i] with { Position = poses[i - 1].Position + Vector3.Transform(Vector3.UnitX * .5f, poses[i - 1].Orientation) };
        var original = poses.ToArray();
        StonexStationaryBlock Block(double start) => new(start, start + 4, new Vector3(0, 0, 9.81f), Vector3.Zero);
        int used = StonexStopGravity.Level(poses, times, [Block(0), Block(20), Block(35.6)], default);

        static float Angle(Vector3 a, Vector3 b) => MathF.Acos(Math.Clamp(Vector3.Dot(a.Normalized(), b.Normalized()), -1f, 1f));
        float StopTilt(int i) => Angle(Vector3.Transform(Vector3.UnitZ, poses[i].Orientation), Vector3.UnitZ);
        float worstStop = new[] { 10, 100, 110, 178, 197 }.Max(StopTilt);
        float stepChange = Enumerable.Range(1, count - 1).Max(i =>
            (poses[i].RelativeTo(poses[i - 1]).Position - original[i].RelativeTo(original[i - 1]).Position).Length);
        float headingChange = Angle(Vector3.Transform(Vector3.UnitX, poses[0].Orientation),
            Vector3.Transform(Vector3.UnitX, original[0].Orientation));
        float midway = StopTilt(150);
        check("Stop gravity levelling removes accumulated roll at stops and keeps body-frame steps and initial heading",
            used == 63 && worstStop < MathHelper.DegreesToRadians(.02f) && stepChange < 1e-4f && headingChange < 1e-5f &&
            midway < MathHelper.DegreesToRadians(.5f),
            string.Create(CultureInfo.InvariantCulture, $"observations {used}, stop tilt {MathHelper.RadiansToDegrees(worstStop):F4} deg, between stops {MathHelper.RadiansToDegrees(midway):F3} deg, step change {stepChange:E2} m, heading {headingChange:E2} rad"));
        check("Stop gravity levelling leaves a trajectory without stops unchanged",
            StonexStopGravity.Level(original.ToArray(), times, [], default) == 0, "");

        // Global levelling: the same drive tilted as a whole by 2 degrees about a horizontal axis. The stops
        // see true up, so one rigid rotation must restore it without turning the heading or the steps.
        var tilt = Quaternion.FromAxisAngle(new Vector3(.6f, .8f, 0), MathHelper.DegreesToRadians(2));
        var level = Enumerable.Range(0, count).Select(i => new StonexPose(new Vector3(i * .5f, i * .1f, 0), heading)).ToArray();
        var tilted = level.Select(p => new StonexPose(Vector3.Transform(p.Position, tilt), (tilt * p.Orientation).Normalized())).ToArray();
        int global = StonexStopGravity.LevelGlobally(tilted, times, [Block(0), Block(20), Block(35.6)], default, out double turned);
        float worstGlobal = Enumerable.Range(0, count).Max(i => Angle(Vector3.Transform(Vector3.UnitZ, tilted[i].Orientation), Vector3.UnitZ));
        float positionError = Enumerable.Range(0, count).Max(i => (tilted[i].Position - level[i].Position).Length);
        float headingError = Angle(Vector3.Transform(Vector3.UnitX, tilted[0].Orientation), Vector3.Transform(Vector3.UnitX, heading));
        check("Global stop levelling turns the whole trajectory rigidly onto the mean stop vertical",
            global == 63 && Math.Abs(turned - MathHelper.DegreesToRadians(2.0)) < 1e-5 && worstGlobal < 1e-5f &&
            positionError < 1e-3f && headingError < 1e-5f,
            string.Create(CultureInfo.InvariantCulture, $"observations {global}, turned {turned * 180 / Math.PI:F5} deg, tilt {worstGlobal:E2} rad, position {positionError:E2} m, heading {headingError:E2} rad"));
        check("Global stop levelling leaves a trajectory without stops unchanged",
            StonexStopGravity.LevelGlobally(level.ToArray(), times, [], default, out _) == 0, "");
    }

    private static void CheckControlPoints(Action<string, bool, string> check)
    {
        // A winding, descending 1200 s drive whose estimate drifts in heading and pitch while
        // moving. Eight plates beside the road are surveyed in a rotated, scaled, offset frame; seven
        // adjust the trajectory, the eighth is held out. Three stops measure the true vertical.
        const int count = 1201;
        var times = Enumerable.Range(0, count).Select(i => (double)i).ToArray();
        bool Stopped(double t) => t <= 5 || t is >= 600 and <= 605 || t >= 1195;
        var truth = new StonexPose[count];
        var estimate = new StonexPose[count];
        double heading = 0;
        float yawDrift = 0, pitchDrift = 0;
        for (int i = 0; i < count; i++)
        {
            heading += .004 * Math.Sin(times[i] / 90);
            var q = Quaternion.FromAxisAngle(Vector3.UnitZ, (float)heading);
            if (i > 0 && !Stopped(times[i])) { yawDrift += 2e-5f; pitchDrift += 1e-5f; }
            var drift = Quaternion.FromAxisAngle(Vector3.UnitZ, yawDrift) * Quaternion.FromAxisAngle(Vector3.UnitY, pitchDrift);
            if (i == 0) { truth[0] = new(Vector3.Zero, q); estimate[0] = truth[0]; continue; }
            var body = Stopped(times[i]) ? Vector3.Zero : new Vector3(2.5f, 0, -.12f);
            truth[i] = new(truth[i - 1].Position + Vector3.Transform(body, truth[i - 1].Orientation), q);
            estimate[i] = new(estimate[i - 1].Position + Vector3.Transform(body, estimate[i - 1].Orientation), (drift * q).Normalized());
        }
        var survey = Matrix3d.CreateRotationZ(.7);
        // The survey grid is also 0.05 % shorter than the odometry, like a projection plus range scale error.
        Vector3d Survey(Vector3d p) => new Vector3d(460000, 260000, 400) + .9995 * new Vector3d(
            survey.M11 * p.X + survey.M21 * p.Y, survey.M12 * p.X + survey.M22 * p.Y, p.Z);
        var targets = new List<StonexControlObservation>();
        for (int k = 0; k < 8; k++)
        {
            int i = 75 + 150 * k;
            var body = new Vector3d(1.5, k % 2 == 0 ? 2.5 : -2.5, -1.6);
            var world = (Vector3d)truth[i].Position + Vector3d.Transform(body, new Quaterniond(truth[i].Orientation.X,
                truth[i].Orientation.Y, truth[i].Orientation.Z, truth[i].Orientation.W));
            targets.Add(new(k.ToString(CultureInfo.InvariantCulture), times[i], body, Survey(world)));
        }
        StonexStationaryBlock Block(double start, double end) => new(start, end,
            Vector3.Transform(new Vector3(0, 0, 9.81f), Quaternion.Invert(truth[(int)start].Orientation)), Vector3.Zero);
        var blocks = new[] { Block(0, 5), Block(600, 605), Block(1195, 1200) };
        var held = targets[3];
        var used = targets.Where(t => t != held).ToArray();
        StonexControlFit Error(StonexPose[] poses, out double error)
        {
            var fit = StonexControlPoints.Adjust(poses, times, used, blocks);
            error = (fit.ToSurvey(StonexControlPoints.Locate(poses, times, held.Time, held.Body)) - held.Surveyed).Length;
            return fit;
        }
        var adjusted = estimate.ToArray();
        var fit = Error(adjusted, out double heldError);
        double worstUsed = fit.Residuals.Max(r => r.Residual.Length);
        // Tilt is judged in the level survey frame, which the similarity may rotate the map into.
        // The co-estimated accelerometer bias lets stops trade a few hundredths of a degree with it.
        double tilt = new[] { 602, 1197 }.Max(i =>
        {
            var p = (Vector3d)adjusted[i].Position;
            var bodyUp = (Vector3d)Vector3.Transform(Vector3.UnitZ, adjusted[i].Orientation);
            return Vector3d.CalculateAngle((fit.ToSurvey(p + bodyUp) - fit.ToSurvey(p)).Normalized(), Vector3d.UnitZ);
        });
        var start = new[] { 0, 1, 2 }.Max(i => (adjusted[i].Position - estimate[i].Position).Length);
        check("Surveyed ground targets correct heading and pitch drift and predict a held-out plate",
            worstUsed < .05 && heldError < .15 && MathHelper.RadiansToDegrees(tilt) < .05 && start < 1e-3,
            string.Create(CultureInfo.InvariantCulture,
                $"used residual max {worstUsed:F3} m, held-out {heldError:F3} m, stop tilt {MathHelper.RadiansToDegrees(tilt):F4} deg, start shift {start:E1} m"));
    }

    private static void CheckReverseDeskew(Action<string, bool, string> check)
    {
        // Track two fixed targets across a 90-degree turn. Each replay must collapse
        // their returns into the same two voxels in its own physical anchor frame.
        var turn = Quaternion.FromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
        var forward = new StonexPose(Vector3.Zero, turn);
        var samples = new List<StonexSample>();
        Vector3[] targets = [new(3.15f, 2.12f, .4f), new(-1.83f, 4.22f, .4f)];
        for (int i = 0; i <= 2; i++)
        {
            Quaternion toBody = Quaternion.Slerp(Quaternion.Identity, turn, i / 2f).Inverted();
            foreach (Vector3 t in targets) samples.Add(new(Vector3.Transform(t, toBody), 5, i / 2.0));
        }
        var scan = new StonexScan(0, 1, samples.ToArray(), null);
        var atStart = StonexSlam.Downsample(scan, StonexPose.Identity.RelativeTo(forward), null, true);
        var atEnd = StonexSlam.Downsample(scan, forward, null, false);
        check("Forward and reverse Stonex deskew anchor the same firings at opposite physical scan boundaries",
            atStart.Length == 2 && atEnd.Length == 2 && targets.Select((target, i) =>
                (atStart[i].Position - target).Length < 1e-5f &&
                (forward.Transform(atEnd[i].Position) - target).Length < 1e-5f).All(ok => ok), "");
    }

    private static void CheckSurfaceRegistration(Action<string, bool, string> check)
    {
        var floor = (from x in Enumerable.Range(-10, 21)
                     from y in Enumerable.Range(-10, 21)
                     select new Vector3(x * .24f, y * .24f, 0)).ToArray();
        Quaternion yaw = Quaternion.FromAxisAngle(Vector3.UnitZ, .02f);
        var gyro = new StonexRotationBound(yaw * Quaternion.FromAxisAngle(Vector3.UnitY, .015f), .04f);
        var match = new StonexAlignment(StonexPose.Identity, 1, 0);
        var plane = StonexSurfaceRegistration.Refine(floor, new PointSpatialIndex(floor), match, .65f, gyro, default, out _)!.Value;
        Vector3 up = Vector3.Transform(Vector3.UnitZ, plane.Pose.Orientation);
        check("A single plane corrects gyro tilt while preserving rotation around its normal",
            (up - Vector3.UnitZ).Length < .001f && (yaw.Inverted() * plane.Pose.Orientation).Xyz.Length < .001f,
            plane.Pose.Orientation.ToString());

        var corner = floor.Concat(floor.Select(p => new Vector3(p.X, -3, p.Y)))
            .Concat(floor.Select(p => new Vector3(3, p.X, p.Y))).ToArray();
        var room = StonexSurfaceRegistration.Refine(corner, new PointSpatialIndex(corner), match, .65f, gyro, default, out _)!.Value;
        check("Three orthogonal surfaces can correct all gyro rotation axes",
            room.Pose.Orientation.Xyz.Length < .001f && room.Pose.Position.Length < .002f && room.Overlap == 1,
            room.Pose.ToString());

        var isolated = Enumerable.Range(0, 21).Select(i => new Vector3((i - 10) * 1.5f, 0, 0)).ToArray();
        var sparse = StonexSurfaceRegistration.Refine(isolated, new PointSpatialIndex(isolated), match, .65f,
            gyro, default, out int planes);
        check("Sparse matching targets preserve the calibrated gyro prediction",
            planes == 0 && sparse is { } held && (gyro.Origin.Inverted() * held.Pose.Orientation).Xyz.Length < 1e-6f, "");
    }

    private static void CheckConstrainedRegistration(Action<string, bool, string> check)
    {
        // A distant patch turns about the scanner. Locking the angle forces ICP
        // to translate the patch to its target centroid instead.
        Vector3[] patch = (from x in Enumerable.Range(18, 5)
                           from y in Enumerable.Range(-2, 5)
                           select new Vector3(x, y, 0)).ToArray();
        Quaternion yaw = Quaternion.FromAxisAngle(Vector3.UnitZ, .015f);
        var target = patch.Select(p => Vector3.Transform(p, yaw)).ToArray();
        var fit = StonexRegistration.Align(patch, new PointSpatialIndex(target), StonexPose.Identity, .6f,
            default, new(Quaternion.Identity, 0));
        Vector3 center = new(20, 0, 0);
        float rms = MathF.Sqrt(patch.Zip(target, (p, t) => (fit.Pose.Transform(p) - t).LengthSquared).Average());
        check("Gyro-constrained ICP translates the weighted centroid using the accepted rotation",
            (fit.Pose.Position - (Vector3.Transform(center, yaw) - center)).Length < .001f &&
            fit.Pose.Orientation == Quaternion.Identity && fit.Overlap == 1 && Math.Abs(fit.Rms - rms) < 1e-5f, fit.ToString());

        var limit = new StonexRotationBound(yaw, .0001f);
        Quaternion candidate = yaw * Quaternion.FromAxisAngle(Vector3.UnitX, .0003f);
        Quaternion clipped = yaw.Inverted() * limit.Apply(new(-candidate.Xyz, -candidate.W));
        check("Rotation bound resolves sub-milliradian angles with either quaternion sign",
            Math.Abs(2 * MathF.Atan2(clipped.Xyz.Length, MathF.Abs(clipped.W)) - limit.Radians) < 1e-6f, clipped.ToString());

        Vector3[] line = Enumerable.Range(1, 40).Select(x => new Vector3(x, 2 * x, 3 * x)).ToArray();
        var singular = StonexRegistration.Align(line, new PointSpatialIndex(line), StonexPose.Identity, .6f, default);
        check("Collinear matches cannot establish a six-degree pose",
            singular.Overlap == 0 && float.IsPositiveInfinity(singular.Rms), singular.ToString());

        Vector3[] narrow = line.Select((p, i) => p + (i % 2 == 0 ? Vector3.UnitY : Vector3.UnitZ) * .05f).ToArray();
        var collapsed = StonexRegistration.Align(narrow, new PointSpatialIndex(line), StonexPose.Identity, .6f, default);
        check("A spread of source returns matched onto a single target line cannot establish a pose",
            collapsed.Overlap == 0 && float.IsPositiveInfinity(collapsed.Rms), collapsed.ToString());

        Vector3 shift = new(.10f, -.05f, .03f);
        Vector3[] contaminated = patch.Select((p, i) => p + shift + (i % 5 == 0 ? .42f * Vector3.UnitX : Vector3.Zero)).ToArray();
        var robust = StonexRegistration.Align(patch, new PointSpatialIndex(contaminated), StonexPose.Identity, .65f,
            default, new(Quaternion.Identity, 0));
        check("Biased in-gate outliers have limited influence while the RMS includes their residuals",
            (robust.Pose.Position - shift).Length < .006f && robust.Overlap == 1 && robust.Rms > .15f, robust.ToString());
    }

    private static void CheckPlaneRegistration(Action<string, bool, string> check)
    {
        // A floor and two walls sampled on a 0.2 m grid. The scan samples the same surfaces half a cell
        // away, so no scan return coincides with a map return and only the surfaces themselves agree.
        static Vector3[] Room(float offset) => (from u in Enumerable.Range(-12, 24)
                                                from v in Enumerable.Range(-12, 24)
                                                let a = u * .2f + offset
                                                let b = v * .2f + offset
                                                from p in new[] { new Vector3(a, b, -1.5f), new Vector3(a, -3, b), new Vector3(3, a, b) }
                                                select p).ToArray();
        Vector3[] map = Room(0);
        var truth = new StonexPose(new(.05f, -.03f, .02f),
            (Quaternion.FromAxisAngle(Vector3.UnitZ, .01f) * Quaternion.FromAxisAngle(Vector3.UnitX, .005f)).Normalized());
        Vector3[] scan = Room(.1f).Select(p => StonexPose.Identity.RelativeTo(truth).Transform(p)).ToArray();
        var fit = StonexRegistration.AlignPlanes(scan, new PointSpatialIndex(map), StonexPose.Identity, .65f, default);
        Quaternion error = (truth.Orientation.Inverted() * fit.Pose.Orientation).Normalized();
        check("Point-to-plane registration recovers a pose between differently sampled surfaces",
            error.Xyz.Length < .0002f && (fit.Pose.Position - truth.Position).Length < .002f && fit.Overlap == 1,
            fit.Pose.ToString());

        var held = StonexRegistration.AlignPlanes(scan, new PointSpatialIndex(map), StonexPose.Identity, .65f, default,
            new(Quaternion.Identity, 0));
        check("Point-to-plane registration keeps an orientation fixed by the gyro bound",
            held.Pose.Orientation == Quaternion.Identity && held.Overlap > .9f, held.Pose.ToString());
    }

    private static void CheckHybridRegistration(Action<string, bool, string> check)
    {
        var times = Enumerable.Range(0, 101).Select(i => (double)i).ToArray();
        StonexStationaryBlock[] stops = [new(0, 2, Vector3.UnitZ, default), new(49, 51, Vector3.UnitZ, default),
            new(98, 100, Vector3.UnitZ, default)];
        var original = times.Select(t => new StonexPose(new((float)t, (float)Math.Sin(t / 10) * 10, 0),
            Quaternion.Identity)).ToArray();
        var planes = original.Select((p, i) => new StonexPose(
            p.Position + new Vector3(.3f, -.4f, .01f * p.Position.X + (i == 42 ? .08f : 0)),
            Quaternion.FromAxisAngle(Vector3.UnitZ, .2f) *
            Quaternion.FromAxisAngle(Vector3.UnitX, i == 42 ? .02f : 0))).ToArray();
        var track = original.ToArray();
        var fit = StonexHybridRegistration.Refine(track, planes, times, stops, default);
        check("Hybrid transfers vertical detail and tilt without importing a rigid grade, translation or yaw",
            fit.Rejection == null && track[0].Position == original[0].Position &&
            Math.Abs(track[^1].Position.Z) < .003 && Math.Abs(track[42].Position.Z - .04) < .003 &&
            Math.Abs(track[42].Orientation.X) > .003 && track.Select((p, i) => p.Position.Xy == original[i].Position.Xy &&
                Math.Abs(p.Orientation.Z) < 1e-6 && Math.Abs(p.Orientation.LengthSquared - 1) < 1e-5).All(b => b),
            fit.ToString());
        track = original.ToArray();
        var sparse = StonexHybridRegistration.Refine(track, planes, times, [stops[0], stops[^1]], default);
        var line = original.Select(p => p with { Position = p.Position.X * Vector3.UnitX }).ToArray();
        var weak = StonexHybridRegistration.Refine(track, line, times, stops, default);
        check("Hybrid keeps the original poses with sparse stops or collinear plane geometry",
            sparse.Rejection != null && weak.Rejection != null && track.SequenceEqual(original), "");
        var broken = planes.ToArray();
        broken[90] = broken[90] with { Position = broken[90].Position + Vector3.UnitZ };
        var rejected = StonexHybridRegistration.Refine(track, broken, times, stops, default);
        check("Late height discontinuity cannot leave a partially corrected trajectory",
            rejected.Rejection != null && track.SequenceEqual(original), rejected.ToString());
        bool cancelled = false;
        try { StonexHybridRegistration.Refine(track, planes, times, stops, new CancellationToken(true)); }
        catch (OperationCanceledException) { cancelled = true; }
        check("Cancelled hybrid registration leaves the input intact", cancelled && track.SequenceEqual(original), "");
    }

    private static void CheckAdaptivePlaneWeights(Action<string, bool, string> check)
    {
        var times = Enumerable.Range(0, 301).Select(i => (double)i).ToArray();
        StonexStationaryBlock[] stops = [new(0, 4, Vector3.UnitZ, default), new(148, 152, Vector3.UnitZ, default),
            new(296, 300, Vector3.UnitZ, default)];
        var track = times.Select(t => new StonexPose(new((float)(t * 3), (float)Math.Sin(t / 10) * 10, 0),
            Quaternion.Identity)).ToArray();
        var planes = track.Select((p, i) => new StonexPose(p.Position + new Vector3(0, 0, .1f * MathF.Sin(i * .05f)),
            Quaternion.FromAxisAngle(Vector3.UnitX, .01f))).ToArray();
        var strong = Enumerable.Repeat(12d, times.Length).ToArray();
        var weak = strong.Select(s => s * .001).ToArray();
        StonexHybridWeights Weights(double[] support) => StonexHybridWeights.Estimate(track, planes, times, stops,
            Vector3d.UnitZ, Vector3d.UnitZ, support, default);
        var a = Weights(strong);
        var b = Weights(weak);
        check("Adaptive height trusts repeatable planes between stops while inconsistent tilt carries little weight",
            a.Height[75] > a.Height[150] && a.Height[75] > b.Height[75] && a.Tilt[75] < .1 &&
            a.Height.All(w => w is >= 0 and <= .85) && a.Tilt.All(w => w is >= 0 and <= .5), "");
        var missing = track.ToArray();
        var rejected = StonexHybridRegistration.Refine(missing, planes, times, stops, default, new double[times.Length]);
        check("No overlapping surfaces leaves every adaptive pose untouched",
            rejected.Rejection != null && missing.SequenceEqual(track), "");
        var refined = track.ToArray();
        var fit = StonexHybridRegistration.Refine(refined, planes, times, stops, default, strong);
        check("Weighted hybrid preserves the initial position and horizontal track while correcting height",
            fit.Weights != null && fit.HeightRms > 0 && refined[0].Position == track[0].Position &&
            refined.Select((p, i) => p.Position.Xy == track[i].Position.Xy).All(same => same), fit.ToString());
        Array.Fill(track, track[119], 120, 10);
        var held = Weights(strong);
        check("Distance smoothing freezes the plane shares while the scanner is held",
            held.Height[119] == held.Height[129] && held.Tilt[119] == held.Tilt[129], "");

        var map = Enumerable.Repeat(StonexPose.Identity, 4).ToArray();
        var monitor = new StonexPlaneSupport(map, [1, 2, 3, 4], [new(1, 2, Vector3.UnitZ, default)]);
        for (int i = 0; i < 4; i++)
        {
            var points = (from x in Enumerable.Range(1, 5) from y in Enumerable.Range(1, 5)
                          select new StonexSample(new(x * .15f, i == 3 ? .2f : y * .15f, i == 2 ? .46f : .4f), 1, i + .5)).ToArray();
            monitor.Observe(new(i, i + 1, points, null));
        }
        var scores = monitor.Complete();
        check("Surface support rewards repeated planes, discounts 6 cm residuals and rejects lines",
            scores[0] == 0 && scores[1] > .99 && Math.Abs(scores[2] - .2) < .001 && scores[3] == 0, "");
    }

    private static void CheckJointKeyframes(Action<string, bool, string> check)
    {
        var times = Enumerable.Range(0, 1001).Select(i => i * .2).ToArray();
        var epochs = Enumerable.Range(0, 2001).Select(i => i * .1).ToArray();
        static StonexPose Pose(double time)
        {
            double s = Math.Clamp(time - 10, 0, 180);
            return new(new((float)(s * 2), (float)(25 * Math.Sin(s / 25)), 0), Quaternion.Identity);
        }
        StonexStationaryBlock[] stops = [new(1, 4, Vector3.UnitZ, default), new(5, 9, Vector3.UnitZ, default),
            new(192, 196, Vector3.UnitZ, default)];
        var weighted = times.Select(Pose).ToArray();
        var frame = new StonexPose(new(2, 3, 5), Quaternion.FromAxisAngle(Vector3.UnitZ, .08f));
        var rigid = epochs.Select(t => frame.Then(Pose(t))).ToArray();
        var track = weighted.ToArray();
        var same = StonexJointKeyframes.Refine(track, times, rigid, epochs, stops, default);
        check("Joint keyframes remove an arbitrary rigid offset and accept unequal sample rates",
            same.Rejection == null && same.Count > 30 && same.PeakCorrection < .0001 &&
            Math.Abs(same.DenseHeightShare - .5) < 1e-6, same.ToString());
        var bent = epochs.Select(t => Pose(t) with
        {
            Position = Pose(t).Position + new Vector3(0, .4f, .4f) * (float)Math.Sin(t / 10),
            Orientation = Quaternion.FromAxisAngle(Vector3.UnitX, (float)(t * .0002))
        }).ToArray();
        track = weighted.ToArray();
        var fit = StonexJointKeyframes.Refine(track, times, bent, epochs, stops, default);
        check("Joint refinement preserves stops and attitude and downweights inconsistent verticals",
            fit.Rejection == null && fit.PeakCorrection > .05 && fit.DenseHeightShare < .1 &&
            track[0] == weighted[0] && track[0] == track[50] && track[950] == track[^1] &&
            track.All(p => p.Orientation == Quaternion.Identity), fit.ToString());
        track = weighted.ToArray();
        var missing = StonexJointKeyframes.Refine(track, times, rigid, epochs, [], default);
        var line = epochs.Select(t => new StonexPose(new((float)t, 0, 0), Quaternion.Identity)).ToArray();
        var singular = StonexJointKeyframes.Refine(track, times, line, epochs, stops, default);
        bool badTime = false, cancelled = false;
        try { StonexJointKeyframes.Refine(track, times, rigid[1..], epochs[1..], stops, default); }
        catch (InvalidDataException) { badTime = true; }
        try { StonexJointKeyframes.Refine(track, times, rigid, epochs, stops, new CancellationToken(true)); }
        catch (OperationCanceledException) { cancelled = true; }
        check("Joint refinement rejects missing gravity, degenerate geometry and incomplete coverage atomically",
            missing.Rejection != null && singular.Rejection != null && badTime && cancelled && track.SequenceEqual(weighted), "");
    }

    private static void CheckHorizontalFusion(Action<string, bool, string> check)
    {
        var options = new StonexSlamOptions().WithHorizontalFusion();
        check("FusionGnss uses motion heights and leaves other estimators opt-in",
            options.HorizontalFusion && options.MotionHeight && options.JointKeyframes && !options.HybridRegistration &&
            !options.WithMotionHeight().HorizontalFusion && !options.WithJointKeyframes().HorizontalFusion, "");

        var times = Enumerable.Range(0, 1200).Select(i => (double)i).ToArray();
        var poses = times.Select(t => new StonexPose(new((float)(3 * t), (float)(50 * Math.Sin(t / 100)), 0),
            Quaternion.Identity)).ToArray();
        static Vector3d Half(int i) => new(0, 2 * Math.Sin(i / 60d), 0);
        StonexCourseFix Fix(int i, double share, double scale)
        {
            var x = (Vector3d)poses[i].Position + 2 * share * Half(i);
            return new(times[i], 3, 0) { EastNorth = new Vector2d(100, 200) + new Vector2d(-x.Y, x.X) * scale };
        }
        StonexHorizontalFit Fit(StonexCourseFix[] fixes, bool scale = true, CancellationToken token = default) =>
            StonexHorizontalFusion.Fit(poses, times, Vector3d.UnitZ, Half, fixes, scale, token);
        var mixed = Enumerable.Range(0, times.Length).Select(i => Fix(i, .7, 1)).ToArray();
        var fit = Fit(mixed);
        check("Horizontal fusion recovers an intermediate dense weight after translation and rotation",
            fit.Windows == 40 && fit.DenseShare == .7 && Math.Abs(fit.ScaleDelta) < 1e-10, fit.ToString());
        var scaled = Enumerable.Range(0, times.Length).Select(i => Fix(i, .5, .9996)).ToArray();
        var corrected = Fit(scaled);
        check("Only stable long chords can change horizontal scale",
            corrected.DenseShare == .5 && Math.Abs(corrected.ScaleDelta + .0004) < 1e-9 &&
            Fit(scaled, false).ScaleDelta == 0 && Fit(scaled[..540]).ScaleDelta == 0 &&
            Fit(Enumerable.Range(0, times.Length).Select(i => Fix(i, .5, 1.01)).ToArray()).ScaleDelta == 0,
            corrected.ToString());
        var sparse = Fit(mixed[..90]);
        var uneven = Fit(mixed.Where((_, i) => i / 60 % 3 != 0).ToArray());
        bool cancelled = false;
        try { Fit(mixed, token: new CancellationToken(true)); }
        catch (OperationCanceledException) { cancelled = true; }
        check("Sparse or missing minutes retain the equal mix and cancellation stops the fit",
            sparse.DenseShare == .5 && sparse.ScaleDelta == 0 && uneven.DenseShare == .5 &&
            uneven.ScaleDelta == 0 && Fit([]).Reason != null && cancelled, "");
    }

    private static void CheckLocalStrain(Action<string, bool, string> check)
    {
        var mode = new StonexSlamOptions().WithStrainGnss();
        check("StrainGnss enables robust refinement and resets with earlier modes",
            mode.StrainGnss && mode.RobustGnss && mode.MultiScaleGnss &&
            !mode.WithRobustGnss().StrainGnss && !mode.WithAdaptiveGnss().StrainGnss, "");
        var up = new Vector3d(0, .6, .8);
        var side = Vector3d.Cross(up, Vector3d.UnitX);
        var route = Enumerable.Range(0, 101).Select(k => 6 * k * Vector3d.UnitX).ToArray();
        var shifts = route.Select(p => .001 * p + .003 * p.X * up + 2 * side).ToArray();
        var axial = StonexSubmapSolver.IntegratedStrain(route, shifts, up, 6, 40);
        check("Signed strain rejects vertical drift and rigid translation in a tilted frame",
            axial[0] == Vector3d.Zero && (axial[^1] - .6 * Vector3d.UnitX).Length < 1e-10, "");
        for (int i = 0; i < route.Length; i++)
            shifts[i] = Math.Min(i, 100 - i) * .006 * Vector3d.UnitX;
        var local = StonexSubmapSolver.IntegratedStrain(route, shifts, up, 6, 40);
        check("Opposite local scale errors cancel globally but remain visible halfway along the route",
            local[50].X > .24 && local[50].X < .3 && local[^1].Length < 1e-10, "");
        var vertical = StonexSubmapSolver.IntegratedStrain(route.Select(p => up * p.X).ToArray(), shifts, up, 6, 40);
        check("Vertical segments supply no horizontal strain", vertical.All(v => v.Length < 1e-10), "");
        Vector3d[] peak = [Vector3d.Zero, .02 * side, .093 * side, .03 * side, Vector3d.Zero];
        StonexSubmapSolver.LimitStrainRate(peak, 6);
        check("Local strain rate limits preserve endpoints and bound the intermediate deformation",
            peak[0] == Vector3d.Zero && peak[^1] == Vector3d.Zero &&
            peak.Zip(peak.Skip(1)).All(pair => (pair.Second - pair.First).Length <= .06), "");
    }

    private static void CheckRobustHorizontal(Action<string, bool, string> check)
    {
        var mode = new StonexSlamOptions().WithRobustGnss();
        check("RobustGnss adds directional refinement only when selected",
            mode.RobustGnss && mode.DeformGnss && mode.MultiScaleGnss &&
            !mode.WithDeformGnss().RobustGnss && !mode.WithAdaptiveGnss().RobustGnss, "");

        var up = new Vector3d(0, .6, .8);
        var across = Vector3d.Cross(up, Vector3d.UnitX);
        var tangent = Vector3d.UnitX + .3 * up;
        var delta = 2 * tangent + .01 * across - up;
        var small = StonexSubmapSolver.CrossTrack(delta, tangent, up, 6);
        var large = StonexSubmapSolver.CrossTrack(delta * 1000, tangent, up, 6);
        check("Cross-track correction respects tilted gravity and is independent of travel direction",
            Math.Abs(Vector3d.Dot(small, up)) < 1e-12 && Math.Abs(Vector3d.Dot(small, tangent)) < 1e-12 &&
            (small - StonexSubmapSolver.CrossTrack(delta, -tangent, up, 6)).Length < 1e-12 &&
            Vector3d.Dot(small, across) > .009, "");
        check("Cross-track outliers saturate and vertical motion has no horizontal tangent",
            large.Length > .059 && large.Length < .06 &&
            StonexSubmapSolver.CrossTrack(delta, up, up, 6) == Vector3d.Zero, "");
    }

    private static void CheckMultiScale(Action<string, bool, string> check)
    {
        var mode = new StonexSlamOptions().WithMultiScaleGnss();
        check("MultiScaleGnss is opt-in and resets with the parent modes",
            mode.MultiScaleGnss && mode.ContinuousGnss && !mode.WithContinuousGnss().MultiScaleGnss &&
            !mode.WithPlaneConfidence().MultiScaleGnss && !mode.WithAdaptiveGnss().MultiScaleGnss, "");

        var times = Enumerable.Range(0, 121).Select(i => (double)i).ToArray();
        var track = times.Select(t => new StonexPose(new((float)t, 0, 0), Quaternion.Identity)).ToArray();
        var maps = new StonexSubmaps(track, times, true, true);
        StonexStationaryBlock[] stops = [new(0, 2, Vector3.UnitZ, default), new(50, 52, Vector3.UnitZ, default),
            new(117, 119, Vector3.UnitZ, default)];
        // All three baseline ranges support a shortening of 800 ppm.
        for (int k = 1; k < maps.Centres.Length; k++)
        for (int gap = 1; gap <= Math.Min(k, 4); gap++)
        for (int j = 0; j < 20; j++)
            maps.Matches.Add(new(k - gap, k, new(6 * k - 3 * gap, 0, 0), Vector3d.UnitX,
                6 * gap * .0008, 0, 6 * (k - gap), 6 * k, j % 4 == 0));

        var poses = track.ToArray();
        var scaleFit = StonexSubmapSolver.Refine(maps, poses, times, stops, default, multiScale: true);
        check("Multi-scale correction shortens an elongated trajectory exactly once without changing height",
            scaleFit.ScaleFit is { } scale && Math.Abs(scale.Delta + .0008) < 1e-8 &&
            Math.Abs(poses[^1].Position.X - 119.904) < .00001 && poses[0].Position == track[0].Position &&
            poses.All(p => p.Position.Z == 0), scaleFit.ToString());
        var vertical = StonexHorizontalScale.Estimate(maps, Vector3d.UnitX, default, out _);
        check("A vertical span supplies no horizontal scale information", vertical.Delta == 0, vertical.ToString());

        for (int i = 0; i < maps.Matches.Count; i++)
        {
            var m = maps.Matches[i];
            maps.Matches[i] = m with { Error = 3 * m.Error };
        }
        var capped = StonexHorizontalScale.Estimate(maps, Vector3d.UnitZ, default, out _);
        check("Large changes are limited to one metre per kilometre", capped.Delta == -.001, capped.ToString());
        for (int i = 0; i < maps.Matches.Count; i++)
        {
            var m = maps.Matches[i];
            if (m.Holdout && m.To - m.From >= 12) maps.Matches[i] = m with { Error = -m.Error };
        }
        var veto = StonexHorizontalScale.Estimate(maps, Vector3d.UnitZ, default, out _);
        check("Contradictory held-out long baselines veto scale without changing the training estimate",
            veto.Delta == 0 && veto.All == capped.All && veto.Long == capped.Long, veto.ToString());

        // The odd number of fine intervals requires interpolation at both grid boundaries.
        var epochs = Enumerable.Range(0, 1027).Select(i => (double)i).ToArray();
        var path = epochs.Select(t => new StonexPose(new((float)t, 0, 0), Quaternion.Identity)).ToArray();
        // The last 180 m need no shortening even though the route as a whole does.
        var partial = new StonexSubmaps(path[..601], epochs[..601], true, true);
        for (int k = 3; k < partial.Centres.Length; k++)
        for (int j = 0; j < 8; j++)
            partial.Matches.Add(new(k - 3, k, new(6 * k - 9, 0, 0), Vector3d.UnitX,
                k <= 70 ? .018 : 0, 0, 6 * (k - 3), 6 * k, j % 4 == 0));
        var tapered = StonexHorizontalScale.Estimate(partial, Vector3d.UnitZ, default, out var offsets);
        check("Scale fades where the measured planes already agree",
            offsets != null && offsets[1].X < -.003 && offsets[^1] == offsets[^2] &&
            tapered.MeanDelta > tapered.Delta && tapered.MeanDelta < 0, tapered.ToString());

        var motion = new StonexIntraScan(epochs.Length, 0);
        motion.Integrate(0, .01, Quaternion.Identity, Quaternion.Identity, Vector3d.UnitZ,
            Enumerable.Repeat(Quaterniond.Identity, StonexIntraScan.Steps).ToArray(),
            Enumerable.Repeat(Vector3d.UnitZ * 9.80665, StonexIntraScan.Steps).ToArray());
        var longMaps = new StonexSubmaps(path, epochs, true, true, motion);
        for (int k = 1; k < longMaps.Centres.Length; k++)
        for (int gap = 1; gap <= Math.Min(k, 3); gap++)
        for (int j = 0; j < 20; j++)
        {
            double arm = j % 2 == 0 ? 8 : -8;
            double yaw = .001 * (Math.Sin(.3 * k) - Math.Sin(.3 * (k - gap)));
            longMaps.Matches.Add(new(k - gap, k, new(6 * k - 3 * gap, arm, 0), Vector3d.UnitX,
                arm * yaw, 0, 6 * (k - gap), 6 * k, j % 5 == 0));
        }
        var fit = StonexSubmapSolver.Refine(longMaps, path, epochs, stops, default, multiScale: true);
        check("Both pose resolutions preserve endpoint anchors and reduce the held-out heading errors",
            longMaps.Continuous && fit.Rejection == null && fit.ScaleFit == null && fit.LongRmsAfter < fit.LongRmsBefore &&
            path[0].Position == Vector3.Zero && path[^1].Position == new Vector3(1026, 0, 0) &&
            path[30].Orientation.Z > .0002, fit.ToString());
        CheckLocalDeformation(check, longMaps, epochs, stops);
    }

    private static void CheckLocalDeformation(Action<string, bool, string> check, StonexSubmaps maps,
        double[] times, StonexStationaryBlock[] stops)
    {
        var mode = new StonexSlamOptions().WithDeformGnss();
        check("DeformGnss enables both resolutions and resets when a parent mode is selected",
            mode.MultiScaleGnss && mode.DeformGnss && !mode.WithMultiScaleGnss().DeformGnss &&
            !mode.WithContinuousGnss().DeformGnss && !mode.WithAdaptiveGnss().DeformGnss, "");

        var centres = maps.Centres;
        var angles = centres.Select(p => new Vector3d(0, .002 * Math.Sin(.04 * p.X), .001 * Math.Cos(.04 * p.X))).ToArray();
        var weights = centres.Select(_ => 1d).ToArray();
        var field = StonexSubmapSolver.LocalRotationField(centres, angles, weights, 3);
        var moved = centres.Select(p => p + new Vector3d(100, 200, -50)).ToArray();
        var shifted = StonexSubmapSolver.LocalRotationField(moved, angles, weights, 3);
        check("Local rotations transfer tilt and heading independently of the coordinate origin",
            field.Max(v => Math.Abs(v.Y)) > .001 && field.Max(v => Math.Abs(v.Z)) > .001 &&
            field.Zip(shifted).All(p => (p.First - p.Second).Length < 1e-10), "");

        StonexPose[] Straight() => times.Select(t => new StonexPose(new((float)t, 0, 0), Quaternion.Identity)).ToArray();
        // A vertical ripple gives the six-component solve a residual that the yaw fit cannot remove.
        for (int k = 2; k < centres.Length; k++)
            for (int j = 0; j < 20; j++)
                maps.Matches.Add(new(k - 2, k, new(6 * k - 6, 0, 0), Vector3d.UnitZ,
                    .005 * Math.Sin(.7 * k), 0, 6 * (k - 2), 6 * k, j % 5 == 0));
        var original = Straight();
        var revised = Straight();
        var parent = StonexSubmapSolver.Refine(maps, original, times, stops, default, multiScale: true);
        var fit = StonexSubmapSolver.Refine(maps, revised, times, stops, default, deform: true);
        check("Joint deformation must improve both held-out RMS values and preserve endpoints and stop tilt",
            fit.Deformed && fit.After < parent.After && fit.RmsAfter < parent.RmsAfter &&
            fit.LongRmsAfter < parent.LongRmsAfter && revised[0].Position == original[0].Position &&
            revised[^1].Position == original[^1].Position && Math.Abs(revised[51].Orientation.Y) < 1e-7 &&
            revised.Any(p => Math.Abs(p.Orientation.Y) > 1e-5), fit.ToString());
        var robust = Straight();
        var directional = StonexSubmapSolver.Refine(maps, robust, times, stops, default, robust: true);
        check("Directional refinement retains stop height and cannot worsen the validated solution",
            directional.Rejection == null && directional.After <= fit.After &&
            directional.LongRmsAfter <= fit.LongRmsAfter && directional.RmsAfter <= fit.RmsAfter &&
            new[] { 1, 51, 118 }.All(i => Math.Abs(robust[i].Position.Z - revised[i].Position.Z) < 1e-6),
            directional.ToString());
        var strain = Straight();
        var adjusted = StonexSubmapSolver.Refine(maps, strain, times, stops, default, strain: true);
        check("Local strain preserves long route endpoints and the accepted validation bounds",
            adjusted.Rejection == null && adjusted.After <= directional.After &&
            adjusted.LongRmsAfter <= directional.LongRmsAfter && adjusted.RmsAfter <= directional.RmsAfter &&
            strain[0].Position == robust[0].Position && strain[^1].Position == robust[^1].Position,
            adjusted.ToString());
        maps.Matches.RemoveAll(m => m.Holdout);
        var unchanged = Straight();
        var rejected = StonexSubmapSolver.Refine(maps, unchanged, times, stops, default, deform: true);
        check("Missing validation planes reject local deformation without modifying any pose",
            !rejected.Deformed && rejected.Rejection != null && unchanged.SequenceEqual(Straight()), rejected.ToString());
        var noSupport = StonexSubmapSolver.Refine(maps, unchanged, times, stops, default, strain: true);
        check("Local strain requires independent validation planes",
            !noSupport.Deformed && noSupport.Rejection != null && unchanged.SequenceEqual(Straight()), noSupport.ToString());
    }

    private static void CheckContinuousMotion(Action<string, bool, string> check)
    {
        var mode = new StonexSlamOptions().WithContinuousGnss();
        check("ContinuousGnss adds time compensation only to the selected plane-confidence replay",
            mode.ContinuousGnss && mode.PlaneConfidence && mode.LongRangeRegistration &&
            !mode.WithPlaneConfidence().ContinuousGnss && !mode.WithAdaptiveGnss().ContinuousGnss, "");

        // A quadratic minimum at +3 ms, with a second independent estimate on the same side.
        var lag = StonexImuSync.Estimate(new Vector3d(169, 9, 49), 200);
        check("Clock correction recovers an interior minimum and rejects flat or conflicting probes",
            Math.Abs(lag - .003) < 1e-10 && StonexImuSync.Select(lag, .0031, .00305) == .003 &&
            StonexImuSync.Select(lag, -.002, 0) == 0 && StonexImuSync.Select(lag, .009, .006) == 0 &&
            StonexImuSync.Select(.011, .011, .011) == 0 &&
            double.IsNaN(StonexImuSync.Estimate(Vector3d.One, 200)) &&
            double.IsNaN(StonexImuSync.Estimate(new(169, 9, 49), 2)), lag.ToString());

        const int steps = StonexIntraScan.Steps;
        const double dt = .2 / steps;
        var motion = new StonexIntraScan(3, 0);
        var turns = Enumerable.Repeat(Quaterniond.Identity, steps).ToArray();
        var gravity = 9.80665 * Vector3d.UnitZ;
        var force = Enumerable.Repeat(gravity + 2 * Vector3d.UnitX, steps).ToArray();
        var a = StonexPose.Identity;
        var b = new StonexPose(new(.04f, 0, 0), Quaternion.Identity);
        motion.Integrate(0, dt, a.Orientation, b.Orientation, Vector3d.UnitZ, turns, force);
        var mid = motion.At(a, b, 0, .5);
        check("Intra-scan acceleration reproduces quadratic displacement while preserving both anchor positions",
            Math.Abs(mid.Position.X - .01) < 1e-7 && motion.At(a, b, 0, 0).Position == a.Position &&
            motion.At(a, b, 0, 1).Position == b.Position && Math.Abs(motion.At(a, b, 1, .5).Position.X - .02) < 1e-7,
            mid.Position.ToString());

        for (int i = 0; i < steps; i++)
        {
            // Add a constant angular bias to a forward turn followed by a reverse turn.
            turns[i] = Quaterniond.FromAxisAngle(Vector3d.UnitZ, dt * (i < steps / 2 ? 1.01 : -.99));
            force[i] = gravity;
        }
        motion.Integrate(1, dt, a.Orientation, b.Orientation, Vector3d.UnitZ, turns, force);
        var point = motion.At(a, b, 1, .5).Transform(Vector3.UnitX);
        check("Continuous deskew removes a constant angular drift and retains the intermediate turn",
            Math.Abs(point.Y - Math.Sin(.1)) < 1e-6 && motion.At(a, b, 1, 1).Orientation == b.Orientation,
            point.ToString());
    }

    private static void CheckSubmaps(Action<string, bool, string> check)
    {
        var options = new StonexSlamOptions().WithSubmapRegistration();
        check("SubmapGnss extends lateral fusion only when requested",
            options.SubmapRegistration && options.LateralConstraint && !options.WithLateralConstraint().SubmapRegistration &&
            !options.WithAdaptiveGnss().SubmapRegistration, "");
        check("Submaps suppress unsupported travel along a wall and ignore horizontal ground",
            StonexSubmapSolver.SupportedDirection(new(0, 0, 1), Vector2d.UnitX) == Vector2d.Zero &&
            StonexSubmapSolver.SupportedDirection(default, Vector2d.UnitY) == Vector2d.Zero &&
            StonexSubmapSolver.SupportedDirection(new(1, 0, 0), Vector2d.One) == Vector2d.UnitX, "");

        var times = Enumerable.Range(0, 121).Select(i => (double)i).ToArray();
        var original = times.Select(t => new StonexPose(new((float)t, 0, 0), Quaternion.Identity)).ToArray();
        var poses = original.ToArray();
        var maps = new StonexSubmaps(poses, times);
        StonexStationaryBlock[] stops = [new(0, 2, Vector3.UnitZ, default), new(50, 52, Vector3.UnitZ, default),
            new(117, 119, Vector3.UnitZ, default)];
        check("Submaps leave an unsupported trajectory untouched",
            StonexSubmapSolver.Refine(maps, poses, times, stops, default).Rejection != null && poses.SequenceEqual(original), "");

        // The same wall observed on either side of a submap boundary with 20 mm of drift.
        foreach (double t in new[] { .1, .2, .3, 6.1, 6.2, 6.3 })
        {
            var points = new StonexSample[16];
            for (int i = 0; i < points.Length; i++)
                points[i] = new(new((float)(11.2 - t + (t > 6 ? .02 : 0)), .05f + .12f * (i % 4),
                    .05f + .12f * (i / 4)), 0, t);
            maps.Observe(new(t, t + .1, points, null), default);
        }
        maps.Complete(default);
        check("Both submap resolutions recover the signed plane separation and share the validation split",
            maps.Matches.Count == 2 && maps.Matches.All(m => Math.Abs(Math.Abs(m.Error) - .02) < 1e-5 &&
            m.Holdout == maps.Matches[0].Holdout), maps.Matches.Count.ToString());

        // Opposite lever arms isolate yaw. Reversing only held-out errors must veto the same fit.
        foreach (bool reversed in new[] { true, false })
        {
            maps.Matches.Clear();
            for (int k = 1; k < maps.Centres.Length; k++)
            for (int r = 0; r < 100; r++)
            {
                double y = r % 2 == 0 ? 9 : -9;
                bool held = r % 5 == 0;
                double yaw = .002 * (Math.Sin(.5 * k) - Math.Sin(.5 * (k - 1)));
                maps.Matches.Add(new(k - 1, k, new(6 * k - 3, y, 0), Vector3d.UnitX,
                    y * yaw * (held && reversed ? -1 : 1), 0, 6 * (k - 1), 6 * k, held));
            }
            var fit = StonexSubmapSolver.Refine(maps, poses, times, stops, default);
            if (reversed)
                check("Held-out planes can veto an adjustment without partial pose changes",
                    fit.After > fit.Before && fit.Rejection != null && poses.SequenceEqual(original), fit.ToString());
            else
                check("Submap plane adjustment recovers heading and keeps endpoint positions",
                    fit.Rejection == null && fit.RmsAfter < .3 * fit.RmsBefore && poses[18].Orientation.Z > .0005 &&
                    poses[0].Position == original[0].Position && poses[^1].Position == original[^1].Position, fit.ToString());
        }

        var extended = options.WithLongRangeRegistration();
        check("LongRangeGnss can be disabled without changing the original submap mode",
            extended.LongRangeRegistration && extended.SubmapRegistration && !options.LongRangeRegistration &&
            !extended.WithSubmapRegistration().LongRangeRegistration && !extended.WithLateralConstraint().SubmapRegistration, "");
        var longMaps = new StonexSubmaps(original, times, true);
        var adaptive = extended.WithPlaneConfidence();
        check("Plane confidence is opt-in and resets with the parent replay modes",
            adaptive.PlaneConfidence && adaptive.LongRangeRegistration && !extended.PlaneConfidence &&
            !adaptive.WithLongRangeRegistration().PlaneConfidence && !adaptive.WithAdaptiveGnss().PlaneConfidence, "");
        var weightedMaps = new StonexSubmaps(original, times, planeConfidence: true);
        // A wall 30 m of travel apart. Cell x=5 is held out, x=6 is training.
        // Only the latter may contribute to the new 2 m fit.
        foreach (double t in new[] { .1, .2, .3, 30.1, 30.2, 30.3 })
        {
            var points = new StonexSample[32];
            for (int i = 0; i < points.Length; i++)
                points[i] = new(new((float)(5.2 + i / 16 - t), .05f + .12f * (i % 4),
                    .05f + .12f * (i / 4 % 4)), 0, t);
            longMaps.Observe(new(t, t + .1, points, null), default);
            weightedMaps.Observe(new(t, t + .1, points, null), default);
        }
        longMaps.Complete(default);
        weightedMaps.Complete(default);
        check("Three scans per wall determine support without changing held-out planes",
            weightedMaps.Matches.Count == 5 && weightedMaps.Matches.Zip(longMaps.Matches).All(pair =>
                pair.First.Holdout ? pair.First == pair.Second :
                Math.Abs(pair.First.SupportWeight - Math.Sqrt(.3)) < 1e-10 &&
                pair.First.FitVariance is >= 0 and < .000001), "");
        check("Distant 2 m planes exclude held-out child cells",
            longMaps.Matches.Count == 5 && longMaps.Matches.Count(m => m.Holdout) == 2 &&
            longMaps.Matches.All(m => m.Holdout == (m.Centre.X < 6) && m.B - m.A == 5), longMaps.Matches.Count.ToString());
        longMaps.Matches.Clear();
        longMaps.Matches.AddRange(maps.Matches);
        poses = original.ToArray();
        var missing = StonexSubmapSolver.Refine(longMaps, poses, times, stops, default);
        check("LongRangeGnss requires held-out observations at long baselines",
            missing.LongPairs == 0 && missing.Rejection != null && poses.SequenceEqual(original), missing.ToString());

        // Pairs between the most widely separated cells exercise the full matrix band.
        foreach (bool reversed in new[] { true, false })
        {
            longMaps.Matches.RemoveAll(m => m.B - m.A > 1);
            for (int k = longMaps.Horizon; k < longMaps.Centres.Length; k++)
            for (int r = 0; r < 20; r++)
            {
                int i = k - longMaps.Horizon;
                double y = r % 2 == 0 ? 9 : -9;
                bool held = r % 5 == 0;
                double yaw = .002 * (Math.Sin(.5 * k) - Math.Sin(.5 * i));
                longMaps.Matches.Add(new(i, k, new(3 * (i + k), y, 0), Vector3d.UnitX,
                    y * yaw * (held && reversed ? -1 : 1), 0, 6 * i, 6 * k, held));
            }
            var fit = StonexSubmapSolver.Refine(longMaps, poses, times, stops, default);
            if (reversed)
                check("Deteriorating distant planes veto an otherwise supported solution",
                    fit.LongRmsAfter > fit.LongRmsBefore && fit.Rejection != null && poses.SequenceEqual(original), fit.ToString());
            else
                check("LongRangeGnss preserves endpoints while correcting the synthetic heading",
                    fit.Rejection == null && fit.LongRmsAfter < fit.LongRmsBefore && poses[18].Orientation.Z > .0005 &&
                    poses[0].Position == original[0].Position && poses[^1].Position == original[^1].Position,
                    $"{fit} Yaw component {poses[18].Orientation.Z}, end {poses[^1].Position}");
        }

        // Move the lever arm to the vertical axis to produce pitch instead of yaw.
        for (int i = 0; i < longMaps.Matches.Count; i++)
        {
            var m = longMaps.Matches[i];
            longMaps.Matches[i] = m with { Centre = new(m.Centre.X, 0, -m.Centre.Y) };
        }
        poses = original.ToArray();
        var tiltFit = StonexSubmapSolver.Refine(longMaps, poses, times, stops, default);
        check("LongRangeGnss transfers tilt to height and holds the measured stop tilt",
            tiltFit.Rejection == null && poses.Any(p => Math.Abs(p.Position.Z) > .0001) &&
            Math.Abs(poses[51].Orientation.Y) < 1e-6 && poses[0].Position.Z == 0 && poses[^1].Position.Z == 0,
            tiltFit.ToString());
        var line = StonexSubmapSolver.TurnWeights(longMaps.Centres);
        var bend = StonexSubmapSolver.TurnWeights([new(-2, 0, 0), new(-1, 0, 0), default, new(0, 1, 0), new(0, 2, 0)]);
        check("Straight runs retain tilt support and a bend increases it locally",
            line.All(v => v == .01) && bend[2] > bend[1] && bend[1] > bend[0] && bend[0] == bend[^1], "");
        var scatter = Enumerable.Range(0, 90).Select(i =>
            new Vector2d(1, i < 30 ? 0 : i < 60 ? .0004 : .01)).ToArray();
        var gains = StonexSubmapSolver.TransportGains(scatter, 6);
        check("Horizontal gains are relative, bounded and neutral without measurements",
            gains[0] == 2 && gains[^1] == .5 && Math.Abs(gains[45] - 1) < 1e-10 &&
            StonexSubmapSolver.TransportGains(new Vector2d[20], 6).All(g => g == 1), "");
        weightedMaps.Matches.Clear();
        weightedMaps.Matches.AddRange(longMaps.Matches);
        poses = original.ToArray();
        var weightedFit = StonexSubmapSolver.Refine(weightedMaps, poses, times, stops, default);
        check("Confidence weighting preserves stationary tilt and both endpoint positions",
            weightedFit.Rejection == null && weightedFit.LongRmsAfter < weightedFit.LongRmsBefore &&
            Math.Abs(poses[51].Orientation.Y) < 1e-6 && poses[0].Position == original[0].Position &&
            poses[^1].Position == original[^1].Position, weightedFit.ToString());
    }

    private static void CheckLateralConstraint(Action<string, bool, string> check)
    {
        var options = new StonexSlamOptions().WithLateralConstraint();
        check("LateralGnss is opt-in and builds on pose fusion",
            options.LateralConstraint && options.PoseFusion && !options.WithPoseFusion().LateralConstraint &&
            !options.WithLocalFusion().LateralConstraint && !options.WithAdaptiveGnss().LateralConstraint, "");

        var lengths = Enumerable.Repeat(10d, 80).ToArray();
        var residuals = Enumerable.Range(0, 80).Select(i => .02 * Math.Sin(i * .15)).ToArray();
        var angle = StonexLateralConstraint.SolveYaw(lengths, residuals, 3);
        double error = residuals.Select((v, i) => Math.Pow(v - 2 * angle[i] - 8 * angle[i + 1], 2)).Sum();
        check("Lateral heading solve reduces turn residuals and preserves zero motion",
            error < residuals.Sum(v => v * v) / 4 &&
            StonexLateralConstraint.SolveYaw(lengths, new double[80], 3).All(v => v == 0), "");

        // Simulate a scanner three metres ahead of the axle, moving through bends.
        // Only the measured positions receive the extra lateral oscillation.
        var times = Enumerable.Range(0, 4501).Select(i => i * .2).ToArray();
        var observations = new StonexPose[times.Length];
        var distance = new double[times.Length];
        var fixes = new List<StonexCourseFix>();
        var axle = Vector3d.Zero;
        for (int i = 0; i < times.Length; i++)
        {
            double t = times[i];
            static double Heading(double t) => .45 * Math.Sin(t / 12);
            if (i > 0) axle += Vector3d.Transform(.5 * Vector3d.UnitX, Quaterniond.FromAxisAngle(Vector3d.UnitZ, Heading(t - .1)));
            var q = Quaterniond.FromAxisAngle(Vector3d.UnitZ, Heading(t)) *
                Quaterniond.FromAxisAngle(Vector3d.UnitX, .02 * Math.Sin(t / 4));
            var point = axle + Vector3d.Transform(new Vector3d(3, 0, 1), q);
            if (i % 5 == 0) fixes.Add(new(t, 2.5, 0) { EastNorth = new(point.X, point.Y) });
            point += .3 * Math.Sin(t / 35) * Vector3d.UnitY;
            observations[i] = new((Vector3)point, new Quaternion((Vector3)q.Xyz, (float)q.W));
            distance[i] = i * .5;
        }
        StonexStationaryBlock[] blocks = [new(0, 1, Vector3.UnitZ, default)];
        var track = observations.ToArray();
        var result = StonexLateralConstraint.Refine(track, times, distance, Vector3d.UnitZ, blocks, fixes, default);
        check("Lateral fusion distinguishes real scanner motion in bends from imposed side drift",
            result.Rejection == null && result.Gain < 0 && Math.Abs(result.YawArm - 3) < .15 &&
            result.TurnAfter < result.TurnBefore && track[0].Position == observations[0].Position &&
            track.Select((p, i) => p.Position.Z == observations[i].Position.Z).All(v => v), result.ToString());
        track = observations.ToArray();
        var sparse = StonexLateralConstraint.Refine(track, times, distance, Vector3d.UnitZ, blocks, fixes.Take(100).ToArray(), default);
        bool cancelled = false;
        try { StonexLateralConstraint.Refine(track, times, distance, Vector3d.UnitZ, blocks, fixes, new CancellationToken(true)); }
        catch (OperationCanceledException) { cancelled = true; }
        check("Lateral fusion retains all input poses on insufficient coverage or cancellation",
            sparse.Rejection != null && cancelled && track.SequenceEqual(observations), sparse.ToString());
    }

    private static void CheckPoseFusion(Action<string, bool, string> check)
    {
        var options = new StonexSlamOptions().WithPoseFusion();
        check("Pose fusion is opt-in and requires local fusion",
            options.PoseFusion && options.LocalFusion && options.HorizontalFusion && options.MotionHeight &&
            !options.WithLocalFusion().PoseFusion && !options.WithAdaptiveGnss().PoseFusion, "");

        const int n = 181;
        var times = Enumerable.Range(0, n + 4).Select(i => (double)i).ToArray();
        var distance = times.Select(t => 10 * Math.Clamp(t - 2, 0, n - 1)).ToArray();
        var source = Enumerable.Range(0, n).Select(i => new Vector3d(10 * i, 0, 0)).ToArray();
        var local = new StonexLocalFit(10, new Vector2d[n], new Vector3d[n], Enumerable.Repeat(Vector3d.UnitX, n).ToArray());
        var turn = Quaterniond.FromAxisAngle(Vector3d.UnitZ, .01);
        var original = distance.Select(s => new StonexPose(
            (Vector3)(new Vector3d(3, 5, 1) + Vector3d.Transform(new Vector3d(s, 0, 0), turn)), Quaternion.Identity)).ToArray();
        StonexStationaryBlock[] stops = [new(0, 2, Vector3.UnitZ, default), new(89, 91, Vector3.UnitZ, default),
            new(182, 184, Vector3.UnitZ, default)];
        var track = original.ToArray();
        var fit = StonexPoseRefinement.Refine(track, times, stops, distance, source, source, local, Vector3d.UnitZ, false, default);
        check("Pose fusion follows a known yaw and preserves repeated positions and the starting point",
            fit.Rejection == null && track[0].Position == original[0].Position && track[0] == track[2] &&
            track[^1] == track[^3] && Math.Abs(track[90].Orientation.Z - Math.Sin(.005)) < .0001 &&
            track.All(p => Math.Abs(p.Orientation.LengthSquared - 1) < 1e-6), fit.ToString());
        var control = original.ToArray();
        var baseline = StonexPoseRefinement.Refine(control, times, stops, distance, source, source, local, Vector3d.UnitZ, true, default);
        check("Position-only control isolates the effect of rotating the scan",
            baseline.Rejection == null && control.All(p => p.Orientation == Quaternion.Identity) &&
            control.Select(p => p.Position).SequenceEqual(track.Select(p => p.Position)), baseline.ToString());

        track = original.ToArray();
        var bent = source.Select(v => v + Vector3d.UnitZ * (.5 * Math.Sin(v.X / 200))).ToArray();
        var bad = StonexPoseRefinement.Refine(track, times, stops, distance, bent, bent, local, Vector3d.UnitZ, false, default);
        bool cancelled = false;
        try { StonexPoseRefinement.Refine(track, times, stops, distance, source, source, local, Vector3d.UnitZ, false, new CancellationToken(true)); }
        catch (OperationCanceledException) { cancelled = true; }
        check("Pose fusion rejects degraded gravity alignment and cancellation without modifying the track",
            bad.Rejection?.Contains("tilt") == true && cancelled && track.SequenceEqual(original), bad.ToString());
    }

    private static void CheckLocalFusion(Action<string, bool, string> check)
    {
        var options = new StonexSlamOptions().WithLocalFusion();
        check("Local fusion is opt-in and uses the global horizontal and motion estimates",
            options.LocalFusion && options.HorizontalFusion && options.MotionHeight &&
            !options.WithHorizontalFusion().LocalFusion && !options.WithAdaptiveGnss().LocalFusion, "");

        var times = Enumerable.Range(0, 1200).Select(i => (double)i).ToArray();
        var poses = times.Select(t => new StonexPose(new((float)(3 * t), 0, 0), Quaternion.Identity)).ToArray();
        static Vector3d Half(double t) => new(0, .6 * Math.Sin(t / 45), 0);
        var keys = Enumerable.Range(0, 361).Select(i => new Vector3d(10 * i, 0, 0)).ToArray();
        var geometry = new StonexLocalGeometry(times.Select(t => 3 * t).ToArray(), 10, keys,
            keys.Select(p => Half(p.X / 3)).ToArray());
        var fixes = times.Select(t => new StonexCourseFix(t, 3, 0)
        {
            // Quarter turn and translation, then switch from the primary to the dense estimate.
            EastNorth = new Vector2d(500 - (t < 600 ? 0 : 2 * Half(t).Y), 100 + 3 * t)
        }).ToArray();
        StonexHorizontalFit Fit(StonexCourseFix[] observations, StonexLocalGeometry? geometry) =>
            StonexHorizontalFusion.Fit(poses, times, Vector3d.UnitZ, i => Half(i), observations, false, default, geometry);
        var fit = Fit(fixes, geometry);
        var local = fit.Local;
        check("Local cross-track shares follow changing evidence while along-track weights stay at the prior",
            local != null && local.Shares[90].Y < local.Shares[270].Y &&
            local.Shares.All(w => w.X == fit.DenseShare && w.Y >= 0 && w.Y <= 1) &&
            local.Corrections[0] == Vector3d.Zero && local.Corrections.All(d => d.Z == 0 && d.X == 0) &&
            local.Corrections.Any(d => Math.Abs(d.Y) > .01), fit.ToString());
        var gap = fixes.Where(f => f.Time < 300 || f.Time >= 330).ToArray();
        var fallback = Fit(gap, geometry);
        var global = Fit(gap, null);
        check("A missing RMC window or short trip preserves the global fusion result",
            fallback.Local == null && fallback.DenseShare == global.DenseShare && fallback.ScaleDelta == global.ScaleDelta &&
            Fit(fixes[..510], geometry).Local == null, fallback.ToString());
    }

    private static void CheckMotionHeight(Action<string, bool, string> check)
    {
        var options = new StonexSlamOptions().WithJointKeyframes().WithMotionHeight();
        check("Motion height combines adaptive and dense tracks without a plane pass",
            options.MotionHeight && options.JointKeyframes && options.AdaptiveGnss && !options.HybridRegistration &&
            !options.WithJointKeyframes().MotionHeight && !options.WithAdaptiveGnss().MotionHeight, "");

        var times = Enumerable.Range(0, 1501).Select(i => i * .2).ToArray();
        var track = times.Select(t => new StonexPose(new((float)Math.Clamp(t - 10, 0, 280), 0, 0), Quaternion.Identity)).ToArray();
        var vertical = new Vector3d(.01, 0, 1).Normalized();
        var force = Enumerable.Repeat(9.81 * vertical, times.Length - 1).ToArray();
        // A 1 m/s velocity change straddles the two midpoints at each end of the drive.
        force[49] += 2.5 * Vector3d.UnitX;
        force[50] += 2.5 * Vector3d.UnitX;
        force[1449] -= 2.5 * Vector3d.UnitX;
        force[1450] -= 2.5 * Vector3d.UnitX;
        var dz = StonexMotionHeight.Integrate(track, times, Vector3d.UnitZ, force, default);
        var localDz = StonexMotionHeight.Integrate(track, times, Vector3d.UnitZ, force, default, StonexMotionHeight.LocalSigma);
        check("Local motion height preserves stops and integrates a known tilt",
            localDz != null && localDz[50] == 0 && localDz[^1] == localDz[^51] &&
            Math.Abs(localDz[^1] - 280 * vertical.X) < .0001, "");
        check("Motion height integrates projected travel without accumulating drift at rest",
            dz != null && dz[0] == 0 && dz[50] == 0 && Math.Abs(dz[^1] - 280 * vertical.X) < 1e-5 &&
            dz[^1] == dz[^51], "");

        // A vehicle accelerating on level ground must not acquire a slope.
        for (int i = 0; i < track.Length; i++)
            track[i] = new(new((float)(.01 * times[i] * times[i]), 0, 0), Quaternion.Identity);
        Array.Fill(force, new Vector3d(.02, 0, 9.81));
        dz = StonexMotionHeight.Integrate(track, times, Vector3d.UnitZ, force, default);
        check("Motion height cancels sustained acceleration inside the full Gaussian window",
            dz != null && Math.Abs(dz[1200] - dz[300]) < .003, "");

        bool cancelled = false;
        try { StonexMotionHeight.Integrate(track, times, Vector3d.UnitZ, force, new CancellationToken(true)); }
        catch (OperationCanceledException) { cancelled = true; }
        force[200] = new(double.NaN, 0, 0);
        var invalid = StonexMotionHeight.Integrate(track, times, Vector3d.UnitZ, force, default);
        force[200] = force[0];
        times[200] += .05;
        check("Motion height rejects invalid gravity, irregular sampling and cancellation",
            cancelled && invalid == null && StonexMotionHeight.Integrate(track, times, Vector3d.UnitZ, force, default) == null, "");
    }

    private static void CheckGyroBiasFilter(Action<string, bool, string> check)
    {
        // The offset drifts linearly in Z from 0.05 to 0.15 mrad/s over 300 s. Stops at 0 s and 150 s,
        // a slowly turning "stop" at 200 s, and registered 0.2 s scans of a steady turn elsewhere.
        static Vector3 Truth(double t) => new(.0004f, -.0008f, (float)(.00005 + .0001 * t / 300));
        var stops = new List<StonexStationaryBlock>
        {
            new(0, 4.8, Vector3.UnitZ * 9.81f, Truth(2.4)),
            new(150, 154.8, Vector3.UnitZ * 9.81f, Truth(152.4)),
            new(200, 204.8, Vector3.UnitZ * 9.81f, Truth(202.4) + new Vector3(0, 0, .0005f))
        };
        var filter = new StonexGyroBiasFilter(Truth(2.4), 1e-4, stops);
        Quaternion turn = Quaternion.FromAxisAngle(Vector3.UnitZ, .02f);
        for (double t = 4.8; t < 300; t += .2)
        {
            filter.Advance(.2, t);
            if (t is >= 150 and < 155 || t is >= 200 and < 205) { filter.BreakWindow(); continue; }
            Quaternion raw = (turn * Quaternion.FromAxisAngle(Truth(t).Normalized(), Truth(t).Length * .2f)).Normalized();
            filter.ObserveMotion(raw, turn, .2);
        }
        check("The gyro-bias filter tracks a drifting offset and rejects a slowly turning stop",
            // With 2 mrad registration noise per window and the random-walk density the time constant
            // sqrt(R/q) is 200 s; this ramp, started at 0 s, is followed about 150 s behind at 300 s.
            (filter.Rate - Truth(150)).Length < .00001f && filter.AcceptedStops == 2 && filter.RejectedStops == 1 &&
            filter.AcceptedWindows > 250,
            FormattableString.Invariant($"rate {filter.Rate * 1000} vs {Truth(150) * 1000} mrad/s, stops {filter.AcceptedStops}/{filter.RejectedStops}, windows {filter.AcceptedWindows}/{filter.RejectedWindows}"));

        // Vendor-like fast tracking: a 0.5 mrad/s step at 60 s is followed within 10 s.
        Vector3 before = new(.0004f, -.0008f, .00005f), after = before + new Vector3(0, 0, .0005f);
        var fast = new StonexGyroBiasFilter(before, 1e-4, [], 7e-4);
        double settled = double.NaN;
        for (double t = 0; t < 120; t += .2)
        {
            fast.Advance(.2, t);
            Vector3 truth = t < 60 ? before : after;
            fast.ObserveMotion((turn * Quaternion.FromAxisAngle(truth.Normalized(), truth.Length * .2f)).Normalized(), turn, .2);
            if (t >= 60 && double.IsNaN(settled) && Math.Abs(fast.Rate.Z - after.Z) < .1f * .0005f) settled = t - 60;
        }
        check("A fast gyro-bias random walk follows a 0.5 mrad/s step within ten seconds",
            settled < 10 && (fast.Rate - after).Length < .00001f && fast.RejectedWindows == 0,
            FormattableString.Invariant($"settled after {settled:F1} s, rate {fast.Rate * 1000} mrad/s, rejected {fast.RejectedWindows}"));
    }

    private static void CheckGyroBiasSmoother(Action<string, bool, string> check)
    {
        // 300 s of 0.2 s scans: a drifting offset on all axes, a tumbling turn between four stops of two
        // contiguous blocks each, and 1 mrad registration noise per scan orientation.
        static Vector3d Truth(double t) => new(.0004 + .0001 * t / 300, -.0008 - .00005 * t / 300, .00005 + .0001 * t / 300);
        static Vector3d Turn(double t) => new(.05 * Math.Sin(t / 7), .03 * Math.Cos(t / 11), .1);
        double[] stopStarts = [0, 100, 200, 290.4];
        bool Still(double t) => stopStarts.Any(s => t >= s && t < s + 9.6);
        var random = new Random(7);
        var scans = new List<StonexSmootherScan>();
        var truth = new List<Quaterniond>();
        var blocks = new List<StonexStationaryBlock>();
        Quaterniond attitude = Quaterniond.Identity;
        for (int i = 0; i < 1500; i++)
        {
            double start = .2 * i, end = start + .2, centre = start + .1;
            Vector3d omega = Still(centre) ? Vector3d.Zero : Turn(centre);
            Quaterniond step = StonexGyroBiasSmoother.Exp(omega * .2);
            if (i > 0) attitude = (attitude * step).Normalized();
            Quaterniond raw = (step * StonexGyroBiasSmoother.Exp(Truth(centre) * .2)).Normalized();
            Vector3d noise = new(random.NextDouble() - .5, random.NextDouble() - .5, random.NextDouble() - .5);
            scans.Add(new(start, end, raw, (attitude * StonexGyroBiasSmoother.Exp(noise * .002)).Normalized(), Vector3d.Zero));
            truth.Add(attitude);
        }
        foreach (double s in stopStarts)
            for (int b = 0; b < 2; b++)
            {
                double from = s + 4.8 * b, to = from + 4.8;
                int index = (int)Math.Round(to / .2) - 1;
                Vector3d up = Vector3d.Transform(new Vector3d(0, 0, 9.81), truth[index].Inverted()) + new Vector3d(.02, -.01, 0);
                blocks.Add(new(from, to, (Vector3)up, (Vector3)Truth((from + to) / 2)));
            }
        var schedule = StonexGyroBiasSmoother.Solve(scans, blocks, null);
        double worst = Enumerable.Range(0, 31).Max(k => (schedule.BiasAt(10 * k) - Truth(10 * k)).Length);
        var attitudes = schedule.Integrate(scans);
        // Registration noise leaves the heading free; gravity at the stops holds the tilt, and between the stops
        // the 1 mrad scan noise allows about 0.07 mrad/s of offset error (noise-free data is solved exactly).
        double tilt = 0;
        for (int i = 0; i < truth.Count; i += 50)
        {
            var q = attitudes[i].Rotation;
            Vector3d estimated = Vector3d.Transform(Vector3d.UnitZ, new Quaterniond(q.X, q.Y, q.Z, q.W).Inverted());
            Vector3d actual = Vector3d.Transform(Vector3d.UnitZ, truth[i].Inverted());
            tilt = Math.Max(tilt, Math.Acos(Math.Clamp(Vector3d.Dot(estimated, actual), -1, 1)) * 180 / Math.PI);
        }
        check("The batch gyro-bias smoother recovers a drifting offset, the tilt and the accelerometer offset",
            worst < 1e-4 && tilt < .1 && (schedule.AccelerometerBias - new Vector3d(.02, -.01, 0)).Length < .005 &&
            schedule.Stops == 4 && schedule.GravityMedian < .005,
            FormattableString.Invariant($"worst bias error {worst * 1000:F4} mrad/s, worst tilt {tilt:F4} deg, accelerometer {schedule.AccelerometerBias}, gravity {schedule.GravityMedian:F4}, {schedule.Iterations} iterations"));
    }

    private static void CheckGravityProfile(Action<string, bool, string> check)
    {
        // Eight stops; the third has two contiguous blocks, the fourth a slow 0.5 mrad/s turn about Z.
        Vector3 offset = new(.0004f, -.0008f, .00005f);
        var blocks = new List<StonexStationaryBlock>();
        for (int i = 0; i < 8; i++)
        {
            Vector3 rate = offset + new Vector3(.0001f * i, 0, i == 3 ? .0005f : 0);
            blocks.Add(new(50 * i, 50 * i + 4.8, Vector3.UnitZ * 9.81f, rate));
            if (i == 2) blocks.Add(new(50 * i + 4.8, 50 * i + 9.6, Vector3.UnitZ * 9.81f, rate + new Vector3(.0001f, 0, 0)));
        }
        var schedule = StonexGravityProfile.StopBiasSchedule(blocks);
        check("The stop bias schedule merges contiguous blocks and drops a slowly turning stop",
            schedule.Count == 7 && schedule.All(stop => stop.Time != 152.4) &&
            Math.Abs(schedule[2].Time - 104.8) < 1e-9 && Math.Abs(schedule[2].Rate.X - (offset.X + .00025f)) < 1e-7f &&
            schedule.All(stop => Math.Abs(stop.Rate.Z - offset.Z) < 1e-7f),
            string.Join(" ", schedule.Select(stop => FormattableString.Invariant($"{stop.Time:F1}"))));

        Vector3 up = new Vector3(1, 0, 3).Normalized();
        Quaternion pitch = Quaternion.FromAxisAngle(Vector3.UnitY, .12f);
        Vector3 tilted = Vector3.Transform(up, pitch.Inverted());
        var scans = Enumerable.Range(0, 90).Select(i => new StonexInertialScan(
            .2 * i, .2 * (i + 1), i == 75 ? null : Quaternion.Identity,
            i < 24 ? 9.81f * up : 9.81f * tilted, i < 24 || i is >= 48 and < 72)).ToArray();
        var profile = StonexGravityProfile.Build(scans, .008, default);
        check("A later gravity observation constrains tilt between two stops in an inclined start frame",
            profile.Blocks.Count == 2 && Math.Abs(profile.Bias.Seconds - 9.6) < 1e-6 &&
            profile.TryGet(7.2, out var between, out _, out _) && (between - (up + tilted).Normalized()).Length < .002f &&
            profile.TryGet(1, out var early, out _, out _) && (early - up).Length < 1e-5f &&
            !profile.TryGet(15.5, out _, out _, out _), "");
        var vibrating = scans.Take(24).Select((s, i) => s with { Acceleration = (i % 2 == 0 ? up : -up) * 9.81f }).ToArray();
        check("A changing force direction with a constant norm cannot calibrate stationary gravity",
            StonexGravityProfile.Build(vibrating, .008, default).Blocks.Count == 0, "");
        var variableBias = scans.Select((s, i) => i >= 48 && i < 72 ?
            s with { Delta = Quaternion.FromAxisAngle(Vector3.UnitY, .0002f) } : s).ToArray();
        var variableProfile = StonexGravityProfile.Build(variableBias, .008, default);
        check("Gravity transport uncertainty grows between stationary blocks with different gyro rates",
            variableProfile.TryGet(2.4, out _, out _, out float atStop) &&
            variableProfile.TryGet(7.2, out _, out _, out float betweenStops) &&
            atStop < 1e-6f && betweenStops > .002f, "");
        var turnAndReturn = scans.Take(72).Select((s, i) => s with
        {
            Delta = Quaternion.FromAxisAngle(Vector3.UnitY, i is >= 24 and < 36 ? .05f : i is >= 36 and < 48 ? -.05f : 0),
            Acceleration = s.Stationary ? 9.81f * up : null
        }).ToArray();
        var rotating = StonexGravityProfile.Build(turnAndReturn, .008, default);
        check("Opposite gyro turns between identical stops retain the intermediate body-frame inclination",
            rotating.TryGet(7.2, out var atTurn, out _, out _) &&
            (atTurn - Vector3.Transform(up, Quaternion.FromAxisAngle(Vector3.UnitY, -.6f))).Length < 1e-5f, "");
        var yaw = Quaternion.FromAxisAngle(Vector3.UnitZ, .35f);
        var bound = new StonexRotationBound(yaw, .02f) { BodyUp = Vector3.UnitZ, LocalUp = Vector3.Transform(Vector3.UnitZ, pitch) };
        Quaternion correction = bound.Apply(yaw) * yaw.Inverted();
        check("A gravity update preserves yaw and respects the scan angular bound",
            correction.Y > .0099f && Math.Abs(correction.Z) < 1e-6 && Math.Abs(correction.X) < 1e-6 &&
            2 * Math.Atan2(correction.Xyz.Length, correction.W) < .02001, correction.ToString());
    }

    private static void CheckGyroBias(Action<string, bool, string> check)
    {
        var bias = new StonexGyroBias(.008);
        Vector3 axis = new Vector3(1, -2, 3).Normalized();
        Quaternion offset = Quaternion.FromAxisAngle(axis, .0002f);
        double t = 0;
        void Add(Quaternion? delta, int n)
        {
            for (int i = 0; i < n; i++, t += .2) bias.Observe(t, t + .2, delta);
        }
        Add(offset, 12);
        t += .2;
        Add(offset, 12);
        Add(null, 1);
        Add(Quaternion.FromAxisAngle(axis, .0005f), 24);
        check("Gaps and coherent slow turns cannot produce a stationary gyro bias",
            bias.ObservationSeconds == 0 && bias.Rate == Vector3.Zero, "");
        Add(offset, 12);
        Add(new Quaternion(-offset.Xyz, -offset.W), 12);
        Add(null, 20);
        check("A covered stationary block estimates a signed three-axis bias and retains it during motion",
            Math.Abs(bias.ObservationSeconds - 4.8) < 1e-6 && (bias.Rate - .001f * axis).Length < 1e-7f &&
            (offset * bias.Correction(.2)).Xyz.Length < 1e-7f, bias.Rate.ToString());
        Add(offset, 12);
        var restarted = new StonexGyroBias(.008, bias.Observations);
        Quaternion opposite = offset.Inverted();
        for (int i = 0; i < 12; i++) restarted.Observe(i * .2, (i + 1) * .2, opposite);
        check("A later replay carries accepted observations and discards the incomplete block",
            restarted.Observations == bias.Observations, "");
        for (int i = 12; i < 24; i++) restarted.Observe(i * .2, (i + 1) * .2, opposite);
        check("New stationary observations update the warm-start estimate by duration",
            Math.Abs(restarted.ObservationSeconds - 9.6) < 1e-6 && restarted.Rate.Length < 1e-7f, "");
    }

    private static void CheckStationaryRotation(Action<string, bool, string> check)
    {
        static StonexScan Scan(int i, double angle) => new(i * .2, (i + 1) * .2, [],
            Quaterniond.FromAxisAngle(Vector3d.UnitZ, angle));
        var slowTurn = Enumerable.Range(0, 8).Select(i => Scan(i, .002)).ToArray();
        check("A coherent slow turn vetoes the stationary pose even below the per-scan rate threshold",
            StonexSlam.HasResolvedRotation(slowTurn), "");
        var vibration = Enumerable.Range(0, 8).Select(i => Scan(i, i % 2 == 0 ? .002 : -.002)).ToArray();
        check("Opposing gyro increments stay below stationary geometry resolution",
            !StonexSlam.HasResolvedRotation(vibration), "");
        check("Uncovered and non-contiguous intervals break gyro accumulation",
            !StonexSlam.HasResolvedRotation([Scan(0, .005), new(.2, .4, [], null), Scan(2, .005), Scan(4, .005)]), "");
    }

    private static void CheckLocalMap(Action<string, bool, string> check)
    {
        var map = new StonexSlam.LocalMap();
        Vector3 wall = new(4, 0, 0);
        map.Add(StonexPose.Identity, [new(wall, 0, 0)]);
        for (int i = 0; i < 10; i++)
            map.Add(StonexPose.Identity, [new(wall + new Vector3(.04f, 0, 0), 0, i + 1)]);
        var index = map.GetIndex(Vector3.Zero, default);
        check("Calibrated map retains the first observation of a nearby voxel across rotor sweeps",
            index.TryNearest(wall, .01f, out var retained) && retained == wall, "");
        Vector3 newPoint = new(5, 2, 0);
        map.Add(StonexPose.Identity, [new(newPoint, 0, 12)]);
        check("An immediate registration retry can use newly acquired geometry",
            !index.TryNearest(newPoint, .1f, out _) &&
            map.GetIndex(Vector3.Zero, default, refresh: true).TryNearest(newPoint, .1f, out _), "");
        Vector3 moved = new(70, 0, 0);
        map.Add(new(moved, Quaternion.Identity), [new(wall, 0, 13)]);
        index = map.GetIndex(moved, default);
        check("Moving the scanner evicts out-of-range geometry and indexes the new scan in world coordinates",
            !index.TryNearest(wall, .1f, out _) && index.TryNearest(wall + moved, .1f, out _), "");
    }

    private static void CheckGyro(string directory, Action<string, bool, string> check)
    {
        string path = Path.Combine(directory, "scan.fmimr");
        const long week = 604800_000000L;
        double sunday = new DateTimeOffset(2026, 7, 5, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        const double scale = .0006108652451075613;
        foreach (long start in new[] { (1L << 24) - 10_000, week - 10_000 })
        {
            Write(start, 35, skip: 21);
            using var gyro = new StonexGyroRecording(path, sunday + start * 1e-6, readAcceleration: true);
            double time = sunday + start * 1e-6;
            Quaterniond? rotation = gyro.Integrate(time + .0025, time + .0185, default, out var acceleration);
            check("Signed I2000 XYZ acceleration uses the SI header scale and the gyro time interval",
                acceleration is { } a && (a - new Vector3(-16000, 12000, -60000) * .00015322890249f).Length < .00001f, "");
            check("Signed I2000 integration survives counter and UTC week boundaries",
                rotation is { } q && Math.Abs(2 * Math.Atan2(q.X, q.W) + .016 * scale * 1000) < 2e-6, $"start {start} rotation {rotation}");
            check("An IMU sequence gap excludes only its interval",
                gyro.Integrate(time + .019, time + .024, default, out var gapAcceleration) == null && gapAcceleration == null &&
                gyro.Integrate(time + .025, time + .030, default).HasValue &&
                gyro.Integrate(time + .031, time + .045, default) == null, "");
            using var shifted = new StonexGyroRecording(path, time, readAcceleration: true, offset: .007);
            check("Positive IMU shift queries later samples, including gaps and accelerometer coverage",
                shifted.Integrate(time + .012, time + .017, default, out var gap) == null && gap == null &&
                shifted.Integrate(time + .019, time + .024, default, out var valid) != null && valid != null, "");
        }
        Write(0, 50, reverseAt: 21);
        var mount = StonexDeviceProfile.Registered.Single(x => x.Serial == "X200GO2601217").Mount;
        using (var gyro = new StonexGyroRecording(path, sunday))
        {
            var profile = StonexScanRotations.Read(gyro, mount, sunday + .001, sunday + .041, default, out var delta);
            var expected = mount.BodyDelta(Quaterniond.FromAxisAngle(Vector3d.UnitX, -.0195 * scale * 1000));
            Vector3 probe = Vector3.Transform(Vector3.UnitZ, expected);
            check("Firing-time deskew resolves a turn that reverses before scan end",
                profile != null && delta is { } q && q.Xyz.Length < .00001 &&
                (Vector3.Transform(Vector3.UnitZ, profile.AtFraction(.5)) - probe).Length < .0005 &&
                (Vector3.Transform(Vector3.UnitZ, profile.AtFraction(0)) - Vector3.UnitZ).Length < .0001 &&
                (Vector3.Transform(Vector3.UnitZ, profile.AtFraction(1)) - Vector3.UnitZ).Length < .0001, "");
        }
        Write(0, 60, skip: 16);
        using (var gyro = new StonexGyroRecording(path, sunday))
        {
            var missing = StonexScanRotations.Read(gyro, mount, sunday + .001, sunday + .031, default, out var delta);
            var covered = StonexScanRotations.Read(gyro, mount, sunday + .031, sunday + .051, default, out var nextDelta);
            check("Timed deskew rejects a partial profile and resumes on the next covered scan",
                missing == null && !delta.HasValue && covered != null && nextDelta.HasValue, "");
        }
        Write(0, 60, magnitude: 1000);
        using (var gyro = new StonexGyroRecording(path, sunday))
        {
            var raw = StonexScanRotations.Read(gyro, mount, sunday + .001, sunday + .041, default, out _)!;
            var bias = new StonexGyroBias(.008);
            var offset = mount.BodyDelta(Quaterniond.FromAxisAngle(Vector3d.UnitX, -.2 * scale));
            for (int i = 0; i < 24; i++) bias.Observe(i * .2, (i + 1) * .2, offset);
            var corrected = raw.RemoveBias(bias.Rate, .04, out var total);
            check("Bias compensation cancels a constant offset at firing times and preserves the raw profile",
                total.Xyz.Length < 2e-7f && corrected.AtFraction(.5).Xyz.Length < 2e-7f &&
                raw.AtFraction(.5).Xyz.Length > 1e-6f, total.ToString());
        }
        Write(0, 20);
        byte[] damaged = File.ReadAllBytes(path);
        BinaryPrimitives.WriteDoubleLittleEndian(damaged.AsSpan(256), double.NaN);
        File.WriteAllBytes(path, damaged);
        bool rejectedScale = false;
        try { using var unused = new StonexGyroRecording(path, sunday, readAcceleration: true); }
        catch (InvalidDataException e) when (e.Message.Contains("accelerometer scale")) { rejectedScale = true; }
        using (var gyro = new StonexGyroRecording(path, sunday))
            check("An unknown accelerometer scale blocks two-pass decoding and preserves gyro-only use",
                rejectedScale && gyro.Integrate(sunday + .001, sunday + .006, default).HasValue, "");
        damaged[^1] ^= 1;
        File.WriteAllBytes(path, damaged);
        using (var gyro = new StonexGyroRecording(path, sunday))
        {
            bool rejected = false;
            try { gyro.Integrate(sunday + .001, sunday + .025, default); }
            catch (InvalidDataException ex) when (ex.Message.Contains("checksum")) { rejected = true; }
            check("A corrupted I2000 frame fails before it can constrain a pose", rejected, "");
        }
        Write(0, 40_030, magnitude: 0);
        var times = Enumerable.Range(1, 200).Select(i => sunday + .2 * i).ToArray();
        var straight = times.Select((_, i) => new StonexPose(new Vector3(Math.Clamp(i - 30, 0, 140), 0, 0),
            Quaternion.Identity)).ToArray();
        string report = StonexFactoryGnss.Refine(directory, mount, straight, times, default);
        check("Without RMC the stationary IMU solution preserves constant heading and held endpoints",
            report.Contains("missing GNSS") && straight[0] == StonexPose.Identity &&
            (straight[^1].Position - new Vector3(140, 0, 0)).Length < 1e-4, report);
        Write(0, 40_030, skip: 1001, magnitude: 0);
        var beforeGap = straight.ToArray();
        bool rejectedGap = false;
        try { StonexFactoryGnss.Refine(directory, mount, straight, times, default); }
        catch (InvalidDataException) { rejectedGap = true; }
        check("FactoryGnss rejects missing IMU intervals before mutating the track", rejectedGap && straight.SequenceEqual(beforeGap), "");
        Write(216000_000000L - 10_000, 3030);

        void Write(long start, int count, int skip = -1, int reverseAt = -1, int magnitude = 1_000_000)
        {
            using var stream = File.Create(path);
            var header = new byte[1024];
            "feimarobotics-slam-imu"u8.CopyTo(header);
            "feima-i2000-imu"u8.CopyTo(header.AsSpan(50));
            BinaryPrimitives.WriteDoubleLittleEndian(header.AsSpan(248), scale);
            BinaryPrimitives.WriteDoubleLittleEndian(header.AsSpan(256), .00015322890249080956);
            stream.Write(header);
            for (int i = 0; i < count; i++)
            {
                long stamp = (start + i * 1000) % week;
                if (i % 100 == 0)
                {
                    byte[] anchor = Frame(22, 0x1041, i / 100);
                    BinaryPrimitives.WriteInt64LittleEndian(anchor.AsSpan(5), stamp);
                    Emit(anchor);
                }
                if (i == skip) continue;
                if (i == 5)
                {
                    Emit(Frame(87, 0x5158, 4));
                    Emit(Frame(28, 0x1659, 2));
                    Emit(Frame(24, 0x1255, 7));
                }
                byte[] sample = Frame(33, 0x1b39, i);
                BinaryPrimitives.WriteInt32LittleEndian(sample.AsSpan(5), (int)(stamp & 0xffffff));
                BinaryPrimitives.WriteUInt32LittleEndian(sample.AsSpan(8), 0x70000000 | (unchecked((uint)-16000) & 0x0fffffff));
                BinaryPrimitives.WriteInt32LittleEndian(sample.AsSpan(12), 12000);
                BinaryPrimitives.WriteInt32LittleEndian(sample.AsSpan(16), -60000);
                int rate = reverseAt < 0 || i < reverseAt ? -magnitude : i == reverseAt ? 0 : magnitude;
                BinaryPrimitives.WriteUInt32LittleEndian(sample.AsSpan(20), 0x70000000 | (unchecked((uint)rate) & 0x0fffffff));
                Emit(sample);
            }
            byte[] Frame(int size, ushort type, int sequence)
            {
                var frame = new byte[size];
                "FM"u8.CopyTo(frame);
                frame[2] = unchecked((byte)sequence);
                BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(3), type);
                return frame;
            }
            void Emit(byte[] frame)
            {
                frame[^1] = unchecked((byte)frame.Sum(x => (int)x));
                stream.Write(frame);
            }
        }
    }

    private static void WriteCapture(string directory)
    {
        File.WriteAllText(Path.Combine(directory, "slam_calib.yaml"),
            "parameters:\n  hardware:\n    deviceType: SLAM200\n    lidar2rasterR: [0, 0, 0, 1]\n    raster2bodyR: [0, 0, 0, 1]\n");
        using (var lidar = File.Create(Path.Combine(directory, "scan.fmlidar")))
        {
            var header = new byte[1024];
            "feimarobotics-slam-lidar"u8.CopyTo(header);
            lidar.Write(header);
            var packet = new byte[820];
            ReadOnlySpan<byte> packetHeader = [0xee, 0xff, 6, 1, 0, 0, 32, 6, 1, 5, 3, 1];
            packetHeader.CopyTo(packet);
            packet[802] = 0x3d;
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(803), 600);
            ReadOnlySpan<byte> utc = [126, 7, 7, 12, 0, 0];
            utc.CopyTo(packet.AsSpan(805));
            for (uint i = 0; i < 3000; i++)
            {
                packet[810] = (byte)(i / 1000);
                BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(811), i % 1000 * 1000);
                BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(816), i);
                for (int block = 0; block < 6; block++)
                {
                    int bin = (int)(i % 200);
                    int azimuth = (bin * 180 + (block / 3) * 90) % 36000;
                    int offset = 12 + 130 * block;
                    BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(offset), (ushort)azimuth);
                    for (int channel = 0; channel < 32; channel++)
                    {
                        int entry = offset + 2 + channel * 4;
                        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(entry), (ushort)(800 + (bin * 19 + channel * 13) % 440));
                        packet[entry + 2] = 170;
                    }
                }
                lidar.Write(packet);
            }
        }
        using var rotor = File.Create(Path.Combine(directory, "scan.fmraster"));
        var rasterHeader = new byte[1024];
        "feimarobotics-slam-raster"u8.CopyTo(rasterHeader);
        "feima-raster-1"u8.CopyTo(rasterHeader.AsSpan(50));
        BinaryPrimitives.WriteInt32LittleEndian(rasterHeader.AsSpan(232), 2048);
        rotor.Write(rasterHeader);
        var sample = new byte[21];
        "FM"u8.CopyTo(sample);
        sample[5] = 2;
        sample[6] = 12;
        for (uint i = 0; i <= 3000; i++)
        {
            sample[8] = (byte)(i / 1000);
            BinaryPrimitives.WriteUInt32LittleEndian(sample.AsSpan(9), i % 1000 * 1_000_000);
            rotor.Write(sample);
        }
    }
}
