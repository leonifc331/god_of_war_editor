using System.Numerics;
using GowEditor.Core.Resources;
using GowEditor.Serialization;

namespace GowEditor.Core.Import;

public class GltfImporter
{
    public struct ImportOptions
    {
        public string FilePath;
        public string ObjectName;
        public string InstanceName;
        public TextureImportMode TextureMode;
        public Vector3 Position;
        public Vector3 Rotation;
        public float Scale;
        public Dictionary<int, string>? TextureNameOverrides;
        public Dictionary<int, string>? MaterialNameOverrides;
        public ushort ServerType; // 0x1D = Tri (static), 0x0E = STri (dynamic skinned)
        public DmaVifBuilder DmaBuilder;
        public bool AllowExtendedPrecision; // Use 32-bit VIF UNPACK for UVs/positions when 16-bit would overflow
        public bool UvShiftEnabled; // Shift UV islands by integer amounts to fit GS ±2047 texel limit
        public int PartitionLevels; // Spatial grid partitioning: 0=disabled, 2-4=subdivisions per axis
        public bool EnableBvh; // Build BVH sphere tree (sets bit 0x10 in mesh flags)
        public bool EnableGroupBbox; // Store per-primitive bounding spheres in groups (group flag 0x01)
    }

    public struct ImportResult
    {
        public List<WadTag> Tags;
        public string ObjectName;
        public int ResourceCount;
    }

    /// Import a GLTF/GLB file and produce structured WAD tags ready for insertion.
    public static ImportResult Import(ImportOptions options)
    {
        var gltfData = GltfParser.Parse(options.FilePath);
        var objectName = SanitizeName(options.ObjectName, 20);

        var resolvedTexNames = ResolveNames(gltfData.Textures.Count,
            i => options.TextureNameOverrides?.GetValueOrDefault(i) ?? gltfData.Textures[i].Name, 16);

        var (textureGfxEntries, paletteGfxEntries, txrEntries) =
            ConvertTextures(gltfData, resolvedTexNames, options.TextureMode == TextureImportMode.Palette256);

        var resolvedMatNames = ResolveNames(gltfData.Materials.Count,
            i => options.MaterialNameOverrides?.GetValueOrDefault(i) ?? gltfData.Materials[i].Name, 16);

        var matEntries = ConvertMaterials(gltfData, resolvedMatNames, resolvedTexNames);

        bool hasSkeleton = gltfData.Skins.Count > 0;
        var skinnedJoints = hasSkeleton ? CollectSkinnedJoints(gltfData) : new HashSet<int>();

        var prototype = BuildGoPrototype(objectName, gltfData, skinnedJoints);
        int jointCount = (int)prototype.JointsCount;
        ushort serverType = options.ServerType != 0 ? options.ServerType : (ushort)0x1D;

        var dmaBuilder = options.DmaBuilder ?? new DmaVifBuilder();
        var meshData = BuildMesh(gltfData, objectName, dmaBuilder, hasSkeleton, jointCount, serverType, options.AllowExtendedPrecision, options.UvShiftEnabled, options.PartitionLevels, options.EnableBvh, options.EnableGroupBbox);
        var mdlData = BuildMdl(gltfData, jointCount).Marshal();

        var instanceName = !string.IsNullOrEmpty(options.InstanceName)
            ? SanitizeName(options.InstanceName, 22)
            : SanitizeName("go" + objectName, 22);
        var instData = BuildGoInstance(objectName, options).Marshal();

        int tagIndex = 0;
        var tags = WadTagBuilder.BuildStructuredTags(
            objectName,
            textureGfxEntries, paletteGfxEntries, txrEntries, matEntries,
            SanitizeName(objectName, 16), meshData,
            objectName, mdlData,
            objectName, prototype.Marshal(),
            instanceName, instData,
            ref tagIndex);

        return new ImportResult
        {
            Tags = tags,
            ObjectName = objectName,
            ResourceCount = CountResourceTags(tags)
        };
    }

    private static string[] ResolveNames(int count, Func<int, string?> nameSource, int maxLen)
    {
        var names = new string[count];
        for (int i = 0; i < count; i++)
            names[i] = SanitizeName(nameSource(i) ?? "unnamed", maxLen);
        DeduplicateNames(names, maxLen);
        return names;
    }

    private static (List<(string gfxName, byte[] gfxData)> gfx,
                     List<(string palName, byte[] palData)> pal,
                     List<(string txrName, byte[] txrData, string gfxRefName)> txr)
        ConvertTextures(GltfImportData gltfData, string[] resolvedTexNames, bool usePalette)
    {
        var gfxEntries = new List<(string, byte[])>();
        var palEntries = new List<(string, byte[])>();
        var txrEntries = new List<(string, byte[], string)>();

        for (int i = 0; i < gltfData.Textures.Count; i++)
        {
            var tex = gltfData.Textures[i];
            var texName = resolvedTexNames[i];

            var converted = TextureConverter.ConvertRGBA(
                tex.PixelsRGBA, tex.Width, tex.Height, texName, usePalette);

            gfxEntries.Add((texName, converted.TextureGfx.Marshal()));
            if (converted.PaletteGfx != null)
                palEntries.Add((texName, converted.PaletteGfx.Marshal()));
            txrEntries.Add((texName, converted.Txr.Marshal(), texName));
        }

        return (gfxEntries, palEntries, txrEntries);
    }

    private static List<(string matName, byte[] matData, string texRefName)> ConvertMaterials(
        GltfImportData gltfData, string[] resolvedMatNames, string[] resolvedTexNames)
    {
        var matEntries = new List<(string, byte[], string)>();
        for (int i = 0; i < gltfData.Materials.Count; i++)
        {
            var gltfMat = gltfData.Materials[i];
            var mat = ConvertMaterial(gltfMat, gltfData, resolvedTexNames);
            var texRefName = gltfMat.TextureIndex >= 0 && gltfMat.TextureIndex < gltfData.Textures.Count
                ? resolvedTexNames[gltfMat.TextureIndex] : "";
            matEntries.Add((resolvedMatNames[i], mat.Marshal(), texRefName));
        }
        return matEntries;
    }

    private static int CountResourceTags(List<WadTag> tags)
    {
        int count = 0;
        foreach (var tag in tags)
        {
            if (tag is WadTagResource) count++;
            if (tag is WadTagGroup group)
                count += CountResourceTags(group.Children);
        }
        return count;
    }

