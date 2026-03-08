using System.Numerics;
using GowEditor.Core.Resources;

namespace GowEditor.Core.Animation;

/// Holds all animation state for a single game object instance.
/// Manages multiple ClipPlayers (one per active animation) and accumulates results.
public class InstanceAnimationState
{
    public Guid InstanceId { get; }

    // Active players - can have multiple (e.g., skinning + material + UV)
    private readonly List<ClipPlayer> _activePlayers = new();

    // Source animations for this instance
    private readonly List<GowAnimation> _animations = new();

    // Accumulated results from all players
    public Dictionary<int, float> TextureUValues { get; } = new();
    public Dictionary<int, float> TextureVValues { get; } = new();
    public Dictionary<int, uint> TextureSheetIndices { get; } = new();

    // Material animation results (see ClipPlayer for channel mapping)
    public (float R, float G, float B, float A) MaterialColor { get; private set; } = (1f, 1f, 1f, 1f);
    public (float R, float G, float B, float A) EmissiveColor { get; private set; } = (0f, 0f, 0f, 0f);
    public float MaterialAlpha { get; private set; } = 1f;
    public bool HasMaterialColor { get; private set; }
    public bool HasEmissiveColor { get; private set; }
    public bool HasMaterialAlpha { get; private set; }

    public Dictionary<int, (float X, float Y, float Z, float W)> JointRotations { get; } = new();
    public Dictionary<int, (float X, float Y, float Z)> JointPositions { get; } = new();
    public Dictionary<int, (float X, float Y, float Z)> JointScales { get; } = new();

    // Track which joints have additive values (deltas to add to idle pose)
    public HashSet<int> AdditiveRotationJoints { get; } = new();
    public HashSet<int> AdditivePositionJoints { get; } = new();
    public HashSet<int> AdditiveScaleJoints { get; } = new();

    // Playback state
    public bool IsPlaying { get; private set; }
    public float TimeScale { get; set; } = 1.0f;

    // Cached shader data - pre-allocated to avoid per-frame allocations
    private readonly Vector2[] _cachedUVOffsets = new Vector2[4];
    private Vector4 _cachedMaterialColor = Vector4.One;
    private bool _uvOffsetsDirty = true;
    private bool _materialColorDirty = true;

    // Frame-based skeleton update tracking (reset externally per frame)
    public bool SkeletonUpdatedThisFrame { get; set; }

    public InstanceAnimationState(Guid instanceId)
    {
        InstanceId = instanceId;
    }

    /// Initialize with animation references, optionally auto-playing flagged animations.
    public void Initialize(IEnumerable<GowAnimation?> animations,
        bool autoPlay = true, bool forceAutoPlay = false)
    {
        _animations.Clear();
        _activePlayers.Clear();

        foreach (var anim in animations)
        {
            if (anim == null) continue;
            _animations.Add(anim);

            // Check for autoplay: force mode always plays, normal mode checks FlagAutoplay
            bool shouldAutoPlay = autoPlay && (forceAutoPlay || anim.AnmData.FlagAutoplay);
            if (shouldAutoPlay)
            {
                // Play first clip of each autoplay animation
                foreach (var group in anim.AnmData.Groups)
                {
                    foreach (var clip in group.Clips)
                    {
                        var player = new ClipPlayer();
                        player.SetClip(clip, loop: clip.IsLooped);
                        player.Play();
                        _activePlayers.Add(player);
                        break; // Only first clip per group
                    }
                    break; // Only first group
                }
            }
        }

        IsPlaying = _activePlayers.Any(p => p.IsPlaying);
    }

    /// Play all autoplay-flagged animations
    public void PlayDefaults()
    {
        foreach (var anim in _animations)
        {
            if (anim.AnmData.FlagAutoplay)
            {
                foreach (var group in anim.AnmData.Groups)
                {
                    foreach (var clip in group.Clips)
                    {
                        var player = new ClipPlayer();
                        player.SetClip(clip, loop: clip.IsLooped);
                        player.Play();
                        _activePlayers.Add(player);
                        break;
                    }
                    break;
                }
            }
        }

        IsPlaying = _activePlayers.Any(p => p.IsPlaying);
    }

    /// Stop all animations
    public void StopAll()
    {
        foreach (var player in _activePlayers)
            player.Stop();

        IsPlaying = false;
    }

    /// Clear all animations and players
    public void Clear()
    {
        _activePlayers.Clear();
        ClearResults();
        IsPlaying = false;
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
    }

