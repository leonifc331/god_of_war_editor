using System.Numerics;
using SharpGLTF.Schema2;
using StbImageSharp;

namespace GowEditor.Core.Import;

public static class GltfParser
{
    public static GltfImportData Parse(string filePath)
    {
        var model = ModelRoot.Load(filePath);
        var result = new GltfImportData { SourcePath = filePath };

        // Extract textures
        foreach (var gltfTex in model.LogicalTextures)
        {
            var image = gltfTex.PrimaryImage;
            if (image == null) continue;

            var imageContent = image.Content;
            var imageBytes = imageContent.Content.ToArray();

            var decoded = ImageResult.FromMemory(imageBytes, ColorComponents.RedGreenBlueAlpha);

            result.Textures.Add(new GltfTextureData
            {
                Name = !string.IsNullOrEmpty(image.Name) ? image.Name : $"tex{gltfTex.LogicalIndex}",
                PixelsRGBA = decoded.Data,
                Width = decoded.Width,
                Height = decoded.Height
            });
        }

        // Extract materials
        foreach (var gltfMat in model.LogicalMaterials)
        {
            var matData = new GltfMaterialData
            {
                Name = !string.IsNullOrEmpty(gltfMat.Name) ? gltfMat.Name : $"mat{gltfMat.LogicalIndex}",
            };

            var pbr = gltfMat.FindChannel("BaseColor");
            if (pbr != null)
            {
                var factor = pbr.Value.Color;
                matData.BaseColor = new Vector4(factor.X, factor.Y, factor.Z, factor.W);

                var texInfo = pbr.Value.Texture;
                if (texInfo != null)
                {
                    matData.TextureIndex = texInfo.LogicalIndex;
                }
            }

            var mr = gltfMat.FindChannel("MetallicRoughness");
            if (mr != null)
            {
#pragma warning disable CS0618 // Suppress obsolete warning for Parameter
                matData.Roughness = mr.Value.Parameter.Y;
#pragma warning restore CS0618
            }

            var emissive = gltfMat.FindChannel("Emissive");
            if (emissive != null)
            {
                var ec = emissive.Value.Color;
                matData.EmissiveColor = new Vector3(ec.X, ec.Y, ec.Z);
            }

            matData.AlphaMode = gltfMat.Alpha switch
            {
                SharpGLTF.Schema2.AlphaMode.MASK => GltfAlphaMode.Mask,
                SharpGLTF.Schema2.AlphaMode.BLEND => GltfAlphaMode.Blend,
                _ => GltfAlphaMode.Opaque
            };

            result.Materials.Add(matData);
        }

        // Extract meshes
        foreach (var gltfMesh in model.LogicalMeshes)
        {
            var meshData = new GltfMeshData
            {
                Name = !string.IsNullOrEmpty(gltfMesh.Name) ? gltfMesh.Name : $"mesh{gltfMesh.LogicalIndex}",
            };

            foreach (var prim in gltfMesh.Primitives)
            {
                var primData = new GltfPrimitiveData
                {
                    MaterialIndex = prim.Material?.LogicalIndex ?? -1
                };

                var posAccessor = prim.GetVertexAccessor("POSITION");
                if (posAccessor != null)
                {
                    primData.Positions = posAccessor.AsVector3Array().ToArray();
                }

                var normAccessor = prim.GetVertexAccessor("NORMAL");
                if (normAccessor != null)
                {
                    primData.Normals = normAccessor.AsVector3Array().ToArray();
                }
                else
                {
                    primData.Normals = new Vector3[primData.Positions.Length];
                    Array.Fill(primData.Normals, Vector3.UnitY);
                }

                var colorAccessor = prim.GetVertexAccessor("COLOR_0");
                if (colorAccessor != null)
                {
                    primData.Colors = colorAccessor.AsVector4Array().ToArray();
                }

                var uvAccessor = prim.GetVertexAccessor("TEXCOORD_0");
                if (uvAccessor != null)
                {
                    primData.UVs = uvAccessor.AsVector2Array().ToArray();
                }
                else
                {
                    primData.UVs = new Vector2[primData.Positions.Length];
                }

                var jointsAccessor = prim.GetVertexAccessor("JOINTS_0");
                if (jointsAccessor != null)
                {
                    var jointsArray = jointsAccessor.AsVector4Array();
                    primData.JointIndices = new int[jointsArray.Count][];
                    for (int v = 0; v < jointsArray.Count; v++)
                    {
                        var j = jointsArray[v];
                        primData.JointIndices[v] = new[] { (int)j.X, (int)j.Y, (int)j.Z, (int)j.W };
                    }
                }

                var weightsAccessor = prim.GetVertexAccessor("WEIGHTS_0");
                if (weightsAccessor != null)
                {
                    var weightsArray = weightsAccessor.AsVector4Array();
                    primData.JointWeights = new float[weightsArray.Count][];
                    for (int v = 0; v < weightsArray.Count; v++)
                    {
                        var w = weightsArray[v];
                        primData.JointWeights[v] = new[] { w.X, w.Y, w.Z, w.W };
                    }
                }

                var indices = prim.GetIndices();
                if (indices != null)
                {
                    primData.Indices = indices.Select(i => (int)i).ToArray();
                }
                else
                {
                    // Non-indexed geometry — generate sequential indices
                    primData.Indices = Enumerable.Range(0, primData.Positions.Length).ToArray();
                }

                meshData.Primitives.Add(primData);
            }

            result.Meshes.Add(meshData);
        }

        // Extract nodes
        foreach (var node in model.LogicalNodes)
        {
            // Use GetDecomposed() to safely get SRT even if stored as matrix
            var decomposed = node.LocalTransform.GetDecomposed();
            var nodeData = new GltfNodeData
            {
                Name = !string.IsNullOrEmpty(node.Name) ? node.Name : $"node{node.LogicalIndex}",
                ParentIndex = node.VisualParent?.LogicalIndex ?? -1,
                ChildIndices = node.VisualChildren.Select(c => c.LogicalIndex).ToArray(),
                Translation = decomposed.Translation,
                Rotation = decomposed.Rotation,
                Scale = decomposed.Scale,
                SkinIndex = node.Skin?.LogicalIndex ?? -1,
                MeshIndex = node.Mesh?.LogicalIndex ?? -1,
            };
            result.Nodes.Add(nodeData);
        }

        // Extract skins
        foreach (var skin in model.LogicalSkins)
        {
            var jointIndices = new int[skin.JointsCount];
            for (int i = 0; i < skin.JointsCount; i++)
            {
                var jointPair = skin.GetJoint(i);
                jointIndices[i] = jointPair.Joint.LogicalIndex;
            }

            var ibmAccessor = skin.GetInverseBindMatricesAccessor();
            var ibmArray = ibmAccessor?.AsMatrix4x4Array()?.ToArray() ?? Array.Empty<Matrix4x4>();

            result.Skins.Add(new GltfSkinData
            {
                Name = !string.IsNullOrEmpty(skin.Name) ? skin.Name : $"skin{skin.LogicalIndex}",
                JointNodeIndices = jointIndices,
                InverseBindMatrices = ibmArray,
            });
        }

        if (result.Materials.Count == 0)
        {
            result.Materials.Add(new GltfMaterialData
            {
                Name = "default",
                BaseColor = Vector4.One,
            });
        }

        return result;
    }
}
