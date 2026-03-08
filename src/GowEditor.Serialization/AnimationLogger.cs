using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GowEditor.Serialization;

/// Logs animation data to files for debugging. Called from GowAnimation when ParseLog is enabled.
public static class AnimationLogger
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static void LogAnimation(string outputDir, Anm anm)
    {
        try
        {
            var dir = Path.Combine(outputDir, "animation");
            Directory.CreateDirectory(dir);

            var headerPath = Path.Combine(dir, "header.json");
            var header = new AnimHeaderLog
            {
                Magic = $"0x{anm.Magic:X8}",
                Flags = $"0x{anm.Flags:X8}",
                FlagAutoplay = anm.FlagAutoplay,
                FlagIsExternal = anm.FlagIsExternal,
                FlagJointRotation = anm.FlagJointRotation,
                FlagJointPosition = anm.FlagJointPosition,
                FlagJointScale = anm.FlagJointScale,
                FileSize = anm.FileSize,
                ClipsCount = anm.ClipsCount,
                DataTypes = anm.DataTypes.Select(dt => new DataTypeLog
                {
                    TypeId = dt._uID,
                    TypeName = dt.TypeName,
                    Param1 = dt._uResultID,
                    Param1Hex = $"0x{dt._uResultID:X2}",
                    TrackSpecsCount = dt._uNumStreamSets,
                    TrackSpecsStartIndex = dt.TrackSpecsStartIndex
                }).ToArray(),
                GroupsCount = anm.Groups.Length
            };
            File.WriteAllText(headerPath, JsonSerializer.Serialize(header, JsonOptions));

            foreach (var group in anm.Groups)
            {
                var groupDir = Path.Combine(dir, $"group_{group._uID}_{SanitizeName(group._cName)}");
                Directory.CreateDirectory(groupDir);

                var groupInfo = new GroupLog
                {
                    Index = group._uID,
                    Name = group._cName,
                    Flags = $"0x{group._uFlags:X8}",
                    IsExternal = group.IsExternal,
                    BaseFileIndex = group._uBaseFileIndex,
                    NumStreamSets = group._uNumStreamSets,
                    ClipsCount = group.Clips.Length
                };
                File.WriteAllText(Path.Combine(groupDir, "group.json"), JsonSerializer.Serialize(groupInfo, JsonOptions));

                foreach (var clip in group.Clips)
                {
                    var clipName = string.IsNullOrEmpty(clip._cName) ? $"clip_{clip._uNumScripts}" : SanitizeName(clip._cName);
                    var clipPath = Path.Combine(groupDir, $"{clipName}.json");

                    var clipLog = new ClipLog
                    {
                        NumScripts = clip._uNumScripts,
                        Name = clip._cName,
                        Flags = $"0x{clip._uFlags:X8}",
                        Duration = clip.Duration,
                        TimeScale = clip._fTimeScale,
                        IsLooped = clip.IsLooped,
                        IsAdditive = clip.IsAdditive,
                        HasRotation = clip.HasRotation,
                        HasPosition = clip.HasPosition,
                        HasScale = clip.HasScale,
                        NumStreamSets = clip._uNumStreamSets,
                        TrackSpecs = clip.TrackSpecs.Select((ts, i) => new TrackSpecLog
                        {
                            Index = i,
                            NumStreamHeaders = ts._uNumStreamHeaders,
                            StreamHeaderOffset = $"0x{ts._sStreamHeaderOffset:X}",
                            SampleFreq = ts._fSampleFreq,
                            AnimatorID = ts._uAnimatorID,
                            SetID = ts._uSetID,
                            NumDeltaStreamHeaders = ts._uNumDeltaStreamHeaders,
                            DataSampleByteSize = ts._uDataSampleByteSize
                        }).ToArray(),
                        ParsedTracks = clip.ParsedTracks.Select(LogTrackData).ToArray()
                    };

                    File.WriteAllText(clipPath, JsonSerializer.Serialize(clipLog, JsonOptions));
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[AnimationLogger] Error logging to {outputDir}: {ex.Message}");
        }
    }

    private static TrackDataLog LogTrackData(AnimTrackData trackData)
    {
        var log = new TrackDataLog
        {
            TypeId = trackData.DataType._uID,
            TypeName = trackData.DataType.TypeName,
            Param1 = trackData.DataType._uResultID,
            Param1Hex = $"0x{trackData.DataType._uResultID:X2}",
            StreamsCount = trackData.Streams.Count,
            Streams = trackData.Streams.Select(LogStream).ToArray()
        };

        if (trackData.SkinningData != null)
        {
            log.SkinningData = LogSkinningData(trackData.SkinningData);
        }

        return log;
    }

    private static SkinningDataLog LogSkinningData(AnimSkinningData skinning)
    {
        return new SkinningDataLog
        {
            RotationStreams = skinning.RotationStreams.Select(LogSkinningStream).ToArray(),
            PositionStreams = skinning.PositionStreams.Select(LogSkinningStream).ToArray(),
            ScaleStreams = skinning.ScaleStreams.Select(LogSkinningStream).ToArray(),
            RotationFrameTime = skinning.RotationFrameTime,
            PositionFrameTime = skinning.PositionFrameTime,
            ScaleFrameTime = skinning.ScaleFrameTime
        };
    }

    private static SkinningStreamLog LogSkinningStream(AnimSkinningStream stream)
    {
        return new SkinningStreamLog
        {
            IsAdditive = stream.IsAdditive,
            Manager = new StreamManagerLog
            {
                NumSamples = stream.Manager.NumSamples,
                SampleOffset = stream.Manager.SampleOffset,
                EndSampleOff = stream.Manager.EndSampleOff,
                DataOff = stream.Manager.DataOff
            },
            Channels = stream.Samples.ToDictionary(
                kv => kv.Key.ToString(),
                kv => new SamplesLog
                {
                    Count = kv.Value.Length,
                    First10 = kv.Value.Take(10).ToArray(),
                    Last5 = kv.Value.Length > 5 ? kv.Value.Skip(kv.Value.Length - 5).ToArray() : Array.Empty<float>(),
                    Min = kv.Value.Length > 0 ? kv.Value.Min() : 0,
                    Max = kv.Value.Length > 0 ? kv.Value.Max() : 0
                }
            )
        };
    }

    private static StreamLog LogStream(AnimStream stream)
    {
        return new StreamLog
        {
            Descriptor = new StreamDescrLog
            {
                ChannelOffset = stream.Descr.ChannelOffset,
                Flags = $"0x{stream.Descr.Flags:X2}",
                IsAdditive = stream.Descr.IsAdditive,
                HasCustomBitmap = stream.Descr.HasCustomBitmap,
                ShiftAmount = stream.Descr.ShiftAmount,
                DataSegment = stream.Descr.DataSegment
            },
            Manager = new StreamManagerLog
            {
                NumSamples = stream.Manager.NumSamples,
                SampleOffset = stream.Manager.SampleOffset,
                EndSampleOff = stream.Manager.EndSampleOff,
                DataOff = stream.Manager.DataOff
            },
            FloatSamples = stream.FloatSamples.ToDictionary(
                kv => kv.Key.ToString(),
                kv => new SamplesLog
                {
                    Count = kv.Value.Length,
                    First10 = kv.Value.Take(10).ToArray(),
                    Last5 = kv.Value.Length > 5 ? kv.Value.Skip(kv.Value.Length - 5).ToArray() : Array.Empty<float>(),
                    Min = kv.Value.Length > 0 ? kv.Value.Min() : 0,
                    Max = kv.Value.Length > 0 ? kv.Value.Max() : 0
                }
            ),
            IntSamples = stream.IntSamples.ToDictionary(
                kv => kv.Key.ToString(),
                kv => new IntSamplesLog
                {
                    Count = kv.Value.Length,
                    First10 = kv.Value.Take(10).ToArray(),
                    Min = kv.Value.Length > 0 ? kv.Value.Min() : 0,
                    Max = kv.Value.Length > 0 ? kv.Value.Max() : 0
                }
            )
        };
    }

    private static string SanitizeName(string name)
    {
        if (string.IsNullOrEmpty(name)) return "unnamed";
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            sb.Append(invalid.Contains(c) ? '_' : c);
        }
        return sb.ToString();
    }

    #region Log Data Classes

    public class AnimHeaderLog
    {
        public string Magic { get; set; } = "";
        public string Flags { get; set; } = "";
        public bool FlagAutoplay { get; set; }
        public bool FlagIsExternal { get; set; }
        public bool FlagJointRotation { get; set; }
        public bool FlagJointPosition { get; set; }
        public bool FlagJointScale { get; set; }
        public uint FileSize { get; set; }
        public uint ClipsCount { get; set; }
        public DataTypeLog[] DataTypes { get; set; } = Array.Empty<DataTypeLog>();
        public int GroupsCount { get; set; }
    }

    public class DataTypeLog
    {
        public ushort TypeId { get; set; }
        public string TypeName { get; set; } = "";
        public byte Param1 { get; set; }
        public string Param1Hex { get; set; } = "";
        public byte TrackSpecsCount { get; set; }
        public int TrackSpecsStartIndex { get; set; }
    }

    public class GroupLog
    {
        public uint Index { get; set; }
        public string Name { get; set; } = "";
        public string Flags { get; set; } = "";
        public bool IsExternal { get; set; }
        public uint BaseFileIndex { get; set; }
        public uint NumStreamSets { get; set; }
        public int ClipsCount { get; set; }
    }

    public class ClipLog
    {
        public uint NumScripts { get; set; }
        public string Name { get; set; } = "";
        public string Flags { get; set; } = "";
        public float Duration { get; set; }
        public float TimeScale { get; set; }
        public bool IsLooped { get; set; }
        public bool IsAdditive { get; set; }
        public bool HasRotation { get; set; }
        public bool HasPosition { get; set; }
        public bool HasScale { get; set; }
        public uint NumStreamSets { get; set; }
        public TrackSpecLog[] TrackSpecs { get; set; } = Array.Empty<TrackSpecLog>();
        public TrackDataLog[] ParsedTracks { get; set; } = Array.Empty<TrackDataLog>();
    }

    public class TrackSpecLog
    {
        public int Index { get; set; }
        public ushort NumStreamHeaders { get; set; }
        public string StreamHeaderOffset { get; set; } = "";
        public float SampleFreq { get; set; }
        public byte AnimatorID { get; set; }
        public byte SetID { get; set; }
        public ushort NumDeltaStreamHeaders { get; set; }
        public ushort DataSampleByteSize { get; set; }
    }

    public class TrackDataLog
    {
        public ushort TypeId { get; set; }
        public string TypeName { get; set; } = "";
        public byte Param1 { get; set; }
        public string Param1Hex { get; set; } = "";
        public int StreamsCount { get; set; }
        public StreamLog[] Streams { get; set; } = Array.Empty<StreamLog>();
        public SkinningDataLog? SkinningData { get; set; }
    }

    public class StreamLog
    {
        public StreamDescrLog Descriptor { get; set; } = new();
        public StreamManagerLog Manager { get; set; } = new();
        public Dictionary<string, SamplesLog> FloatSamples { get; set; } = new();
        public Dictionary<string, IntSamplesLog> IntSamples { get; set; } = new();
    }

    public class StreamDescrLog
    {
        public ushort ChannelOffset { get; set; }
        public string Flags { get; set; } = "";
        public bool IsAdditive { get; set; }
        public bool HasCustomBitmap { get; set; }
        public int ShiftAmount { get; set; }
        public byte DataSegment { get; set; }
    }

    public class StreamManagerLog
    {
        public ushort NumSamples { get; set; }
        public ushort SampleOffset { get; set; }
        public ushort EndSampleOff { get; set; }
        public ushort DataOff { get; set; }
    }

    public class SamplesLog
    {
        public int Count { get; set; }
        public float[] First10 { get; set; } = Array.Empty<float>();
        public float[] Last5 { get; set; } = Array.Empty<float>();
        public float Min { get; set; }
        public float Max { get; set; }
    }

    public class IntSamplesLog
    {
        public int Count { get; set; }
        public uint[] First10 { get; set; } = Array.Empty<uint>();
        public uint Min { get; set; }
        public uint Max { get; set; }
    }

    public class SkinningDataLog
    {
        public SkinningStreamLog[] RotationStreams { get; set; } = Array.Empty<SkinningStreamLog>();
        public SkinningStreamLog[] PositionStreams { get; set; } = Array.Empty<SkinningStreamLog>();
        public SkinningStreamLog[] ScaleStreams { get; set; } = Array.Empty<SkinningStreamLog>();
        public float RotationFrameTime { get; set; }
        public float PositionFrameTime { get; set; }
        public float ScaleFrameTime { get; set; }
    }

    public class SkinningStreamLog
    {
        public bool IsAdditive { get; set; }
        public StreamManagerLog Manager { get; set; } = new();
        public Dictionary<string, SamplesLog> Channels { get; set; } = new();
    }

    #endregion
}
