Version = 1
Surface = Lit
Fog = On

Parameters
    MainTexture: Texture
    Tint: Color = White
    Amplitude: Float = 0.1
    Speed: Float = 2

Functions
    GetWind(position: Vector3): Vector3
    {
        phase: Float = Time * Speed + Dot(position, Vector3(0, 1, 0))
        wave: Float = Sin(phase)
        offset: Vector3 = Vector3(wave * Amplitude, 0, 0)

        return position + offset
    }

Outputs
    BaseColor = Sample(MainTexture, UV) * Tint
    VertexPosition = GetWind(LocalPosition)
