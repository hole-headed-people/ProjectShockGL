// Lit Fresnel glow using typed user functions and immutable local values.
Version = 1
Surface = Lit
Fog = ApplyFog

Parameters
    MainTexture: Texture
    Tint: Color = White
    GlowColor: Color = Color(0.25, 1, 0.5, 1)
    Strength: Float = 1
    Power: Float = 3
    ApplyFog: Bool = true

Functions
    GetGlow(normal: Vector3, view: Vector3): Vector3
    {
        edge: Float = Fresnel(normal, view, Power)
        intensity: Float = edge * Strength
        glow: Vector3 = RGB(GlowColor) * intensity

        return glow
    }

Outputs
    BaseColor = Sample(MainTexture, UV) * Tint
    Emission = GetGlow(WorldNormal, ViewDirection)
    Alpha = 1
