using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

internal readonly record struct StonexConstraint(int From, int To, StonexPose Relative, float Weight);

internal static class StonexPoseGraph
{
    // Relax relative SE(3) constraints in both directions with the first pose fixed.
    // Sequential edges retain odometry while accepted revisit edges spread corrections.
    public static void Optimize(StonexPose[] trajectory, IReadOnlyList<StonexConstraint> constraints, CancellationToken cancellation)
    {
        if (constraints.Count == 0) return;
        var edges = new List<StonexConstraint>[trajectory.Length];
        for (int i = 0; i < edges.Length; i++) edges[i] = [];
        for (int i = 1; i < trajectory.Length; i++)
        {
            StonexPose delta = trajectory[i].RelativeTo(trajectory[i - 1]);
            Add(new(i - 1, i, delta, 1));
        }
        foreach (var constraint in constraints) Add(constraint);

        // A Gauss-Seidel sweep in both directions propagates each correction along the chain.
        for (int iteration = 0; iteration < 100; iteration++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (int i = 1; i < trajectory.Length; i++) Adjust(i);
            for (int i = trajectory.Length - 2; i >= 1; i--) Adjust(i);
        }

        void Add(StonexConstraint edge)
        {
            edges[edge.To].Add(edge);
            edges[edge.From].Add(new(edge.To, edge.From, StonexPose.Identity.RelativeTo(edge.Relative), edge.Weight));
        }

        void Adjust(int index)
        {
            Vector3 position = Vector3.Zero;
            Vector4 orientation = Vector4.Zero;
            float weight = 0;
            Quaternion reference = trajectory[index].Orientation;
            foreach (StonexConstraint edge in edges[index])
            {
                StonexPose candidate = trajectory[edge.From].Then(edge.Relative);
                var q = new Vector4(candidate.Orientation.Xyz, candidate.Orientation.W);
                if (Vector4.Dot(q, new Vector4(reference.Xyz, reference.W)) < 0) q = -q;
                position += candidate.Position * edge.Weight;
                orientation += q * edge.Weight;
                weight += edge.Weight;
            }
            orientation.Normalize();
            trajectory[index] = new(position / weight, new Quaternion(orientation.Xyz, orientation.W));
        }
    }
}
