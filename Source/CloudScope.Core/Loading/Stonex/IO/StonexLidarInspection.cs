namespace CloudScope.Loading.Stonex;

public static partial class StonexSlam
{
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
}
