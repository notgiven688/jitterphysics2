using System;
using JitterDemo.Renderer.OpenGL;

namespace JitterDemo.Renderer;

/// <summary>
/// Estimate ambient occlusion once per screen region, independently of scene
/// overdraw and MSAA. The lit pass filters the result against the surface depth.
/// </summary>
internal sealed class ScreenSpaceOcclusion
{
    private const int DepthSize = 1024;
    private const int OcclusionSize = DepthSize / 2;

    private readonly Texture2D depth = new();
    private readonly Framebuffer depthTarget = new();
    private readonly Texture2D occlusion = new();
    private readonly Framebuffer occlusionTarget = new();
    private readonly Vao triangle = new();
    private readonly Shader shader = new(Vs, Fs);

    public ScreenSpaceOcclusion()
    {
        depth.Allocate(TextureFormat.Depth, DepthSize, DepthSize, TexelType.Float);
        depth.SetMinMagFilter(TextureFilter.Nearest, TextureFilter.Nearest);
        depth.SetWrap(TextureWrap.ClampToEdge);
        depthTarget.AttachDepthTexture(depth);

        occlusion.Allocate(TextureFormat.RG16F, OcclusionSize, OcclusionSize, TexelType.Float);
        occlusion.SetMinMagFilter(TextureFilter.Linear, TextureFilter.Linear);
        occlusion.SetWrap(TextureWrap.ClampToEdge);
        occlusionTarget.AttachColorTexture(occlusion);
        Framebuffer.Default.Bind();

        shader.Use();
        shader.Set("uDepth", 0);
    }

    public void Render(Camera camera, Shader depthShader, Action<CullMode> drawCallback)
    {
        GLDevice.Viewport(0, 0, DepthSize, DepthSize);
        depthTarget.Bind();
        GLDevice.Clear(ClearFlags.Depth);
        depthShader.Set("uDepthMatrix", camera.ProjectionMatrix * camera.ViewMatrix);
        drawCallback(CullMode.Back);

        GLDevice.Viewport(0, 0, OcclusionSize, OcclusionSize);
        occlusionTarget.Bind();
        depth.Bind(0);
        shader.Use();
        shader.Set("uProjection", camera.ProjectionMatrix);
        GLDevice.Disable(Capability.Blend);
        triangle.Bind();
        GLDevice.DrawArrays(DrawMode.Triangles, 0, 3);
        GLDevice.Enable(Capability.Blend);
    }

    public void Bind(uint unit) => occlusion.Bind(unit);

    private const string Vs = @"
#version 330 core
out vec2 vUV;

void main()
{
    vUV = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
    gl_Position = vec4(vUV * 2.0 - 1.0, 0.0, 1.0);
}
";

    private const string Fs = @"
#version 330 core
in vec2 vUV;
out vec2 result;

uniform sampler2D uDepth;
uniform mat4 uProjection;

vec3 position(vec2 uv, vec2 scale)
{
    vec2 size = vec2(textureSize(uDepth, 0));
    vec2 tap = (floor(uv * size) + 0.5) / size;
    float z = texture(uDepth, tap).r * 2.0 - 1.0;
    float depth = uProjection[3][2] / (z + uProjection[2][2]);
    return vec3((tap * 2.0 - 1.0) / scale, -1.0) * depth;
}

void main()
{
    vec2 scale = vec2(uProjection[0][0], uProjection[1][1]);
    vec2 pixel = 1.0 / vec2(textureSize(uDepth, 0));
    vec2 center = vUV + 0.5 * pixel;
    vec3 p = position(center, scale);
    // Use the nearer neighbor on each axis to avoid crossing silhouettes.
    vec3 l = p - position(center - vec2(pixel.x, 0), scale);
    vec3 r = position(center + vec2(pixel.x, 0), scale) - p;
    vec3 b = p - position(center - vec2(0, pixel.y), scale);
    vec3 t = position(center + vec2(0, pixel.y), scale) - p;
    vec3 n = normalize(cross(abs(l.z) < abs(r.z) ? l : r, abs(b.z) < abs(t.z) ? b : t));

    // Rotate a spiral of taps per pixel. The range and falloff are in world units.
    float radius = clamp(-0.063 * p.z, 0.32, 1.45);
    vec2 range = scale * radius / (-2.0 * p.z);
    float angle = 6.283185 * fract(52.982 * fract(dot(gl_FragCoord.xy, vec2(0.06711, 0.00584))));
    vec2 dir = vec2(sin(angle), cos(angle));
    const int taps = 24;
    float sum = 0.0;
    for (int i = 0; i < taps; i++)
    {
        vec2 uv = center + dir * range * (float(i) + 1.0) / float(taps);
        dir = mat2(-0.737, 0.676, -0.676, -0.737) * dir;
        vec3 delta = position(uv, scale) - p;
        float d = max(length(delta), 0.001);
        float horizon = max(0.0, dot(n, delta) / d - 0.08);
        sum += horizon * (1.0 - smoothstep(0.0, radius, d));
    }
    result = vec2(min(0.52, sum * (3.0 / float(taps))), -p.z);
}
";
}
