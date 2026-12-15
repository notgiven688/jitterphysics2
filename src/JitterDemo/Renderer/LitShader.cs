using JitterDemo.Renderer.OpenGL;

namespace JitterDemo.Renderer;

/// Phong lit shader consumed by <see cref="InstancedDrawable"/> for the lit pass.
/// Samples <see cref="ShadowCaster.CascadeCount"/> shadow maps bound to texture
/// units 0..CASCADES-1, a diffuse texture on unit 3 and optional camera depth on unit 4.
public static class LitShader
{
    public static Shader Create()
    {
        var shader = new Shader(Vs, Fs);
        shader.Use();

        // Bind the samplers to the fixed texture units matched by ShadowCaster / InstancedDrawable.
        shader.Set("uShadowNear", 0);
        shader.Set("uShadowMid", 1);
        shader.Set("uShadowFar", 2);
        shader.Set("uDiffuse", 3);
        shader.Set("uCameraDepth", 4);

        return shader;
    }

    // Vertex: 8-float vertex stream (pos, normal, uv) + per-instance mat4 + color.
    // The normal is transformed by the inverse-transpose of the instance matrix so
    // that non-uniform scale (which the demo uses heavily) does not warp shading.
    private const string Vs = @"
#version 330 core

layout(location = 0) in vec3 aPos;
layout(location = 1) in vec3 aNormal;
layout(location = 2) in vec2 aTexCoord;
layout(location = 3) in mat4 aInstanceModel;
layout(location = 7) in vec3 aInstanceColor;

uniform mat4 uView;
uniform mat4 uProjection;

out vec3 vWorldPos;
out vec3 vWorldNormal;
out vec2 vTexCoord;
out vec3 vInstanceColor;

void main()
{
    vec4 wp = aInstanceModel * vec4(aPos, 1.0);
    vWorldPos = wp.xyz;
    vWorldNormal = normalize(mat3(transpose(inverse(aInstanceModel))) * aNormal);
    vTexCoord = vec2(aTexCoord.x, 1.0 - aTexCoord.y);
    vInstanceColor = aInstanceColor;
    gl_Position = uProjection * uView * wp;
}
";

