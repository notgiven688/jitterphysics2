using JitterDemo.Renderer.OpenGL;

namespace JitterDemo.Renderer;

/// Phong lit shader consumed by <see cref="InstancedDrawable"/> for the lit pass.
/// Samples <see cref="ShadowCaster.CascadeCount"/> shadow maps bound to texture
/// units 0..CASCADES-1, a diffuse texture on unit 3 and optional ambient occlusion on unit 4.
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
        shader.Set("uOcclusion", 4);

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
    bool boxEdges;
};

uniform Material uMat;
uniform vec3 uViewPos;
uniform mat4 uView;
uniform vec3 uSunDir;

uniform mat4 uLightMatrices[3];
uniform float uCascadeSplits[3];

uniform sampler2DShadow uShadowNear;
uniform sampler2DShadow uShadowMid;
uniform sampler2DShadow uShadowFar;
uniform sampler2D uDiffuse;
uniform sampler2D uOcclusion;
uniform bool uAmbientOcclusion;
uniform mat4 uProjection;

in vec3 vWorldPos;
in vec3 vWorldNormal;
in vec2 vTexCoord;
in vec3 vInstanceColor;

out vec4 FragColor;

float sampleLight(mat4 lightMatrix, sampler2DShadow shadowmap, vec3 n)
{
    vec4 lp = lightMatrix * vec4(vWorldPos, 1.0);
    vec3 proj = lp.xyz / lp.w * 0.5 + 0.5;
    if (proj.z > 1.0) return 1.0;

    // Each tap blends four depth comparisons. A wider footprint on the floor
    // softens cast shadows while keeping the seams between stacked bodies crisp.
    vec2 stride = (uMat.grid ? 2.0 : 1.25) / vec2(textureSize(shadowmap, 0));
    // The floor is culled from the light pass. Count coplanar box bottoms
    // as shadowed so the filter doesn't leave a bright line at the contact.
    proj.z += uMat.grid ? 0.00015 : -0.0001 - 0.00055 * (1.0 - max(0.0, dot(n, uSunDir)));
    float light = 0.0;
    for (int x = -1; x <= 1; x++)
    for (int y = -1; y <= 1; y++)
        light += texture(shadowmap, vec3(proj.xy + stride * vec2(x,y), proj.z));
    return light / 9.0;
}

float lightForPixel(vec3 n)
{
    float viewDepth = abs((uView * vec4(vWorldPos, 1.0)).z);
    if (viewDepth < uCascadeSplits[0]) return sampleLight(uLightMatrices[0], uShadowNear, n);
    if (viewDepth < uCascadeSplits[1]) return sampleLight(uLightMatrices[1], uShadowMid, n);
    return sampleLight(uLightMatrices[2], uShadowFar, n);
}

// Blend nearby samples, rejecting geometry at other depths so that contact
// shading doesn't bleed onto objects in front of it.
float ambientOcclusion()
{
    vec3 p = (uView * vec4(vWorldPos, 1.0)).xyz;
    vec2 scale = vec2(uProjection[0][0], uProjection[1][1]);
    vec2 size = vec2(textureSize(uOcclusion, 0));
    vec2 center = p.xy / -p.z * scale * 0.5 + 0.5;
    const vec2 taps[5] = vec2[5](vec2(0), vec2(-1, -1), vec2(1, -1), vec2(-1, 1), vec2(1, 1));
    vec2 sum = vec2(0.0);
    for (int i = 0; i < 5; i++)
    {
        vec2 value = texture(uOcclusion, center + 1.3 * taps[i] / size).rg;
        float dz = (value.y + p.z) / max(0.02, -0.012 * p.z);
        sum += vec2(value.x, 1.0) / (1.0 + dz * dz);
    }
    return sum.x / max(0.1, sum.y);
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
    float lit = lightForPixel(n);
    vec3 color;

    if (uMat.grid)
    {
        // Trade fine lines for a coarser scale as the camera pulls back.
        float coarse = smoothstep(35.0, 115.0, length(eye));
        float grid = 0.050 * gridLines(vWorldPos.xz / 5.0)
                   + mix(0.035 * gridLines(vWorldPos.xz), 0.050 * gridLines(vWorldPos.xz / 25.0), coarse);
        grid *= mix(0.35, 1.0, smoothstep(0.04, 0.23, viewDir.y));
        color = (uMat.tint + grid) * mix(vec3(0.43, 0.49, 0.57), vec3(1.0), lit);
    }
    else
    {
        vec3 base = mix(uMat.tint, vInstanceColor, uMat.vertexColorWeight);
        if (uMat.textureWeight > 0.0)
            base = mix(base, texture(uDiffuse, vTexCoord).rgb, min(1.0, uMat.textureWeight));

        // Cool skylight above, warm light reflected by the ground below.
        vec3 fill = mix(vec3(0.53, 0.47, 0.40), vec3(0.64, 0.71, 0.81), 0.5 + 0.5 * n.y);
        fill += vec3(0.06, 0.095, 0.12) * max(0.0, n.x);
        float diffuse = max(dot(n, uSunDir), 0.0);
        color = base * (fill + vec3(0.63, 0.56, 0.45) * diffuse * lit);
        if (uMat.specular != vec3(0.0))
        {
            float edge = pow(1.0 - clamp(dot(viewDir, n), 0.0, 1.0), 4.0);
            float spec = pow(max(dot(n, normalize(uSunDir + viewDir)), 0.0), uMat.shininess);
            color += uMat.specular * (spec * lit + edge * 0.55);
            color += vec3(0.11, 0.14, 0.17) * edge;
        }
        if (uMat.boxEdges)
        {
            // Light the upper lip and shade the lower lip without changing the box silhouette.
            vec2 width = max(fwidth(vTexCoord), vec2(0.0001));
            vec2 dist = min(vTexCoord, 1.0 - vTexCoord) / width;
            vec2 lip = (1.0 - smoothstep(0.0, 1.3, dist)) * (1.0 - smoothstep(0.06, 0.24, width));
            vec2 facing = sign(vTexCoord - 0.5) * dFdy(vTexCoord) / width;
            color *= 1.0 - 0.13 * max(lip.x, lip.y);
            color += 0.19 * max(0.0, dot(lip, facing)) * (0.6 + 0.4 * lit);
        }
        color = mix(color, vec3(0.53, 0.74, 0.96), 0.48 * smoothstep(75.0, 300.0, length(eye)));
    }

    if (uAmbientOcclusion) color *= 1.0 - ambientOcclusion();
    FragColor = vec4(color, uMat.alpha);
}
";
}
