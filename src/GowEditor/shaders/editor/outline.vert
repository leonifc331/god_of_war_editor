#version 330 core

layout (location = 0) in vec3 aPosition;
layout (location = 1) in vec3 aNormal;
layout (location = 4) in vec2 aBoneIndices;
layout (location = 5) in float aBoneWeight;

uniform mat4 uProjection;
uniform mat4 uView;
uniform mat4 uModel;
uniform float uOutlineWidth;
uniform int uUseSkinning;

// UBOs for bone matrices (same as unified shader)
layout(std140) uniform BoneMatrices {
    mat4 uBoneMatrices[256];
};

void main()
{
    vec3 finalPosition;
    vec3 finalNormal;

    // Apply skinning if enabled
    if (uUseSkinning == 1)
    {
        int boneIndex1 = int(aBoneIndices.x);
        int boneIndex2 = int(aBoneIndices.y);
        float weight1 = aBoneWeight;
        float weight2 = 1.0 - aBoneWeight;

        mat4 bone1 = uBoneMatrices[boneIndex1];
        mat4 bone2 = uBoneMatrices[boneIndex2];
        mat4 boneTransform = bone1 * weight1 + bone2 * weight2;

        finalPosition = vec3(boneTransform * vec4(aPosition, 1.0));
        finalNormal = mat3(boneTransform) * aNormal;
    }
    else
    {
        finalPosition = aPosition;
        finalNormal = aNormal;
    }

    // Expand position along normal for outline effect
    vec3 expandedPosition = finalPosition + normalize(finalNormal) * uOutlineWidth;

    vec4 worldPos = uModel * vec4(expandedPosition, 1.0);
    gl_Position = uProjection * uView * worldPos;
}