    // Fragment: material struct matches fields set by InstancedDrawable.ApplyMaterial.
    // Cascade count and split logic are hard-compiled to 3 for simplicity; change
    // both the GLSL and ShadowCaster.CascadeCount together if you need more.
    private const string Fs = @"
#version 330 core

struct Material {
    vec3  tint;
    vec3  specular;
    float shininess;
    float alpha;
    float vertexColorWeight;
    float textureWeight;
    float normalFlip;
    bool grid;
};

uniform Material uMat;
uniform vec3 uViewPos;
uniform mat4 uView;
uniform vec3 uSunDir;

uniform mat4 uLightMatrices[3];
uniform float uCascadeSplits[3];

uniform sampler2D uShadowNear;
uniform sampler2D uShadowMid;
uniform sampler2D uShadowFar;
uniform sampler2D uDiffuse;
uniform sampler2D uCameraDepth;
uniform bool uAmbientOcclusion;
uniform mat4 uProjection;

in vec3 vWorldPos;
in vec3 vWorldNormal;
in vec2 vTexCoord;
in vec3 vInstanceColor;

out vec4 FragColor;

float sampleShadow(mat4 lightMatrix, sampler2D shadowmap, vec3 n)
{
    vec4 lp = lightMatrix * vec4(vWorldPos, 1.0);
    vec3 proj = lp.xyz / lp.w * 0.5 + 0.5;
    if (proj.z > 1.0) return 0.0;

    // Small PCF kernel to soften the edge of contact shadows.
    vec2 texel = 1.0 / vec2(textureSize(shadowmap, 0));
    float bias = 0.0001 + 0.00055 * (1.0 - max(0.0, dot(n, uSunDir)));
    float shadow = 0.0;
    for (int x = -1; x <= 1; x++)
    for (int y = -1; y <= 1; y++)
    {
        float depth = texture(shadowmap, proj.xy + texel * vec2(x,y)).r;
        shadow += step(depth + bias, proj.z);
    }
    return shadow / 9.0;
}

float shadowForPixel(vec3 n)
{
    float viewDepth = abs((uView * vec4(vWorldPos, 1.0)).z);
    if (viewDepth < uCascadeSplits[0]) return sampleShadow(uLightMatrices[0], uShadowNear, n);
    if (viewDepth < uCascadeSplits[1]) return sampleShadow(uLightMatrices[1], uShadowMid, n);
    return sampleShadow(uLightMatrices[2], uShadowFar, n);
}

// Estimate local occlusion from nearby camera-depth samples. Reconstruct in
// view space so the falloff and the rejection of distant surfaces use meters.
float ambientOcclusion(vec3 n)
{
    vec3 p = (uView * vec4(vWorldPos, 1.0)).xyz;
    vec3 normal = mat3(uView) * n;
    vec2 scale = vec2(uProjection[0][0], uProjection[1][1]);
    vec2 center = p.xy / -p.z * scale;
    float radius = clamp(-0.025 * p.z, 0.25, 0.85);
    vec2 range = scale * radius / -p.z;
    // Rotate the taps from pixel to pixel to avoid bands at depth discontinuities.
    float angle = 0.45 * fract(52.982 * fract(dot(gl_FragCoord.xy, vec2(0.06711, 0.00584))));
    vec2 dir = vec2(sin(angle), cos(angle));
    float occlusion = 0.0;
    for (int i = 0; i < 9; i++)
    {
        vec2 uv = center + dir * range * (float(i) + 1.0) / 9.0;
        dir = mat2(-0.737, 0.676, -0.676, -0.737) * dir;
        float z = texture(uCameraDepth, uv * 0.5 + 0.5).r * 2.0 - 1.0;
        float depth = uProjection[3][2] / (z + uProjection[2][2]);
        vec3 delta = vec3(uv / scale, -1.0) * depth - p;
        float d = max(length(delta), 0.001);
        float horizon = max(0.0, dot(normal, delta) / d - 0.08);
        occlusion += horizon * max(0.0, 1.0 - d / radius);
    }
    return min(0.5, occlusion * 0.24);
}

// Filter in screen space, then fade out lines that are too dense to resolve.
float gridLines(vec2 p)
{
    vec2 pixel = max(fwidth(p), vec2(0.0001));
    vec2 dist = abs(fract(p - 0.5) - 0.5) / pixel;
    vec2 lines = (1.0 - smoothstep(0.0, 1.0, dist)) * (1.0 - smoothstep(0.12, 0.5, pixel));
    return max(lines.x, lines.y);
}

void main()
{
    vec3 n = normalize(vWorldNormal) * uMat.normalFlip;
    vec3 eye = uViewPos - vWorldPos;
    vec3 viewDir = normalize(eye);
    float lit = 1.0 - shadowForPixel(n);
    vec3 color;

    if (uMat.grid)
    {
        float grid = 0.050 * gridLines(vWorldPos.xz) + 0.042 * gridLines(vWorldPos.xz / 5.0);
        float pool = 1.0 - smoothstep(0.0, 18.0, length(vWorldPos.xz));
        color = vec3(0.136, 0.166, 0.215) + grid + vec3(0.077, 0.083, 0.095) * pool;
        color *= 0.48 + 0.52 * lit;
        // Scale the haze with camera height to keep distant contact shadows visible.
        float haze = smoothstep(max(24.0, eye.y * 1.6), max(125.0, eye.y * 4.5), length(eye));
        float edge = smoothstep(80.0, 100.0, max(abs(vWorldPos.x), abs(vWorldPos.z)));
        color = mix(color, vec3(0.22, 0.27, 0.35), mix(haze, 1.0, edge));
    }
    else
    {
        vec3 base = mix(uMat.tint, vInstanceColor, uMat.vertexColorWeight);
        if (uMat.textureWeight > 0.0)
            base = mix(base, texture(uDiffuse, vTexCoord).rgb, min(1.0, uMat.textureWeight));
        vec3 fill = mix(vec3(0.42, 0.44, 0.51), vec3(0.72, 0.77, 0.86), 0.5 + 0.5 * n.y);
        float diffuse = max(dot(n, uSunDir), 0.0);
        float edge = pow(1.0 - clamp(dot(viewDir, n), 0.0, 1.0), 3.0);
        float spec = pow(max(dot(n, normalize(uSunDir + viewDir)), 0.0), uMat.shininess);
        float bounce = smoothstep(0.0, 0.6, vWorldPos.y);
        color = base * (fill * (0.72 + 0.28 * bounce) + vec3(0.58, 0.52, 0.42) * diffuse * lit);
        color += uMat.specular * (spec * lit + edge * 0.32);
        color += vec3(0.09, 0.12, 0.15) * edge;
        color += vec3(0.035, 0.046, 0.066) * max(0.0, n.x);
        color = mix(color, vec3(0.22, 0.27, 0.35), 0.45 * smoothstep(60.0, 260.0, length(eye)));
    }

    if (uAmbientOcclusion) color *= 1.0 - ambientOcclusion(n);
    FragColor = vec4(color, uMat.alpha);
}
";
}
