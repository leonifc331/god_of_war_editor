#version 430 core

in vec3 FragPos;
in vec3 Normal;
in vec2 TexCoord0;
in vec2 TexCoord1;
in vec2 ReflectCoord;  // Spheremap UV for reflection/environment mapping
in vec4 Color;
in vec4 DebugInfo;  // x=boneIndex1, y=boneIndex2, z=weight, w=unused
flat in int DrawIndex;

out vec4 FragColor;

uniform sampler2D uTexture;
uniform int uUseLighting;             // 0=unlit, 1=lit
uniform vec3 uLightDir;               // Light direction (for lit mode)
uniform vec3 uAmbientColor;           // Ambient light color
uniform float uShininess;             // Shininess factor
uniform int uDebugMode;               // 0=normal, 1=joint index, 2=weight, 3=blend joints
uniform int uSkeletonJointCount;      // For blend joint detection
uniform int uJointMapLength;          // Length of jointMap for this primitive

// SSBO path control
uniform int uUseSsbo;                 // 0=legacy uniforms, 1=SSBO path

// Legacy uniforms (used when uUseSsbo == 0)
uniform int uHasTexture;
uniform vec4 uColor;
uniform vec3 uEmissiveColor;
uniform vec2 uUVOffsets[4];
uniform int uTextureLayer;
uniform int uMaterialStage;
uniform int uUseReflection;
uniform int uAlphaCutout;

// SSBO per-draw data (same struct as vertex shader)
struct DrawData {
    mat4  model;
    vec4  normalMatRow0;
    vec4  normalMatRow1;
    vec4  normalMatRow2;
    vec4  color;
    vec4  emissiveAndPad;
    vec4  uvOffsets01;
    vec4  uvOffsets23;
    uint  packedFlags;
    int   boneSetIndex;
    uint  _pad0;
    uint  _pad1;
};

layout(std430, binding = 2) buffer DrawDataBuffer {
    DrawData drawData[];
};

// HSV to RGB conversion for coloring joints
vec3 hsv2rgb(vec3 c) {
    vec4 K = vec4(1.0, 2.0 / 3.0, 1.0 / 3.0, 3.0);
    vec3 p = abs(fract(c.xxx + K.xyz) * 6.0 - K.www);
    return c.z * mix(K.xxx, clamp(p - K.xxx, 0.0, 1.0), c.y);
}

void main()
{
    // Debug visualization modes
    if (uDebugMode > 0)
    {
        vec3 debugColor = vec3(1.0);
        int boneIdx1 = int(DebugInfo.x);
        int boneIdx2 = int(DebugInfo.y);
        float weight = DebugInfo.z;

        if (uDebugMode == 1) {
            float hue = mod(float(boneIdx1) * 0.618033988749895, 1.0);
            debugColor = hsv2rgb(vec3(hue, 0.8, 0.9));
        } else if (uDebugMode == 2) {
            debugColor = vec3(1.0 - weight, weight, 0.2);
        } else if (uDebugMode == 3) {
            bool isBlend1 = boneIdx1 >= uSkeletonJointCount;
            bool isBlend2 = boneIdx2 >= uSkeletonJointCount;
            bool outOfRange1 = boneIdx1 >= uJointMapLength;
            bool outOfRange2 = boneIdx2 >= uJointMapLength;
            if (outOfRange1 || outOfRange2) debugColor = vec3(1.0, 1.0, 0.0);
            else if (isBlend1 || isBlend2) debugColor = vec3(1.0, 0.3, 0.3);
            else debugColor = vec3(0.3, 0.5, 1.0);
        } else if (uDebugMode == 4) {
            if (boneIdx1 >= 80 || boneIdx2 >= 80) debugColor = vec3(1.0, 0.5, 0.0);
            else debugColor = vec3(0.5, 0.5, 0.5);
        }
        FragColor = vec4(debugColor, 1.0);
        return;
    }

    // Read per-draw material params from SSBO or legacy uniforms
    vec4 matColor;
    vec3 emissiveColor;
    vec2 uvOffsets[4];
    int textureLayer;
    int materialStage;
    bool hasTexture;
    bool useReflection;
    bool isAlphaCutout;

    if (uUseSsbo == 1) {
        DrawData dd = drawData[DrawIndex];
        matColor = dd.color;
        emissiveColor = dd.emissiveAndPad.xyz;
        uvOffsets[0] = dd.uvOffsets01.xy;
        uvOffsets[1] = dd.uvOffsets01.zw;
        uvOffsets[2] = dd.uvOffsets23.xy;
        uvOffsets[3] = dd.uvOffsets23.zw;
        uint flags = dd.packedFlags;
        hasTexture    = (flags & 0x01u) != 0u;
        textureLayer  = int((flags >> 1) & 0x01u);
        materialStage = int((flags >> 2) & 0x03u);
        useReflection = (flags & 0x20u) != 0u;
        isAlphaCutout = (flags & 0x40u) != 0u;
    } else {
        matColor = uColor;
        emissiveColor = uEmissiveColor;
        uvOffsets[0] = uUVOffsets[0];
        uvOffsets[1] = uUVOffsets[1];
        uvOffsets[2] = uUVOffsets[2];
        uvOffsets[3] = uUVOffsets[3];
        hasTexture = (uHasTexture == 1);
        textureLayer = uTextureLayer;
        materialStage = uMaterialStage;
        useReflection = (uUseReflection == 1);
        isAlphaCutout = (uAlphaCutout == 1);
    }

    // Select UV coordinates
    vec2 baseUV;
    if (useReflection) {
        baseUV = ReflectCoord;
    } else {
        baseUV = (textureLayer == 0) ? TexCoord0 : TexCoord1;
    }

    // Apply UV animation offset for this material stage
    vec2 animatedUV = baseUV + uvOffsets[materialStage];
    vec4 texColor = hasTexture ? texture(uTexture, animatedUV) : vec4(1.0);
    vec4 baseColor = texColor * Color * matColor;

    // Alpha cutout
    if (isAlphaCutout && baseColor.a < 0.376) {
        discard;
    }

    vec3 finalColor;

    if (uUseLighting == 1) {
        vec3 norm = normalize(Normal);
        vec3 lightDir = normalize(uLightDir);
        float diff = max(dot(norm, lightDir), 0.0);
        vec3 ambient = uAmbientColor * baseColor.rgb;
        vec3 diffuse = diff * baseColor.rgb;
        finalColor = ambient + diffuse + emissiveColor;
    } else {
        finalColor = baseColor.rgb + emissiveColor;
    }

    FragColor = vec4(finalColor, baseColor.a);
}
