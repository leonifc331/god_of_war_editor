namespace GowEditor.Core.Resources;

/// Handler value type for script evaluation.
public enum HandlerValueType
{
    Float,
    Int,
    Bool,
    String,
    Any
}

/// Defines a single handler slot for an entity type.
public record HandlerDefinition
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public HandlerValueType ValueType { get; init; }
    public object? DefaultValue { get; init; }
    public bool IsBaseHandler { get; init; }
}

/// Policy value description for entity types.
public record PolicyValue(int Value, string Description);

/// Defines an entity type with its handlers and field overrides.
public class EntityTypeDefinition
{
    public EntityType Type { get; init; }
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public int RuntimeSize { get; init; }

    /// Description for the Policy field for this type.
    public string? PolicyDescription { get; init; }

    /// Known policy values and their meanings for this type.
    public PolicyValue[] PolicyValues { get; init; } = Array.Empty<PolicyValue>();

    /// All handlers for this entity type, in order.
    public HandlerDefinition[] Handlers { get; init; } = Array.Empty<HandlerDefinition>();
}

/// Static registry of all entity type definitions.
public static class EntityTypeRegistry
{
    // Base handlers shared by sensor types (indices match WAD handler IDs)
    private static readonly HandlerDefinition[] BaseHandlers = new[]
    {
        new HandlerDefinition { Id = 0, Name = "m_Enabled", Description = "Is this entity active and responding to events", ValueType = HandlerValueType.Bool, DefaultValue = true, IsBaseHandler = true },
        new HandlerDefinition { Id = 1, Name = "m_RefractoryPeriod", Description = "Minimum time between triggers (seconds)", ValueType = HandlerValueType.Float, DefaultValue = 0.0f, IsBaseHandler = true },
        new HandlerDefinition { Id = 2, Name = "m_ResponseDelay", Description = "Delay before executing handler (seconds)", ValueType = HandlerValueType.Float, DefaultValue = 0.0f, IsBaseHandler = true },
        new HandlerDefinition { Id = 3, Name = "m_DelayedEnable", Description = "Time before entity becomes enabled", ValueType = HandlerValueType.Bool, DefaultValue = true, IsBaseHandler = true },
        new HandlerDefinition { Id = 4, Name = "m_Execute", Description = "Main script to execute when triggered", ValueType = HandlerValueType.Any, DefaultValue = null, IsBaseHandler = true },
        new HandlerDefinition { Id = 5, Name = "m_DebugString", Description = "Debug output string", ValueType = HandlerValueType.String, DefaultValue = null, IsBaseHandler = true },
        new HandlerDefinition { Id = 6, Name = "m_MarkerID", Description = "Associated marker entity ID", ValueType = HandlerValueType.Int, DefaultValue = 0, IsBaseHandler = true },
    };

    // Helper to create type-specific handlers followed by base handlers
    private static HandlerDefinition[] WithBaseHandlers(params HandlerDefinition[] typeSpecific)
    {
        var baseOffset = typeSpecific.Length;
        return typeSpecific.Concat(BaseHandlers.Select(h => h with { Id = baseOffset + h.Id })).ToArray();
    }

