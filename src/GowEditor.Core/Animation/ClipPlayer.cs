using GowEditor.Serialization;

namespace GowEditor.Core.Animation;

/// Evaluates a single animation clip at a given time.
/// This is the core evaluation unit - InstanceAnimationState uses multiple ClipPlayers.
public class ClipPlayer
{
    private AnmFileHeader? _clip;
    private float _time;
    private float _timeScale = 1.0f;
    private bool _isPlaying;
    private bool _loop;
    // Evaluated results - cleared and populated each Evaluate() call
    public Dictionary<int, float> TextureUValues { get; } = new();
    public Dictionary<int, float> TextureVValues { get; } = new();
    public Dictionary<int, uint> TextureSheetIndices { get; } = new();

    // Material animation targets 9 channels (from GOW renMaterial::CreateAttachedClients):
    // 0-3: m_AmbientDiffuseSpecCoeff (X, Y, Z, W) - diffuse color multiplier
    // 4-7: m_EmissiveColor (R, G, B, A) - emissive/self-illumination
    // 8: m_fAlpha - material alpha/transparency
    public (float R, float G, float B, float A) MaterialColor { get; private set; } = (1f, 1f, 1f, 1f);
    public (float R, float G, float B, float A) EmissiveColor { get; private set; } = (0f, 0f, 0f, 0f);
    public float MaterialAlpha { get; private set; } = 1f;
    public bool HasMaterialColor { get; private set; }
    public bool HasEmissiveColor { get; private set; }
    public bool HasMaterialAlpha { get; private set; }

    // Skinning results - NaN means "not animated, keep idle value"
    // Raw values replace idle pose, Additive values add to idle pose
    public Dictionary<int, (float X, float Y, float Z, float W)> JointRotations { get; } = new();
    public Dictionary<int, (float X, float Y, float Z)> JointPositions { get; } = new();
    public Dictionary<int, (float X, float Y, float Z)> JointScales { get; } = new();

    // Track which joints have ONLY additive values (never touched by raw streams)
    // These need to be added to idle pose; joints touched by raw use values directly
    public HashSet<int> AdditiveRotationJoints { get; } = new();
    public HashSet<int> AdditivePositionJoints { get; } = new();
    public HashSet<int> AdditiveScaleJoints { get; } = new();

    // Track joints that were EVER set by raw streams (persists across frames until reset)
    // Once a raw stream touches a joint, it's no longer "additive-only"
    private HashSet<int> _rawRotationJoints = new();
    private HashSet<int> _rawPositionJoints = new();
    private HashSet<int> _rawScaleJoints = new();

    // Track last processed sample index per stream to avoid re-adding same delta
    // Key = stream hashcode, Value = (lastSampleIdx, lastProcessedJoints)
    private Dictionary<int, int> _lastRotationSampleIdx = new();
    private Dictionary<int, int> _lastPositionSampleIdx = new();
    private Dictionary<int, int> _lastScaleSampleIdx = new();

    public bool IsPlaying => _isPlaying;

    public void SetClip(AnmFileHeader clip, bool loop = true)
    {
        _clip = clip;
        _loop = loop;
        _time = 0f;
        _isPlaying = false;
        ClearResults();
    }

    public void Play() => _isPlaying = true;
    public void Pause() => _isPlaying = false;

    public void Stop()
    {
        _isPlaying = false;
        _time = 0f;
    }

    private void ClearResults()
    {
        TextureUValues.Clear();
        TextureVValues.Clear();
        TextureSheetIndices.Clear();
        MaterialColor = (1f, 1f, 1f, 1f);
        EmissiveColor = (0f, 0f, 0f, 0f);
        MaterialAlpha = 1f;
        HasMaterialColor = false;
        HasEmissiveColor = false;
        HasMaterialAlpha = false;
        JointRotations.Clear();
        JointPositions.Clear();
        JointScales.Clear();
        AdditiveRotationJoints.Clear();
        AdditivePositionJoints.Clear();
        AdditiveScaleJoints.Clear();
        // Also clear raw tracking - only persists during continuous playback
        _rawRotationJoints.Clear();
        _rawPositionJoints.Clear();
        _rawScaleJoints.Clear();
        // Clear sample index tracking
        _lastRotationSampleIdx.Clear();
        _lastPositionSampleIdx.Clear();
        _lastScaleSampleIdx.Clear();
    }