    /// Insert imported tags into a WAD and process its resources.
    /// Places tags in the correct position within the WAD tag hierarchy
    /// (after Data666 marker, inside the Header888 root group).
    /// Returns the list of newly created resources for registration in the project.
    public static List<Resource> InsertIntoWad(WadFile wad, ImportResult importResult)
    {
        // Assign tag indices continuing from existing tags
        int maxTagIndex = wad.GetMaxTagIndex();
        foreach (var tag in importResult.Tags)
            ReassignTagIndices(tag, ref maxTagIndex);

        // Find the insertion point: inside Header888 root group, before CXT sub-context groups.
        // Real WADs place resources after Data666 and before CXT groups (CXT_default, etc.).
        var insertionList = FindInsertionList(wad);
        int insertIndex = FindInsertionIndex(insertionList);
        for (int i = 0; i < importResult.Tags.Count; i++)
            insertionList.Insert(insertIndex + i, importResult.Tags[i]);

        // Process the new tags: create resources and register them
        var newResources = new List<Resource>();
        foreach (var tag in importResult.Tags)
        {
            if (tag is WadTagGroup group)
                newResources.AddRange(ProcessImportedGroup(wad, group));
            else if (tag is WadTagResource resourceTag && resourceTag.OriginalSize > 0)
            {
                var resource = CreateResourceFromTag(resourceTag);
                if (resource != null)
                {
                    resourceTag.Resource = resource;
                    resource.Path = resourceTag.Name;
                    resource.Metadata.Name = resourceTag.Name;
                    resource.Metadata.TagIndex = resourceTag.TagIndex;
                    wad.RegisterResource(resourceTag.Name, resourceTag.TagIndex, resource);
                    newResources.Add(resource);
                }
            }
        }

        // Assign unique GOIDs to newly imported instances (real WADs use 1-based sequential IDs)
        ushort maxGoid = 0;
        foreach (var inst in wad.GetResourcesOfType<GowGameObjectInstance>())
        {
            if (inst.InstanceData.Id > maxGoid)
                maxGoid = inst.InstanceData.Id;
        }
        foreach (var res in newResources)
        {
            if (res is GowGameObjectInstance newInst)
            {
                newInst.InstanceData.Id = ++maxGoid;
                newInst.Metadata.IsDirty = true;
            }
        }

        ResolveAllNameReferences(wad);

        wad.InvalidateCaches();
        return newResources;
    }

    /// Find the correct tag list to insert new resources into.
    /// Looks for Header888 root group first, then falls back to wad.RootTags.
    private static List<WadTag> FindInsertionList(WadFile wad)
    {
        // Look for Header888 root group - all WAD content lives inside it
        foreach (var tag in wad.RootTags)
        {
            if (tag is WadTagGroup group && group.Kind == WadTagKind.Header888)
                return group.Children;
        }

        // No Header888 found - insert directly into root tags
        return wad.RootTags;
    }

    /// Find the index to insert new resources at — before the first CXT sub-context group.
    /// In real WADs, CXT groups (CXT_default, CXT_bvXXX, etc.) come after all resource
    /// definitions. The primary CXT (CXT_levelname) is nested inside the WAD server group
    /// at the top and is not affected.
    private static int FindInsertionIndex(List<WadTag> tags)
    {
        for (int i = 0; i < tags.Count; i++)
        {
            if (tags[i] is WadTagGroup group && IsCxtGroup(group))
                return i;
        }
        return tags.Count;
    }

    /// Check if a group is a CXT sub-context group (contains a CXT_ data tag as first resource).
    private static bool IsCxtGroup(WadTagGroup group)
    {
        foreach (var child in group.Children)
        {
            if (child is WadTagResource rt && rt.OriginalSize > 0)
                return rt.Name.StartsWith("CXT_");
        }
        return false;
    }

    private static List<Resource> ProcessImportedGroup(WadFile wad, WadTagGroup group)
    {
        var directResources = new List<Resource>();
        var nameReferences = new List<string>();

        foreach (var tag in group.Children)
        {
            if (tag is WadTagResource resourceTag && resourceTag.OriginalSize > 0)
            {
                var resource = CreateResourceFromTag(resourceTag);
                if (resource != null)
                {
                    resourceTag.Resource = resource;
                    resource.Path = resourceTag.Name;
                    resource.Metadata.Name = resourceTag.Name;
                    resource.Metadata.TagIndex = resourceTag.TagIndex;
                    wad.RegisterResource(resourceTag.Name, resourceTag.TagIndex, resource);
                    directResources.Add(resource);
                }
            }
            else if (tag is WadTagResource { OriginalSize: 0 } ||
                     tag is WadTagRaw { Kind: WadTagKind.Variable24 })
            {
                nameReferences.Add(tag.Name);
            }
        }

        // Resolve group dependencies
        var referencedResources = new List<Resource>();
        foreach (var name in nameReferences)
        {
            var refResource = wad.LookupByNameNearIndex<Resource>(name, int.MaxValue);
            if (refResource != null)
                referencedResources.Add(refResource);
        }

        var allGroupResources = directResources.Concat(referencedResources).ToList();
        if (allGroupResources.Count > 1)
        {
            foreach (var resource in directResources)
            {
                var deps = allGroupResources.Where(r => r != resource).ToList();
                resource.SetGroupDependencies(deps);
            }
        }

        // Instance → prototype links resolved by ResolveAllNameReferences after all resources created

        return directResources;
    }

    private static Resource? CreateResourceFromTag(WadTagResource tag)
    {
        var data = tag.OriginalData;
        if (data.Length < 4) return null;

        uint magic = BitConverter.ToUInt32(data, 0);
        var buf = new BufStack(data);

        return magic switch
        {
            Gfx.GFX_MAGIC => new GowGfx { GfxData = Gfx.Parse(buf) },
            Txr.TXR_MAGIC => CreateGowTexture(buf),
            Mat.MAT_MAGIC => CreateGowMaterial(buf),
            Mesh.MESH_MAGIC => new GowMesh { MeshData = Mesh.Parse(buf) },
            Mdl.MAGIC => new GowModel { MdlData = Mdl.Parse(buf) },
            GoPrototype.MAGIC => CreateGowPrototype(buf),
            GoInstance.MAGIC => new GowGameObjectInstance { InstanceData = GoInstance.Parse(buf) },
            GowCollision.COLLISION_MAGIC => CreateGowCollision(data),
            _ => null
        };
    }

    private static GowTexture CreateGowTexture(BufStack buf)
    {
        var txrData = Txr.Parse(buf);
        var texture = new GowTexture { TxrData = txrData };
        texture.Metadata.Type = "Texture";
        return texture;
    }

