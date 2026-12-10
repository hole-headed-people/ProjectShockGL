// MainTexture uses this Image's texture or atlas when no resource override is provided.
Surface = Unlit
Fog = Off

Parameters
    MainTexture: Texture
    Speed: Float = 2
    MinimumBrightness: Float = 0.5

Functions
    GetColor(): Color
    {
        pixel: Color = Sample(MainTexture, UV)
        wave: Float = Sin(UnscaledTime * Speed) * 0.5 + 0.5
        brightness: Float = Lerp(MinimumBrightness, 1, wave)

        return Color(RGB(pixel) * brightness, pixel.a)
    }

Outputs
    BaseColor = GetColor()