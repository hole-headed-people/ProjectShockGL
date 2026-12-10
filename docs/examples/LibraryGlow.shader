// Requires Libraries/SurfaceMath.shaderfunctions somewhere under Content/Shaders.
Surface = Lit
Fog = On

Parameters
    MainTexture: Texture
    Tint: Color = White
    GlowColor: Color = Color(0.25, 1, 0.5, 1)
    Strength: Float = 0.5
    Power: Float = 3

Outputs
    BaseColor = Sample(MainTexture, UV) * Tint
    Emission = RGB(GlowColor) * GetEdge(WorldNormal, ViewDirection, Power) * Strength