    private static GowMaterial CreateGowMaterial(BufStack buf)
    {
        var matData = Mat.Parse(buf);
        matData.CalculateSubLayer();
        matData.CalculateLayerFromFlags();
        matData.CalculateSortKey();
        var material = new GowMaterial { MatData = matData };
        material.Metadata.Type = "Material";
        return material;
    }

    private static GowCollision CreateGowCollision(byte[] data)
    {
        var bs = new BufStack(data, "collision");
        var collision = GowCollision.Parse(bs);
        collision.Metadata.Type = "GowCollision";
        return collision;
    }

    private static GowGameObjectPrototype CreateGowPrototype(BufStack buf)
    {
        var protoData = GoPrototype.Parse(buf);
        var proto = new GowGameObjectPrototype
        {
            PrototypeData = protoData,
            Skeleton = new Skeleton(protoData)
        };
        proto.Metadata.Type = "Object";
        return proto;
    }

    private static void ReassignTagIndices(WadTag tag, ref int index)
    {
        tag.TagIndex = ++index;
        if (tag is WadTagGroup group)
        {
            foreach (var child in group.Children)
                ReassignTagIndices(child, ref index);
        }
    }

    /// Count how many new clients each server type needs and increment MaxClients.
    /// Updates both per-server context headers (GFXX, TXRX, MATX, MDLX, etc.)
    /// and the root CXT header which controls global client allocation for GOServer.
    /// Root-level server context MaxClients are hardcoded defaults identical across all WADs
    /// (e.g. TextureServer=800, GfxClutServer=1024, SoundServer=768, most others=512).
    /// They should NOT be modified when importing resources — the game expects these exact values.
    /// Only sub-context CXTs (CXT_default, CXT_bvXXX) have content-dependent MaxClients
    /// that must be updated when attaching/detaching instances (handled by Commands.cs).

    // Phase 5: Material conversion
    private static Mat ConvertMaterial(GltfMaterialData gltfMat, GltfImportData gltfData, string[] resolvedTexNames)
    {
        // Game opaque materials use alpha=0 with defaultAlpha=1; only blend mode uses actual alpha
        bool isBlend = gltfMat.AlphaMode == GltfAlphaMode.Blend;
        var mat = new Mat
        {
            m_AmbientDiffuseSpecCoeff = new Vector3(gltfMat.BaseColor.X, gltfMat.BaseColor.Y, gltfMat.BaseColor.Z),
            m_fSpecularFocusCoeff = 128f * (1f - gltfMat.Roughness) * (1f - gltfMat.Roughness),
            m_EmissiveColor = gltfMat.EmissiveColor,
            m_fAlpha = isBlend ? gltfMat.BaseColor.W : 0f,
            m_fDefaultAlpha = 1f,
            Unk0x30 = 1,
        };

        // Standard game flagsMask for most materials
        const ulong standardFlagsMask = 0xFFFFFFFF00FEFF7B;

        if (gltfMat.TextureIndex >= 0 && gltfMat.TextureIndex < gltfData.Textures.Count)
        {
            var texName = resolvedTexNames[gltfMat.TextureIndex];

            // Base flags: gsAlphaRegister=0x44 (bits 24-31), FilterLinear (bit 16), HaveTexture (bit 7)
            // 0x44 at bits 24-31 = standard alpha blend register value used by most game materials
            // Layer selection bits 32-36 left at 0 — CalculateLayerFromFlags defaults to layer 2
            ulong flags = (0x44UL << 24) | (1UL << 16) | (1UL << 7);

            ulong flagsMask = standardFlagsMask;

            switch (gltfMat.AlphaMode)
            {
                case GltfAlphaMode.Mask:
                    flags |= (1UL << 2); // MatFlagAlphaCutout
                    break;
                case GltfAlphaMode.Blend:
                    flags |= (1UL << 19); // MatFlagDisableDepthWrite for transparent
                    break;
            }

            mat.Layers = new[]
            {
                new RenMaterialStage
                {
                    _Flags = flags,
                    _FlagsMask = flagsMask,
                    Texture = "TXR_" + texName,
                    m_NormalisedColorOffset = Vector4.One,
                    m_fAlpha = 1f,
                    _uFlags = 0,
                }
            };
            mat.Layers[0].ParseFlags();
        }
        else
        {
            // No texture - vertex color only material
            // Same gsAlphaRegister=0x44 + FilterLinear, no HaveTexture bit
            ulong flags = (0x44UL << 24) | (1UL << 16);

            mat.Layers = new[]
            {
                new RenMaterialStage
                {
                    _Flags = flags,
                    _FlagsMask = standardFlagsMask,
                    Texture = "",
                    m_NormalisedColorOffset = Vector4.One,
                    m_fAlpha = 1f,
                    _uFlags = 0,
                }
            };
            mat.Layers[0].ParseFlags();
        }

        mat.CalculateSubLayer();
        mat.CalculateLayerFromFlags();
        mat.CalculateSortKey();

        return mat;
    }

