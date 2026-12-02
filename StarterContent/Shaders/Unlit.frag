#version 330 core

in vec2 vTexCoord;
in vec3 vWorldPos;

out vec4 FragColor;

uniform sampler2D uTexture;
uniform vec4 uColor;
uniform int uSurfaceMode = 1;
uniform float uAlphaCutoff;

uniform vec3 uCameraPos;
uniform vec3 uFogColor;
uniform float uFogNear;
uniform float uFogFar;
uniform bool uFogEnabled;

/* SHADER_ASSET_DECLARATIONS */

void main()
{
    /* SHADER_ASSET_SURFACE_BEGIN */
    vec4 texColor = texture(uTexture, vTexCoord);
    if (uSurfaceMode == 1 && texColor.a < uAlphaCutoff) discard;
    vec3 finalColor = texColor.rgb * uColor.rgb;
    /* SHADER_ASSET_SURFACE_END */
    /* SHADER_ASSET_EMISSION */

    if (uFogEnabled /* SHADER_ASSET_FOG */)
    {
        float dist = length(vWorldPos - uCameraPos);
        float fogFactor = clamp((uFogFar - dist) / (uFogFar - uFogNear), 0.0, 1.0);
        finalColor = mix(uFogColor, finalColor, fogFactor);
    }
    
    FragColor = vec4(finalColor, uSurfaceMode == 0 ? 1.0 : texColor.a * uColor.a /* SHADER_ASSET_ALPHA */);
}
