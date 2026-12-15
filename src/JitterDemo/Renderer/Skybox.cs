using JitterDemo.Renderer.OpenGL;

namespace JitterDemo.Renderer;

public sealed class Skybox
{
    private Vao vao = null!;
    private Shader shader = null!;
    private CubemapTexture cubemap = null!;

    public void Load()
    {
        shader = new Shader(Vs, Fs);
        vao = new Vao();

        var vertexBuffer = GpuBuffer.Vertex();
        vertexBuffer.Upload<float>(CubeVertices);
        vao.Attrib(0, vertexBuffer, 3, AttribType.Float, 3 * sizeof(float), 0);

        cubemap = new CubemapTexture();
    }

    public void Draw(Camera camera)
    {
        GLDevice.DepthMask(false);
        GLDevice.CullFace(CullMode.Back);

        shader.Use();
        shader.Set("uView", camera.ViewMatrix);
        shader.Set("uProjection", camera.ProjectionMatrix);

        vao.Bind();
        cubemap.Bind();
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

void main()
{
    float elevation = smoothstep(0.0, 0.9, normalize(vDir).y);
    FragColor = vec4(mix(vec3(0.22, 0.27, 0.35), vec3(0.07, 0.10, 0.16), elevation), 1.0);
}
";
}