    // Phase 3+4: Build mesh from GLTF data
    private static byte[] BuildMesh(GltfImportData gltfData, string objectName, DmaVifBuilder dmaBuilder, bool hasSkeleton = false, int jointCount = 1, ushort serverType = 0x1D, bool allowExtendedPrecision = false, bool uvShiftEnabled = false, int partitionLevels = 0, bool enableBvh = true, bool enableGroupBbox = true)
    {
        // Group bboxes are only used for static meshes in the original game
        if (hasSkeleton)
            enableGroupBbox = false;

        // Collect all primitives across all GLTF meshes
        var allPrimitives = new List<(GltfPrimitiveData prim, int matIndex)>();
        foreach (var mesh in gltfData.Meshes)
        {
            foreach (var prim in mesh.Primitives)
            {
                allPrimitives.Add((prim, prim.MaterialIndex >= 0 ? prim.MaterialIndex : 0));
            }
        }

        // UV island shifting: shift each island's UVs by integer amounts to fit GS texel limit
        if (uvShiftEnabled)
        {
            for (int i = 0; i < allPrimitives.Count; i++)
            {
                var (prim, matIndex) = allPrimitives[i];
                if (prim.UVs.Length == 0) continue;

                int texW = 256, texH = 256;
                if (matIndex < gltfData.Materials.Count)
                {
                    var texIdx = gltfData.Materials[matIndex].TextureIndex;
                    if (texIdx >= 0 && texIdx < gltfData.Textures.Count)
                    {
                        texW = gltfData.Textures[texIdx].Width;
                        texH = gltfData.Textures[texIdx].Height;
                    }
                }

                var (shiftedUvs, islands) = MeshPreprocessor.UvShiftIslands(
                    prim.UVs, prim.Indices, texW, texH);

                allPrimitives[i] = (new GltfPrimitiveData
                {
                    Positions = prim.Positions,
                    Normals = prim.Normals,
                    UVs = shiftedUvs,
                    Colors = prim.Colors,
                    Indices = prim.Indices,
                    MaterialIndex = prim.MaterialIndex,
                    JointIndices = prim.JointIndices,
                    JointWeights = prim.JointWeights,
                }, matIndex);

                foreach (var island in islands)
                {
                    if (island.ExceedsLimit)
                        Console.WriteLine($"Warning: UV island still exceeds GS texel limit after shift (max texel: {island.MaxTexelU:F0},{island.MaxTexelV:F0})");
                }
            }
        }

        // Build RenTriParm for each primitive, splitting skinned meshes that exceed joint limit
        var renPrimitiveList = new List<RenTriParm>();
        for (int i = 0; i < allPrimitives.Count; i++)
        {
            var (prim, matIndex) = allPrimitives[i];
            bool isSkinned = hasSkeleton && prim.JointIndices.Length > 0 && prim.JointWeights.Length > 0;

            if (isSkinned)
            {
                // Check if we need to split by joint limit
                var skinning = new SkinningReducer.VertexSkinning[prim.Positions.Length];
                for (int v = 0; v < prim.Positions.Length; v++)
                    skinning[v] = SkinningReducer.ReduceSkinning(prim.JointIndices[v], prim.JointWeights[v]);

                var splitIndices = SkinningReducer.SplitIndicesByJointLimit(prim.Indices, skinning);
                if (splitIndices.Count > 1)
                {
                    // Split into multiple primitives
                    foreach (var subIndices in splitIndices)
                    {
                        var subPrim = SplitPrimitiveByIndices(prim, subIndices);
                        renPrimitiveList.Add(CreateRenTriParm(subPrim, (ushort)matIndex, hasSkeleton, gltfData, serverType));
                    }
                    // Replace original in allPrimitives list for bbox calculation
                    // Remove original, add splits
                    allPrimitives.RemoveAt(i);
                    foreach (var subIndices in splitIndices)
                    {
                        var subPrim = SplitPrimitiveByIndices(prim, subIndices);
                        allPrimitives.Insert(i, (subPrim, matIndex));
                    }
                    i += splitIndices.Count - 1; // Adjust loop counter
                    continue;
                }
            }
            renPrimitiveList.Add(CreateRenTriParm(prim, (ushort)matIndex, hasSkeleton, gltfData, serverType));
        }

        // Spatial partitioning: split static mesh into grid cells → multiple Parts
        // Only available when BVH is enabled (bit 0x10 creates per-part BVH tree)
        bool usePartitioning = enableBvh && partitionLevels >= 2 && serverType == 0x1D && !hasSkeleton;

        RenModelPart[] parts;
        MeshVector[] vectors;

        if (usePartitioning)
        {
            var (partsList, vectorsList) = BuildPartitionedParts(
                allPrimitives, renPrimitiveList, gltfData, hasSkeleton, serverType,
                dmaBuilder, partitionLevels, enableGroupBbox);
            parts = partsList;
            vectors = vectorsList;
        }
        else
        {
            var renPrimitives = renPrimitiveList.ToArray();

            var allPositions = new List<Vector3>();
            BoundingBox[]? boundingBoxes = null;
            if (enableGroupBbox)
            {
                boundingBoxes = new BoundingBox[allPrimitives.Count];
                for (int i = 0; i < allPrimitives.Count; i++)
                {
                    boundingBoxes[i] = CalculateBoundingSphere(allPrimitives[i].prim.Positions);
                    allPositions.AddRange(allPrimitives[i].prim.Positions);
                }
            }
            else
            {
                for (int i = 0; i < allPrimitives.Count; i++)
                    allPositions.AddRange(allPrimitives[i].prim.Positions);
            }

            var group = new RenPartDetailSet
            {
                _fMaxZ = -34359738368.0f,
                _uNumPrims = (uint)renPrimitives.Length,
                _uFlags = (ushort)(enableGroupBbox ? 0x01 : 0x00),
                Primitives = renPrimitives,
                BoundingBoxes = boundingBoxes ?? Array.Empty<BoundingBox>()
            };

            parts = new[]
            {
                new RenModelPart
                {
                    _uNumParents = 1,
                    JointId = 0,
                    Groups = new[] { group }
                }
            };

            // Cull sphere must be in _uCullRootJoint (BaseBoneIndex=0) bone-local space.
            // The game transforms it by the bone's world matrix before frustum testing.
            // The GLTF InverseBindMatrix for a joint transforms FROM model space TO bone-local space.
            var cullPositions = allPositions.ToArray();
            if (hasSkeleton && gltfData.Skins.Count > 0 && gltfData.Skins[0].InverseBindMatrices.Length > 0)
            {
                var invBindMatrix = gltfData.Skins[0].InverseBindMatrices[0]; // BaseBoneIndex = 0
                for (int i = 0; i < cullPositions.Length; i++)
                    cullPositions[i] = Vector3.Transform(cullPositions[i], invBindMatrix);
            }
            var meshCullSphere = CalculateBoundingSphere(cullPositions);
            vectors = new[]
            {
                new MeshVector
                {
                    PartIndex = -1,
                    InstanceIndex = 0,
                    Radius = meshCullSphere.Size,
                    X = meshCullSphere.Pos.X,
                    Y = meshCullSphere.Pos.Y,
                    Z = meshCullSphere.Pos.Z,
                }
            };
        }

        var rootJointName = hasSkeleton && gltfData.Skins.Count > 0 && gltfData.Skins[0].JointNodeIndices.Length > 0
            ? SanitizeName(gltfData.Nodes[gltfData.Skins[0].JointNodeIndices[0]].Name, 23)
            : "main";

        var gowMesh = new Mesh
        {
            Magic = Mesh.MESH_MAGIC,
            PartsCount = (uint)parts.Length,
            TotalTriangles = 0,
            TotalVertices = 0,
            TotalStrips = 0,
            VectorsCount = (uint)vectors.Length,
            Pad1c = 0,
            Flags = hasSkeleton ? 0x24u : (enableBvh ? 0x10u : 0x00u),
            Pad24 = 0,
            SkeletonJointsCount = (uint)jointCount,
            BlendJointsCount = 0,
            Unk30 = 0,
            BaseBoneIndex = 0,
            RootJointName = rootJointName,
            Parts = parts,
            Vectors = vectors,
            BlendJoints = Array.Empty<BlendJoint>(),
        };

        return gowMesh.Marshal(dmaBuilder, allowExtendedPrecision);
    }

