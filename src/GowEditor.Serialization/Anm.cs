using System.Numerics;

namespace GowEditor.Serialization;

/// ANM (Animation) file - contains animation clips for skinning, material, texture, etc.
/// Magic: 0x00000003 (GOW1) or 0x00010003 (GOW1 External)
public class Anm
{
    public const uint MAGIC = 0x00000003;
    public const uint EXT_MAGIC = 0x00010003;

    // Animation data type IDs (maps to runtime animator types)
    public const ushort DATATYPE_SKINNING = 0;      // anmMatrixArray - Joint rotation/position/scale
    public const ushort DATATYPE_MATERIAL = 3;      // anmFloat - Material/light color
    public const ushort DATATYPE_INT = 4;           // anmInt - Integer values
    public const ushort DATATYPE_VISIBILITY = 5;    // anmBOOL - Show/hide mesh
    public const ushort DATATYPE_TEXTURE_UV = 8;    // anmUVAnimator - Texture UV offset
    public const ushort DATATYPE_TEXTURE_SHEET = 9; // anmInt2Int16 - Texture frame index
    public const ushort DATATYPE_PARTICLES = 10;    // anmEffectsAnimator - Particle properties
    public const ushort DATATYPE_SOUND = 11;        // anmSoundEmitterAnimator - Sound triggers
    public const ushort DATATYPE_MORPH = 12;        // anmVertex - Per-vertex animation
    public const ushort DATATYPE_BLEND = 13;        // anmBlendSet - Blend set

    // Scale multiplier from GoW1 binary: 0x39C90FD8 as float ≈ 0.000383495
    internal static readonly float SCALE_MULTIPLIER = BitConverter.Int32BitsToSingle(unchecked((int)0x39C90FD8));

    // Header fields
    public uint Magic { get; set; }
    public uint Unk04 { get; set; }                 // 0x04: Always zero?
    public uint Flags { get; set; }                 // 0x08: Animation flags
    public uint FileSize { get; set; }              // 0x0C: Total file size

    // Parsed flags
    public bool FlagAutoplay { get; set; }          // 0x0001: Autoplay
    public bool FlagIsExternal { get; set; }        // 0x0002: External animation
    public bool FlagJointRotation { get; set; }     // 0x1000: Has rotation animation
    public bool FlagJointPosition { get; set; }     // 0x2000: Has position animation
    public bool FlagJointScale { get; set; }        // 0x4000: Has scale animation

    public AnmAnimatorParm[] DataTypes { get; set; } = Array.Empty<AnmAnimatorParm>();
    public AnmFileSet[] Groups { get; set; } = Array.Empty<AnmFileSet>();
    public uint ClipsCount { get; set; }            // 0x14: Total clips count

    public static Anm Parse(BufStack buf)
    {
        var magic = buf.ReadU32();
        if (magic != MAGIC && magic != EXT_MAGIC)
        {
            throw new InvalidDataException($"Invalid ANM magic: 0x{magic:X8}, expected 0x{MAGIC:X8} or 0x{EXT_MAGIC:X8}");
        }

        if (magic == EXT_MAGIC)
        {
            return ParseExternalRef(buf, magic);
        }

        var anm = new Anm
        {
            Magic = magic,
            Unk04 = buf.ReadU32(),
            Flags = buf.ReadU32(),
            FileSize = buf.ReadU32()
        };

        // The Flags field at offset 0x08 has different meanings depending on animation type:
        // - For skinning animations: actual flags (autoplay, external, etc.)
        // - For material animations (UV, color): appears to be a float (frame time or similar)
        // We detect this by checking if the value looks like valid flags (< 0x10000) vs a float
        // IEEE 754 floats in range 0.0-1.0 have exponent bytes like 0x3F, 0x3E, etc.
        bool isLikelyFlags = anm.Flags < 0x10000;  // Valid flags are small values

        anm.FlagAutoplay = isLikelyFlags && (anm.Flags & 0x0001) != 0;
        anm.FlagIsExternal = isLikelyFlags && (anm.Flags & 0x0002) != 0;
        anm.FlagJointRotation = isLikelyFlags && (anm.Flags & 0x1000) != 0;
        anm.FlagJointPosition = isLikelyFlags && (anm.Flags & 0x2000) != 0;
        anm.FlagJointScale = isLikelyFlags && (anm.Flags & 0x4000) != 0;

        if (anm.Unk04 != 0)
        {
            throw new InvalidDataException($"ANM: Unexpected Unk04 value: 0x{anm.Unk04:X8}, expected 0");
        }

        var dataTypesCount = buf.ReadU16();
        var groupsCount = buf.ReadU16();
        anm.ClipsCount = buf.ReadU32();

        if (dataTypesCount > 50 || groupsCount > 200)
        {
            throw new InvalidDataException($"ANM: Suspicious counts - dataTypes={dataTypesCount}, groups={groupsCount}. File may be corrupted.");
        }

        var groupOffsets = new uint[groupsCount];
        for (int i = 0; i < groupsCount; i++)
        {
            groupOffsets[i] = buf.ReadU32();
        }

        anm.DataTypes = new AnmAnimatorParm[dataTypesCount];
        int trackSpecIndex = 0;
        for (int i = 0; i < dataTypesCount; i++)
        {
            var dt = new AnmAnimatorParm
            {
                _uID = buf.ReadU16(),
                _uResultID = buf.ReadU8(),
                _uNumStreamSets = buf.ReadU8(),
                TrackSpecsStartIndex = trackSpecIndex
            };

            bool isKnownType = dt._uID == DATATYPE_SKINNING || dt._uID == DATATYPE_MATERIAL ||
                dt._uID == DATATYPE_VISIBILITY || dt._uID == DATATYPE_TEXTURE_UV ||
                dt._uID == DATATYPE_TEXTURE_SHEET || dt._uID == DATATYPE_PARTICLES ||
                dt._uID == DATATYPE_SOUND || dt._uID == DATATYPE_MORPH || dt._uID == DATATYPE_INT;

            if (!isKnownType)
            {
                throw new InvalidDataException($"ANM: Unknown data type ID: {dt._uID}");
            }

            if (dt._uID == DATATYPE_SKINNING && i != 0)
            {
                throw new InvalidDataException($"ANM: Skinning data type must be first, but found at index {i}");
            }

            if (dt._uID == DATATYPE_SKINNING && dt._uNumStreamSets < 3)
            {
                throw new InvalidDataException($"ANM: Skinning requires at least 3 tracks, got {dt._uNumStreamSets}");
            }

            anm.DataTypes[i] = dt;
            trackSpecIndex += dt._uNumStreamSets;
        }

        anm.Groups = new AnmFileSet[groupsCount];
        for (int i = 0; i < groupsCount; i++)
        {
            buf.Seek((int)groupOffsets[i]);

            int groupSize = i + 1 < groupsCount
                ? (int)(groupOffsets[i + 1] - groupOffsets[i])
                : (int)(anm.FileSize - groupOffsets[i]);

            anm.Groups[i] = ParseGroup(buf, groupSize, trackSpecIndex, groupOffsets[i], anm.DataTypes);
        }

        return anm;
    }

