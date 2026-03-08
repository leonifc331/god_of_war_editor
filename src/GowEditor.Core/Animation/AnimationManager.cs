using GowEditor.Core.Resources;

namespace GowEditor.Core.Animation;

/// Manages animation state for all game object instances.
/// Provides batch update and global control functionality.
public class AnimationManager
{
    private readonly Dictionary<Guid, InstanceAnimationState> _instanceStates = new();
    // Per-material animation states: instanceId -> (materialIndex -> animationState)
    private readonly Dictionary<Guid, Dictionary<int, InstanceAnimationState>> _materialStates = new();

    // Global controls
    public float GlobalTimeScale { get; set; } = 1.0f;
    public bool IsGloballyPaused { get; private set; }

    /// Get animation state for an instance
    public InstanceAnimationState? GetState(Guid instanceId)
    {
        return _instanceStates.GetValueOrDefault(instanceId);
    }

    /// Get animation state for a specific material of an instance.
    /// Returns null if the material has no animation state.
    public InstanceAnimationState? GetMaterialState(Guid instanceId, int materialIndex)
    {
        if (_materialStates.TryGetValue(instanceId, out var matStates))
        {
            if (matStates.TryGetValue(materialIndex, out var state))
            {
                return state;
            }
        }
        return null;
    }

    /// Clear all instance states
    public void Clear()
    {
        foreach (var state in _instanceStates.Values)
        {
            state.Clear();
        }
        _instanceStates.Clear();

        // Also clear material states
        foreach (var matStates in _materialStates.Values)
        {
            foreach (var state in matStates.Values)
            {
                state.Clear();
            }
        }
        _materialStates.Clear();
    }

    /// Update all instance animations
    public void Update(float deltaTime)
    {
        if (IsGloballyPaused) return;

        float scaledDelta = deltaTime * GlobalTimeScale;

        // Reset skeleton update flags at start of frame
        // This prevents redundant skeleton updates when multiple meshes share a skeleton
        foreach (var state in _instanceStates.Values)
        {
            state.SkeletonUpdatedThisFrame = false;
        }

        // Update instance-level states
        foreach (var state in _instanceStates.Values)
        {
            state.Update(scaledDelta);
        }

        // Update per-material states
        foreach (var matStates in _materialStates.Values)
        {
            foreach (var state in matStates.Values)
            {
                state.Update(scaledDelta);
            }
        }
    }

    /// Initialize animation states for a collection of game objects.
    /// Object-level: skinning, visibility animations
    /// Material-level: UV, color animations (per material, shared across instances with same model)
    public void InitializeForInstances(
        IEnumerable<(Guid instanceId, GowGameObjectPrototype? obj, GowModel? model)> instances,
        Project project,
        bool autoPlay = true)
    {
        // Track processed models to share material animation states across instances
        // Key: model ID, Value: material states dictionary
        var processedModels = new Dictionary<Guid, Dictionary<int, InstanceAnimationState>>();

        foreach (var (instanceId, obj, model) in instances)
        {
            // Object-level animations (skinning, visibility)
            if (obj?.Animation.Value != null)
            {
                var state = new InstanceAnimationState(instanceId);
                state.Initialize([obj.Animation.Value], autoPlay);
                _instanceStates[instanceId] = state;
            }

            // Material-specific animations (UV, color)
            // Share animation states across instances that use the same model
            if (model != null)
            {
                if (!processedModels.TryGetValue(model.Id, out var matStates))
                {
                    // First time seeing this model - create material states
                    matStates = new Dictionary<int, InstanceAnimationState>();
                    for (int matIdx = 0; matIdx < model.Materials.Count; matIdx++)
                    {
                        var mat = model.Materials[matIdx];
                        if (mat?.Animations != null && mat.Animations.Count > 0)
                        {
                            var matState = new InstanceAnimationState(Guid.NewGuid());
                            // Material animations always auto-play in GOW, regardless of FlagAutoplay
                            matState.Initialize(mat.Animations, autoPlay, forceAutoPlay: true);
                            matStates[matIdx] = matState;
                        }
                    }
                    processedModels[model.Id] = matStates;
                }

                // Share the same material states for instances with the same model
                if (matStates.Count > 0)
                {
                    _materialStates[instanceId] = matStates;
                }
            }
        }
    }

}
