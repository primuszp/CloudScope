using System;
using OpenTK.Mathematics;

namespace CloudScope.Selection
{
    internal static class GripHitTestSupport
    {
        // Drawing and section targets build their descriptors in handle order.
        public static bool TryGet(IReadOnlyList<GripDescriptor> grips, int handle, out GripDescriptor grip)
        {
            bool valid = (uint)handle < (uint)grips.Count;
            grip = valid ? grips[handle] : default;
            return valid;
        }

        public static int Nearest(List<GripDescriptor> grips, OrbitCamera camera, int x, int y, float threshold)
        {
            int best = -1;
            foreach (var grip in grips)
            {
                float distance = PointDistance(camera, grip.Position, x, y);
                if (distance < threshold)
                {
                    threshold = distance;
                    best = grip.Index;
                }
            }
            return best;
        }

        public static float SegmentDistance(OrbitCamera camera, Vector3 a, Vector3 b, int x, int y)
        {
            var (ax, ay, aBehind) = camera.WorldToScreen(a);
            var (bx, by, bBehind) = camera.WorldToScreen(b);
            return aBehind || bBehind ? float.MaxValue : GripInteractionMath.SegmentDistance(x, y, ax, ay, bx, by);
        }

        public static float PointDistance(
            OrbitCamera camera,
            Vector3 worldPosition,
            int mouseX,
            int mouseY)
        {
            var (screenX, screenY, behind) = camera.WorldToScreen(worldPosition);
            if (behind)
                return float.MaxValue;

            float dx = screenX - mouseX;
            float dy = screenY - mouseY;
            return MathF.Sqrt(dx * dx + dy * dy);
        }
    }
}