    private static Anm ParseExternalRef(BufStack buf, uint magic)
    {
        buf.Seek(4);
        return new Anm
        {
            Magic = magic,
            Unk04 = buf.ReadU32(),
            FlagIsExternal = true,
            DataTypes = Array.Empty<AnmAnimatorParm>(),
            Groups = Array.Empty<AnmFileSet>()
        };
    }

    private static AnmFileSet ParseGroup(BufStack buf, int groupSize, int totalTrackSpecs, uint groupOffset, AnmAnimatorParm[] dataTypes)
    {
        var group = new AnmFileSet
        {
            _uID = buf.ReadU32(),
            _uBaseFileIndex = buf.ReadU32(),
            _uFlags = buf.ReadU32()
        };

        var clipsCount = buf.ReadU32();
        group._uNumFiles = clipsCount;
        group._uNumStreamSets = buf.ReadU32();
        group._cName = buf.ReadFixedString(0x18);
        group._uNameHash = buf.ReadU32();

        group.IsExternal = (group._uFlags & 0x20000) != 0;

        if (group.IsExternal)
        {
            group.Clips = Array.Empty<AnmFileHeader>();
        }
        else
        {
            var clipOffsets = new uint[clipsCount];
            for (int i = 0; i < clipsCount; i++)
            {
                clipOffsets[i] = buf.ReadU32();
            }

            group.Clips = new AnmFileHeader[clipsCount];
            for (int i = 0; i < clipsCount; i++)
            {
                var clipOffset = clipOffsets[i];
                int clipSize = i + 1 < clipsCount
                    ? (int)(clipOffsets[i + 1] - clipOffsets[i])
                    : groupSize - (int)clipOffset;

                buf.Seek((int)groupOffset + (int)clipOffset);
                group.Clips[i] = ParseClip(buf, clipSize, totalTrackSpecs, dataTypes);
            }
        }

        return group;
    }

    private static AnmFileHeader ParseClip(BufStack buf, int clipSize, int totalTrackSpecs, AnmAnimatorParm[] dataTypes)
    {
        var clipStart = buf.Position;

        var clip = new AnmFileHeader
        {
            _uFlags = buf.ReadU32(),
            _fTweenTime = buf.ReadF32(),
            _uNumStreamSets = buf.ReadU32(),
            _fTimeScale = buf.ReadF32(),
            _fCycleDistance = buf.ReadF32(),
            _fDT = buf.ReadF32()
        };
        var blendButton = buf.ReadU32();
        clip._sBlendNum = (short)(blendButton & 0xFFFF);
        clip._uButton = (ushort)(blendButton >> 16);
        clip.Duration = buf.ReadF32();
        clip._uNameHash = buf.ReadU32();
        clip._cName = buf.ReadFixedString(0x18);
        clip._uFileSize = buf.ReadU32();
        clip._uNumScripts = buf.ReadU32();
        for (int i = 0; i < 8; i++)
        {
            clip._scripts[i] = buf.ReadU32();
        }

        clip.IsLooped = (clip._uFlags & 0x0001) != 0;
        clip.IsNotLooped = (clip._uFlags & 0x0002) != 0;
        clip.IsAdditive = (clip._uFlags & 0x0100) != 0;
        clip.HasRotation = (clip._uFlags & 0x1000) != 0;
        clip.HasPosition = (clip._uFlags & 0x2000) != 0;
        clip.HasScale = (clip._uFlags & 0x4000) != 0;

        clip.TrackSpecs = new AnmStreamSet[totalTrackSpecs];
        for (int i = 0; i < totalTrackSpecs; i++)
        {
            var animatorSetId = buf.ReadU16();
            clip.TrackSpecs[i] = new AnmStreamSet
            {
                _uAnimatorID = (byte)(animatorSetId & 0xFF),
                _uSetID = (byte)(animatorSetId >> 8),
                _uNumStreamHeaders = buf.ReadU16(),
                _uNumDeltaStreamHeaders = buf.ReadU16(),
                _uDataSampleByteSize = buf.ReadU16(),
                _sStreamHeaderOffset = buf.ReadI32(),
                _fSampleFreq = buf.ReadF32(),
                _reserved = buf.ReadU32()
            };
        }

        clip.TrackDataOffset = buf.Position;

        foreach (var dt in dataTypes)
        {
            if (dt._uNumStreamSets == 0) continue;

            var trackSpec = clip.TrackSpecs[dt.TrackSpecsStartIndex];
            if (trackSpec._uNumStreamHeaders == 0) continue;

            try
            {
                var trackDataAbsOffset = clipStart + trackSpec._sStreamHeaderOffset;
                buf.Seek(trackDataAbsOffset);

                AnimTrackData? trackData = dt._uID switch
                {
                    DATATYPE_MATERIAL => AnimTrackParser.ParseInterleaved(buf, trackSpec, dt, "MATERIAL"),
                    DATATYPE_TEXTURE_UV => AnimTrackParser.ParseInterleaved(buf, trackSpec, dt, "TEXTURE_UV"),
                    DATATYPE_TEXTURE_SHEET => AnimTrackParser.ParseTextureSheet(buf, trackSpec, dt),
                    DATATYPE_VISIBILITY => AnimTrackParser.ParseVisibility(buf, trackSpec, dt),
                    DATATYPE_SKINNING => AnimTrackParser.ParseSkinning(buf, clip.TrackSpecs.Skip(dt.TrackSpecsStartIndex).Take(dt._uNumStreamSets).ToArray(), dt, clipStart),
                    _ => null
                };

                if (trackData != null)
                {
                    clip.ParsedTracks.Add(trackData);
                }
            }
            catch (Exception)
            {
                // Parse errors are logged via ParseLog if enabled
            }
        }

        return clip;
    }

