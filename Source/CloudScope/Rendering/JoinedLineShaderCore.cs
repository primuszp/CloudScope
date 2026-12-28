namespace CloudScope.Rendering;

/// <summary>
/// The screen-space expansion shared by the OpenGL and Metal joined-line shaders.
/// </summary>
/// <remarks>
/// Neither core-profile OpenGL nor Metal can widen a native line (see <see cref="LineWidth"/>),
/// so every line in the viewer is a screen-space quad built in the vertex shader. Keeping the
/// expansion in one place - GLSL and MSL only supply a header that maps the vector type names -
/// guarantees a polyline, a gizmo circle and the pivot rings are pixel-identical on both
/// backends. Geometry is emitted overlap-free: a segment stops at the miter intersection on the
/// inside of a bend, at the plain normal offset on the outside, and a round-join fan fills the
/// remaining wedge. Overlapping quads would blend twice and knot every joint of a translucent
/// polyline, which is exactly what a plain per-segment capsule list does.
/// </remarks>
internal static class JoinedLineShaderCore
{
    public const string GlslHeader = @"
#define ATAN2(y, x) atan(y, x)
";

    public const string MetalHeader = @"
#define vec2 float2
#define vec3 float3
#define vec4 float4
#define mat4 float4x4
#define ATAN2(y, x) atan2(y, x)
#define inversesqrt rsqrt
";