    /// Update time and evaluate if playing
    public void Update(float deltaTime)
    {
        if (!_isPlaying || _clip == null) return;

        _time += deltaTime * _timeScale;

        if (_time >= _clip.Duration)
        {
            if (_loop)
            {
                _time = _time % _clip.Duration;
                // Reset skinning values when looping - they need to restart fresh
                JointRotations.Clear();
                JointPositions.Clear();
                JointScales.Clear();
                // Also reset raw tracking so additive streams start fresh
                _rawRotationJoints.Clear();
                _rawPositionJoints.Clear();
                _rawScaleJoints.Clear();
                // Reset sample tracking
                _lastRotationSampleIdx.Clear();
                _lastPositionSampleIdx.Clear();
                _lastScaleSampleIdx.Clear();
            }
            else
            {
                _time = _clip.Duration;
                _isPlaying = false;
            }
        }

        Evaluate();
    }

    /// Evaluate clip at current time, populating result dictionaries
    public void Evaluate()
    {
        if (_clip == null) return;

        // Clear non-skinning results (UV, material, texture sheet)
        // Skinning values persist between frames - they accumulate properly
        // Only reset skinning when animation loops or is explicitly reset
        TextureUValues.Clear();
        TextureVValues.Clear();
        TextureSheetIndices.Clear();
        MaterialColor = (1f, 1f, 1f, 1f);
        EmissiveColor = (0f, 0f, 0f, 0f);
        MaterialAlpha = 1f;
        HasMaterialColor = false;
        HasEmissiveColor = false;
        HasMaterialAlpha = false;

        // Clear additive tracking each frame - it's recalculated based on active streams
        AdditiveRotationJoints.Clear();
        AdditivePositionJoints.Clear();
        AdditiveScaleJoints.Clear();

        foreach (var trackData in _clip.ParsedTracks)
        {
            switch (trackData.DataType._uID)
            {
                case Anm.DATATYPE_SKINNING:
                    EvaluateSkinning(trackData);
                    break;
                case Anm.DATATYPE_MATERIAL:
                    EvaluateMaterialColor(trackData);
                    break;
                case Anm.DATATYPE_TEXTURE_UV:
                    EvaluateTextureUV(trackData);
                    break;
                case Anm.DATATYPE_TEXTURE_SHEET:
                    EvaluateTextureSheet(trackData);
                    break;
            }
        }
    }