    /// Update all active players and accumulate results
    public void Update(float deltaTime)
    {
        deltaTime *= TimeScale;

        // Update all players
        foreach (var player in _activePlayers)
        {
            player.Update(deltaTime);
        }

        // Accumulate results from all players
        AccumulateResults();

        IsPlaying = _activePlayers.Any(p => p.IsPlaying);
    }

    private void AccumulateResults()
    {
        ClearResults();

        // Mark shader caches as dirty since results changed
        _uvOffsetsDirty = true;
        _materialColorDirty = true;

        foreach (var player in _activePlayers)
        {
            // UV values - later player overwrites (could blend in future)
            foreach (var (layer, u) in player.TextureUValues)
            {
                TextureUValues[layer] = u;
            }
            foreach (var (layer, v) in player.TextureVValues)
            {
                TextureVValues[layer] = v;
            }

            // Texture sheet indices
            foreach (var (idx, frame) in player.TextureSheetIndices)
                TextureSheetIndices[idx] = frame;

            // Material properties (last one wins for now)
            if (player.HasMaterialColor)
            {
                MaterialColor = player.MaterialColor;
                HasMaterialColor = true;
            }
            if (player.HasEmissiveColor)
            {
                EmissiveColor = player.EmissiveColor;
                HasEmissiveColor = true;
            }
            if (player.HasMaterialAlpha)
            {
                MaterialAlpha = player.MaterialAlpha;
                HasMaterialAlpha = true;
            }

            // Skinning - merge (NaN values don't overwrite)
            foreach (var (joint, rot) in player.JointRotations)
            {
                if (!JointRotations.ContainsKey(joint))
                {
                    JointRotations[joint] = rot;
                }
                else
                {
                    // Merge: only overwrite non-NaN components
                    var existing = JointRotations[joint];
                    JointRotations[joint] = (
                        float.IsNaN(rot.X) ? existing.X : rot.X,
                        float.IsNaN(rot.Y) ? existing.Y : rot.Y,
                        float.IsNaN(rot.Z) ? existing.Z : rot.Z,
                        float.IsNaN(rot.W) ? existing.W : rot.W
                    );
                }
            }

            foreach (var (joint, pos) in player.JointPositions)
            {
                if (!JointPositions.ContainsKey(joint))
                {
                    JointPositions[joint] = pos;
                }
                else
                {
                    var existing = JointPositions[joint];
                    JointPositions[joint] = (
                        float.IsNaN(pos.X) ? existing.X : pos.X,
                        float.IsNaN(pos.Y) ? existing.Y : pos.Y,
                        float.IsNaN(pos.Z) ? existing.Z : pos.Z
                    );
                }
            }

            foreach (var (joint, scale) in player.JointScales)
            {
                if (!JointScales.ContainsKey(joint))
                {
                    JointScales[joint] = scale;
                }
                else
                {
                    var existing = JointScales[joint];
                    JointScales[joint] = (
                        float.IsNaN(scale.X) ? existing.X : scale.X,
                        float.IsNaN(scale.Y) ? existing.Y : scale.Y,
                        float.IsNaN(scale.Z) ? existing.Z : scale.Z
                    );
                }
            }

            // Merge additive joint tracking from player
            foreach (var joint in player.AdditiveRotationJoints)
                AdditiveRotationJoints.Add(joint);
            foreach (var joint in player.AdditivePositionJoints)
                AdditivePositionJoints.Add(joint);
            foreach (var joint in player.AdditiveScaleJoints)
                AdditiveScaleJoints.Add(joint);
        }
    }