    public byte[] Marshal()
    {
        throw new NotImplementedException("ANM marshaling not yet implemented");
    }

    public override string ToString()
    {
        return $"ANM: groups={Groups.Length}, clips={ClipsCount}, dataTypes={DataTypes.Length}, flags=0x{Flags:X}";
    }

    /// Collect all clip and group names for hash registration.
    /// These names are used by combat files to reference animations.
    public IEnumerable<string> CollectNamesForHashing()
    {
        foreach (var group in Groups)
        {
            if (!string.IsNullOrEmpty(group._cName))
                yield return group._cName.TrimEnd('\0');

            foreach (var clip in group.Clips)
            {
                if (!string.IsNullOrEmpty(clip._cName))
                    yield return clip._cName.TrimEnd('\0');
            }
        }
    }
}

/// Animation data type definition (anmAnimatorParm in GoW2)
public class AnmAnimatorParm
{
    public ushort _uID { get; set; }                // Data type ID (matches GOW2 anmAnimatorParm._uID)
    public byte _uResultID { get; set; }            // Type-specific parameter
    public byte _uNumStreamSets { get; set; }       // Number of track specs

    public int TrackSpecsStartIndex { get; set; }   // Calculated: index into TrackSpecs array

    public string TypeName => _uID switch
    {
        Anm.DATATYPE_SKINNING => "Skinning",
        Anm.DATATYPE_MATERIAL => "Material",
        Anm.DATATYPE_INT => "Int",
        Anm.DATATYPE_VISIBILITY => "Visibility",
        Anm.DATATYPE_TEXTURE_UV => "TextureUV",
        Anm.DATATYPE_TEXTURE_SHEET => "TextureSheet",
        Anm.DATATYPE_PARTICLES => "Particles",
        Anm.DATATYPE_SOUND => "Sound",
        Anm.DATATYPE_MORPH => "Morph",
        Anm.DATATYPE_BLEND => "Blend",
        _ => $"Unknown({_uID})"
    };

    public override string ToString() => $"{TypeName}(resultID={_uResultID}, streamSets={_uNumStreamSets})";
}

/// Animation group (anmFileSet in GoW2)
/// Contains a set of animation files/clips
public class AnmFileSet
{
    public uint _uID { get; set; }                  // Group index
    public uint _uBaseFileIndex { get; set; }       // Starting clip index
    public uint _uFlags { get; set; }               // Group flags
    public uint _uNumFiles { get; set; }            // Number of clips in this group
    public uint _uNumStreamSets { get; set; }       // Track spec count
    public string _cName { get; set; } = "";        // Group name (24 bytes)
    public uint _uNameHash { get; set; }            // Name hash

    public bool IsExternal { get; set; }
    public AnmFileHeader[] Clips { get; set; } = Array.Empty<AnmFileHeader>();

    public override string ToString() => $"Group '{_cName}': clips={Clips.Length}, flags=0x{_uFlags:X}";
}

/// Animation clip (anmFileHeader in GoW2)
/// Single animation file containing keyframe data
public class AnmFileHeader
{
    public uint _uFlags { get; set; }               // Clip flags
    public float _fTweenTime { get; set; }          // Blend time
    public uint _uNumStreamSets { get; set; }       // Number of stream sets
    public float _fTimeScale { get; set; }          // Playback speed multiplier
    public float _fCycleDistance { get; set; }      // Distance per cycle (for locomotion)
    public float _fDT { get; set; }                 // Frame time / sample frequency
    public short _sBlendNum { get; set; }           // Blend number
    public ushort _uButton { get; set; }            // Button input trigger
    public short _sActivateFile { get; set; }       // Activate file index
    public ushort _uFileID { get; set; }            // File identifier
    public uint _uNameHash { get; set; }            // Name hash
    public string _cName { get; set; } = "";        // Clip name (24 bytes)
    public uint _uFileSize { get; set; }            // Total file size
    public uint _uNumScripts { get; set; }          // Number of scripts
    public uint[] _scripts { get; set; } = new uint[8]; // Script handles

    // Derived properties
    public float Duration { get; set; }             // Calculated from data
    public bool IsLooped { get; set; }
    public bool IsNotLooped { get; set; }
    public bool IsAdditive { get; set; }
    public bool HasRotation { get; set; }
    public bool HasPosition { get; set; }
    public bool HasScale { get; set; }

    public AnmStreamSet[] TrackSpecs { get; set; } = Array.Empty<AnmStreamSet>();
    public List<AnimTrackData> ParsedTracks { get; set; } = new();
    public int TrackDataOffset { get; set; }

    public override string ToString() => $"Clip '{_cName}': duration={Duration}s, flags=0x{_uFlags:X}";
}

/// Track specification (anmStreamSet in GoW2)
/// Describes a set of animation streams for a specific animator type
public class AnmStreamSet
{
    public byte _uAnimatorID { get; set; }          // Animator type ID
    public byte _uSetID { get; set; }               // Set ID within animator
    public ushort _uNumStreamHeaders { get; set; }  // Number of stream headers (non-delta)
    public ushort _uNumDeltaStreamHeaders { get; set; } // Number of delta stream headers
    public ushort _uDataSampleByteSize { get; set; } // Size of sample data in bytes
    public int _sStreamHeaderOffset { get; set; }   // Offset to stream headers (signed)
    public float _fSampleFreq { get; set; }         // Sample frequency (frame time)
    public uint _reserved { get; set; }             // Reserved / padding

    public override string ToString() => $"TrackSpec: streams={_uNumStreamHeaders}, delta={_uNumDeltaStreamHeaders}, offset=0x{_sStreamHeaderOffset:X}, freq={_fSampleFreq}";
}