    private void EvaluateSkinning(AnimTrackData trackData)
    {
        if (trackData.SkinningData == null) return;

        var skinning = trackData.SkinningData;

        // Process rotation streams
        // Raw streams set absolute values with interpolation between samples
        // Additive streams add delta ONCE per sample transition
        for (int streamIdx = 0; streamIdx < skinning.RotationStreams.Count; streamIdx++)
        {
            var stream = skinning.RotationStreams[streamIdx];
            var sampleResult = CalculateStreamSampleIndexWithFraction(stream.Manager, _time, skinning.RotationFrameTime);
            if (sampleResult == null) continue;

            var (sampleIdx, fraction) = sampleResult.Value;

            // For additive streams, only add delta when sample index changes
            int streamKey = streamIdx;
            bool isNewSample = true;
            if (stream.IsAdditive)
            {
                if (_lastRotationSampleIdx.TryGetValue(streamKey, out int lastIdx))
                {
                    isNewSample = (sampleIdx != lastIdx);
                }
                _lastRotationSampleIdx[streamKey] = sampleIdx;
            }

            foreach (var (targetIdx, samples) in stream.Samples)
            {
                if (samples.Length == 0) continue;

                int jointIdx = targetIdx / 4;
                int component = targetIdx % 4;

                // Get existing rotation (or NaN if not set)
                if (!JointRotations.TryGetValue(jointIdx, out var rot))
                    rot = (float.NaN, float.NaN, float.NaN, float.NaN);

                float currentValue = component switch { 0 => rot.X, 1 => rot.Y, 2 => rot.Z, 3 => rot.W, _ => float.NaN };
                float newValue;

                if (stream.IsAdditive)
                {
                    // Additive: ADD delta ONLY when transitioning to a new sample
                    if (isNewSample)
                    {
                        float sampleValue = samples[Math.Min(sampleIdx, samples.Length - 1)];
                        float baseValue = float.IsNaN(currentValue) ? 0f : currentValue;
                        newValue = baseValue + sampleValue;
                    }
                    else
                    {
                        continue; // Same sample - don't re-add
                    }

                    if (!_rawRotationJoints.Contains(jointIdx))
                        AdditiveRotationJoints.Add(jointIdx);
                }
                else
                {
                    // Raw: REPLACE with interpolated value between samples
                    int idx0 = Math.Min(sampleIdx, samples.Length - 1);
                    int idx1 = Math.Min(idx0 + 1, samples.Length - 1);
                    newValue = samples[idx0] * (1f - fraction) + samples[idx1] * fraction;

                    _rawRotationJoints.Add(jointIdx);
                    AdditiveRotationJoints.Remove(jointIdx);
                }

                // Apply new value to correct component
                rot = component switch
                {
                    0 => (newValue, rot.Y, rot.Z, rot.W),
                    1 => (rot.X, newValue, rot.Z, rot.W),
                    2 => (rot.X, rot.Y, newValue, rot.W),
                    3 => (rot.X, rot.Y, rot.Z, newValue),
                    _ => rot
                };
                JointRotations[jointIdx] = rot;
            }
        }

        // Process position streams
        // Raw streams set absolute values with interpolation, additive streams add delta ONCE per sample transition
        for (int streamIdx = 0; streamIdx < skinning.PositionStreams.Count; streamIdx++)
        {
            var stream = skinning.PositionStreams[streamIdx];
            var sampleResult = CalculateStreamSampleIndexWithFraction(stream.Manager, _time, skinning.PositionFrameTime);
            if (sampleResult == null) continue;

            var (sampleIdx, fraction) = sampleResult.Value;

            // For additive streams, only add delta when sample index changes
            int streamKey = streamIdx;
            bool isNewSample = true;
            if (stream.IsAdditive)
            {
                if (_lastPositionSampleIdx.TryGetValue(streamKey, out int lastIdx))
                {
                    isNewSample = (sampleIdx != lastIdx);
                }
                _lastPositionSampleIdx[streamKey] = sampleIdx;
            }

            foreach (var (targetIdx, samples) in stream.Samples)
            {
                if (samples.Length == 0) continue;

                // Positions use 4 components (X, Y, Z, W) like rotations - W is usually 1
                int jointIdx = targetIdx / 4;
                int component = targetIdx % 4;

                // Skip W component (index 3) - we only store X, Y, Z
                if (component == 3) continue;

                // Get existing position (or NaN if not set)
                if (!JointPositions.TryGetValue(jointIdx, out var pos))
                    pos = (float.NaN, float.NaN, float.NaN);

                float currentValue = component switch { 0 => pos.X, 1 => pos.Y, 2 => pos.Z, _ => float.NaN };
                float newValue;

                if (stream.IsAdditive)
                {
                    // Additive: ADD delta ONLY when transitioning to a new sample
                    if (isNewSample)
                    {
                        float sampleValue = samples[Math.Min(sampleIdx, samples.Length - 1)];
                        float baseValue = float.IsNaN(currentValue) ? 0f : currentValue;
                        newValue = baseValue + sampleValue;
                    }
                    else
                    {
                        continue; // Same sample - don't re-add
                    }

                    if (!_rawPositionJoints.Contains(jointIdx))
                        AdditivePositionJoints.Add(jointIdx);
                }
                else
                {
                    // Raw: REPLACE with interpolated value between samples
                    int idx0 = Math.Min(sampleIdx, samples.Length - 1);
                    int idx1 = Math.Min(idx0 + 1, samples.Length - 1);
                    newValue = samples[idx0] * (1f - fraction) + samples[idx1] * fraction;

                    _rawPositionJoints.Add(jointIdx);
                    AdditivePositionJoints.Remove(jointIdx);
                }

                // Apply new value to correct component
                pos = component switch
                {
                    0 => (newValue, pos.Y, pos.Z),
                    1 => (pos.X, newValue, pos.Z),
                    2 => (pos.X, pos.Y, newValue),
                    _ => pos
                };
                JointPositions[jointIdx] = pos;
            }
        }

        // Process scale streams
        // Raw streams set absolute values with interpolation, additive streams add delta ONCE per sample transition
        for (int streamIdx = 0; streamIdx < skinning.ScaleStreams.Count; streamIdx++)
        {
            var stream = skinning.ScaleStreams[streamIdx];
            var sampleResult = CalculateStreamSampleIndexWithFraction(stream.Manager, _time, skinning.ScaleFrameTime);
            if (sampleResult == null) continue;

            var (sampleIdx, fraction) = sampleResult.Value;

            // For additive streams, only add delta when sample index changes
            int streamKey = streamIdx;
            bool isNewSample = true;
            if (stream.IsAdditive)
            {
                if (_lastScaleSampleIdx.TryGetValue(streamKey, out int lastIdx))
                {
                    isNewSample = (sampleIdx != lastIdx);
                }
                _lastScaleSampleIdx[streamKey] = sampleIdx;
            }

            foreach (var (targetIdx, samples) in stream.Samples)
            {
                if (samples.Length == 0) continue;

                // Scales use 4 components (X, Y, Z, W) like rotations - W is usually 1
                int jointIdx = targetIdx / 4;
                int component = targetIdx % 4;

                // Skip W component (index 3) - we only store X, Y, Z
                if (component == 3) continue;

                // Get existing scale (or NaN if not set)
                if (!JointScales.TryGetValue(jointIdx, out var scale))
                    scale = (float.NaN, float.NaN, float.NaN);

                float currentValue = component switch { 0 => scale.X, 1 => scale.Y, 2 => scale.Z, _ => float.NaN };
                float newValue;

                if (stream.IsAdditive)
                {
                    // Additive: ADD delta ONLY when transitioning to a new sample
                    if (isNewSample)
                    {
                        float sampleValue = samples[Math.Min(sampleIdx, samples.Length - 1)];
                        // If no existing value (NaN), treat as adding to 1 (default scale)
                        float baseValue = float.IsNaN(currentValue) ? 1f : currentValue;
                        newValue = baseValue + sampleValue;
                    }
                    else
                    {
                        continue; // Same sample - don't re-add
                    }

                    if (!_rawScaleJoints.Contains(jointIdx))
                        AdditiveScaleJoints.Add(jointIdx);
                }
                else
                {
                    // Raw: REPLACE with interpolated value between samples
                    int idx0 = Math.Min(sampleIdx, samples.Length - 1);
                    int idx1 = Math.Min(idx0 + 1, samples.Length - 1);
                    newValue = samples[idx0] * (1f - fraction) + samples[idx1] * fraction;

                    _rawScaleJoints.Add(jointIdx);
                    AdditiveScaleJoints.Remove(jointIdx);
                }

                // Apply new value to correct component
                scale = component switch
                {
                    0 => (newValue, scale.Y, scale.Z),
                    1 => (scale.X, newValue, scale.Z),
                    2 => (scale.X, scale.Y, newValue),
                    _ => scale
                };
                JointScales[jointIdx] = scale;
            }
        }
    }

