using System;
using CloudScope.Rendering;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;

namespace CloudScope.Platform.OpenGL.Rendering
{
    /// <summary>
    /// Draws line lists wider than one pixel as screen-space quads, since core-profile
    /// OpenGL will not widen native lines (see <see cref="LineWidth"/>).
    /// </summary>
    /// <remarks>
    /// The segment endpoints are read straight out of the caller's vertex buffer as two
    /// instanced <c>vec3</c> attributes, so callers upload their line list exactly as they do
    /// for <see cref="PrimitiveType.Lines"/> and nothing has to be expanded on the CPU.
    /// </remarks>
    internal sealed class OpenGlWideLineRenderer : IDisposable
    {
        private const int VertexStride = 3 * sizeof(float);

        private int _program = -1;
        private int _vao = -1;
        private int _uMvp;
        private int _uColor;
        private int _uViewport;
        private int _uWidth;
        private readonly int[] _viewport = new int[4];

        private const string VertSrc = @"
#version 330 core
layout(location = 0) in vec3 aStart;
layout(location = 1) in vec3 aEnd;

uniform mat4  uMVP;
uniform vec2  uViewport;   // framebuffer size in pixels
uniform float uWidth;      // line width in pixels

noperspective out vec2 vLineCoord;
noperspective out float vSegmentLength;

" + JoinedLineShaderCore.GlslHeader + JoinedLineShaderCore.Source + @"
void main()
{
    vec4 a = uMVP * vec4(aStart, 1.0);
    vec4 b = uMVP * vec4(aEnd, 1.0);
    JoinedLineVertex line = joinedLineSegment(a, a, b, b, uViewport, uWidth, gl_VertexID);
    gl_Position = line.position;
    vLineCoord = line.coord;
    vSegmentLength = line.limits.y;
}
";

        private const string FragSrc = @"
#version 330 core
uniform vec4 uColor;
uniform float uWidth;
noperspective in vec2 vLineCoord;
noperspective in float vSegmentLength;
out vec4 FragColor;
" + JoinedLineShaderCore.GlslHeader + JoinedLineShaderCore.Source + @"
void main()
{
    float outside = max(max(-vLineCoord.x, vLineCoord.x - vSegmentLength), 0.0);
    float coverage = lineCoverage(length(vec2(outside, vLineCoord.y)), uWidth);
    FragColor = vec4(uColor.rgb, uColor.a * coverage);
}
";

        /// <summary>
        /// Draws <paramref name="vertexCount"/> line-list vertices from <paramref name="vbo"/>
        /// (tightly packed <c>vec3</c>) as quads <paramref name="widthPixels"/> wide.
        /// The bound program and vertex array are restored before returning, so callers can
        /// keep their own shader state across the call.
        /// </summary>
        /// <param name="vertexStride">
        /// Byte distance between vertices in <paramref name="vbo"/>; pass the interleaved
        /// stride when the buffer carries more than the position.
        /// </param>
        public void Draw(
            int vbo,
            int firstVertex,
            int vertexCount,
            ref Matrix4 mvp,
            Vector4 color,
            float widthPixels,
            int vertexStride = VertexStride)
        {
            int segmentCount = vertexCount / 2;
            if (segmentCount <= 0)
                return;

            EnsureResources();

            GL.GetInteger(GetPName.CurrentProgram, out int previousProgram);
            GL.GetInteger(GetPName.VertexArrayBinding, out int previousVao);
            GL.GetInteger(GetPName.Viewport, _viewport);

            GL.UseProgram(_program);
            GL.BindVertexArray(_vao);
            GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);

            // One instance per segment: attribute 0 is its first endpoint, attribute 1 the second.
            int segmentStride = 2 * vertexStride;
            IntPtr baseOffset = (IntPtr)(firstVertex * vertexStride);
            GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, segmentStride, baseOffset);
            GL.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, segmentStride, baseOffset + vertexStride);

            GL.UniformMatrix4(_uMvp, false, ref mvp);
            GL.Uniform4(_uColor, color.X, color.Y, color.Z, color.W);
            GL.Uniform2(_uViewport, MathF.Max(_viewport[2], 1), MathF.Max(_viewport[3], 1));
            GL.Uniform1(_uWidth, widthPixels);

            GL.DrawArraysInstanced(PrimitiveType.TriangleStrip, 0, 4, segmentCount);

            GL.BindVertexArray(previousVao);
            GL.UseProgram(previousProgram);
        }

        /// <summary>Compiles the shader up front, so a broken build fails at startup.</summary>
        public void EnsureResources()
        {
            if (_program != -1)
                return;

            _program = OpenGlShaderCompiler.CreateProgram(VertSrc, FragSrc, "wide line");
            _uMvp = GL.GetUniformLocation(_program, "uMVP");
            _uColor = GL.GetUniformLocation(_program, "uColor");
            _uViewport = GL.GetUniformLocation(_program, "uViewport");
            _uWidth = GL.GetUniformLocation(_program, "uWidth");

            _vao = GL.GenVertexArray();
            GL.BindVertexArray(_vao);
            GL.EnableVertexAttribArray(0);
            GL.EnableVertexAttribArray(1);
            GL.VertexAttribDivisor(0, 1);
            GL.VertexAttribDivisor(1, 1);
            GL.BindVertexArray(0);
        }

        public void Dispose()
        {
            if (_program != -1)
            {
                GL.DeleteProgram(_program);
                _program = -1;
            }
            if (_vao != -1)
            {
                GL.DeleteVertexArray(_vao);
                _vao = -1;
            }
        }
    }
}