    /// Apply accumulated animation state to a skeleton
    public void ApplyToSkeleton(Skeleton skeleton)
    {
        // Reset skeleton to idle pose before applying animation
        // This ensures bones not in the current animation revert to bind pose
        skeleton.ResetToIdlePose();

        // Apply rotation overrides
        // Animation values are stored in RAW Q.14 format - divide by 16384 here at render time
        const float Q14_DIVISOR = 16384.0f;

        foreach (var (jointIndex, rot) in JointRotations)
        {
            if (jointIndex >= 0 && jointIndex < skeleton.Bones.Count)
            {
                var bone = skeleton.Bones[jointIndex];

                // Check if this joint has additive rotation (delta to add to idle)
                bool isAdditive = AdditiveRotationJoints.Contains(jointIndex);

                if (bone.IsQuaternion)
                {
                    var current = bone.LocalRotation;

                    if (isAdditive)
                    {
                        // Additive quaternion: add scaled delta to current quaternion components
                        // delta is in same Q.14 scale, so: result = current + delta/Q14_DIVISOR
                        var newRot = new Quaternion(
                            float.IsNaN(rot.X) ? current.X : current.X + rot.X / Q14_DIVISOR,
                            float.IsNaN(rot.Y) ? current.Y : current.Y + rot.Y / Q14_DIVISOR,
                            float.IsNaN(rot.Z) ? current.Z : current.Z + rot.Z / Q14_DIVISOR,
                            float.IsNaN(rot.W) ? current.W : current.W + rot.W / Q14_DIVISOR
                        );
                        bone.LocalRotation = Quaternion.Normalize(newRot);
                    }
                    else
                    {
                        // Raw quaternion: replace with absolute value
                        var newRot = new Quaternion(
                            float.IsNaN(rot.X) ? current.X : rot.X / Q14_DIVISOR,
                            float.IsNaN(rot.Y) ? current.Y : rot.Y / Q14_DIVISOR,
                            float.IsNaN(rot.Z) ? current.Z : rot.Z / Q14_DIVISOR,
                            float.IsNaN(rot.W) ? current.W : rot.W / Q14_DIVISOR
                        );
                        bone.LocalRotation = Quaternion.Normalize(newRot);
                    }
                }
                else
                {
                    // Euler angles: value / 16384 * 360 = degrees
                    // If component is NaN (not animated), keep current bone rotation
                    bool hasAnyAnimation = !float.IsNaN(rot.X) || !float.IsNaN(rot.Y) || !float.IsNaN(rot.Z);
                    if (!hasAnyAnimation)
                    {
                        // No animation for this joint - keep current rotation
                        continue;
                    }

                    // Scale factor: raw Q.14 → degrees
                    const float EULER_SCALE = 360.0f / Q14_DIVISOR;

                    // For non-animated components, we need to extract Euler from current quaternion
                    var currentEuler = QuaternionToEuler(bone.LocalRotation);

                    if (isAdditive)
                    {
                        // Additive Euler: add delta (in degrees) to current
                        float eulerX = float.IsNaN(rot.X) ? currentEuler.X : currentEuler.X + rot.X * EULER_SCALE;
                        float eulerY = float.IsNaN(rot.Y) ? currentEuler.Y : currentEuler.Y + rot.Y * EULER_SCALE;
                        float eulerZ = float.IsNaN(rot.Z) ? currentEuler.Z : currentEuler.Z + rot.Z * EULER_SCALE;

                        float radX = eulerX * MathF.PI / 180.0f;
                        float radY = eulerY * MathF.PI / 180.0f;
                        float radZ = eulerZ * MathF.PI / 180.0f;

                        // Use ZYX order for bone rotations
                        bone.LocalRotation = CreateFromEulerZYX(radX, radY, radZ);
                    }
                    else
                    {
                        // Raw Euler: replace with absolute value
                        float eulerX = float.IsNaN(rot.X) ? currentEuler.X : rot.X * EULER_SCALE;
                        float eulerY = float.IsNaN(rot.Y) ? currentEuler.Y : rot.Y * EULER_SCALE;
                        float eulerZ = float.IsNaN(rot.Z) ? currentEuler.Z : rot.Z * EULER_SCALE;

                        float radX = eulerX * MathF.PI / 180.0f;
                        float radY = eulerY * MathF.PI / 180.0f;
                        float radZ = eulerZ * MathF.PI / 180.0f;

                        // Use ZYX order for bone rotations
                        bone.LocalRotation = CreateFromEulerZYX(radX, radY, radZ);
                    }
                }
            }
        }

        // Apply position overrides
        foreach (var (jointIndex, pos) in JointPositions)
        {
            if (jointIndex >= 0 && jointIndex < skeleton.Bones.Count)
            {
                var current = skeleton.Bones[jointIndex].LocalPosition;

                // Check if this joint has additive position (delta to add to idle)
                bool isAdditive = AdditivePositionJoints.Contains(jointIndex);

                if (isAdditive)
                {
                    // Additive: ADD delta to current/idle position
                    skeleton.Bones[jointIndex].LocalPosition = new Vector3(
                        float.IsNaN(pos.X) ? current.X : current.X + pos.X,
                        float.IsNaN(pos.Y) ? current.Y : current.Y + pos.Y,
                        float.IsNaN(pos.Z) ? current.Z : current.Z + pos.Z
                    );
                }
                else
                {
                    // Raw: REPLACE position with absolute value
                    skeleton.Bones[jointIndex].LocalPosition = new Vector3(
                        float.IsNaN(pos.X) ? current.X : pos.X,
                        float.IsNaN(pos.Y) ? current.Y : pos.Y,
                        float.IsNaN(pos.Z) ? current.Z : pos.Z
                    );
                }
            }
        }

        // Apply scale overrides
        foreach (var (jointIndex, scale) in JointScales)
        {
            if (jointIndex >= 0 && jointIndex < skeleton.Bones.Count)
            {
                var current = skeleton.Bones[jointIndex].LocalScale;

                // Check if this joint has additive scale (delta to add to idle)
                bool isAdditive = AdditiveScaleJoints.Contains(jointIndex);

                if (isAdditive)
                {
                    // Additive: ADD delta to current/idle scale
                    skeleton.Bones[jointIndex].LocalScale = new Vector3(
                        float.IsNaN(scale.X) ? current.X : current.X + scale.X,
                        float.IsNaN(scale.Y) ? current.Y : current.Y + scale.Y,
                        float.IsNaN(scale.Z) ? current.Z : current.Z + scale.Z
                    );
                }
                else
                {
                    // Raw: REPLACE scale with absolute value
                    skeleton.Bones[jointIndex].LocalScale = new Vector3(
                        float.IsNaN(scale.X) ? current.X : scale.X,
                        float.IsNaN(scale.Y) ? current.Y : scale.Y,
                        float.IsNaN(scale.Z) ? current.Z : scale.Z
                    );
                }
            }
        }

        // Recalculate world matrices
        skeleton.UpdateAnimatedPose();
    }