    private static (RenModelPart[] parts, MeshVector[] vectors) BuildPartitionedParts(
        List<(GltfPrimitiveData prim, int matIndex)> allPrimitives,
        List<RenTriParm> renPrimitiveList,
        GltfImportData gltfData, bool hasSkeleton, ushort serverType,
        DmaVifBuilder dmaBuilder, int partitionLevels, bool enableGroupBbox)
    {
        // Collect ALL positions and build a mapping from global triangle index to (primIdx, localTriIdx)
        var allPositions = new List<Vector3>();
        var allIndicesGlobal = new List<int>();
        var triToPrimMap = new List<(int primIdx, int localTriStart)>();

        int globalVertexOffset = 0;
        for (int p = 0; p < allPrimitives.Count; p++)
        {
            var prim = allPrimitives[p].prim;
            allPositions.AddRange(prim.Positions);

            int triCount = prim.Indices.Length / 3;
            for (int t = 0; t < triCount; t++)
            {
                allIndicesGlobal.Add(prim.Indices[t * 3] + globalVertexOffset);
                allIndicesGlobal.Add(prim.Indices[t * 3 + 1] + globalVertexOffset);
                allIndicesGlobal.Add(prim.Indices[t * 3 + 2] + globalVertexOffset);
                triToPrimMap.Add((p, t * 3));
            }
            globalVertexOffset += prim.Positions.Length;
        }

        // Run spatial partitioning on global positions
        var (triCellIds, grid) = MeshPreprocessor.SpatialPartition(
            allPositions.ToArray(), allIndicesGlobal.ToArray(), partitionLevels);

        // Group triangles by (cellId, primIdx) → collect local triangle indices per source primitive per cell
        // Key: cellId → list of (primIdx, localTriangleIndices[])
        var cellPrimTris = new Dictionary<int, Dictionary<int, List<int>>>();
        for (int gt = 0; gt < triCellIds.Length; gt++)
        {
            int cellId = triCellIds[gt];
            var (primIdx, localTriStart) = triToPrimMap[gt];

            if (!cellPrimTris.TryGetValue(cellId, out var primMap))
            {
                primMap = new Dictionary<int, List<int>>();
                cellPrimTris[cellId] = primMap;
            }
            if (!primMap.TryGetValue(primIdx, out var triList))
            {
                triList = new List<int>();
                primMap[primIdx] = triList;
            }
            // Add the 3 LOCAL indices for this triangle
            var prim = allPrimitives[primIdx].prim;
            triList.Add(prim.Indices[localTriStart]);
            triList.Add(prim.Indices[localTriStart + 1]);
            triList.Add(prim.Indices[localTriStart + 2]);
        }

        // Build Parts: one per non-empty cell
        var parts = new List<RenModelPart>();
        var partSpheres = new List<BoundingBox>();

        foreach (var (cellId, primMap) in cellPrimTris.OrderBy(kv => kv.Key))
        {
            var cellRenPrims = new List<RenTriParm>();
            var cellBboxes = enableGroupBbox ? new List<BoundingBox>() : null;
            var cellPositions = new List<Vector3>();

            foreach (var (primIdx, localIndices) in primMap)
            {
                var sourcePrim = allPrimitives[primIdx].prim;
                int matIndex = allPrimitives[primIdx].matIndex;

                // Split the source primitive to only include triangles in this cell
                var subPrim = SplitPrimitiveByIndices(sourcePrim, localIndices.ToArray());
                var renPrim = CreateRenTriParm(subPrim, (ushort)matIndex, hasSkeleton, gltfData, serverType);

                cellRenPrims.Add(renPrim);
                cellBboxes?.Add(CalculateBoundingSphere(subPrim.Positions));
                cellPositions.AddRange(subPrim.Positions);
            }

            var group = new RenPartDetailSet
            {
                _fMaxZ = -34359738368.0f,
                _uNumPrims = (uint)cellRenPrims.Count,
                _uFlags = (ushort)(enableGroupBbox ? 0x01 : 0x00),
                Primitives = cellRenPrims.ToArray(),
                BoundingBoxes = cellBboxes?.ToArray() ?? Array.Empty<BoundingBox>(),
            };

            parts.Add(new RenModelPart
            {
                _uNumParents = 1,
                JointId = 0,
                Groups = new[] { group },
            });

            // Per-part bounding sphere for the BVH tree
            partSpheres.Add(CalculateBoundingSphere(cellPositions.ToArray()));
        }

        // Build BVH sphere tree matching the game's CullSphere tree format
        var vectors = MeshPreprocessor.BuildSphereTree(partSpheres.ToArray());

        return (parts.ToArray(), vectors);
    }

    internal static BoundingBox CalculateBoundingSphere(Vector3[] positions)
    {
        if (positions.Length == 0)
            return new BoundingBox { Pos = Vector3.Zero, Size = 0 };

        var min = positions[0];
        var max = positions[0];
        for (int i = 1; i < positions.Length; i++)
        {
            min = Vector3.Min(min, positions[i]);
            max = Vector3.Max(max, positions[i]);
        }

        var center = (min + max) * 0.5f;
        float radiusSq = 0;
        for (int i = 0; i < positions.Length; i++)
        {
            float distSq = Vector3.DistanceSquared(positions[i], center);
            if (distSq > radiusSq) radiusSq = distSq;
        }

        return new BoundingBox { Pos = center, Size = MathF.Sqrt(radiusSq) };
    }