/// Stream header base (anmStreamHeaderBase in GoW2)
public struct AnimStreamHeaderBase
{
    public ushort _uChannelOffset { get; set; }     // Channel/joint offset
    public byte _uFlags { get; set; }               // Stream flags
    public byte _uDataSegment { get; set; }         // High byte of 24-bit data offset

    public bool IsAdditive => (_uFlags & 0x01) != 0;
    public bool HasCustomBitmap => (_uFlags & 0x02) != 0;
    public int ShiftAmount => ((sbyte)_uFlags) >> 4;

    public static AnimStreamHeaderBase Parse(BufStack buf)
    {
        return new AnimStreamHeaderBase
        {
            _uChannelOffset = buf.ReadU16(),
            _uFlags = buf.ReadU8(),
            _uDataSegment = buf.ReadU8()
        };
    }
}

/// Stream sub-header (anmStreamSubHeader in GoW2)
public struct AnimStreamSubHeader
{
    public ushort _uNumSamples { get; set; }        // Number of keyframes
    public ushort _uSampleOffset { get; set; }      // Start frame offset
    public ushort _uEndSampleOff { get; set; }      // Hold duration after last sample
    public ushort _uDataOff { get; set; }           // Low 16 bits of data offset

    public int CalcDataOffset(AnimStreamHeaderBase header)
    {
        return (header._uDataSegment << 16) | _uDataOff;
    }

    public static AnimStreamSubHeader Parse(BufStack buf)
    {
        return new AnimStreamSubHeader
        {
            _uNumSamples = buf.ReadU16(),
            _uSampleOffset = buf.ReadU16(),
            _uEndSampleOff = buf.ReadU16(),
            _uDataOff = buf.ReadU16()
        };
    }
}

/// Interleave header for multi-channel data (anmStreamInterleaveHeader in GoW2)
public struct AnimStreamInterleaveHeader
{
    public byte _uNumMasks { get; set; }            // Number of mask words
    public byte _uNumChannels { get; set; }         // Number of active channels
    public ushort _uDataOffset { get; set; }        // Offset to sample data
    public ushort[] _uChannelMask { get; set; }     // Bitmask of active channels

    public static AnimStreamInterleaveHeader Parse(BufStack buf, bool hasCustomBitmap)
    {
        if (!hasCustomBitmap)
        {
            return new AnimStreamInterleaveHeader
            {
                _uNumMasks = 1,
                _uNumChannels = 1,
                _uDataOffset = 0,
                _uChannelMask = new ushort[] { 0x01 }
            };
        }

        var numMasks = buf.ReadU8();
        var numChannels = buf.ReadU8();
        var dataOffset = buf.ReadU16();
        var channelMask = new ushort[numMasks];
        for (int i = 0; i < numMasks; i++)
        {
            channelMask[i] = buf.ReadU16();
        }

        return new AnimStreamInterleaveHeader
        {
            _uNumMasks = numMasks,
            _uNumChannels = numChannels,
            _uDataOffset = dataOffset,
            _uChannelMask = channelMask
        };
    }

}

/// Wrapper for anmStreamHeaderBase with convenient property access
public struct AnimStreamDescr
{
    public ushort ChannelOffset { get => _base._uChannelOffset; set => _base._uChannelOffset = value; }
    public byte Flags { get => _base._uFlags; set => _base._uFlags = value; }
    public byte DataSegment { get => _base._uDataSegment; set => _base._uDataSegment = value; }
    public bool IsAdditive => _base.IsAdditive;
    public bool HasCustomBitmap => _base.HasCustomBitmap;
    public int ShiftAmount => _base.ShiftAmount;

    private AnimStreamHeaderBase _base;

    public AnimStreamDescr(AnimStreamHeaderBase b) => _base = b;

    public static AnimStreamDescr Parse(BufStack buf)
    {
        return new AnimStreamDescr(AnimStreamHeaderBase.Parse(buf));
    }
}

/// Wrapper for anmStreamSubHeader with convenient property access
public struct AnimStreamManager
{
    public ushort NumSamples { get => _sub._uNumSamples; set => _sub._uNumSamples = value; }
    public ushort SampleOffset { get => _sub._uSampleOffset; set => _sub._uSampleOffset = value; }
    public ushort EndSampleOff { get => _sub._uEndSampleOff; set => _sub._uEndSampleOff = value; }
    public ushort DataOff { get => _sub._uDataOff; set => _sub._uDataOff = value; }

    private AnimStreamSubHeader _sub;

    public AnimStreamManager(AnimStreamSubHeader s) => _sub = s;

    public int CalcDataOffset(AnimStreamDescr descr)
    {
        return (descr.DataSegment << 16) | DataOff;
    }

    public static AnimStreamManager Parse(BufStack buf)
    {
        return new AnimStreamManager(AnimStreamSubHeader.Parse(buf));
    }
}

/// Parsed animation stream with keyframe data
public class AnimStream
{
    public AnimStreamDescr Descr { get; set; }
    public AnimStreamManager Manager { get; set; }

    public Dictionary<int, float[]> FloatSamples { get; set; } = new();
    public Dictionary<int, uint[]> IntSamples { get; set; } = new();
}

/// Parsed track data for a specific data type
public class AnimTrackData
{
    public AnmAnimatorParm DataType { get; set; } = new();
    public List<AnimStream> Streams { get; set; } = new();
    public float FrameTime { get; set; }

    public AnimSkinningData? SkinningData { get; set; }
}

/// Skinning animation data - stream-based storage with Manager info per stream
public class AnimSkinningData
{
    public List<AnimSkinningStream> RotationStreams { get; set; } = new();
    public List<AnimSkinningStream> PositionStreams { get; set; } = new();
    public List<AnimSkinningStream> ScaleStreams { get; set; } = new();

    public float RotationFrameTime { get; set; }
    public float PositionFrameTime { get; set; }
    public float ScaleFrameTime { get; set; }
}

/// Single skinning animation stream with timing info preserved
public class AnimSkinningStream
{
    public AnimStreamManager Manager { get; set; } = new();
    public bool IsAdditive { get; set; }

    // Key = BaseTargetDataIndex + bitIndex
    // Rotation: key/4 = jointIndex, key%4 = component (X,Y,Z,W)
    // Position/Scale: key/3 = jointIndex, key%3 = component (X,Y,Z)
    public Dictionary<int, float[]> Samples { get; set; } = new();
}