    /// Calculate sample index AND interpolation fraction for smooth animation.
    /// Returns (sampleIdx, fraction) where fraction is 0.0-1.0 between samples.
    private (int sampleIdx, float fraction)? CalculateStreamSampleIndexWithFraction(AnimStreamManager manager, float time, float frameTime)
    {
        if (frameTime <= 0) return null;

        float animFrame = time / frameTime;

        // Stream is not active before its offset
        if (animFrame < manager.SampleOffset)
            return null;

        // Stream is not active after its duration + hold
        float streamEnd = manager.SampleOffset + manager.NumSamples + manager.EndSampleOff;
        if (animFrame >= streamEnd)
            return null;

        // Calculate sample position relative to stream start
        float streamSamplePos = animFrame - manager.SampleOffset;

        // Hold at last sample if past NumSamples but within EndSampleOff
        if (streamSamplePos >= manager.NumSamples)
            return ((int)manager.NumSamples - 1, 0f);

        int sampleIdx = (int)streamSamplePos;
        float fraction = streamSamplePos - sampleIdx;
        return (sampleIdx, fraction);
    }

    private void EvaluateTextureUV(AnimTrackData trackData)
    {
        // GOW uses _uResultID to specify target material stage:
        // - _uResultID >= 1 (without 0x80): stage index = _uResultID - 1, targets UV offset
        // - _uResultID & 0x80: stage index = _uResultID & 0x7f, targets different UV field
        //
        // From GOW renMaterial::CreateAttachedClients:
        //   if (_uResultID & 0x80) -> targets m_pStages[_uResultID & 0x7f]->offset_0x34
        //   else -> targets m_pStages[_uResultID - 1]->offset_0x14 (UV offset)

        byte resultId = trackData.DataType._uResultID;
        int stageIndex;

        if ((resultId & 0x80) != 0)
        {
            // 0x80 flag set: stage index is in lower 7 bits
            stageIndex = resultId & 0x7f;
        }
        else
        {
            // No 0x80 flag: stage index = resultId - 1
            // resultId of 1 = stage 0, resultId of 2 = stage 1, etc.
            stageIndex = resultId > 0 ? resultId - 1 : 0;
        }

        float frameTime = trackData.FrameTime;

        foreach (var stream in trackData.Streams)
        {
            // FloatSamples key is bitIndex within bitmask, actual channel = ChannelOffset + bitIndex
            // Channel 0 = U offset, Channel 1 = V offset
            int channelBase = stream.Descr.ChannelOffset;

            foreach (var (bitIndex, samples) in stream.FloatSamples)
            {
                if (samples.Length == 0) continue;

                float value = InterpolateFloatWithOffset(samples, frameTime, stream.Manager);

                int actualChannel = channelBase + bitIndex;
                if (actualChannel == 0)
                    TextureUValues[stageIndex] = value;
                else if (actualChannel == 1)
                    TextureVValues[stageIndex] = value;
                // Other channels (2+) might be UV rotation/scale - ignore for now
            }
        }
    }