    /// Create a sub-primitive from a subset of triangle indices, remapping vertices to a compact array.
    internal static GltfPrimitiveData SplitPrimitiveByIndices(GltfPrimitiveData source, int[] subIndices)
    {
        // Build compact vertex remapping
        var vertexMap = new Dictionary<int, int>();
        var remappedIndices = new int[subIndices.Length];
        for (int i = 0; i < subIndices.Length; i++)
        {
            int origIdx = subIndices[i];
            if (!vertexMap.TryGetValue(origIdx, out int newIdx))
            {
                newIdx = vertexMap.Count;
                vertexMap[origIdx] = newIdx;
            }
            remappedIndices[i] = newIdx;
        }

        int vertCount = vertexMap.Count;
        var positions = new Vector3[vertCount];
        var normals = new Vector3[vertCount];
        var uvs = new Vector2[vertCount];
        var colors = source.Colors.Length > 0 ? new Vector4[vertCount] : Array.Empty<Vector4>();
        var jointIndices = source.JointIndices.Length > 0 ? new int[vertCount][] : Array.Empty<int[]>();
        var jointWeights = source.JointWeights.Length > 0 ? new float[vertCount][] : Array.Empty<float[]>();

        foreach (var (origIdx, newIdx) in vertexMap)
        {
            positions[newIdx] = source.Positions[origIdx];
            normals[newIdx] = origIdx < source.Normals.Length ? source.Normals[origIdx] : Vector3.UnitY;
            uvs[newIdx] = origIdx < source.UVs.Length ? source.UVs[origIdx] : Vector2.Zero;
            if (colors.Length > 0)
                colors[newIdx] = origIdx < source.Colors.Length ? source.Colors[origIdx] : Vector4.One;
            if (jointIndices.Length > 0)
                jointIndices[newIdx] = source.JointIndices[origIdx];
            if (jointWeights.Length > 0)
                jointWeights[newIdx] = source.JointWeights[origIdx];
        }

        return new GltfPrimitiveData
        {
            Positions = positions,
            Normals = normals,
            UVs = uvs,
            Colors = colors,
            Indices = remappedIndices,
            MaterialIndex = source.MaterialIndex,
            JointIndices = jointIndices,
            JointWeights = jointWeights,
        };
    }

    internal static RenTriParm CreateRenTriParm(GltfPrimitiveData prim, ushort materialId,
        bool hasSkeleton, GltfImportData gltfData, ushort serverType)
    {
        bool isSkinned = hasSkeleton && prim.JointIndices.Length > 0 && prim.JointWeights.Length > 0;

        // Reduce skinning from 4 to 2 influences per vertex
        SkinningReducer.VertexSkinning[]? skinning = null;
        if (isSkinned)
        {
            // Remap GLTF joint indices (which reference skin.JointNodeIndices) to skeleton joint indices
            // In our BuildSkeletonPrototype, skeleton joint i corresponds to skin.JointNodeIndices[i],
            // so GLTF joint index directly maps to our skeleton joint index
            skinning = new SkinningReducer.VertexSkinning[prim.Positions.Length];
            for (int i = 0; i < prim.Positions.Length; i++)
            {
                skinning[i] = SkinningReducer.ReduceSkinning(prim.JointIndices[i], prim.JointWeights[i]);
            }
        }

        // Build vertices with positions and skinning
        var vertices = new Vertex[prim.Positions.Length];
        for (int i = 0; i < prim.Positions.Length; i++)
        {
            if (skinning != null)
            {
                var s = skinning[i];
                vertices[i] = new Vertex(prim.Positions[i], s.Weight,
                    (ushort)s.SkeletonJoint1, (ushort)s.SkeletonJoint2);
            }
            else
            {
                vertices[i] = new Vertex(prim.Positions[i], 0, 0, 0);
            }
        }

        // Build JointMap and remap vertex joint indices from global to local
        uint[][] jointMaps = Array.Empty<uint[]>();
        if (skinning != null)
        {
            var map = BuildJointMapAndRemapVertices(skinning, vertices);
            jointMaps = new[] { map };
        }

        var indices = prim.Indices;

        return new RenTriParm
        {
            m_uID = isSkinned ? (ushort)0x0E : serverType,
            _uNumDMAChunks = 0, // Will be set by Marshal
            _uMaterialID = materialId,
            _uNumTransforms = 0, // Will be updated during marshal for skinned
            _uNumInstances = 1,
            _Flags = isSkinned ? 0x50u : 0x10u, // 0x50 = 0x10|0x40: flag 0x40 selects args[3] (inverse bind matrices) in RenderLayer
            _FlagsMask = 0xFFFFFFAF, // Standard mask: clears bits 0x10 and 0x40, then Flags restores them
            _uNumChunkSets = 1,
            _uChunksPerVU1Buff = 1,
            _uNextFreeVuBufferId = 0, // computed during Marshal as numVuChunks % 3
            _uNumStrips = (ushort)(indices.Length / 3),
            _uNumVertices = (ushort)vertices.Length,
            Vertices = vertices,
            Normals = prim.Normals,
            UVs = new[] { prim.UVs },
            Colors = new[] { prim.Colors.Length == vertices.Length
                ? prim.Colors
                : Enumerable.Repeat(new Vector4(1, 1, 1, 1), vertices.Length).ToArray() },
            Indices = indices,
            JointMaps = jointMaps,
            VertexSkinning = skinning,
            StageToUVLayerMapping = new StageToUVMapping(),
        };
    }

    internal static RenTriParm CreateRenTriParm(GltfPrimitiveData prim, ushort materialId,
        ushort typeId, uint flags, uint flagsMask, bool hasNormals = true, bool hasUV = true)
    {
        bool isSkinned = prim.JointIndices.Length > 0 && prim.JointWeights.Length > 0;

        SkinningReducer.VertexSkinning[]? skinning = null;
        if (isSkinned)
        {
            skinning = new SkinningReducer.VertexSkinning[prim.Positions.Length];
            for (int i = 0; i < prim.Positions.Length; i++)
                skinning[i] = SkinningReducer.ReduceSkinning(prim.JointIndices[i], prim.JointWeights[i]);
        }

        var vertices = new Vertex[prim.Positions.Length];
        for (int i = 0; i < prim.Positions.Length; i++)
        {
            if (skinning != null)
            {
                var s = skinning[i];
                vertices[i] = new Vertex(prim.Positions[i], s.Weight,
                    (ushort)s.SkeletonJoint1, (ushort)s.SkeletonJoint2);
            }
            else
            {
                vertices[i] = new Vertex(prim.Positions[i], 0, 0, 0);
            }
        }

        // Build JointMap and remap vertex joint indices from global to local
        uint[][] jointMaps = Array.Empty<uint[]>();
        if (skinning != null)
        {
            var map = BuildJointMapAndRemapVertices(skinning, vertices);
            jointMaps = new[] { map };
        }

        // Strip normals/UVs if original prim didn't use them (preserves CL mode)
        var normals = hasNormals ? prim.Normals : Array.Empty<Vector3>();
        var uvData = hasUV ? prim.UVs : Array.Empty<Vector2>();

        return new RenTriParm
        {
            m_uID = typeId,
            _uNumDMAChunks = 0,
            _uMaterialID = materialId,
            _uNumTransforms = 0,
            _uNumInstances = 1,
            _Flags = flags,
            _FlagsMask = flagsMask,
            _uNumChunkSets = 1,
            _uChunksPerVU1Buff = 1,
            _uNextFreeVuBufferId = 0,
            _uNumStrips = (ushort)(prim.Indices.Length / 3),
            _uNumVertices = (ushort)vertices.Length,
            Vertices = vertices,
            Normals = normals,
            UVs = uvData.Length > 0 ? new[] { uvData } : Array.Empty<Vector2[]>(),
            Colors = new[] { prim.Colors.Length == vertices.Length
                ? prim.Colors
                : Enumerable.Repeat(new Vector4(1, 1, 1, 1), vertices.Length).ToArray() },
            Indices = prim.Indices,
            JointMaps = jointMaps,
            VertexSkinning = skinning,
            StageToUVLayerMapping = new StageToUVMapping(),
        };
    }