/// Animation track data parser
public static class AnimTrackParser
{
    /// Parse interleaved float data (UV, Material color)
    public static AnimTrackData ParseInterleaved(BufStack buf, AnmStreamSet trackSpec, AnmAnimatorParm dataType, string typeName)
    {
        var trackData = new AnimTrackData { DataType = dataType, FrameTime = trackSpec._fSampleFreq };
        var trackDataStart = buf.Position;

        for (int i = 0; i < trackSpec._uNumStreamHeaders; i++)
        {
            var stateStart = trackDataStart + (i * 12);
            buf.Seek(stateStart);

            var stream = new AnimStream
            {
                Descr = AnimStreamDescr.Parse(buf),
                Manager = AnimStreamManager.Parse(buf)
            };

            if (stream.Manager.NumSamples == 0)
            {
                if (typeName == "TEXTURE_UV")
                    throw new InvalidDataException($"{typeName}: Multi-stream mode not supported");
                continue;
            }

            var dataOffsetFromState = stream.Manager.CalcDataOffset(stream.Descr);
            var dataAbsOffset = stateStart + dataOffsetFromState;

            buf.Seek(dataAbsOffset);
            var interleave = AnimStreamInterleaveHeader.Parse(buf, stream.Descr.HasCustomBitmap);

            if (interleave._uNumMasks > 1)
            {
                throw new InvalidDataException($"{typeName}: Unsupported numMasks={interleave._uNumMasks}");
            }

            int animDataStep = interleave._uNumChannels * 4;
            int animDataOffset = interleave._uDataOffset;

            ushort bitmask = interleave._uChannelMask.Length > 0 ? interleave._uChannelMask[0] : (ushort)0x01;
            while (bitmask != 0)
            {
                int bitIndex = BitOperations.TrailingZeroCount(bitmask);

                var samples = new float[stream.Manager.NumSamples];
                var samplesStartOffset = dataAbsOffset + animDataOffset;

                for (int frame = 0; frame < stream.Manager.NumSamples; frame++)
                {
                    buf.Seek(samplesStartOffset + frame * animDataStep);
                    samples[frame] = buf.ReadF32();
                }

                stream.FloatSamples[bitIndex] = samples;
                animDataOffset += 4;
                bitmask = (ushort)(bitmask & (bitmask - 1));
            }

            trackData.Streams.Add(stream);
        }

        return trackData;
    }

    /// Parse texture sheet animation (uint32 frame indices)
    public static AnimTrackData ParseTextureSheet(BufStack buf, AnmStreamSet trackSpec, AnmAnimatorParm dataType)
    {
        var trackData = new AnimTrackData { DataType = dataType, FrameTime = trackSpec._fSampleFreq };
        var stateStart = buf.Position;

        if (trackSpec._uNumStreamHeaders > 1)
        {
            throw new InvalidDataException($"TEXTURE_SHEET: _uNumStreamHeaders > 1 not supported");
        }

        if (trackSpec._uNumStreamHeaders == 0)
        {
            return trackData;
        }

        var stream = new AnimStream
        {
            Descr = AnimStreamDescr.Parse(buf),
            Manager = AnimStreamManager.Parse(buf)
        };

        var samples = new uint[stream.Manager.NumSamples];
        var dataAbsOffset = stateStart + stream.Manager.DataOff;

        for (int i = 0; i < stream.Manager.NumSamples; i++)
        {
            buf.Seek(dataAbsOffset + i * 4);
            samples[i] = buf.ReadU32();
        }

        stream.IntSamples[0] = samples;
        trackData.Streams.Add(stream);

        return trackData;
    }

    /// Parse visibility animation (BOOL per joint).
    /// Visibility values: 0 = hidden, non-zero = visible.
    /// Used to show/hide joints during animation (e.g., weapons appearing/disappearing).
    public static AnimTrackData ParseVisibility(BufStack buf, AnmStreamSet trackSpec, AnmAnimatorParm dataType)
    {
        var trackData = new AnimTrackData { DataType = dataType, FrameTime = trackSpec._fSampleFreq };
        var trackDataStart = buf.Position;

        for (int i = 0; i < trackSpec._uNumStreamHeaders; i++)
        {
            var stateStart = trackDataStart + (i * 12);
            buf.Seek(stateStart);

            var stream = new AnimStream
            {
                Descr = AnimStreamDescr.Parse(buf),
                Manager = AnimStreamManager.Parse(buf)
            };

            if (stream.Manager.NumSamples == 0)
            {
                continue;
            }

            var dataOffsetFromState = stream.Manager.CalcDataOffset(stream.Descr);
            var dataAbsOffset = stateStart + dataOffsetFromState;

            buf.Seek(dataAbsOffset);
            var interleave = AnimStreamInterleaveHeader.Parse(buf, stream.Descr.HasCustomBitmap);

            if (interleave._uNumMasks > 1)
            {
                throw new InvalidDataException($"VISIBILITY: Unsupported numMasks={interleave._uNumMasks}");
            }

            int animDataStep = interleave._uNumChannels;
            int animDataOffset = interleave._uDataOffset;

            ushort bitmask = interleave._uChannelMask.Length > 0 ? interleave._uChannelMask[0] : (ushort)0x01;
            while (bitmask != 0)
            {
                int bitIndex = BitOperations.TrailingZeroCount(bitmask);

                var samples = new uint[stream.Manager.NumSamples];
                var samplesStartOffset = dataAbsOffset + animDataOffset;

                for (int frame = 0; frame < stream.Manager.NumSamples; frame++)
                {
                    buf.Seek(samplesStartOffset + frame * animDataStep);
                    samples[frame] = buf.ReadU8();
                }

                stream.IntSamples[bitIndex] = samples;
                animDataOffset += 1;
                bitmask = (ushort)(bitmask & (bitmask - 1));
            }

            trackData.Streams.Add(stream);
        }

        return trackData;
    }

