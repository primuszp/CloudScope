using CloudScope;
using CloudScope.Commands;
using CloudScope.Loading;
using CloudScope.Store;
using CloudScope.Ui;

internal static class ViewerDocumentChecks
{
    public static void Run(Action<string, bool, string> check)
    {
        string directory = Directory.CreateTempSubdirectory("cloudscope-document-").FullName;
        try
        {
            string path = Path.Combine(directory, "sample survey.xyz");
            const string input = "0 0 0\n1 0 0\n0 1 0\n1 1 0\n";
            File.WriteAllText(path, input);
            using var viewer = new ViewerController(640, 480, HeadlessRenderBackend.Create());
            var commands = new ViewerCommandDispatcher(viewer);
            var keyboard = new ViewerKeyboardState();
            void FinishProcessing()
            {
                viewer.ProcessingCompletion.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
                viewer.UpdateFrame(0, keyboard);
            }

            void WaitForUpload()
            {
                if (!SpinWait.SpinUntil(() => viewer.HasPendingFrameWork, TimeSpan.FromSeconds(10)))
                    throw new TimeoutException("Cloud load did not finish.");
            }

            viewer.OpenXyzPointCloud(path);
            WaitForUpload();
            viewer.Reset();
            viewer.UpdateFrame(0, keyboard);
            check("RESET discards a pending cloud upload", !viewer.Status.HasCloud, viewer.Status.SourceName);

            var open = commands.Execute($"OPENXYZ \"{path}\" 4");
            check("OPENXYZ accepts a quoted path followed by a point limit",
                open.Status == CommandStatus.Ended && open.Message.Contains("Reading"), open.Message);
            if (open.Status != CommandStatus.Ended)
            {
                commands.CancelActive();
                viewer.OpenXyzPointCloud(path);
            }
            WaitForUpload();
            viewer.UpdateFrame(0, keyboard);
            var invalidSize = commands.Execute("POINTSIZE NaN");
            check("POINTSIZE rejects a non-finite value",
                invalidSize.Status == CommandStatus.Prompting && float.IsFinite(viewer.PointSize), invalidSize.Message);
            commands.CancelActive();
            float previousSize = viewer.PointSize;
            commands.Execute("SETVAR PDSIZE NaN");
            check("SETVAR preserves the last finite point size", viewer.PointSize == previousSize, "");
            check("Drawing defaults preserve solid two-pixel polylines",
                viewer.Variables.Read("LINEWIDTH") == "LINEWIDTH = 2" && viewer.Variables.Read("LINETYPE") == "LINETYPE = Solid", "");
            commands.Execute("SETVAR LINEWIDTH 0.75");
            commands.Execute("SETVAR LINETYPE dashdot");
            commands.Execute("SETVAR LINEWIDTH NaN");
            commands.Execute("SETVAR LINEWIDTH 0");
            commands.Execute("SETVAR LINETYPE unknown");
            check("Invalid line styles leave the chosen subpixel width and pattern intact",
                viewer.Variables.Read("LINEWIDTH") == "LINEWIDTH = 0.75" && viewer.Variables.Read("LINETYPE") == "LINETYPE = DashDot", "");

            string inner = Path.Combine(directory, "child.scr");
            string outer = Path.Combine(directory, "parent.scr");
            File.WriteAllText(inner, "SETVAR PDSIZE 3\n");
            File.WriteAllText(outer, $"SCRIPT \"{inner}\"\nSETVAR PDSIZE 5\n");
            commands.Execute($"SCRIPT \"{outer}\"");
            check("A nested script finishes before the following parent line", viewer.PointSize == 5, "");
            File.WriteAllText(outer, "MISSINGCOMMAND\nSETVAR PDSIZE 9\n");
            var scriptFailure = commands.Execute($"SCRIPT \"{outer}\"");
            check("An unknown script command stops later changes",
                scriptFailure.Status == CommandStatus.Failed && viewer.PointSize == 5, scriptFailure.Message);

            viewer.ReconstructSurface();
            WaitForUpload();
            viewer.UpdateFrame(0, keyboard);
            int faces = viewer.Status.SurfaceTriangles;
            viewer.OpenPointTileStore(directory);
            check("Opening an invalid store preserves the reconstructed mesh",
                faces > 0 && viewer.Status.SurfaceTriangles == faces, "");
            viewer.SetColorSource(ColorSource.Class);
            check("Changing point colors preserves the reconstructed mesh",
                faces > 0 && viewer.Status.SurfaceTriangles == faces, "");
            string alias = Path.Combine(directory, Path.GetFileName(path).ToUpperInvariant());
            if (File.Exists(alias))
            {
                viewer.ExportPointCloud(alias, PointCloudExportFormat.PlyAscii);
                check("Export preserves the open source through a case alias", File.ReadAllText(path) == input, "");
            }

            viewer.UndoHistory.BeginMark("ground");
            viewer.SegmentGround();
            FinishProcessing();
            viewer.UndoHistory.Commit();
            viewer.ThinPointCloud(50);
            check("Filtering preserves document labels and undo history",
                viewer.LabelledPointCount > 0 && viewer.UndoHistory.CanUndo, "");
            check("Imported XYZ annotations can be saved beside their source",
                viewer.SaveLabels() && File.Exists(path + ".labels.json"), "");
            string writeback = viewer.SaveLabelsToLas();
            check("XYZ annotations cannot be written back as LAS records",
                writeback.Contains("LAS source") && File.ReadAllText(path) == input, writeback);
            viewer.LoadPointCloud(new PointData[4]);
            check("Replacing a cloud clears its labels, source and undo history",
                viewer.LabelledPointCount == 0 && !viewer.UndoHistory.CanUndo && viewer.Status.SourceName == "", "");

            viewer.SegmentGround();
            FinishProcessing();
            string blocked = Directory.CreateDirectory(Path.Combine(directory, "blocked.cloudscope")).FullName;
            var result = commands.Execute($"QUIT YES \"{blocked}\"");
            check("QUIT keeps the document open if saving the annotated project fails",
                result.Status == CommandStatus.Failed && !viewer.CloseRequested && viewer.LabelledPointCount > 0,
                result.Message);

            string las = Path.Combine(directory, "input.las");
            string store = Path.Combine(directory, "indexed store");
            DataIntegrityChecks.WriteLegacyLas(las, 8);
            var index = commands.Execute($"INDEX \"{las}\" \"{store}\" Source Build");
            FinishProcessing();
            if (!File.Exists(Path.Combine(store, PointTileStore.IndexFileName)))
                throw new InvalidOperationException(index.Message);
            check("A published index contains no temporary chunks",
                !Directory.EnumerateDirectories(store, "chunks-*").Any(), store);
            viewer.OpenPointTileStore(store, replace: true);
            string indexFile = Path.Combine(store, PointTileStore.IndexFileName);
            foreach (string protectedPath in new[] { indexFile, las })
            {
                byte[] original = File.ReadAllBytes(protectedPath);
                viewer.SavePlanarPolylines(protectedPath);
                check($"Polyline export preserves {Path.GetFileName(protectedPath)} of an open store",
                    File.ReadAllBytes(protectedPath).SequenceEqual(original), "");
            }
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