    private void EvaluateTextureSheet(AnimTrackData trackData)
    {
        float frameTime = trackData.FrameTime;

        foreach (var stream in trackData.Streams)
        {
            // IntSamples key is bitIndex within bitmask, actual channel = ChannelOffset + bitIndex
            int channelBase = stream.Descr.ChannelOffset;

            foreach (var (bitIndex, samples) in stream.IntSamples)
            {
                if (samples.Length == 0) continue;

                uint value = GetNearestUintWithOffset(samples, frameTime, stream.Manager);
                int actualChannel = channelBase + bitIndex;
                TextureSheetIndices[actualChannel] = value;
            }
        }
    }

    private void EvaluateMaterialColor(AnimTrackData trackData)
    {
        // GOW material animation targets 9 channels (from renMaterial::CreateAttachedClients):
        // 0-3: m_AmbientDiffuseSpecCoeff (X, Y, Z, W) - diffuse color multiplier
        // 4-7: m_EmissiveColor (R, G, B, A) - emissive/self-illumination
        // 8: m_fAlpha - material alpha/transparency

        // Start with current values so non-animated channels keep their values
        float diffR = MaterialColor.R, diffG = MaterialColor.G, diffB = MaterialColor.B, diffA = MaterialColor.A;
        float emR = EmissiveColor.R, emG = EmissiveColor.G, emB = EmissiveColor.B, emA = EmissiveColor.A;
        float alpha = MaterialAlpha;

        float frameTime = trackData.FrameTime;
        bool hasDiffuse = false, hasEmissive = false, hasAlpha = false;

        foreach (var stream in trackData.Streams)
        {
            // FloatSamples key is bitIndex within bitmask, actual channel = ChannelOffset + bitIndex
            int channelBase = stream.Descr.ChannelOffset;

            foreach (var (bitIndex, samples) in stream.FloatSamples)
            {
                if (samples.Length == 0) continue;

                float value = InterpolateFloatWithOffset(samples, frameTime, stream.Manager);

                int actualChannel = channelBase + bitIndex;
                switch (actualChannel)
                {
                    // Channels 0-3: m_AmbientDiffuseSpecCoeff (diffuse color multiplier)
                    case 0: diffR = value; hasDiffuse = true; break;
                    case 1: diffG = value; hasDiffuse = true; break;
                    case 2: diffB = value; hasDiffuse = true; break;
                    case 3: diffA = value; hasDiffuse = true; break;
                    // Channels 4-7: m_EmissiveColor
                    case 4: emR = value; hasEmissive = true; break;
                    case 5: emG = value; hasEmissive = true; break;
                    case 6: emB = value; hasEmissive = true; break;
                    case 7: emA = value; hasEmissive = true; break;
                    // Channel 8: m_fAlpha
                    case 8: alpha = value; hasAlpha = true; break;
                }
            }
        }

        if (hasDiffuse)
        {
            MaterialColor = (diffR, diffG, diffB, diffA);
            HasMaterialColor = true;
        }
        if (hasEmissive)
        {
            EmissiveColor = (emR, emG, emB, emA);
            HasEmissiveColor = true;
        }
        if (hasAlpha)
        {
            MaterialAlpha = alpha;
            HasMaterialAlpha = true;
        }
    }