    /// Parse skinning animation data
    public static AnimTrackData ParseSkinning(BufStack buf, AnmStreamSet[] trackSpecs, AnmAnimatorParm dataType, int clipStart)
    {
        var trackData = new AnimTrackData { DataType = dataType, FrameTime = trackSpecs.Length > 0 ? trackSpecs[0]._fSampleFreq : 0.033333f };
        var skinningData = new AnimSkinningData
        {
            RotationFrameTime = trackSpecs.Length > 0 ? trackSpecs[0]._fSampleFreq : 0.033333f,
            PositionFrameTime = trackSpecs.Length > 1 ? trackSpecs[1]._fSampleFreq : 0.033333f,
            ScaleFrameTime = trackSpecs.Length > 2 ? trackSpecs[2]._fSampleFreq : 0.033333f
        };
        trackData.SkinningData = skinningData;

        var skinBuf = buf.SubBuf($"Skinning@0x{clipStart:X}", clipStart);
        skinBuf.Expand();

        string[] trackNames = { "Rotation", "Position", "Scale" };

        for (int trackIndex = 0; trackIndex < Math.Min(3, trackSpecs.Length); trackIndex++)
        {
            var trackSpec = trackSpecs[trackIndex];
            if (trackSpec._uNumStreamHeaders == 0) continue;

            var trackDataOffset = trackSpec._sStreamHeaderOffset;
            var stateHeadersSize = trackSpec._uNumStreamHeaders * 12;

            var trackBuf = skinBuf.SubBuf($"{trackNames[trackIndex]}Track[{trackSpec._uNumStreamHeaders}]@0x{trackDataOffset:X}", trackDataOffset, stateHeadersSize);

            for (int stateIndex = 0; stateIndex < trackSpec._uNumStreamHeaders; stateIndex++)
            {
                var stateBuf = trackBuf.SubBuf($"State{stateIndex}", stateIndex * 12, 12);

                var header = AnimStreamHeaderBase.Parse(stateBuf);
                var subHeader = AnimStreamSubHeader.Parse(stateBuf);

                if (subHeader._uNumSamples == 0)
                {
                    ParseMultiStreamTrack(skinBuf, skinningData, header, subHeader, trackDataOffset + stateIndex * 12, trackIndex, trackNames[trackIndex]);
                    continue;
                }

                var dataOffset = subHeader.CalcDataOffset(header);
                var dataAbsOffset = trackDataOffset + stateIndex * 12 + dataOffset;
                var stateDataBuf = skinBuf.SubBuf($"{trackNames[trackIndex]}Data_Ch{header._uChannelOffset}@0x{dataAbsOffset:X}", dataAbsOffset);
                stateDataBuf.Expand();

                switch (trackIndex)
                {
                    case 0:
                        ParseRotationTrack(stateDataBuf, skinningData, header, subHeader);
                        break;
                    case 1:
                        ParsePositionTrack(stateDataBuf, skinningData, header, subHeader);
                        break;
                    case 2:
                        ParseScaleTrack(stateDataBuf, skinningData, header, subHeader);
                        break;
                }
            }
        }

        return trackData;
    }

    private static void ParseMultiStreamTrack(BufStack parentBuf, AnimSkinningData data,
        AnimStreamHeaderBase header, AnimStreamSubHeader subHeader, int stateOffset, int trackIndex, string trackName)
    {
        var dataOffset = stateOffset + subHeader.CalcDataOffset(header);
        var msBuf = parentBuf.SubBuf($"MultiStream_{trackName}_Ch{header._uChannelOffset}@0x{dataOffset:X}", dataOffset);
        msBuf.Expand();

        var numAddStreams = msBuf.ReadU8();
        var totalSubStreams = msBuf.ReadU8();

        if (totalSubStreams == 0)
        {
            msBuf.SetSize(2);
            return;
        }

        var headerAndManagersSize = 2 + totalSubStreams * 8;
        msBuf.SetSize(headerAndManagersSize);

        var subManagers = new AnimStreamSubHeader[totalSubStreams];
        for (int i = 0; i < totalSubStreams; i++)
        {
            msBuf.Seek(2 + i * 8);
            subManagers[i] = AnimStreamSubHeader.Parse(msBuf);
        }

        var bitmapOffset = dataOffset + headerAndManagersSize;
        var interleave = ParseBitmapAndShifts(parentBuf, header, bitmapOffset);

        // Additive streams
        for (int i = 0; i < numAddStreams; i++)
        {
            var subManager = subManagers[i];
            if (subManager._uNumSamples == 0) continue;

            var subDataOffset = (header._uDataSegment << 16) | subManager._uDataOff;
            var absSubDataOffset = stateOffset + subDataOffset + interleave.dataOffset;

            int bytesPerSample = trackIndex == 0 ? 1 : 2;
            int streamSize = subManager._uNumSamples * interleave.numComponents * bytesPerSample;
            var subBuf = parentBuf.SubBuf($"Add{i}_{trackName}[{subManager._uNumSamples}]@0x{absSubDataOffset:X}", absSubDataOffset, streamSize);

            var stream = new AnimSkinningStream
            {
                Manager = new AnimStreamManager(subManager),
                IsAdditive = true
            };

            switch (trackIndex)
            {
                case 0:
                    ParseRotationAdditiveSamples(subBuf, stream, header, subManager._uNumSamples, interleave.bitmapWords, interleave.numComponents, interleave.shifts);
                    data.RotationStreams.Add(stream);
                    break;
                case 1:
                    ParsePositionAdditiveSamples(subBuf, stream, header, subManager._uNumSamples, interleave.bitmapWords, interleave.numComponents, interleave.shifts);
                    data.PositionStreams.Add(stream);
                    break;
                case 2:
                    ParseScaleRawSamples(subBuf, stream, header, subManager._uNumSamples, interleave.bitmapWords, interleave.numComponents, Anm.SCALE_MULTIPLIER);
                    data.ScaleStreams.Add(stream);
                    break;
            }
        }

        // Raw streams
        for (int i = numAddStreams; i < totalSubStreams; i++)
        {
            var subManager = subManagers[i];
            if (subManager._uNumSamples == 0) continue;

            var subDataOffset = (header._uDataSegment << 16) | subManager._uDataOff;
            var absSubDataOffset = stateOffset + subDataOffset + interleave.dataOffset;

            int bytesPerSample = trackIndex == 0 ? 2 : (trackIndex == 1 ? 4 : 2);
            int streamSize = subManager._uNumSamples * interleave.numComponents * bytesPerSample;
            var subBuf = parentBuf.SubBuf($"Raw{i}_{trackName}[{subManager._uNumSamples}]@0x{absSubDataOffset:X}", absSubDataOffset, streamSize);

            var stream = new AnimSkinningStream
            {
                Manager = new AnimStreamManager(subManager),
                IsAdditive = false
            };

            switch (trackIndex)
            {
                case 0:
                    ParseRotationRawSamples(subBuf, stream, header, subManager._uNumSamples, interleave.bitmapWords, interleave.numComponents);
                    data.RotationStreams.Add(stream);
                    break;
                case 1:
                    ParsePositionRawSamples(subBuf, stream, header, subManager._uNumSamples, interleave.bitmapWords, interleave.numComponents);
                    data.PositionStreams.Add(stream);
                    break;
                case 2:
                    ParseScaleRawSamples(subBuf, stream, header, subManager._uNumSamples, interleave.bitmapWords, interleave.numComponents, Anm.SCALE_MULTIPLIER);
                    data.ScaleStreams.Add(stream);
                    break;
            }
        }
    }

