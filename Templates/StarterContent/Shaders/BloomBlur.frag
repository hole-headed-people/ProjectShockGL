#version 330 core
in vec2 vTexCoord;
out vec4 FragColor;
uniform sampler2D uTexture;
uniform vec2 uStep;
uniform float uRadius;

void main()
{
    vec3 color = texture(uTexture, vTexCoord).rgb;
    if (uRadius <= 0.0)
    {
        FragColor = vec4(color, 1.0);
        return;
    }
    float sigma = max(uRadius * 0.5, 0.5);
    float denominator = 2.0 * sigma * sigma;
    float total = 1.0;
    int radius = int(ceil(uRadius));
    // Pair adjacent taps through linear filtering, without gaps at large radii.
    for (int i = 1; i <= 64; i += 2)
    {
        if (i > radius) break;
        float first = exp(-float(i * i) / denominator);
        float second = i + 1 <= radius ? exp(-float((i + 1) * (i + 1)) / denominator) : 0.0;
        float weight = first + second;
        float offset = (float(i) * first + float(i + 1) * second) / max(weight, 0.000001);
        color += texture(uTexture, vTexCoord + uStep * offset).rgb * weight;
        color += texture(uTexture, vTexCoord - uStep * offset).rgb * weight;
        total += 2.0 * weight;
    }
    FragColor = vec4(color / total, 1.0);
}