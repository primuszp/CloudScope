using System.Collections.Generic;
using System.Threading;
using CloudScope.Selection;
using OpenTK.Mathematics;

namespace CloudScope.Sections;

/// <summary>Intersects an ordinary selection volume with the points visible in a section.</summary>
public sealed class SectionSelectionQuery(IPointSelectionQuery inner, SectionClip section)
    : IPointSelectionQuery
{
    public bool IsEmpty => inner.IsEmpty;

    public bool Contains(float x, float y, float z) =>
        inner.Contains(x, y, z) && section.Contains(new Vector3(x, y, z));

    public void GetBounds(out Vector3 min, out Vector3 max)
    {
        inner.GetBounds(out min, out max);
        if (!section.Enabled) return;
        section.GetBounds(out var sectionMin, out var sectionMax);
        min = Vector3.ComponentMax(min, sectionMin);
        max = Vector3.ComponentMin(max, sectionMax);
    }

    public IReadOnlyList<int> Resolve(PointData[] points, CancellationToken cancellationToken = default) =>
        PointSelectionQuery.Resolve(this, points, cancellationToken);
}
