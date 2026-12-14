namespace ProjectShockGL.Rendering;

internal static class SkinningShader
{
    internal static string Vertex(bool lit) => Header + (lit ? "out vec3 vNormal;\n" : "") + """
        void main()
        {
            mat4 skin = Joint(int(aJoints.x)) * aWeights.x
                      + Joint(int(aJoints.y)) * aWeights.y
                      + Joint(int(aJoints.z)) * aWeights.z
                      + Joint(int(aJoints.w)) * aWeights.w;
            mat4 transform = uModel * skin;
            vec4 world = transform * vec4(aPosition, 1.0);
            vWorldPos = world.xyz;
            vTexCoord = uUvRect.xy + aTexCoord * uUvRect.zw;
            vLightmapUV = vec2(0.0);
        """ + (lit ? """
            mat3 linear = mat3(transform);
            vec3 normal = abs(determinant(linear)) > 1e-8 ? transpose(inverse(linear)) * aNormal : linear * aNormal;
            vNormal = dot(normal, normal) > 1e-12 ? normalize(normal) : vec3(0.0, 0.0, 1.0);
        """ : "") + "\n gl_Position = uProjection * uView * world;\n}\n";

    private const string Header = """
        #version 330 core
        layout(location = 0) in vec3 aPosition;
        layout(location = 1) in vec3 aNormal;
        layout(location = 2) in vec2 aTexCoord;
        layout(location = 10) in vec4 aJoints;
        layout(location = 11) in vec4 aWeights;
        uniform mat4 uModel;
        uniform mat4 uView;
        uniform mat4 uProjection;
        uniform vec4 uUvRect;
        uniform samplerBuffer uJointMatrices;
        out vec2 vTexCoord;
        out vec2 vLightmapUV;
        out vec3 vWorldPos;
        mat4 Joint(int index)
        {
            int start = index * 4;
            return mat4(texelFetch(uJointMatrices, start), texelFetch(uJointMatrices, start + 1),
                        texelFetch(uJointMatrices, start + 2), texelFetch(uJointMatrices, start + 3));
        }

        """;
}
