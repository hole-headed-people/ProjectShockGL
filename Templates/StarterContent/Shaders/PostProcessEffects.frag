#version 330 core

in vec2 vTexCoord;
out vec4 FragColor;

uniform sampler2D uTexture;
uniform sampler2D uBloomTexture;
uniform float uBloomIntensity;
uniform float uTime;
uniform vec2 uScreenSize;
uniform vec2 uTexelSize;

uniform int uColorAdjustmentEnabled;
uniform float uExposure;
uniform float uContrast;
uniform float uSaturation;
uniform vec3 uColorFilter;
uniform float uVignetteStrength;
uniform float uVignetteRadius;
uniform float uVignetteSoftness;
uniform vec3 uVignetteColor;
uniform float uGrainStrength;
uniform float uGrainSize;
uniform float uGrainSpeed;
uniform float uChromaticAberrationPixels;
uniform int uLiftGammaGainEnabled;
uniform vec3 uLift;
uniform vec3 uGamma;
uniform vec3 uGain;

float grainNoise(vec2 cell, float frame)
{
    uint hash = uint(cell.x) * 1973u + uint(cell.y) * 9277u + uint(frame) * 26699u + 911u;
    hash = (hash ^ (hash >> 16)) * 2246822519u;
    hash = (hash ^ (hash >> 13)) * 3266489917u;
    hash ^= hash >> 16;
    return float(hash & 0x00ffffffu) / 16777215.0;
}

void main()
{
    vec4 scene = texture(uTexture, vTexCoord);
    if (uChromaticAberrationPixels > 0.0)
    {
        vec2 centered = vTexCoord * 2.0 - 1.0;
        vec2 radialPixels = (vTexCoord - 0.5) * uScreenSize;
        vec2 direction = radialPixels / max(length(radialPixels), 0.0001);
        float edgeWeight = clamp(dot(centered, centered) * 0.5, 0.0, 1.0);
        vec2 offset = direction * uTexelSize * uChromaticAberrationPixels * edgeWeight;
        scene.r = texture(uTexture, vTexCoord + offset).r;
        scene.b = texture(uTexture, vTexCoord - offset).b;
    }

    if (uBloomIntensity > 0.0)
        scene.rgb += texture(uBloomTexture, vTexCoord).rgb * uBloomIntensity;

    if (uColorAdjustmentEnabled != 0)
    {
        scene.rgb *= exp2(uExposure) * uColorFilter;
        scene.rgb = (scene.rgb - 0.5) * uContrast + 0.5;
        float luminance = dot(scene.rgb, vec3(0.2126, 0.7152, 0.0722));
        scene.rgb = mix(vec3(luminance), scene.rgb, uSaturation);
    }

    if (uLiftGammaGainEnabled != 0)
    {
        vec3 lifted = scene.rgb + uLift * (1.0 - scene.rgb);
        scene.rgb = pow(max(lifted, vec3(0.0)), 1.0 / max(uGamma, vec3(0.0001))) * uGain;
    }

    if (uVignetteStrength > 0.0)
    {
        float distanceFromCenter = length((vTexCoord - 0.5) * 2.0) / sqrt(2.0);
        float edge = smoothstep(uVignetteRadius, uVignetteRadius + uVignetteSoftness, distanceFromCenter);
        scene.rgb = mix(scene.rgb, uVignetteColor, edge * uVignetteStrength);
    }

    if (uGrainStrength > 0.0)
    {
        vec2 cell = floor(gl_FragCoord.xy / uGrainSize);
        float noise = grainNoise(cell, floor(max(uTime, 0.0) * uGrainSpeed)) - 0.5;
        scene.rgb += noise * uGrainStrength;
    }
    FragColor = vec4(clamp(scene.rgb, 0.0, 1.0), scene.a);
}