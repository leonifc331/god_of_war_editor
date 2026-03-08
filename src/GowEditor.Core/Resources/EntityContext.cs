namespace GowEditor.Core.Resources;

/// Per-WAD entity tracking context. Stores entity ID mappings, references, and script variables.
/// This is shared across all entities in a WAD to enable cross-referencing.
public class EntityContext
{
    /// Maps entity unique ID to entity name for display and reference resolution.
    public Dictionary<ushort, string> EntityIdNameMap { get; } = new();

    /// Maps entity unique ID to list of entity IDs that reference it (via target arrays).
    /// Used to understand entity dependencies and trigger chains.
    public Dictionary<ushort, List<ushort>> EntityReferences { get; } = new();

    /// Tracks all used entity IDs for unique ID allocation.
    private readonly HashSet<ushort> _usedIds = new();

    /// Level-scoped script variables from LEVEL_DATA entities.
    /// Key is variable index, value is variable definition.
    /// Reset when level changes.
    public Dictionary<ushort, ScriptVariable> LevelData { get; } = new();

    /// Global-scoped script variables from GLOBAL_DATA entities.
    /// Key is variable index, value is variable definition.
    /// Persists across level loads (save game data).
    public Dictionary<ushort, ScriptVariable> GlobalData { get; } = new();

    /// All parsed entities in this WAD context.
    public List<GowEntityData> Entities { get; } = new();

    /// Register an entity in this context.
    public void RegisterEntity(GowEntityData entity)
    {
        Entities.Add(entity);
        _usedIds.Add(entity.UniqueId);

        if (!EntityIdNameMap.ContainsKey(entity.UniqueId))
        {
            EntityIdNameMap[entity.UniqueId] = entity.Name;

            // Track references for each target
            foreach (var targetId in entity.TargetEntityIds)
            {
                if (!EntityReferences.TryGetValue(targetId, out var refs))
                {
                    refs = new List<ushort>();
                    EntityReferences[targetId] = refs;
                }
                refs.Add(entity.UniqueId);
            }
        }

        // Register variables from DATA entities (VolumeID is base variable index for DATA types)
        switch (entity.Type)
        {
            case EntityType.LevelData:
                foreach (var (index, variable) in entity.Variables.Select((v, i) => ((ushort)(entity.VolumeID + i), v)))
                {
                    LevelData[index] = variable;
                }
                break;
            case EntityType.GlobalData:
                foreach (var (index, variable) in entity.Variables.Select((v, i) => ((ushort)(entity.VolumeID + i), v)))
                {
                    GlobalData[index] = variable;
                }
                break;
        }
    }

    /// Get entities that reference the given entity ID.
    public IReadOnlyList<ushort> GetReferencingEntities(ushort entityId)
    {
        return EntityReferences.TryGetValue(entityId, out var refs) ? refs : Array.Empty<ushort>();
    }

    /// Allocate a new unique entity ID.
    public ushort AllocateUniqueId()
    {
        ushort id = 1;
        while (_usedIds.Contains(id) && id < ushort.MaxValue)
            id++;
        _usedIds.Add(id);
        return id;
    }

    /// Unregister an entity from this context.
    public void UnregisterEntity(GowEntityData entity)
    {
        Entities.Remove(entity);
        EntityIdNameMap.Remove(entity.UniqueId);
        _usedIds.Remove(entity.UniqueId);

        // Clean up reverse references
        foreach (var targetId in entity.TargetEntityIds)
        {
            if (EntityReferences.TryGetValue(targetId, out var refs))
                refs.Remove(entity.UniqueId);
        }

        // Also remove any references TO this entity from the references map
        EntityReferences.Remove(entity.UniqueId);
    }

    /// Update entity references when targets change.
    public void UpdateEntityReferences(GowEntityData entity, ushort[] oldTargets)
    {
        // Remove old references
        foreach (var targetId in oldTargets)
        {
            if (EntityReferences.TryGetValue(targetId, out var refs))
                refs.Remove(entity.UniqueId);
        }

        // Add new references
        foreach (var targetId in entity.TargetEntityIds)
        {
            if (!EntityReferences.TryGetValue(targetId, out var refs))
            {
                refs = new List<ushort>();
                EntityReferences[targetId] = refs;
            }
            if (!refs.Contains(entity.UniqueId))
                refs.Add(entity.UniqueId);
        }
    }
}

/// Script variable definition from GLOBAL_DATA or LEVEL_DATA entities.
public class ScriptVariable
{
    public ScriptVariableType Type { get; set; }
    public string Name { get; set; } = "";
}

/// Script variable types as defined in sliCode.
public enum ScriptVariableType : byte
{
    Float = 0,
    Int = 1,
    Bool = 2,
    String = 3
}

/// Entity type IDs (0-15).
public enum EntityType : ushort
{
    EntrySensor = 0,
    ExitSensor = 1,
    CreationSensor = 2,
    DestructionSensor = 3,
    EventSensor = 4,
    Animator = 5,
    Unknown6 = 6,
    VisController = 7,
    EventTransmitter = 8,
    Start = 9,
    SpawnEnemy = 10,
    Creator = 11,
    GlobalData = 12,
    LevelData = 13,
    Marker = 14,
    SoundController = 15
}
