#version 330 core
in vec2 vTexCoord;
out vec4 FragColor;
uniform sampler2D uTexture;
uniform vec2 uTargetSize;

void main()
{
    ivec2 size = textureSize(uTexture, 0);
    if (all(equal(size, ivec2(uTargetSize) * 2)))
    {
        FragColor = vec4(texture(uTexture, vTexCoord).rgb, 1.0);
        return;
    }
    vec2 ratio = vec2(size) / uTargetSize;
    vec2 start = floor(gl_FragCoord.xy) * ratio;
    vec2 end = start + ratio;
    ivec2 first = ivec2(floor(start));
    vec3 color = vec3(0.0);
    for (int y = 0; y < 3; y++)
    for (int x = 0; x < 3; x++)
    {
        ivec2 pixel = first + ivec2(x, y);
        vec2 overlap = max(min(vec2(pixel + 1), end) - max(vec2(pixel), start), vec2(0.0));
        float weight = overlap.x * overlap.y;
        if (weight > 0.0) color += texelFetch(uTexture, clamp(pixel, ivec2(0), size - 1), 0).rgb * weight;
    }
    FragColor = vec4(color / (ratio.x * ratio.y), 1.0);
}