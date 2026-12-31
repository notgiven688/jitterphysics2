using JitterDemo.Renderer.OpenGL;

namespace JitterDemo.Renderer;

public sealed class Skybox
{
    private Vao vao = null!;
    private Shader shader = null!;

    public void Load()
    {
        shader = new Shader(Vs, Fs);
        vao = new Vao();

        var vertexBuffer = GpuBuffer.Vertex();
        vertexBuffer.Upload<float>(CubeVertices);
        vao.Attrib(0, vertexBuffer, 3, AttribType.Float, 3 * sizeof(float), 0);
    }

    public void Draw(Camera camera, Vector3 sunDirection)
    {
        GLDevice.DepthMask(false);
        GLDevice.CullFace(CullMode.Back);

        shader.Use();
        shader.Set("uView", camera.ViewMatrix);
        shader.Set("uProjection", camera.ProjectionMatrix);
        shader.Set("uSunDir", sunDirection);

        vao.Bind();
        GLDevice.DrawArrays(DrawMode.Triangles, 0, 36);

        GLDevice.DepthMask(true);
    }

    private static readonly float[] CubeVertices =
    {
        -1.0f,  1.0f, -1.0f, -1.0f, -1.0f, -1.0f,  1.0f, -1.0f, -1.0f,
         1.0f, -1.0f, -1.0f,  1.0f,  1.0f, -1.0f, -1.0f,  1.0f, -1.0f,
        -1.0f, -1.0f,  1.0f, -1.0f, -1.0f, -1.0f, -1.0f,  1.0f, -1.0f,
        -1.0f,  1.0f, -1.0f, -1.0f,  1.0f,  1.0f, -1.0f, -1.0f,  1.0f,
         1.0f, -1.0f, -1.0f,  1.0f, -1.0f,  1.0f,  1.0f,  1.0f,  1.0f,
         1.0f,  1.0f,  1.0f,  1.0f,  1.0f, -1.0f,  1.0f, -1.0f, -1.0f,
        -1.0f, -1.0f,  1.0f, -1.0f,  1.0f,  1.0f,  1.0f,  1.0f,  1.0f,
         1.0f,  1.0f,  1.0f,  1.0f, -1.0f,  1.0f, -1.0f, -1.0f,  1.0f,
        -1.0f,  1.0f, -1.0f,  1.0f,  1.0f, -1.0f,  1.0f,  1.0f,  1.0f,
         1.0f,  1.0f,  1.0f, -1.0f,  1.0f,  1.0f, -1.0f,  1.0f, -1.0f,
        -1.0f, -1.0f, -1.0f, -1.0f, -1.0f,  1.0f,  1.0f, -1.0f, -1.0f,
         1.0f, -1.0f, -1.0f, -1.0f, -1.0f,  1.0f,  1.0f, -1.0f,  1.0f
    };

    private const string Vs = @"
#version 330 core
layout(location = 0) in vec3 aPos;

out vec3 vDir;

uniform mat4 uProjection;
uniform mat4 uView;

void main()
{
    vDir = aPos;
    gl_Position = uProjection * mat4(mat3(uView)) * vec4(aPos, 1.0);
}
";

    private const string Fs = @"
#version 330 core
in vec3 vDir;
out vec4 FragColor;
uniform vec3 uSunDir;

void main()
{
    vec3 dir = normalize(vDir);
    vec3 sky = mix(vec3(0.61, 0.75, 0.86), vec3(0.34, 0.54, 0.76), smoothstep(-0.15, 0.31, dir.y));
    sky = mix(sky, vec3(0.22, 0.36, 0.62), max(dir.y, 0.0));

    // Keep the solar disc aligned with the light casting the scene's shadows.
    float r = length(dir - uSunDir);
    float edge = max(0.00001, fwidth(r));
    float disc = 1.0 - smoothstep(0.020 - edge, 0.020 + edge, r);
    float glow = 0.45 * exp(-4.0 * r) + 0.62 * exp(-28.0 * r);
    sky = mix(sky, vec3(1.0, 0.98, 0.92), min(glow, 1.0));
    FragColor = vec4(mix(sky, vec3(1.0, 1.0, 0.98), disc), 1.0);
}
";
}