    public static readonly Dictionary<EntityType, EntityTypeDefinition> Definitions = new()
    {
        [EntityType.EntrySensor] = new EntityTypeDefinition
        {
            Type = EntityType.EntrySensor,
            Name = "Entry Sensor",
            Description = "Triggers when player/object enters the collision volume",
            RuntimeSize = 0xB0,
            PolicyDescription = "Not used for this type",
            Handlers = BaseHandlers
        },

        [EntityType.ExitSensor] = new EntityTypeDefinition
        {
            Type = EntityType.ExitSensor,
            Name = "Exit Sensor",
            Description = "Triggers when player/object exits the collision volume",
            RuntimeSize = 0xB0,
            PolicyDescription = "Not used for this type",
            Handlers = BaseHandlers
        },

        [EntityType.CreationSensor] = new EntityTypeDefinition
        {
            Type = EntityType.CreationSensor,
            Name = "Creation Sensor",
            Description = "Triggers when an object is created",
            RuntimeSize = 0xB0,
            PolicyDescription = "Creation trigger condition",
            PolicyValues = new[]
            {
                new PolicyValue(1, "Triggers when GO created in entity's WAD context"),
                new PolicyValue(2, "Triggers when entity's attached GO is created"),
                new PolicyValue(3, "Triggers on any GO creation (markerListItem != NULL)"),
                new PolicyValue(4, "Triggers when GO context AND volumeID match"),
                new PolicyValue(5, "Triggers unconditionally on creation state"),
            },
            Handlers = BaseHandlers
        },

        [EntityType.DestructionSensor] = new EntityTypeDefinition
        {
            Type = EntityType.DestructionSensor,
            Name = "Destruction Sensor",
            Description = "Triggers when an object is destroyed",
            RuntimeSize = 0xB0,
            PolicyDescription = "Destruction trigger condition",
            PolicyValues = new[]
            {
                new PolicyValue(1, "Triggers when entity's WAD context is being unloaded"),
                new PolicyValue(2, "Triggers when entity's attached GO is destroyed"),
                new PolicyValue(3, "Triggers on any GO destruction (markerListItem != NULL)"),
                new PolicyValue(4, "Triggers when GO context AND volumeID match"),
            },
            Handlers = BaseHandlers
        },

        [EntityType.EventSensor] = new EntityTypeDefinition
        {
            Type = EntityType.EventSensor,
            Name = "Event Sensor",
            Description = "Triggers when a specific event is received",
            RuntimeSize = 0xD0,
            PolicyDescription = "Event matching mode",
            PolicyValues = new[]
            {
                new PolicyValue(1, "Triggers if m_MarkerID matches (or is 0 for any marker)"),
                new PolicyValue(2, "Triggers if GO context, volumeID, AND markerID all match"),
                new PolicyValue(3, "Triggers when markerListItem context matches entity's context"),
            },
            Handlers = WithBaseHandlers(
                new HandlerDefinition { Id = 0, Name = "EventID", Description = "Event ID to listen for (see Known Event IDs)", ValueType = HandlerValueType.Int, DefaultValue = 0 },
                new HandlerDefinition { Id = 1, Name = "EventArg", Description = "Required event argument filter (-1=any)", ValueType = HandlerValueType.Int, DefaultValue = 0 },
                new HandlerDefinition { Id = 2, Name = "ResponseMode", Description = "How to respond: 0=once, 1=always, 2=toggle", ValueType = HandlerValueType.Int, DefaultValue = 0 }
            )
        },

        [EntityType.Animator] = new EntityTypeDefinition
        {
            Type = EntityType.Animator,
            Name = "Animator",
            Description = "Controls animation playback on attached game object",
            RuntimeSize = 0xD0,
            PolicyDescription = "Animation initialization mode",
            PolicyValues = new[]
            {
                new PolicyValue(1, "Sets GO animation state to paused on PRE_CREATION"),
            },
            Handlers = WithBaseHandlers(
                new HandlerDefinition { Id = 0, Name = "AnimationName", Description = "Name of animation clip to play", ValueType = HandlerValueType.String, DefaultValue = null },
                new HandlerDefinition { Id = 1, Name = "AnimationFlags", Description = "Flags: 1=loop, 2=blend, 4=priority", ValueType = HandlerValueType.Int, DefaultValue = 0 },
                new HandlerDefinition { Id = 2, Name = "AnimationSpeed", Description = "Playback speed multiplier", ValueType = HandlerValueType.Float, DefaultValue = 1.0f },
                new HandlerDefinition { Id = 3, Name = "StartOffset", Description = "Start time offset in seconds", ValueType = HandlerValueType.Float, DefaultValue = 0.0f }
            )
        },

        [EntityType.Unknown6] = new EntityTypeDefinition
        {
            Type = EntityType.Unknown6,
            Name = "Unknown Type 6",
            Description = "Unknown entity type - has stub StateNotify",
            RuntimeSize = 0xF0,
            PolicyDescription = "Unknown",
            Handlers = WithBaseHandlers(
                new HandlerDefinition { Id = 0, Name = "ObjectName", Description = "Target object name", ValueType = HandlerValueType.String, DefaultValue = null },
                new HandlerDefinition { Id = 1, Name = "Unknown1", Description = "Unknown parameter", ValueType = HandlerValueType.Int, DefaultValue = 0 },
                new HandlerDefinition { Id = 2, Name = "Scale", Description = "Scale multiplier", ValueType = HandlerValueType.Float, DefaultValue = 1.0f },
                new HandlerDefinition { Id = 3, Name = "Unknown3", Description = "Unknown float parameter", ValueType = HandlerValueType.Float, DefaultValue = 0.0f },
                new HandlerDefinition { Id = 4, Name = "Unknown4", Description = "Unknown float (default 10.0)", ValueType = HandlerValueType.Float, DefaultValue = 10.0f },
                new HandlerDefinition { Id = 5, Name = "Unknown5", Description = "Unknown float (default 100.0)", ValueType = HandlerValueType.Float, DefaultValue = 100.0f },
                new HandlerDefinition { Id = 6, Name = "Unknown6", Description = "Unknown int parameter", ValueType = HandlerValueType.Int, DefaultValue = 0 }
            )
        },

        [EntityType.VisController] = new EntityTypeDefinition
        {
            Type = EntityType.VisController,
            Name = "Visibility Controller",
            Description = "Controls object visibility, fade, and rendering state. JointID selects which mesh part to toggle.",
            RuntimeSize = 0x110,
            PolicyDescription = "Not used for this type",
            Handlers = WithBaseHandlers(
                new HandlerDefinition { Id = 0, Name = "VisMode", Description = "Visibility mode: 0=hide, 1=show, 2=fade in, 3=fade out", ValueType = HandlerValueType.Int, DefaultValue = 0 },
                new HandlerDefinition { Id = 1, Name = "TargetObject", Description = "Target object index or -1 for attached", ValueType = HandlerValueType.Int, DefaultValue = 0 },
                new HandlerDefinition { Id = 2, Name = "Param1", Description = "Mode-specific parameter 1", ValueType = HandlerValueType.Int, DefaultValue = 0 },
                new HandlerDefinition { Id = 3, Name = "Param2", Description = "Mode-specific parameter 2", ValueType = HandlerValueType.Int, DefaultValue = 0 },
                new HandlerDefinition { Id = 4, Name = "Param3", Description = "Mode-specific parameter 3", ValueType = HandlerValueType.Int, DefaultValue = 0 },
                new HandlerDefinition { Id = 5, Name = "Param4", Description = "Mode-specific parameter 4", ValueType = HandlerValueType.Int, DefaultValue = 0 },
                new HandlerDefinition { Id = 6, Name = "Param5", Description = "Mode-specific parameter 5", ValueType = HandlerValueType.Int, DefaultValue = 0 },
                new HandlerDefinition { Id = 7, Name = "Param6", Description = "Mode-specific parameter 6", ValueType = HandlerValueType.Int, DefaultValue = 0 },
                new HandlerDefinition { Id = 8, Name = "FadeTime", Description = "Fade duration in seconds", ValueType = HandlerValueType.Float, DefaultValue = 1.0f },
                new HandlerDefinition { Id = 9, Name = "ExtraParam1", Description = "Extra parameter 1", ValueType = HandlerValueType.Int, DefaultValue = 0 },
                new HandlerDefinition { Id = 10, Name = "ExtraParam2", Description = "Extra parameter 2", ValueType = HandlerValueType.Int, DefaultValue = 0 }
            )
        },

        [EntityType.EventTransmitter] = new EntityTypeDefinition
        {
            Type = EntityType.EventTransmitter,
            Name = "Event Transmitter",
            Description = "Broadcasts events to target entities",
            RuntimeSize = 0xD0,
            PolicyDescription = "Not used for this type",
            Handlers = WithBaseHandlers(
                new HandlerDefinition { Id = 0, Name = "EventID", Description = "Event ID to send (see Known Event IDs)", ValueType = HandlerValueType.Int, DefaultValue = 0 },
                new HandlerDefinition { Id = 1, Name = "EventArg", Description = "Event argument data", ValueType = HandlerValueType.Int, DefaultValue = 0 },
                new HandlerDefinition { Id = 2, Name = "TargetFilter", Description = "Target selection: 0=all, 1=first enabled", ValueType = HandlerValueType.Int, DefaultValue = 0 }
            )
        },

        [EntityType.Start] = new EntityTypeDefinition
        {
            Type = EntityType.Start,
            Name = "Start/Spawn Point",
            Description = "Player spawn point, checkpoint, or warp destination",
            RuntimeSize = 0xC0,
            PolicyDescription = "Not used for this type",
            Handlers = new[]
            {
                new HandlerDefinition { Id = 0, Name = "CameraName", Description = "Camera to activate on spawn", ValueType = HandlerValueType.String, DefaultValue = null },
                new HandlerDefinition { Id = 1, Name = "WarpName", Description = "Warp destination name (used by LoadForWarp)", ValueType = HandlerValueType.String, DefaultValue = null },
            }
        },

        [EntityType.SpawnEnemy] = new EntityTypeDefinition
        {
            Type = EntityType.SpawnEnemy,
            Name = "Enemy Creator",
            Description = "Spawns enemy instances with configurable behavior",
            RuntimeSize = 0x110,
            PolicyDescription = "Not used for this type",
            Handlers = WithBaseHandlers(
                new HandlerDefinition { Id = 0, Name = "EnemyType", Description = "Enemy template/type ID", ValueType = HandlerValueType.Int, DefaultValue = 0 },
                new HandlerDefinition { Id = 1, Name = "SpawnLimit", Description = "Max concurrent spawns (-1=unlimited)", ValueType = HandlerValueType.Int, DefaultValue = -1 },
                new HandlerDefinition { Id = 2, Name = "AutoSpawn", Description = "Spawn immediately on creation", ValueType = HandlerValueType.Bool, DefaultValue = false },
                new HandlerDefinition { Id = 3, Name = "Respawn", Description = "Respawn enemy after death", ValueType = HandlerValueType.Bool, DefaultValue = false },
                new HandlerDefinition { Id = 4, Name = "SpawnDelay", Description = "Delay between spawns (frames)", ValueType = HandlerValueType.Int, DefaultValue = 0 },
                new HandlerDefinition { Id = 5, Name = "GroupID", Description = "Combat group assignment", ValueType = HandlerValueType.Int, DefaultValue = 0 },
                new HandlerDefinition { Id = 6, Name = "DifficultyMask", Description = "Difficulty levels to spawn on (bitmask)", ValueType = HandlerValueType.Int, DefaultValue = 0 },
                new HandlerDefinition { Id = 7, Name = "TwkID", Description = "Tweak parameter set ID (-1=none)", ValueType = HandlerValueType.Int, DefaultValue = -1 },
                new HandlerDefinition { Id = 8, Name = "BehaviorFlags", Description = "AI behavior modifier flags", ValueType = HandlerValueType.Int, DefaultValue = 0 },
                new HandlerDefinition { Id = 9, Name = "EnemyName", Description = "Override name for spawned enemy", ValueType = HandlerValueType.String, DefaultValue = null }
            )
        },

        [EntityType.Creator] = new EntityTypeDefinition
        {
            Type = EntityType.Creator,
            Name = "Object Creator",
            Description = "Creates game objects (props, items, effects)",
            RuntimeSize = 0x110,
            PolicyDescription = "Not used for this type",
            Handlers = WithBaseHandlers(
                new HandlerDefinition { Id = 0, Name = "ObjectName", Description = "Object template name to create", ValueType = HandlerValueType.String, DefaultValue = null },
                new HandlerDefinition { Id = 1, Name = "TwkName", Description = "Tweak set name for object", ValueType = HandlerValueType.String, DefaultValue = null },
                new HandlerDefinition { Id = 2, Name = "Scale", Description = "Size multiplier", ValueType = HandlerValueType.Float, DefaultValue = 1.0f },
                new HandlerDefinition { Id = 3, Name = "ParentJoint", Description = "Attach to bone index (-1=world)", ValueType = HandlerValueType.Int, DefaultValue = -1 },
                new HandlerDefinition { Id = 4, Name = "TwkID", Description = "Tweak parameter ID (-1=none)", ValueType = HandlerValueType.Int, DefaultValue = -1 },
                new HandlerDefinition { Id = 5, Name = "InstanceLimit", Description = "Max instances (-1=unlimited)", ValueType = HandlerValueType.Int, DefaultValue = -1 },
                new HandlerDefinition { Id = 6, Name = "CreateFlags", Description = "Creation behavior flags", ValueType = HandlerValueType.Int, DefaultValue = 0 },
                new HandlerDefinition { Id = 7, Name = "Unknown7", Description = "Unknown parameter", ValueType = HandlerValueType.Int, DefaultValue = 0 },
                new HandlerDefinition { Id = 8, Name = "Persistent", Description = "Survive level transitions", ValueType = HandlerValueType.Bool, DefaultValue = false },
                new HandlerDefinition { Id = 9, Name = "AutoCreate", Description = "Create on entity creation", ValueType = HandlerValueType.Bool, DefaultValue = false }
            )
        },

        [EntityType.GlobalData] = new EntityTypeDefinition
        {
            Type = EntityType.GlobalData,
            Name = "Global Data",
            Description = "Persistent variables that survive level loads (save game data)",
            RuntimeSize = 0x140,
            PolicyDescription = "Variable count stored in this entity",
            Handlers = Array.Empty<HandlerDefinition>()
        },

        [EntityType.LevelData] = new EntityTypeDefinition
        {
            Type = EntityType.LevelData,
            Name = "Level Data",
            Description = "Level-scoped variables reset on level change",
            RuntimeSize = 0x140,
            PolicyDescription = "Variable count stored in this entity",
            Handlers = Array.Empty<HandlerDefinition>()
        },

        [EntityType.Marker] = new EntityTypeDefinition
        {
            Type = EntityType.Marker,
            Name = "Marker",
            Description = "Named position for cameras, AI, cutscenes to reference. StateNotify is empty stub.",
            RuntimeSize = 0xB0,
            PolicyDescription = "Not used for this type",
            Handlers = new[]
            {
                new HandlerDefinition { Id = 0, Name = "MarkerID", Description = "Unique marker identifier", ValueType = HandlerValueType.Int, DefaultValue = 0, IsBaseHandler = true },
            }
        },

        [EntityType.SoundController] = new EntityTypeDefinition
        {
            Type = EntityType.SoundController,
            Name = "Sound Controller",
            Description = "Controls music and sound playback. JointID attaches 3D sound to skeleton bone.",
            RuntimeSize = 0xE0,
            PolicyDescription = "Not used for this type",
            Handlers = WithBaseHandlers(
                new HandlerDefinition { Id = 0, Name = "MusicGroupID", Description = "Sound bank/group ID", ValueType = HandlerValueType.Int, DefaultValue = 1 },
                new HandlerDefinition { Id = 1, Name = "Volume", Description = "Playback volume (0-1, -1=default)", ValueType = HandlerValueType.Float, DefaultValue = -1.0f },
                new HandlerDefinition { Id = 2, Name = "Pitch", Description = "Pitch modifier (-999=default)", ValueType = HandlerValueType.Float, DefaultValue = -999.0f },
                new HandlerDefinition { Id = 3, Name = "FadeInTime", Description = "Fade in duration (-1=instant)", ValueType = HandlerValueType.Float, DefaultValue = -1.0f },
                new HandlerDefinition { Id = 4, Name = "FadeOutTime", Description = "Fade out duration (-1=instant)", ValueType = HandlerValueType.Float, DefaultValue = -1.0f },
                new HandlerDefinition { Id = 5, Name = "Priority", Description = "Sound priority (-99999=default)", ValueType = HandlerValueType.Int, DefaultValue = -99999 }
            )
        },
    };

    public static EntityTypeDefinition GetDefinition(EntityType type)
    {
        return Definitions.TryGetValue(type, out var def) ? def : new EntityTypeDefinition
        {
            Type = type,
            Name = $"Unknown Type {(int)type}",
            Description = "Unknown entity type",
            RuntimeSize = 0xB0,
            Handlers = BaseHandlers
        };
    }
}