    private static uint[] BuildJointMapAndRemapVertices(
        SkinningReducer.VertexSkinning[] skinning, Vertex[] vertices)
    {
        var uniqueJoints = new SortedSet<int>();
        foreach (var s in skinning)
        {
            uniqueJoints.Add(s.SkeletonJoint1);
            uniqueJoints.Add(s.SkeletonJoint2);
        }

        var jointMap = uniqueJoints.ToArray();
        var globalToLocal = new Dictionary<int, ushort>();
        for (int i = 0; i < jointMap.Length; i++)
            globalToLocal[jointMap[i]] = (ushort)i;

        for (int i = 0; i < vertices.Length; i++)
        {
            var s = skinning[i];
            vertices[i] = new Vertex(
                vertices[i].Position, s.Weight,
                globalToLocal[s.SkeletonJoint1],
                globalToLocal[s.SkeletonJoint2]);
        }

        return jointMap.Select(j => (uint)j).ToArray();
    }

    private static HashSet<int> CollectSkinnedJoints(GltfImportData gltfData)
    {
        var used = new HashSet<int>();
        foreach (var mesh in gltfData.Meshes)
        {
            foreach (var prim in mesh.Primitives)
            {
                if (prim.JointIndices.Length == 0 || prim.JointWeights.Length == 0)
                    continue;
                for (int i = 0; i < prim.Positions.Length; i++)
                {
                    var reduced = SkinningReducer.ReduceSkinning(prim.JointIndices[i], prim.JointWeights[i]);
                    used.Add(reduced.SkeletonJoint1);
                    used.Add(reduced.SkeletonJoint2);
                }
            }
        }
        return used;
    }

    // Phase 7: Build GoPrototype
    private static GoPrototype BuildGoPrototype(string objectName, GltfImportData gltfData, HashSet<int> skinnedJoints)
    {
        if (gltfData.Skins.Count == 0)
            return BuildSingleJointPrototype(objectName);

        return BuildSkeletonPrototype(objectName, gltfData, skinnedJoints);
    }

    private static GoPrototype BuildSingleJointPrototype(string objectName)
    {
        return new GoPrototype
        {
            Magic = GoPrototype.MAGIC,
            JointsCount = 1,
            Flags = 0, // bit 0 = allocate _pJointVisBuffer (enables CalcSkinHierarchyWithVisCheck)
            Name = objectName,
            Joints = new[]
            {
                new AnmJoint
                {
                    _uFlags = 0x20, // IsJoint
                    _sChildIdx = -1,
                    _sSiblingIdx = -1,
                    _sParentIdx = -1,
                    _sJOIndex = -1,
                    _fMaxZ = -34359738368.0f, // 0xD1000000: sentinel used by all game joints
                    Name = "main"
                }
            },
            ParentToJointMatrices = new[] { Matrix4x4.Identity },
            ExternalMatrices = Array.Empty<Matrix4x4>(),
            InvBindPoseMatrices = Array.Empty<Matrix4x4>(),
            IdlePositions = new[] { new Vector4(0, 0, 0, 1) },
            IdleRotations = new[] { new Vector4Int(0, 0, 0, 16384) }, // Q14 identity quat (w=1.0)
            IdleScales = new[] { new Vector4(1, 1, 1, 1) },
            NonBakeablePivots = Array.Empty<Vector4>(),
            GameObjectAnimJoint = -1,
        };
    }

    private static GoPrototype BuildSkeletonPrototype(string objectName, GltfImportData gltfData, HashSet<int> skinnedJoints)
    {
        var skin = gltfData.Skins[0];
        int jointCount = skin.JointNodeIndices.Length;

        // Build node-to-joint mapping
        var nodeToJoint = new Dictionary<int, int>();
        for (int i = 0; i < jointCount; i++)
            nodeToJoint[skin.JointNodeIndices[i]] = i;

        var joints = new AnmJoint[jointCount];
        var parentToJointMatrices = new Matrix4x4[jointCount];
        var idlePositions = new Vector4[jointCount];
        var idleRotations = new Vector4Int[jointCount];
        var idleScales = new Vector4[jointCount];

        // First pass: set basic joint data
        for (int i = 0; i < jointCount; i++)
        {
            int nodeIdx = skin.JointNodeIndices[i];
            var node = gltfData.Nodes[nodeIdx];

            // Determine parent joint index
            short parentJointIdx = -1;
            if (node.ParentIndex >= 0 && nodeToJoint.TryGetValue(node.ParentIndex, out int pj))
                parentJointIdx = (short)pj;

            bool isSkinned = skinnedJoints.Contains(i);
            uint flags = 0x20 | 0x8000; // IsJoint | IsQuaternion
            if (isSkinned)
                flags |= 0x80; // IsSkinned

            joints[i] = new AnmJoint
            {
                _uFlags = flags,
                _sChildIdx = -1,
                _sSiblingIdx = -1,
                _sParentIdx = parentJointIdx,
                _sJOIndex = -1,
                _fMaxZ = -34359738368.0f, // 0xD1000000: sentinel used by all game joints
                Name = SanitizeName(node.Name, 23),
            };

            // Sanitize quaternion — zero-length quaternion causes NaN in matrix and normalization
            var rawQ = node.Rotation;
            float qLenSq = rawQ.X * rawQ.X + rawQ.Y * rawQ.Y + rawQ.Z * rawQ.Z + rawQ.W * rawQ.W;
            var q = qLenSq < 0.0001f ? Quaternion.Identity : Quaternion.Normalize(rawQ);

            // Build local transform matrix: S * R * T
            var localMatrix = Matrix4x4.CreateScale(node.Scale) *
                              Matrix4x4.CreateFromQuaternion(q) *
                              Matrix4x4.CreateTranslation(node.Translation);
            parentToJointMatrices[i] = localMatrix;

            idlePositions[i] = new Vector4(node.Translation, 1);
            idleRotations[i] = new Vector4Int(
                (int)MathF.Round(q.X * 16384f),
                (int)MathF.Round(q.Y * 16384f),
                (int)MathF.Round(q.Z * 16384f),
                (int)MathF.Round(q.W * 16384f));

            idleScales[i] = new Vector4(node.Scale, 1);
        }

        // Second pass: build child/sibling linked list
        for (int i = 0; i < jointCount; i++)
        {
            var children = new List<int>();
            for (int j = 0; j < jointCount; j++)
            {
                if (joints[j]._sParentIdx == i)
                    children.Add(j);
            }

            if (children.Count > 0)
            {
                joints[i]._sChildIdx = (short)children[0];
                for (int k = 0; k < children.Count - 1; k++)
                    joints[children[k]]._sSiblingIdx = (short)children[k + 1];
            }
        }

        // Build inverse bind pose matrices only for skinned joints
        var invBindPoseList = new List<Matrix4x4>();
        short invId = 0;
        for (int i = 0; i < jointCount; i++)
        {
            if ((joints[i]._uFlags & 0x80) != 0) // IsSkinned
            {
                joints[i].InvId = invId;
                invId++;
                invBindPoseList.Add(i < skin.InverseBindMatrices.Length
                    ? skin.InverseBindMatrices[i]
                    : Matrix4x4.Identity);
            }
        }
        var invBindPose = invBindPoseList.ToArray();

        return new GoPrototype
        {
            Magic = GoPrototype.MAGIC,
            JointsCount = (uint)jointCount,
            Flags = 0, // bit 0 = allocate _pJointVisBuffer (enables CalcSkinHierarchyWithVisCheck)
            Name = objectName,
            Joints = joints,
            ParentToJointMatrices = parentToJointMatrices,
            ExternalMatrices = Array.Empty<Matrix4x4>(),
            InvBindPoseMatrices = invBindPose,
            IdlePositions = idlePositions,
            IdleRotations = idleRotations,
            IdleScales = idleScales,
            NonBakeablePivots = Array.Empty<Vector4>(),
            GameObjectAnimJoint = -1,
        };
    }