    private static (ushort[] bitmapWords, int numComponents, int dataOffset, sbyte[] shifts) ParseBitmapAndShifts(
        BufStack buf, AnimStreamHeaderBase header, int bitmapOffset)
    {
        if (!header.HasCustomBitmap)
        {
            sbyte defaultShift = (sbyte)header.ShiftAmount;
            return (new ushort[] { 0x01 }, 1, 0, new sbyte[] { defaultShift });
        }

        buf.Seek(bitmapOffset);
        var numMaskWords = buf.ReadU8();
        var pairedElementsCount = buf.ReadU8();
        var sampleDataOffset = buf.ReadU16();

        var bitmapWords = new ushort[numMaskWords];
        for (int i = 0; i < numMaskWords; i++)
        {
            bitmapWords[i] = buf.ReadU16();
        }

        var shifts = new sbyte[Math.Max(1, (int)pairedElementsCount)];
        if (pairedElementsCount <= 1)
        {
            shifts[0] = (sbyte)header.ShiftAmount;
        }
        else
        {
            buf.Seek(bitmapOffset + 4 + numMaskWords * 2);
            for (int i = 0; i < pairedElementsCount; i++)
            {
                shifts[i] = buf.ReadI8();
            }
        }

        return (bitmapWords, pairedElementsCount, sampleDataOffset, shifts);
    }

    private static void IterateBitmapBits(ushort[] bitmapWords, int numComponents, Action<int, int> action)
    {
        int bitIndex = 0;
        int dataIndex = 0;

        for (int wordIdx = 0; wordIdx < bitmapWords.Length && dataIndex < numComponents; wordIdx++)
        {
            int word = bitmapWords[wordIdx];
            for (int bit = 0; bit < 16 && dataIndex < numComponents; bit++)
            {
                if ((word & (1 << bit)) != 0)
                {
                    action(bitIndex, dataIndex);
                    dataIndex++;
                }
                bitIndex++;
            }
        }
    }

    private static float ShiftToCoeff(sbyte shift)
    {
        if (shift == 0) return 1.0f;
        if (shift < 0) return 1 << (-shift);
        return 1.0f / (1 << shift);
    }

    private static void ParseRotationTrack(BufStack dataBuf, AnimSkinningData data,
        AnimStreamHeaderBase header, AnimStreamSubHeader subHeader)
    {
        int frameCount = subHeader._uNumSamples;
        bool isAdditive = header.IsAdditive;

        var (bitmapWords, numComponents, bitmapDataOffset, shifts) = ParseBitmapHeaderFromBuf(dataBuf, header);

        int bytesPerSample = isAdditive ? 1 : 2;
        int streamSize = bitmapDataOffset + frameCount * numComponents * bytesPerSample;
        dataBuf.SetSize(streamSize);

        int samplesSize = frameCount * numComponents * bytesPerSample;
        var samplesBuf = dataBuf.SubBuf($"Samples[{frameCount}x{numComponents}]", bitmapDataOffset, samplesSize);

        var stream = new AnimSkinningStream
        {
            Manager = new AnimStreamManager(subHeader),
            IsAdditive = isAdditive
        };

        if (isAdditive)
        {
            ParseRotationAdditiveSamples(samplesBuf, stream, header, frameCount, bitmapWords, numComponents, shifts);
        }
        else
        {
            ParseRotationRawSamples(samplesBuf, stream, header, frameCount, bitmapWords, numComponents);
        }

        data.RotationStreams.Add(stream);
    }

    private static void ParsePositionTrack(BufStack dataBuf, AnimSkinningData data,
        AnimStreamHeaderBase header, AnimStreamSubHeader subHeader)
    {
        int frameCount = subHeader._uNumSamples;
        bool isAdditive = header.IsAdditive;

        var (bitmapWords, numComponents, bitmapDataOffset, shifts) = ParseBitmapHeaderFromBuf(dataBuf, header);

        int bytesPerSample = isAdditive ? 2 : 4;
        int streamSize = bitmapDataOffset + frameCount * numComponents * bytesPerSample;
        dataBuf.SetSize(streamSize);

        int samplesSize = frameCount * numComponents * bytesPerSample;
        var samplesBuf = dataBuf.SubBuf($"PosSamples[{frameCount}x{numComponents}]", bitmapDataOffset, samplesSize);

        var stream = new AnimSkinningStream
        {
            Manager = new AnimStreamManager(subHeader),
            IsAdditive = isAdditive
        };

        if (isAdditive)
        {
            ParsePositionAdditiveSamples(samplesBuf, stream, header, frameCount, bitmapWords, numComponents, shifts);
        }
        else
        {
            ParsePositionRawSamples(samplesBuf, stream, header, frameCount, bitmapWords, numComponents);
        }

        data.PositionStreams.Add(stream);
    }

