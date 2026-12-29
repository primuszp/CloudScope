using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using CloudScope;
using CloudScope.Commands;
using CloudScope.Loading;

internal static class ExchangeChecks
{
    private sealed record SurfaceFixture(string Name, float[] Positions, int Neighbors, float MaximumEdge, int[] Indices, float[] Normals);
    private sealed class DirectProgress(Action<int> report) : IProgress<int> { public void Report(int value) => report(value); }

    public static async Task Run(Action<string, bool, string> check)
    {
        string dir = Path.Combine(Path.GetTempPath(), "cloudscope-exchange-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string xyz = Path.Combine(dir, "input.xyz");
            File.WriteAllText(xyz, "100001.25 200000.5 3 255 0 0\n100003.25 200002.5 5 0 0 255\n");
            var cloud = XyzPointCloudLoader.Load(xyz);
            var dataset = cloud.ToDataset();
            dataset.ApplyFilter(new ZFilter(4, 6));
            foreach (var format in Enum.GetValues<PointCloudExportFormat>())
            {
                string output = Path.Combine(dir, format.ToString());
                using (var stream = File.Create(output)) PointCloudExporter.Write(stream, dataset, format, _ => 6);
                if (format is PointCloudExportFormat.PlyAscii or PointCloudExportFormat.PlyBinary)
                {
                    var result = PlyPointCloudLoader.Load(output);
                    check($"{format} export preserves world coordinates and source mapping",
                        result.LoadedCount == 1 && Math.Abs(result.CenterX - 100003.25) < 1e-6 && result.Points[0].B == 1 && result.Attributes.Class[0] == 6, "");
                }
                else if (format == PointCloudExportFormat.Pts)
                    check("PTS export reimports filtered sample", PtsPointCloudLoader.Load(output).LoadedCount == 1, "");
                else
                    check($"{format} export contains world coordinates", File.ReadAllText(output).Contains("100003.25"), "");
            }

            File.WriteAllText(xyz, "0 0 1000 255 0 0\n1 1 0.1 0 1 0\n");
            var dim = XyzPointCloudLoader.Load(xyz).ToDataset();
            dim.ApplyFilter(new ZFilter(0, 1));
            foreach (var format in new[] { PointCloudExportFormat.PlyAscii, PointCloudExportFormat.PlyBinary })
            {
                string path = Path.Combine(dir, $"{format}.ply");
                using (var stream = File.Create(path)) PointCloudExporter.Write(stream, dim, format);
                var reloaded = PlyPointCloudLoader.Load(path);
                check($"{format} preserves a single dark green byte after filtering",
                    reloaded.Points.Single().G == 1f / 255, reloaded.Points[0].G.ToString());
                check($"{format} exports the exact height used by the filter",
                    reloaded.Attributes.Z.Single() == 0.1, reloaded.Attributes.Z[0].ToString("R"));
            }
            string ply = Path.Combine(dir, "bad.ply");
            File.WriteAllText(ply, "ply\nformat ascii 1.0\nelement vertex 1\nproperty float x\nproperty float y\nproperty float z\n" +
                "property float red\nproperty float green\nproperty float blue\nend_header\n1 2 3 NaN 0 1\n");
            bool invalidColor = false;
            try { PlyPointCloudLoader.Load(ply); } catch (InvalidDataException) { invalidColor = true; }
            check("PLY rejects non-finite RGB before GPU upload", invalidColor, "");
            File.WriteAllText(xyz, "X,Y,Z\ninvalid 2 3\n1 2 3\n");
            bool invalidRow = false;
            try { XyzPointCloudLoader.Load(xyz); } catch (InvalidDataException) { invalidRow = true; }
            check("XYZ rejects a malformed first record after a column header", invalidRow, "");

            string ptx = Path.Combine(dir, "scan.ptx");
            const string scanHeader = "1\n2\n0 0 0\n1 0 0\n0 1 0\n0 0 1\n0 1 0 0\n-1 0 0 0\n0 0 1 0\n10 20 30 1\n";
            File.WriteAllText(ptx, scanHeader + "1 2 3 1 255 0 0\n0 0 0 0 0 0 0\n");
            var transformed = PtxPointCloudLoader.Load(ptx);
            check("PTX row-vector rotation, translation and invalid point omission",
                transformed.LoadedCount == 1 && transformed.CenterX == 8 && transformed.CenterY == 21 && transformed.CenterZ == 33, "");
            File.WriteAllText(ptx, scanHeader + "1 2 3 1\n");
            check("PTX stops at the requested limit before reading another record",
                PtxPointCloudLoader.Load(ptx, 1).LoadedCount == 1, "");
            bool rejected = false;
            try { PtxPointCloudLoader.Load(ptx); } catch (EndOfStreamException) { rejected = true; }
            check("PTX rejects truncated scans", rejected, "");

            string e57 = Path.Combine(AppContext.BaseDirectory, "Fixtures", "two-scans.e57");
            var decoded = E57PointCloudLoader.Load(e57);
            check("Independent libE57 fixture: multiple scans, pose and invalid masks", decoded.LoadedCount == 4 &&
                Math.Abs(decoded.CenterX - 506.5) < 1e-4 && Math.Abs(decoded.CenterY - 1010.5) < 1e-4 && Math.Abs(decoded.CenterZ - 1520) < 1e-4,
                $"count={decoded.LoadedCount}; center={decoded.CenterX},{decoded.CenterY},{decoded.CenterZ}");
            var limited = E57PointCloudLoader.Load(e57, 2);
            check("E57 limits count valid records in scan order, skipping invalid measurements",
                limited.LoadedCount == 2 && Enumerable.Range(0, 2).All(i =>
                    Math.Abs(limited.CenterX + limited.Points[i].X - decoded.CenterX - decoded.Points[i].X) < 1e-4 &&
                    Math.Abs(limited.CenterY + limited.Points[i].Y - decoded.CenterY - decoded.Points[i].Y) < 1e-4), "");
            var reopened = E57PointCloudLoader.Load(e57, decoded.LoadedCount);
            check("An E57 project's saved point count reproduces the full source",
                reopened.ToDataset().SourcePayloadSha256 == decoded.ToDataset().SourcePayloadSha256, "");
            string damaged = Path.Combine(dir, "damaged.e57");
            byte[] bytes = File.ReadAllBytes(e57); bytes[60] ^= 1; File.WriteAllBytes(damaged, bytes);
            rejected = false;
            try { E57PointCloudLoader.Load(damaged); } catch (InvalidDataException) { rejected = true; }
            check("E57 rejects checksum corruption", rejected, "");

            var points = (from y in Enumerable.Range(0, 5) from x in Enumerable.Range(0, 5) select new PointData { X = x, Y = y, Z = 0 }).ToArray();
            var attrs = new PointCloudAttributes(new byte[25], new ushort[25], new byte[25], new double[25], 0, 0);
            var plane = new PointCloudDataset(points, 25, 4, false, 1, attrs, 100, 200, 300);
            var mesh = SurfaceReconstruction.Build(plane, 8, 1.5f);
            check("Surface reconstruction produces nondegenerate plane triangles", mesh.Indices.Length >= 3 &&
                mesh.Indices.All(i => i >= 0 && i < 25) && Enumerable.Range(0, mesh.Indices.Length / 3).All(t =>
                    OpenTK.Mathematics.Vector3.Cross(mesh.Vertices[mesh.Indices[t * 3 + 1]] - mesh.Vertices[mesh.Indices[t * 3]],
                        mesh.Vertices[mesh.Indices[t * 3 + 2]] - mesh.Vertices[mesh.Indices[t * 3]]).Z > 0), "");
            var obj = new StringWriter(); MeshExporter.WriteObj(obj, mesh);
            check("OBJ exports world coordinates and one-based faces", obj.ToString().Contains("v 100 200 300") && obj.ToString().Contains("\nf "), "");

            var fixtures = JsonSerializer.Deserialize<SurfaceFixture[]>(File.ReadAllText(
                Path.Combine(AppContext.BaseDirectory, "Fixtures", "surface-reference.json")),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            foreach (var fixture in fixtures)
            {
                int count = fixture.Positions.Length / 3;
                var sample = Enumerable.Range(0, count).Select(i => new PointData
                { X = fixture.Positions[i * 3], Y = fixture.Positions[i * 3 + 1], Z = fixture.Positions[i * 3 + 2] }).ToArray();
                var data = new PointCloudDataset(sample, count, 100, false, 1,
                    new PointCloudAttributes(new byte[count], new ushort[count], new byte[count], new double[count], 0, 0));
                var reconstructed = SurfaceReconstruction.Build(data, fixture.Neighbors, fixture.MaximumEdge);
                check($"Reference surface {fixture.Name}: triangle indices and winding", reconstructed.Indices.SequenceEqual(fixture.Indices),
                    $"actual={reconstructed.Indices.Length / 3}; expected={fixture.Indices.Length / 3}");
                check($"Reference surface {fixture.Name}: PCA normals", Enumerable.Range(0, count).All(i =>
                    Math.Abs(reconstructed.Normals[i].X - fixture.Normals[i * 3]) < 1e-5 &&
                    Math.Abs(reconstructed.Normals[i].Y - fixture.Normals[i * 3 + 1]) < 1e-5 &&
                    Math.Abs(reconstructed.Normals[i].Z - fixture.Normals[i * 3 + 2]) < 1e-5), "");
            }
            using (var stop = new CancellationTokenSource())
            {
                int count = 200_001;
                var sample = Enumerable.Range(0, count).Select(i => new PointData { X = i % 501, Y = i / 501 }).ToArray();
                var data = new PointCloudDataset(sample, count, 1000, false, 1,
                    new PointCloudAttributes(new byte[count], new ushort[count], new byte[count], new double[count], 0, 0));
                bool cancelled = false;
                try { SurfaceReconstruction.Build(data, cancellation: stop.Token,
                    progress: new DirectProgress(p => { if (p == 10) stop.Cancel(); })); }
                catch (OperationCanceledException) { cancelled = true; }
                check("Reconstruction accepts more than 200,000 points and cancels during indexing", cancelled, "");
            }
            check("OBJ exports per-vertex normals and indexed normal references", obj.ToString().Contains("\nvn ") && obj.ToString().Contains("//"), "");
            var colored = mesh with { Colors = Enumerable.Repeat(new OpenTK.Mathematics.Vector3(1, 0, 0), mesh.Vertices.Length).ToArray() };
            var coloredObj = new StringWriter(); MeshExporter.WriteObj(coloredObj, colored);
            check("OBJ exports optional vertex colors", coloredObj.ToString().Contains("v 100 200 300 1 0 0"), "");

            int port;
            var socket = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); socket.Start();
            port = ((IPEndPoint)socket.LocalEndpoint).Port; socket.Stop();
            string stopPayload = new string('x', 256 * 1024) + " Árvíztűrő tükörfúrógép";
            LocalCommandServer? server = null;
            using var api = server = new LocalCommandServer(port, (command, token) =>
            {
                if (command == "STOP") server!.StopAfterCurrentResponse();
                return Task.FromResult<object>(new { command, ready = true, detail = command == "STOP" ? stopPayload : "" });
            });
            using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(5) };
            var unauthorized = await client.GetAsync("/health");
            check("Local API rejects missing token", unauthorized.StatusCode == HttpStatusCode.Unauthorized, "");
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", api.Token);
            check("Local API authenticated health", (await client.GetAsync("/health")).IsSuccessStatusCode, "");
            var reply = await client.PostAsync("/exec", new StringContent("{\"command\":\"THIN 25\"}", Encoding.UTF8, "application/json"));
            check("Local API forwards commands without separate handlers", reply.IsSuccessStatusCode && (await reply.Content.ReadAsStringAsync()).Contains("THIN 25"), "");
            foreach (string malformed in new[] { "{}", "{\"command\":123}", "{\"command\":null}", "[1]", "broken" })
            {
                using var invalid = await client.PostAsync("/exec", new StringContent(malformed, Encoding.UTF8, "application/json"));
                check($"Local API rejects malformed command payload {malformed}", invalid.StatusCode == HttpStatusCode.BadRequest, "");
            }
            check("Local API remains healthy after malformed requests", (await client.GetAsync("/health")).IsSuccessStatusCode, "");
            using var stopRequest = new HttpRequestMessage(HttpMethod.Post, "/exec")
            { Content = new StringContent("{\"command\":\"STOP\"}", Encoding.UTF8, "application/json") };
            // Read headers first, so shutdown must also preserve a body the client has not consumed yet.
            using var stopped = await client.SendAsync(stopRequest, HttpCompletionOption.ResponseHeadersRead);
            check("Local API stop response closes the connection gracefully", stopped.Headers.ConnectionClose == true, "");
            long? declaredLength = stopped.Content.Headers.ContentLength;
            byte[] stopBody = await stopped.Content.ReadAsByteArrayAsync();
            check("Local API stop response declares its complete UTF-8 byte length", declaredLength == stopBody.Length, "");
            using var stopResult = JsonDocument.Parse(stopBody);
            check("Local API stop command receives a complete large response", stopped.IsSuccessStatusCode &&
                stopResult.RootElement.GetProperty("command").GetString() == "STOP" &&
                stopResult.RootElement.GetProperty("detail").GetString() == stopPayload, "");
        }
        catch (Exception ex) { check("Exchange integration checks", false, ex.ToString()); }
        finally { Directory.Delete(dir, true); }
    }
}