    // Phase 7: Build Mdl
    private static Mdl BuildMdl(GltfImportData gltfData, int jointCount = 1)
    {
        bool isSkinned = jointCount > 1;

        // LOD sentinel values: -2147483648.0 / 2147483648.0 / -2147483648.0 = "always visible"
        float lodNear = -2147483648.0f;
        float lodMid = 2147483648.0f;
        float lodFar = -2147483648.0f;

        return new Mdl
        {
            Magic = Mdl.MAGIC,
            Unk04 = 0,
            LodRanges = new float[] { lodNear, lodMid, lodFar },
            MaterialCount = (uint)gltfData.Materials.Count,
            MeshCount = 1,
            JointsCount = (uint)jointCount,
            ModelFlags = isSkinned ? 0x18u : 0x00u, // 0x08=isAnimated, 0x10=HasInverseBindMatrices (enables CalcSkinHierarchy → args[3] for prim flag 0x40)
            LayerID = 0,
            GROBFlagsMaskLow = 0xFFFFE7FB,
            GROBFlagsMaskHigh = 0xFFFFFFFF,
        };
    }

    // Phase 7: Build GoInstance
    private static GoInstance BuildGoInstance(string objectName, ImportOptions options)
    {
        var scale = options.Scale > 0 ? options.Scale : 1.0f;
        return new GoInstance
        {
            Magic = GoInstance.MAGIC,
            ObjectName = objectName,
            Id = 0,
            Flags = 1,
            LocalPosition = new Vector4(options.Position.X, options.Position.Y, options.Position.Z, 1.0f),
            Rotation = new Vector4(options.Rotation.X, options.Rotation.Y, options.Rotation.Z, scale),
            WorldPosition = new Vector4(options.Position.X, options.Position.Y, options.Position.Z, 1.0f),
            parentGOID = -1,
            parentJointID = -1,
        };
    }

    private static void ResolveAllNameReferences(WadFile wad)
    {
        foreach (var resource in wad.NamespaceResources)
        {
            switch (resource)
            {
                case GowTexture tex:
                    tex.Gfx.Value = wad.LookupByNameNearIndex<GowGfx>(tex.TxrData.GfxName, tex.Metadata.TagIndex);
                    tex.Pal.Value = wad.LookupByNameNearIndex<GowGfx>(tex.TxrData.PalName, tex.Metadata.TagIndex);
                    tex.LodTexture.Value = wad.LookupByNameNearIndex<GowTexture>(tex.TxrData.SubTxrName, tex.Metadata.TagIndex);
                    break;

                case GowMaterial mat:
                    mat.Textures.Clear();
                    foreach (var layer in mat.MatData.Layers)
                    {
                        var texture = wad.LookupByNameNearIndex<GowTexture>(layer.Texture, mat.Metadata.TagIndex)
                                   ?? (!string.IsNullOrEmpty(layer.Texture) ? wad.LookupByNameNearIndex<GowTexture>("TXR_" + layer.Texture, mat.Metadata.TagIndex) : null);
                        mat.Textures.Add(texture);
                    }
                    break;

                case GowGameObjectInstance inst:
                    if (inst.Prototype.Value == null)
                    {
                        inst.Prototype.Value = wad.LookupByNameNearIndex<GowGameObjectPrototype>(
                            inst.InstanceData.ObjectName, inst.Metadata.TagIndex);
                        inst.UpdateTransform();
                    }
                    break;
            }
        }
    }

    private static void DeduplicateNames(string[] names, int maxLen)
    {
        var seen = new Dictionary<string, int>();
        for (int i = 0; i < names.Length; i++)
        {
            var name = names[i];
            if (seen.TryGetValue(name, out int count))
            {
                var suffix = $"_{count}";
                names[i] = name.Length + suffix.Length <= maxLen
                    ? name + suffix
                    : name[..(maxLen - suffix.Length)] + suffix;
                seen[name] = count + 1;
            }
            else
            {
                seen[name] = 1;
            }
        }
    }

    private static string SanitizeName(string name, int maxLen)
    {
        // Replace non-ASCII and problematic chars
        var sanitized = new char[Math.Min(name.Length, maxLen)];
        for (int i = 0; i < sanitized.Length; i++)
        {
            char c = name[i];
            if (c >= 0x20 && c <= 0x7E && c != '/' && c != '\\')
                sanitized[i] = c;
            else
                sanitized[i] = '_';
        }
        var result = new string(sanitized).TrimEnd();
        return string.IsNullOrEmpty(result) ? "imported" : result;
    }
}