    private static void ParseScaleTrack(BufStack dataBuf, AnimSkinningData data,
        AnimStreamHeaderBase header, AnimStreamSubHeader subHeader)
    {
        int frameCount = subHeader._uNumSamples;

        var (bitmapWords, numComponents, bitmapDataOffset, _) = ParseBitmapHeaderFromBuf(dataBuf, header);

        int streamSize = bitmapDataOffset + frameCount * numComponents * 2;
        dataBuf.SetSize(streamSize);

        int samplesSize = frameCount * numComponents * 2;
        var samplesBuf = dataBuf.SubBuf($"ScaleSamples[{frameCount}x{numComponents}]", bitmapDataOffset, samplesSize);

        var stream = new AnimSkinningStream
        {
            Manager = new AnimStreamManager(subHeader),
            IsAdditive = header.IsAdditive
        };

        ParseScaleRawSamples(samplesBuf, stream, header, frameCount, bitmapWords, numComponents, Anm.SCALE_MULTIPLIER);
        data.ScaleStreams.Add(stream);
    }

    private static (ushort[] bitmapWords, int numComponents, int bitmapDataOffset, sbyte[] shifts) ParseBitmapHeaderFromBuf(
        BufStack dataBuf, AnimStreamHeaderBase header)
    {
        if (!header.HasCustomBitmap)
        {
            sbyte defaultShift = (sbyte)header.ShiftAmount;
            return (new ushort[] { 0x01 }, 1, 0, new sbyte[] { defaultShift });
        }

        dataBuf.Seek(0);
        var numMasks = dataBuf.ReadU8();
        var numComponents = dataBuf.ReadU8();
        var bitmapDataOffset = dataBuf.ReadU16();

        var bitmapWords = new ushort[numMasks];
        for (int i = 0; i < numMasks; i++)
        {
            bitmapWords[i] = dataBuf.ReadU16();
        }

        var shifts = new sbyte[Math.Max((int)numComponents, 1)];
        if (numComponents <= 1)
        {
            shifts[0] = (sbyte)header.ShiftAmount;
        }
        else
        {
            dataBuf.Seek(4 + numMasks * 2);
            for (int i = 0; i < numComponents && i < shifts.Length; i++)
            {
                shifts[i] = dataBuf.ReadI8();
            }
        }

        return (bitmapWords, numComponents, bitmapDataOffset, shifts);
    }

    private static void ParseRotationRawSamples(BufStack samplesBuf, AnimSkinningStream stream,
        AnimStreamHeaderBase header, int frameCount, ushort[] bitmapWords, int numComponents)
    {
        int baseTargetIdx = header._uChannelOffset;

        IterateBitmapBits(bitmapWords, numComponents, (bitIndex, dataIndex) =>
        {
            int targetIdx = baseTargetIdx + bitIndex;
            var samples = new float[frameCount];

            for (int frame = 0; frame < frameCount; frame++)
            {
                int frameOffset = (frame * numComponents + dataIndex) * 2;
                samplesBuf.Seek(frameOffset);
                samples[frame] = samplesBuf.ReadI16();
            }

            stream.Samples[targetIdx] = samples;
        });
    }

    private static void ParseRotationAdditiveSamples(BufStack samplesBuf, AnimSkinningStream stream,
        AnimStreamHeaderBase header, int frameCount, ushort[] bitmapWords, int numComponents, sbyte[] shifts)
    {
        int baseTargetIdx = header._uChannelOffset;

        IterateBitmapBits(bitmapWords, numComponents, (bitIndex, dataIndex) =>
        {
            if (dataIndex >= shifts.Length) return;

            int targetIdx = baseTargetIdx + bitIndex;
            float coeff = ShiftToCoeff(shifts[dataIndex]);
            var samples = new float[frameCount];

            for (int frame = 0; frame < frameCount; frame++)
            {
                int frameOffset = frame * numComponents + dataIndex;
                samplesBuf.Seek(frameOffset);
                samples[frame] = samplesBuf.ReadI8() * coeff;
            }

            stream.Samples[targetIdx] = samples;
        });
    }

    private static void ParsePositionRawSamples(BufStack samplesBuf, AnimSkinningStream stream,
        AnimStreamHeaderBase header, int frameCount, ushort[] bitmapWords, int numComponents)
    {
        int baseTargetIdx = header._uChannelOffset;

        IterateBitmapBits(bitmapWords, numComponents, (bitIndex, dataIndex) =>
        {
            int targetIdx = baseTargetIdx + bitIndex;
            var samples = new float[frameCount];

            for (int frame = 0; frame < frameCount; frame++)
            {
                int frameOffset = (frame * numComponents + dataIndex) * 4;
                samplesBuf.Seek(frameOffset);
                samples[frame] = samplesBuf.ReadF32();
            }

            stream.Samples[targetIdx] = samples;
        });
    }

    private static void ParsePositionAdditiveSamples(BufStack samplesBuf, AnimSkinningStream stream,
        AnimStreamHeaderBase header, int frameCount, ushort[] bitmapWords, int numComponents, sbyte[] shifts)
    {
        int baseTargetIdx = header._uChannelOffset;

        IterateBitmapBits(bitmapWords, numComponents, (bitIndex, dataIndex) =>
        {
            if (dataIndex >= shifts.Length) return;

            int targetIdx = baseTargetIdx + bitIndex;
            float coeff = ShiftToCoeff(shifts[dataIndex]) / 256.0f;
            var samples = new float[frameCount];

            for (int frame = 0; frame < frameCount; frame++)
            {
                int frameOffset = (frame * numComponents + dataIndex) * 2;
                samplesBuf.Seek(frameOffset);
                samples[frame] = samplesBuf.ReadI16() * coeff;
            }

            stream.Samples[targetIdx] = samples;
        });
    }

    private static void ParseScaleRawSamples(BufStack samplesBuf, AnimSkinningStream stream,
        AnimStreamHeaderBase header, int frameCount, ushort[] bitmapWords, int numComponents, float multiplier)
    {
        int baseTargetIdx = header._uChannelOffset;

        IterateBitmapBits(bitmapWords, numComponents, (bitIndex, dataIndex) =>
        {
            int targetIdx = baseTargetIdx + bitIndex;
            var samples = new float[frameCount];

            for (int frame = 0; frame < frameCount; frame++)
            {
                int frameOffset = (frame * numComponents + dataIndex) * 2;
                samplesBuf.Seek(frameOffset);
                samples[frame] = samplesBuf.ReadU16() * multiplier;
            }

            stream.Samples[targetIdx] = samples;
        });
    }
}