    /// Get UV offsets array for shader uniform.
    /// Returns a cached array - do not modify the returned array.
    public Vector2[] GetUVOffsetsForShader(int layerCount = 4)
    {
        if (_uvOffsetsDirty)
        {
            for (int i = 0; i < 4; i++)
            {
                float u = TextureUValues.GetValueOrDefault(i, 0f);
                float v = TextureVValues.GetValueOrDefault(i, 0f);
                _cachedUVOffsets[i] = new Vector2(u, v);
            }
            _uvOffsetsDirty = false;
        }
        return _cachedUVOffsets;
    }

    /// Get material color for shader uniform.
    /// Returns a cached value that's updated when animation changes.
    public Vector4 GetMaterialColorForShader()
    {
        if (_materialColorDirty)
        {
            _cachedMaterialColor = new Vector4(MaterialColor.R, MaterialColor.G, MaterialColor.B, MaterialColor.A);
            _materialColorDirty = false;
        }
        return _cachedMaterialColor;
    }


    /// Convert quaternion to Euler angles (in degrees)
    /// Uses the same convention as Go's utils.QuatToEuler
    private static Vector3 QuaternionToEuler(Quaternion q)
    {
        // Normalize the quaternion
        q = Quaternion.Normalize(q);

        // Direct port of Go's utils.QuatToEuler
        // Roll (X-axis rotation)
        float sinr_cosp = 2.0f * (q.W * q.X + q.Y * q.Z);
        float cosr_cosp = 1.0f - 2.0f * (q.X * q.X + q.Y * q.Y);
        float roll = MathF.Atan2(sinr_cosp, cosr_cosp);

        // Pitch (Y-axis rotation)
        float sinp = 2.0f * (q.W * q.Y - q.Z * q.X);
        float pitch;
        if (MathF.Abs(sinp) >= 1.0f)
            pitch = MathF.CopySign(MathF.PI / 2.0f, sinp); // Gimbal lock
        else
            pitch = MathF.Asin(sinp);

        // Yaw (Z-axis rotation)
        float siny_cosp = 2.0f * (q.W * q.Z + q.X * q.Y);
        float cosy_cosp = 1.0f - 2.0f * (q.Y * q.Y + q.Z * q.Z);
        float yaw = MathF.Atan2(siny_cosp, cosy_cosp);

        // Convert to degrees
        return new Vector3(
            roll * 180.0f / MathF.PI,
            pitch * 180.0f / MathF.PI,
            yaw * 180.0f / MathF.PI
        );
    }

    /// Create quaternion from Euler angles using ZYX order for bone rotations.
    private static Quaternion CreateFromEulerZYX(float radX, float radY, float radZ)
    {
        var qZ = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, radZ);
        var qY = Quaternion.CreateFromAxisAngle(Vector3.UnitY, radY);
        var qX = Quaternion.CreateFromAxisAngle(Vector3.UnitX, radX);
        return qZ * qY * qX;
    }
}
