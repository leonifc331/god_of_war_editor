#version 430 core

layout (location = 0) in vec3 aPosition;
layout (location = 1) in vec3 aNormal;
layout (location = 2) in vec2 aTexCoord0;    // UV Layer 0
layout (location = 3) in vec4 aColor;
layout (location = 4) in vec2 aBoneIndices;  // Optional: bone indices for skinning
layout (location = 5) in float aBoneWeight;  // Optional: bone weight for skinning
layout (location = 7) in vec2 aTexCoord1;    // UV Layer 1 (GOW uses max 2 UV layers)

out vec3 FragPos;
out vec3 Normal;
out vec2 TexCoord0;
out vec2 TexCoord1;
out vec2 ReflectCoord;  // Spheremap UV for reflection/environment mapping
out vec4 Color;
out vec4 DebugInfo;  // x=boneIndex1, y=boneIndex2, z=weight, w=unused
flat out int DrawIndex;

uniform mat4 uProjection;
uniform mat4 uView;
uniform int uDebugMode;                // 0=normal, 1=joint index, 2=weight, 3=blend joints
uniform int uSkeletonJointCount;       // For blend joint detection

// SSBO path: per-draw material data
uniform int uUseSsbo;                 // 0=legacy uniforms, 1=SSBO path
uniform int uDrawIndex;               // index into SSBO drawData array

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

layout(std430, binding = 3) buffer BoneDataBuffer {
    mat4 boneMatrices[];
};

// Legacy UBOs (used when uUseSsbo == 0)
uniform mat4 uModel;
uniform int uUseSkinning;
layout(std140) uniform BoneMatrices {
    mat4 uBoneMatrices[256];
};
layout(std140) uniform InvBoneMatrices {
    mat4 uInvBoneMatrices[256];
};

void main()
{
    vec3 finalPosition;
    vec3 finalNormal;

    // Pass bone info to fragment shader for debug visualization
    DebugInfo = vec4(aBoneIndices.x, aBoneIndices.y, aBoneWeight, 0.0);

    mat4 modelMatrix;
    mat3 normalMatrix;
    bool doSkinning;

    if (uUseSsbo == 1) {
        int di = uDrawIndex;
        DrawIndex = di;
        DrawData dd = drawData[di];
        modelMatrix = dd.model;
        normalMatrix = mat3(dd.normalMatRow0.xyz, dd.normalMatRow1.xyz, dd.normalMatRow2.xyz);
        doSkinning = (dd.packedFlags & 0x10u) != 0u;

        if (doSkinning) {
            int boneBase = dd.boneSetIndex * 256;
            int boneIndex1 = int(aBoneIndices.x);
            int boneIndex2 = int(aBoneIndices.y);
            float weight1 = aBoneWeight;
            float weight2 = 1.0 - aBoneWeight;

            mat4 bone1 = boneMatrices[boneBase + boneIndex1];
            mat4 bone2 = boneMatrices[boneBase + boneIndex2];
            mat4 boneTransform = bone1 * weight1 + bone2 * weight2;

            finalPosition = vec3(boneTransform * vec4(aPosition, 1.0));
            finalNormal = mat3(boneTransform) * aNormal;
        } else {
            finalPosition = aPosition;
            finalNormal = aNormal;
        }
    } else {
        DrawIndex = uDrawIndex;
        modelMatrix = uModel;
        normalMatrix = mat3(transpose(inverse(uModel))); // Legacy: compute on GPU
        doSkinning = (uUseSkinning == 1);

        if (doSkinning) {
            int boneIndex1 = int(aBoneIndices.x);
            int boneIndex2 = int(aBoneIndices.y);
            float weight1 = aBoneWeight;
            float weight2 = 1.0 - aBoneWeight;

            mat4 bone1 = uBoneMatrices[boneIndex1];
            mat4 bone2 = uBoneMatrices[boneIndex2];
            mat4 boneTransform = bone1 * weight1 + bone2 * weight2;

            finalPosition = vec3(boneTransform * vec4(aPosition, 1.0));
            finalNormal = mat3(boneTransform) * aNormal;
        } else {
            finalPosition = aPosition;
            finalNormal = aNormal;
        }
    }

    vec4 worldPos = modelMatrix * vec4(finalPosition, 1.0);
    FragPos = worldPos.xyz;
    Normal = normalMatrix * finalNormal;

    // Pass UV layers to fragment shader (GOW uses max 2)
    TexCoord0 = aTexCoord0;
    TexCoord1 = aTexCoord1;

    Color = aColor;

    gl_Position = uProjection * uView * worldPos;

    // Calculate spheremap UV for reflection/environment mapping
    vec3 viewNormal = mat3(uView) * Normal;
    viewNormal = normalize(viewNormal);
    ReflectCoord = viewNormal.xy * 0.5 + 0.5;
}
