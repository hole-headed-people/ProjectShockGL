#version 330 core
in vec2 vTexCoord;
out vec4 FragColor;
uniform sampler2D uTexture;
uniform float uThreshold;

void main()
{
    vec3 color = texture(uTexture, vTexCoord).rgb;
    float brightness = max(color.r, max(color.g, color.b));
    float contribution = max(brightness - uThreshold, 0.0) / max(brightness, 0.0001);
    FragColor = vec4(color * contribution, 1.0);
}