    /// <summary>JOINED_LINE_ARC_SEGMENTS must match <see cref="PolylineRenderGeometry.JoinArcSegments"/>.</summary>
    public const string Source = @"
#define JOINED_LINE_ARC_SEGMENTS 8.0
#define JOINED_LINE_UNBOUNDED 1e30

struct JoinedLineVertex
{
    vec4 position;   // clip space
    vec2 coord;      // pixels: along/across the segment, or radial offset inside a join
    vec4 limits;     // body interval for segments, two unit rays for joins
};

// Rougier, JCGT 2013, listing 1 and gl-agg/path.frag (ThirdParty/gl-agg-LICENSE.txt).
// Leave two additional Gaussian radii outside the nominal edge in the geometry.
#define LINE_AA 0.5
float lineRadius(float width) { return 0.5 * max(width, 1.0) + 2.0 * LINE_AA; }

float lineCoverage(float distanceToStroke, float width)
{
    // Put the half-coverage contour at the requested width, including 1 px dots
    // straddling a pixel boundary (sqrt(log(2)) Gaussian radii from the core).
    float core = 0.5 * max(width, 1.0) - 0.83255 * LINE_AA;
    float d = max(distanceToStroke - core, 0.0) / LINE_AA;
    return min(width, 1.0) * exp(-d * d);
}

vec2 joinedLinePerpendicular(vec2 v) { return vec2(-v.y, v.x); }

bool joinedLineSamePoint(vec4 a, vec4 b)
{
    vec3 delta = a.xyz / a.w - b.xyz / b.w;
    return dot(delta, delta) < 1e-12;
}

// A plain outer normal leaves space for the arc. On the inside both quads
// stop at the same miter, so translucent strokes only blend once.
vec2 joinedLineJointOffset(
    vec2 incoming, vec2 outgoing, vec2 normal,
    float side, float halfWidth, float incomingLength, float outgoingLength)
{
    float turn = incoming.x * outgoing.y - incoming.y * outgoing.x;
    float innerSide = turn >= 0.0 ? 1.0 : -1.0;
    vec2 plain = normal * side * halfWidth;
    if (side != innerSide || (abs(turn) < 1e-6 && dot(incoming, outgoing) > 0.0))
        return plain;

    vec2 incomingNormal = joinedLinePerpendicular(incoming);
    vec2 miterSum = incomingNormal + joinedLinePerpendicular(outgoing);
    if (dot(miterSum, miterSum) < 1e-12)
        return plain;   // a 180 degree reversal has no intersection

    vec2 miter = normalize(miterSum);
    float miterLength = halfWidth / max(abs(dot(miter, incomingNormal)), 0.1);
    // Both segments clamp against the same shorter neighbour, so their inner corners stay
    // on one point; without the clamp a sharp bend folds the quad past its far end.
    miterLength = min(miterLength, min(incomingLength, outgoingLength));
    return miter * innerSide * miterLength;
}

// vertexIndex 0..3 of a triangle strip: 0 and 1 at the start point, 2 and 3 at the end.
JoinedLineVertex joinedLineSegment(
    vec4 clipPrevious, vec4 clipStart, vec4 clipEnd, vec4 clipNext,
    vec2 viewport, float width, int vertexIndex)
{
    JoinedLineVertex result;
    bool atStart = vertexIndex < 2;
    float side = (vertexIndex - 2 * (vertexIndex / 2)) == 0 ? -1.0 : 1.0;
    vec4 clipHere = atStart ? clipStart : clipEnd;
    result.position = clipHere;
    result.coord = vec2(0.0, 0.0);
    result.limits = vec4(0.0);

    // Behind the eye the perspective divide is meaningless; collapsing the quad keeps the
    // segment from smearing across the whole viewport.
    if (clipStart.w <= 0.0 || clipEnd.w <= 0.0)
        return result;

    vec2 halfViewport = max(viewport, vec2(1.0, 1.0)) * 0.5;
    vec2 pStart = clipStart.xy / clipStart.w * halfViewport;
    vec2 pEnd = clipEnd.xy / clipEnd.w * halfViewport;
    vec2 delta = pEnd - pStart;
    float length2 = dot(delta, delta);
    vec2 direction = length2 > 1e-12 ? delta * inversesqrt(length2) : vec2(1.0, 0.0);
    vec2 normal = joinedLinePerpendicular(direction);
    float segmentLength = sqrt(length2);
    float halfWidth = lineRadius(width);

    bool startJoins = clipPrevious.w > 0.0 && !joinedLineSamePoint(clipPrevious, clipStart);
    bool endJoins = clipNext.w > 0.0 && !joinedLineSamePoint(clipNext, clipEnd);

    vec2 here = atStart ? pStart : pEnd;
    vec2 offset;
    if (atStart ? startJoins : endJoins)
    {
        vec4 clipOther = atStart ? clipPrevious : clipNext;
        vec2 other = clipOther.xy / clipOther.w * halfViewport;
        float otherLength = length(other - here);
        vec2 incoming = atStart && otherLength > 1e-6 ? (here - other) / otherLength : direction;
        vec2 outgoing = !atStart && otherLength > 1e-6 ? (other - here) / otherLength : direction;
        offset = joinedLineJointOffset(
            incoming, outgoing, normal, side, halfWidth,
            atStart ? otherLength : segmentLength,
            atStart ? segmentLength : otherLength);
    }
    else
    {
        // A free end is extended by the half width and rounded by the fragment shader.
        offset = normal * side * halfWidth + direction * (atStart ? -halfWidth : halfWidth);
    }

    result.position = vec4(clipHere.xy + offset / halfViewport * clipHere.w, clipHere.z, clipHere.w);
    result.coord = vec2((atStart ? 0.0 : segmentLength) + dot(offset, direction), dot(offset, normal));
    result.limits = vec4(startJoins ? -JOINED_LINE_UNBOUNDED : 0.0,
                         endJoins ? JOINED_LINE_UNBOUNDED : segmentLength, 0.0, 0.0);
    return result;
}

// A round join drawn as a triangle list fanning from the inner intersection point over the
// outer arc, so it exactly covers the wedge the two segment quads leave open.
JoinedLineVertex joinedLineJoin(
    vec4 clipPrevious, vec4 clipJoint, vec4 clipNext,
    vec2 viewport, float width, int vertexIndex)
{
    JoinedLineVertex result;
    result.position = clipJoint;
    result.coord = vec2(0.0, 0.0);
    result.limits = vec4(0.0);
    if (clipPrevious.w <= 0.0 || clipJoint.w <= 0.0 || clipNext.w <= 0.0)
        return result;

    vec2 halfViewport = max(viewport, vec2(1.0, 1.0)) * 0.5;
    vec2 pPrevious = clipPrevious.xy / clipPrevious.w * halfViewport;
    vec2 pJoint = clipJoint.xy / clipJoint.w * halfViewport;
    vec2 pNext = clipNext.xy / clipNext.w * halfViewport;
    vec2 incomingDelta = pJoint - pPrevious;
    vec2 outgoingDelta = pNext - pJoint;
    float incomingLength = length(incomingDelta);
    float outgoingLength = length(outgoingDelta);
    if (incomingLength < 1e-6 || outgoingLength < 1e-6)
        return result;

    vec2 incoming = incomingDelta / incomingLength;
    vec2 outgoing = outgoingDelta / outgoingLength;
    float turn = incoming.x * outgoing.y - incoming.y * outgoing.x;
    float angle = ATAN2(turn, dot(incoming, outgoing));
    if (abs(angle) < 1e-4)
        return result;   // collinear: the segment quads already meet without a gap

    float innerSide = turn >= 0.0 ? 1.0 : -1.0;
    float halfWidth = lineRadius(width);
    vec2 incomingNormal = joinedLinePerpendicular(incoming);

    int triangle = vertexIndex / 3;
    int corner = vertexIndex - triangle * 3;
    vec2 point;
    if (corner == 0)
    {
        point = joinedLineJointOffset(
            incoming, outgoing, incomingNormal, innerSide, halfWidth,
            incomingLength, outgoingLength);
    }
    else
    {
        float step = float(triangle + corner - 1) / JOINED_LINE_ARC_SEGMENTS;
        vec2 spoke = incomingNormal * (-innerSide) * halfWidth;
        float rotation = angle * step;
        float cosine = cos(rotation);
        float sine = sin(rotation);
        point = vec2(
            spoke.x * cosine - spoke.y * sine,
            spoke.x * sine + spoke.y * cosine);
    }

    result.position = vec4(
        clipJoint.xy + point / halfViewport * clipJoint.w, clipJoint.z, clipJoint.w);
    result.coord = point;
    result.limits = vec4(-incoming, outgoing);
    return result;
}

// Analytic dash atlas for gl-agg patterns (1,2), (0,2), (1,2,0,2), (1,2,0,2,0,2).
// The nearest mark is either behind the sample or ahead of it. Never let a mark
// beyond a free end bleed back into the last gap.
float lineDashDistance(float along, vec2 bounds, vec4 pattern)
{
    float period = pattern.y;
    float units = pattern.z;
    float unit = period / units;
    // Clip against the full path, even when a cap spans several short segments.
    // An interval beginning exactly at the terminal endpoint is outside.
    float end = min(bounds.y, pattern.w);
    float x = min(max(along, bounds.x), end - 1e-4);
    float start = period * floor((x + pattern.x) / period) - pattern.x;
    float stop = min(start + (units == 2.0 ? 0.0 : unit), end);
    float d = abs(along - clamp(along, start, stop));
    if (start + period < end - 1e-4) d = min(d, abs(start + period - along));
    if (units >= 5.0 && start + 3.0 * unit < end - 1e-4)
        d = min(d, abs(start + 3.0 * unit - along));
    if (units == 7.0 && start + 5.0 * unit < end - 1e-4)
        d = min(d, abs(start + 5.0 * unit - along));
    return d;
}

float joinedLineCoverage(vec2 coord, vec4 limits, vec4 pattern, float width)
{
    // Project the join onto the nearer arm. In the outer wedge the closest
    // point is the joint itself. In the inner wedge use the arm's true distance.
    if (dot(limits.zw, limits.zw) > 0.0)
    {
        float a = max(dot(coord, limits.xy), 0.0);
        float b = max(dot(coord, limits.zw), 0.0);
        vec2 delta = coord - (a > b ? a * limits.xy : b * limits.zw);
        coord = vec2(a > b ? -a : b, length(delta));
        limits = vec4(-JOINED_LINE_UNBOUNDED, JOINED_LINE_UNBOUNDED, 0.0, 0.0);
    }
    // The cursor rubber band keeps its original flat caps and duty cycle.
    if (pattern.y > 0.0 && pattern.z == 0.0)
    {
        float u = coord.x + pattern.x;
        u -= pattern.y * floor(u / pattern.y);
        float coverage = clamp(min(u, pattern.y * 0.55 - u) + 0.5, 0.0, 1.0);
        if (coord.x > limits.y || coord.x < limits.x) return 0.0;
        return lineCoverage(abs(coord.y), width) * coverage;
    }
    float outside = pattern.y > 0.0 ? lineDashDistance(coord.x, limits.xy, pattern)
        : max(max(limits.x - coord.x, coord.x - limits.y), 0.0);
    return lineCoverage(length(vec2(outside, coord.y)), width);
}
";
}
