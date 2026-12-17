using CloudScope.Loading.Stonex;
using OpenTK.Mathematics;

internal static class StonexVideoChecks
{
    internal static void Run(string survey, Action<string, bool, string> check)
    {
        var modes = StonexSlamMode.All;
        check("All Stonex presets round-trip by keyword and retain their sensor requirements",
            modes.Count == 30 && modes.All(m => StonexSlamMode.Find(m.Name.ToLowerInvariant()) == m &&
                (m.Group == StonexModeGroup.Baseline) == !(m.Options.UseMountCalibration || m.Options.UseTimedDeskew ||
                    m.Options.UsesSurveyCalibration || m.Options.UseGyroBiasSmoother) &&
                (m.Group == StonexModeGroup.SurveyTuned) == (m.Options.AdaptiveGnss || m.Options.UseGnssCourse)) &&
            StonexSlamMode.Find("Lidar").Options == new StonexSlamOptions() &&
            StonexSlamMode.Find("Auto").Options == new StonexSlamOptions { AutoCalibrate = true } &&
            StonexSlamMode.Find("FactoryYaml").Options == new StonexSlamOptions { UseFactoryYaml = true } &&
            StonexSlamMode.Find("FactoryGnss").Options is { UseFactoryYaml: true, UseFactoryGnss: true, ReadGyro: true } &&
            StonexSlamMode.Find("StrainGnss").Options == new StonexSlamOptions().WithStrainGnss(), StonexSlamMode.Describe());

        string cam = Directory.CreateDirectory(Path.Combine(survey, "COLOR_CAM")).FullName;
        string times = Path.Combine(cam, "corcam_1.ts");
        File.WriteAllText(times, "604799.95\n0.02\n0.02\n0.15\n");
        const double sunday = 315964800;
        var clock = StonexCameraTimeline.Read(times, sunday);
        check("Stonex UTC week rollover, missing exposure and repeated timestamps preserve decoder indices",
            clock.Duplicates == 1 && clock.Gaps == 1 && clock.Nearest(sunday - .04) == 0 &&
            clock.Nearest(sunday + .02) == -1 && clock.Nearest(sunday + .08) == -1 && clock.Nearest(sunday + .15) == 3,
            string.Join(", ", clock.Times));
        File.WriteAllText(times, "12.5\n12.4\n");
        check("Stonex inventory flags invalid timestamps and absent second camera",
            StonexVideo.Inspect(survey).Contains("Disordered") && StonexVideo.Inspect(survey).Contains("corcam_2: missing"), times);
        var rigPath = Directory.CreateDirectory(Path.Combine(survey, "optics")).FullName;
        File.WriteAllText(Path.Combine(rigPath, "slam_calib.yaml"), "    sn: unit1");
        File.WriteAllText(Path.Combine(rigPath, "pano_calib.yaml"), "sn: unit2");
        check("Panorama serial mismatch is reported independently of video availability",
            StonexVideo.Inspect(rigPath).Contains("different devices"), rigPath);
        File.WriteAllText(Path.Combine(rigPath, "pano_calib.yaml"), "sn: \"unit1\"");
        check("Matching panorama metadata is distinguished from raw lens data",
            StonexVideo.Inspect(rigPath).Contains("Panorama coordinates are separate"), rigPath);

        string trackPath = Path.Combine(cam, "test.csv");
        File.WriteAllText(trackPath, "unix_time_utc,x_m,y_m,z_m,qx,qy,qz,qw\n0,0,0,0,0,0,0,1\n" +
            "0.2,2,0,0,0,0,0,1\n0.8,8,0,0,0,0,0,1\n");
        var track = new StonexVideoTrack(trackPath);
        check("Video poses interpolate at exposure time without extrapolating or crossing trajectory gaps",
            track.TryAt(.1, out var pose) && pose.Position == Vector3.UnitX && !track.TryAt(.4, out _) &&
            !track.TryAt(-.1, out _) && !track.TryAt(.9, out _), trackPath);

        check("Unknown mounts cannot inherit the original vehicle mask", Rejects(() => StonexVideoMask.Read(survey)), survey);
        var defaults = StonexVideoMask.Read(survey, "Stonex.vehicle-mask.json");
        var left = new StonexVideoMask(defaults["corcam_1"], 100, 100);
        var right = new StonexVideoMask(defaults["corcam_2"], 100, 100);
        check("Both vehicle roofs and the left camera cable are masked independently",
            left.Excludes(5850) && right.Excludes(5850) && left.Excludes(4525) && !right.Excludes(4525) &&
            left.Excludes(7090) && right.Excludes(7010) && !left.Excludes(5050) && !right.Excludes(5050), cam);
        var model = new StonexCamera([100,100,2,50,50,40,40,0,0,0,0], [1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1]);
        var rig = new StonexCamera([3000,3000,2,1500,1500,820,820,0,0,0,0],
            [1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1]);
        check("Camera trials reject radial folds, clipped circles and invalid numbers",
            Rejects(() => rig.TrialLens([1500,1500,820,820,-1,0,0,0])) &&
            Rejects(() => rig.TrialLens([1500,1500,1200,820,0,0,0,0])) &&
            Rejects(() => rig.TrialLens([1500,1500,820,820,0,0,double.NaN,0])), survey);
        var trial = rig.TrialLens([1480,1490,820,820,.001,0,0,0]);
        check("A lens trial keeps the mount and leaves production intrinsics unchanged",
            trial.Pixel(Vector3.UnitZ, out _, out _) == 1490 * 3000 + 1480 &&
            rig.Pixel(Vector3.UnitZ, out _, out _) == 1500 * 3000 + 1500 &&
            trial.Pixel(new Vector3(1,0,1), out _, out _) == 1490 * 3000 + 2124, survey);
        var frames = new WhiteFrames();
        using var stream = new StonexFrameFusion(1, model, new([.1], 0, 0), left, track, frames, 0);
        StonexVideoPoint[] points =
        [
            new(new(1, 1, 2), .11, 0), new(new(1, 0, -2), .11, 0),
            new(new(1, 0, 2), .11, 0), new(new(1, 0, 4), .11, 0)
        ];
        Queue<StonexVideoBatch> window = new();
        window.Enqueue(new(.11, .11, points));
        stream.Process(window, .2, default);
        var white = points[2].Votes.Choose();
        check("Masked white never reaches the sampler, visible white remains RGB 255",
            points[0].Votes.Count == 0 && points[1].Votes.Count == 0 && stream.Masked == 1 && frames.Reads == 1 &&
            white == new VideoColor(255, 255, 255, 1), white.ToString());
        check("A nearer surface hides the farther point along the same ray",
            stream.Occluded == 1 && points[3].Votes.Count == 0, stream.Occluded.ToString());
        var votes = new StonexColorVotes();
        votes.Offer(.01f, white);
        votes.Offer(.2f, new(10, 20, 30, 2));
        votes.Offer(.3f, new(11, 21, 31, 2));
        check("Multiple views reject a transient white outlier without mixing foreground and background",
            votes.Choose() == new VideoColor(11, 21, 31, 2), votes.Choose().ToString());
        var refined = model.Refine(new(0, .1, 0));
        check("A positive camera Y residual shifts the optical axis right",
            refined.Pixel(new(0, 0, 2), out float depth, out _) == 5054 && Math.Abs(depth - 2) < 1e-5, depth.ToString());
        var moving = new WhiteFrames();
        using var fusion = new StonexFrameFusion(2, model, new([.08, .11, .11, .18], 1, 0), right, track, moving, .02);
        StonexVideoPoint[] pair = [new(new(1, 0, 2), .1, 0), new(new(1, 0, 4), .1, 0)];
        Queue<StonexVideoBatch> sequence = new();
        sequence.Enqueue(new(.1, .1, pair));
        fusion.Process(sequence, .15, default);
        check("Lag is added to exposure time and duplicate frames do not vote",
            moving.Reads == 1 && pair[0].Votes.Count == 1 && pair[1].Votes.Count == 0, moving.Reads.ToString());
        fusion.Process(sequence, .21, default);
        check("A later viewpoint recovers a previously occluded point",
            moving.Reads == 2 && pair[0].Votes.Count == 2 && pair[1].Votes.Choose().Camera == 2, moving.Reads.ToString());
        for (int i = 1; i < 10; i++) votes.Offer(i, new(200, 200, 200, 1));
        check("View selection keeps a bounded set of the lowest-cost samples", votes.Count == 5 &&
            votes.Choose() != white, votes.Choose().ToString());
        var fallback = new StonexColorVotes();
        fallback.Offer(1, white, distant: true);
        var local = new VideoColor(32, 45, 80, 2);
        fallback.Offer(2, local);
        fallback.Offer(.1f, white, distant: true);
        check("Distant views only fill missing colors, even when they arrive before a local view",
            fallback.Count == 1 && !fallback.DistantOnly && fallback.Choose() == local, fallback.Choose().ToString());
        check("Extended video search cannot cross a trajectory discontinuity",
            track.CrossesGap(.1, .8) && track.CrossesGap(.8, .2) && !track.CrossesGap(0, .2) &&
            !track.CrossesGap(.8, .8), trackPath);

        File.AppendAllText(trackPath, "1,8,0,0,0,0,0,1\n1.2,8,0,0,0,0,0,1\n1.4,8,0,0,0,0,0,1\n");
        var extendedFrames = new WhiteFrames();
        using var extended = new StonexFrameFusion(1, model, new([.8], 0, 0), left, new StonexVideoTrack(trackPath),
            extendedFrames, 0, extended: true);
        StonexVideoPoint[] context = [new(new(8, 0, 2), .8, 0)];
        StonexVideoPoint[] targets = [new(new(8, 0, 4), 1.4, 0), new(new(9, 0, 2), 1.4, 0)];
        Queue<StonexVideoBatch> contextWindow = new();
        contextWindow.Enqueue(new(.8, .8, context, DepthOnly: true));
        contextWindow.Enqueue(new(1.4, 1.4, targets));
        extended.Process(contextWindow, 1.4, default);
        check("Extra LiDAR context hides background without gaining votes or hiding a separate direction",
            context[0].Votes.Count == 0 && targets[0].Votes.Count == 0 && targets[1].Votes.DistantOnly &&
            targets[1].Votes.Count == 1 && extended.Occluded == 1, extended.Occluded.ToString());
        File.WriteAllText(StonexVideoMask.PathIn(survey), "{\"corcam_1\":[]}");
        check("An incomplete custom mask cannot silently disable body exclusion",
            Rejects(() => StonexVideoMask.Read(survey)) &&
            Rejects(() => new StonexVideoMask([[[0,0],[1,1],[0,1],[1,0]]], 10, 10)), cam);
    }

    private static bool Rejects(Action action)
    {
        try { action(); return false; }
        catch (InvalidDataException) { return true; }
    }

    private sealed class WhiteFrames : IStonexVideoFrames
    {
        public int Reads { get; private set; }
        public ReadOnlySpan<byte> Frame(int index)
        {
            Reads++;
            return Enumerable.Repeat(byte.MaxValue, 100 * 100 * 3).ToArray();
        }

        public void Dispose() { }
    }
}