    /// Interpolate float samples for UV/material animations
    /// Matches JS Animation.js logic exactly:
    ///   let floatStep = newTime / trackSpec.FrameTime;
    ///   let step = Math.trunc(floatStep) % (Count - 1);
    ///   let nextStep = (step + 1) % Count;
    ///   let blendFactor = floatStep - Math.floor(floatStep);
    private float InterpolateFloatWithOffset(float[] samples, float frameTime, AnimStreamManager manager)
    {
        if (samples.Length == 0) return 0f;
        if (samples.Length == 1) return samples[0];
        if (frameTime <= 0) return samples[0];

        // JS: let floatStep = newTime / trackSpec.FrameTime;
        // Note: JS uses raw time, not accounting for manager.Offset for UV animations
        float floatStep = _time / frameTime;

        // JS: let step = Math.trunc(floatStep) % (data.Stream.Manager.Count - 1);
        // This wraps step within [0, Count-2], allowing seamless looping
        int count = samples.Length;
        int step;
        if (count > 1)
        {
            step = (int)floatStep % (count - 1);
            if (step < 0) step += (count - 1);  // Handle negative modulo
        }
        else
        {
            step = 0;
        }

        // JS: let nextStep = (step + 1) % data.Stream.Manager.Count;
        int nextStep = (step + 1) % count;

        // JS: let blendFactor2 = floatStep - Math.floor(floatStep);
        float blendFactor = floatStep - MathF.Floor(floatStep);

        // JS: stream[step] * blendFactor1 + stream[nextStep] * blendFactor2
        return samples[step] * (1 - blendFactor) + samples[nextStep] * blendFactor;
    }

    /// Get nearest uint sample for texture sheet animations
    /// Matches JS logic: step = Math.trunc(floatStep) % length
    private uint GetNearestUintWithOffset(uint[] samples, float frameTime, AnimStreamManager manager)
    {
        if (samples.Length == 0) return 0;
        if (samples.Length == 1) return samples[0];
        if (frameTime <= 0) return samples[0];

        // JS: var floatStep = newTime / trackSpec.FrameTime;
        // JS: var step = Math.trunc(floatStep) % trackTyped.length;
        float floatStep = _time / frameTime;
        int step = (int)floatStep % samples.Length;
        if (step < 0) step += samples.Length;  // Handle negative modulo

        return samples[step];
    }
}
