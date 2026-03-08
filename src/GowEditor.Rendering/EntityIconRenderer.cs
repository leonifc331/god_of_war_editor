using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;

namespace GowEditor.Rendering;

/// Entity types that can be displayed as icons in the viewport
public enum EntityType
{
    Unknown,        // Default box icon
    AudioEmitter,   // Speaker icon (cone)
    Trigger,        // Cube outline
    Waypoint,       // Diamond
    Spawn,          // Arrow pointing up
    Camera,         // Camera frustum
    Light,          // Sun/bulb
    Script,         // Gear icon
    Particle,       // Star/sparkle
    Collision,      // Shield
    Model           // Mesh icon (for reference)
}

/// Renders icons for entities that don't have visual models
public class EntityIconRenderer : IDisposable
{
    private LineBatcher _lineBatcher = new();
    private float _iconSize = 30f;


    public static EntityType MapCoreEntityType(GowEditor.Core.Resources.EntityType coreType)
    {
        return coreType switch
        {
            GowEditor.Core.Resources.EntityType.SoundController => EntityType.AudioEmitter,
            GowEditor.Core.Resources.EntityType.EntrySensor or
            GowEditor.Core.Resources.EntityType.ExitSensor or
            GowEditor.Core.Resources.EntityType.EventSensor => EntityType.Trigger,
            GowEditor.Core.Resources.EntityType.Marker => EntityType.Waypoint,
            GowEditor.Core.Resources.EntityType.Start or
            GowEditor.Core.Resources.EntityType.SpawnEnemy => EntityType.Spawn,
            GowEditor.Core.Resources.EntityType.Animator => EntityType.Script,
            GowEditor.Core.Resources.EntityType.EventTransmitter => EntityType.Script,
            GowEditor.Core.Resources.EntityType.Creator => EntityType.Spawn,
            GowEditor.Core.Resources.EntityType.VisController => EntityType.Light,
            GowEditor.Core.Resources.EntityType.CreationSensor or
            GowEditor.Core.Resources.EntityType.DestructionSensor => EntityType.Trigger,
            GowEditor.Core.Resources.EntityType.GlobalData or
            GowEditor.Core.Resources.EntityType.LevelData => EntityType.Script,
            _ => EntityType.Unknown
        };
    }

    /// Renders an entity icon at the given position using Core EntityType
    public void AddIcon(Vector3 position, GowEditor.Core.Resources.EntityType coreType, bool isSelected, float scale = 1.0f)
    {
        AddIcon(position, MapCoreEntityType(coreType), isSelected, scale);
    }

    /// Renders an entity icon at the given position
    public void AddIcon(Vector3 position, EntityType type, bool isSelected, float scale = 1.0f)
    {
        float size = _iconSize * scale;
        Color4 color = GetColorForType(type);

        if (isSelected)
        {
            // Brighter color for selected entities
            color = new Color4(
                Math.Min(1f, color.R + 0.3f),
                Math.Min(1f, color.G + 0.3f),
                Math.Min(1f, color.B + 0.3f),
                1f);
        }

        switch (type)
        {
            case EntityType.AudioEmitter:
                DrawSpeakerIcon(position, size, color);
                break;
            case EntityType.Trigger:
                DrawTriggerIcon(position, size, color);
                break;
            case EntityType.Waypoint:
                DrawWaypointIcon(position, size, color);
                break;
            case EntityType.Spawn:
                DrawSpawnIcon(position, size, color);
                break;
            case EntityType.Camera:
                DrawCameraIcon(position, size, color);
                break;
            case EntityType.Light:
                DrawLightIcon(position, size, color);
                break;
            case EntityType.Script:
                DrawScriptIcon(position, size, color);
                break;
            case EntityType.Particle:
                DrawParticleIcon(position, size, color);
                break;
            case EntityType.Collision:
                DrawCollisionIcon(position, size, color);
                break;
            case EntityType.Model:
                DrawModelIcon(position, size, color);
                break;
            default:
                DrawUnknownIcon(position, size, color);
                break;
        }
    }

    /// Renders all queued icons and clears the batch
    public void Render(ShaderProgram lineShader, Matrix4 projection, Matrix4 view)
    {
        GL.Disable(EnableCap.DepthTest);
        _lineBatcher.Render(projection, view, Matrix4.Identity);
        GL.Enable(EnableCap.DepthTest);

        // Clear after rendering so icons don't accumulate
        _lineBatcher.Clear();
    }

    private Color4 GetColorForType(EntityType type)
    {
        return type switch
        {
            EntityType.AudioEmitter => new Color4(0.2f, 0.8f, 0.2f, 1f),   // Green
            EntityType.Trigger => new Color4(1f, 0.5f, 0f, 1f),           // Orange
            EntityType.Waypoint => new Color4(0.2f, 0.6f, 1f, 1f),        // Blue
            EntityType.Spawn => new Color4(1f, 1f, 0.2f, 1f),             // Yellow
            EntityType.Camera => new Color4(0.8f, 0.2f, 0.8f, 1f),        // Magenta
            EntityType.Light => new Color4(1f, 1f, 0.6f, 1f),             // Light yellow
            EntityType.Script => new Color4(0.6f, 0.6f, 0.6f, 1f),        // Gray
            EntityType.Particle => new Color4(1f, 0.4f, 0.4f, 1f),        // Light red
            EntityType.Collision => new Color4(0.4f, 1f, 1f, 1f),         // Cyan
            EntityType.Model => new Color4(0.8f, 0.8f, 0.8f, 1f),         // White
            _ => new Color4(0.7f, 0.7f, 0.7f, 1f)                         // Default gray
        };
    }

    // Speaker/Audio icon (cone shape)
    private void DrawSpeakerIcon(Vector3 pos, float size, Color4 color)
    {
        float s = size * 0.5f;

        // Speaker body (rectangle)
        _lineBatcher.AddLine(pos + new Vector3(-s * 0.3f, -s * 0.3f, 0), pos + new Vector3(-s * 0.3f, s * 0.3f, 0), color);
        _lineBatcher.AddLine(pos + new Vector3(-s * 0.3f, s * 0.3f, 0), pos + new Vector3(0, s * 0.3f, 0), color);
        _lineBatcher.AddLine(pos + new Vector3(0, s * 0.3f, 0), pos + new Vector3(0, -s * 0.3f, 0), color);
        _lineBatcher.AddLine(pos + new Vector3(0, -s * 0.3f, 0), pos + new Vector3(-s * 0.3f, -s * 0.3f, 0), color);

        // Sound waves (arcs)
        _lineBatcher.AddLine(pos + new Vector3(s * 0.2f, -s * 0.4f, 0), pos + new Vector3(s * 0.4f, 0, 0), color);
        _lineBatcher.AddLine(pos + new Vector3(s * 0.4f, 0, 0), pos + new Vector3(s * 0.2f, s * 0.4f, 0), color);

        _lineBatcher.AddLine(pos + new Vector3(s * 0.5f, -s * 0.6f, 0), pos + new Vector3(s * 0.7f, 0, 0), color);
        _lineBatcher.AddLine(pos + new Vector3(s * 0.7f, 0, 0), pos + new Vector3(s * 0.5f, s * 0.6f, 0), color);
    }

    // Trigger icon (cube outline)
    private void DrawTriggerIcon(Vector3 pos, float size, Color4 color)
    {
        float s = size * 0.4f;
        _lineBatcher.AddCube(pos, s, color);
    }

    // Waypoint icon (diamond shape)
    private void DrawWaypointIcon(Vector3 pos, float size, Color4 color)
    {
        float s = size * 0.5f;

        // Diamond shape
        _lineBatcher.AddLine(pos + new Vector3(0, s, 0), pos + new Vector3(s * 0.5f, 0, 0), color);
        _lineBatcher.AddLine(pos + new Vector3(s * 0.5f, 0, 0), pos + new Vector3(0, -s, 0), color);
        _lineBatcher.AddLine(pos + new Vector3(0, -s, 0), pos + new Vector3(-s * 0.5f, 0, 0), color);
        _lineBatcher.AddLine(pos + new Vector3(-s * 0.5f, 0, 0), pos + new Vector3(0, s, 0), color);

        // Cross inside
        _lineBatcher.AddLine(pos + new Vector3(-s * 0.2f, 0, 0), pos + new Vector3(s * 0.2f, 0, 0), color);
        _lineBatcher.AddLine(pos + new Vector3(0, -s * 0.3f, 0), pos + new Vector3(0, s * 0.3f, 0), color);
    }

    // Spawn icon (upward arrow)
    private void DrawSpawnIcon(Vector3 pos, float size, Color4 color)
    {
        float s = size * 0.5f;

        // Arrow stem
        _lineBatcher.AddLine(pos + new Vector3(0, -s, 0), pos + new Vector3(0, s, 0), color);

        // Arrow head
        _lineBatcher.AddLine(pos + new Vector3(0, s, 0), pos + new Vector3(-s * 0.3f, s * 0.5f, 0), color);
        _lineBatcher.AddLine(pos + new Vector3(0, s, 0), pos + new Vector3(s * 0.3f, s * 0.5f, 0), color);

        // Base circle
        _lineBatcher.AddCircle(pos + new Vector3(0, -s, 0), Vector3.UnitY, s * 0.3f, color, 8);
    }

    // Camera icon (frustum)
    private void DrawCameraIcon(Vector3 pos, float size, Color4 color)
    {
        float s = size * 0.4f;

        // Camera body
        _lineBatcher.AddCube(pos, s * 0.5f, color);

        // Lens/frustum
        _lineBatcher.AddLine(pos + new Vector3(s * 0.25f, s * 0.25f, s * 0.25f), pos + new Vector3(s, s * 0.5f, s * 0.5f), color);
        _lineBatcher.AddLine(pos + new Vector3(s * 0.25f, -s * 0.25f, s * 0.25f), pos + new Vector3(s, -s * 0.5f, s * 0.5f), color);
        _lineBatcher.AddLine(pos + new Vector3(s * 0.25f, s * 0.25f, -s * 0.25f), pos + new Vector3(s, s * 0.5f, -s * 0.5f), color);
        _lineBatcher.AddLine(pos + new Vector3(s * 0.25f, -s * 0.25f, -s * 0.25f), pos + new Vector3(s, -s * 0.5f, -s * 0.5f), color);
    }

    // Light icon (sun/rays)
    private void DrawLightIcon(Vector3 pos, float size, Color4 color)
    {
        float s = size * 0.3f;

        // Center sphere (simplified as circle)
        _lineBatcher.AddCircle(pos, Vector3.UnitY, s * 0.4f, color, 12);

        // Rays
        for (int i = 0; i < 8; i++)
        {
            float angle = i * MathHelper.TwoPi / 8;
            float innerR = s * 0.5f;
            float outerR = s;
            var inner = pos + new Vector3(MathF.Cos(angle) * innerR, 0, MathF.Sin(angle) * innerR);
            var outer = pos + new Vector3(MathF.Cos(angle) * outerR, 0, MathF.Sin(angle) * outerR);
            _lineBatcher.AddLine(inner, outer, color);
        }
    }

    // Script icon (gear)
    private void DrawScriptIcon(Vector3 pos, float size, Color4 color)
    {
        float s = size * 0.4f;

        // Gear teeth outline
        int teeth = 6;
        for (int i = 0; i < teeth; i++)
        {
            float angle1 = i * MathHelper.TwoPi / teeth;
            float angle2 = (i + 0.5f) * MathHelper.TwoPi / teeth;
            float angle3 = (i + 1) * MathHelper.TwoPi / teeth;

            var p1 = pos + new Vector3(MathF.Cos(angle1) * s, MathF.Sin(angle1) * s, 0);
            var p2 = pos + new Vector3(MathF.Cos(angle2) * s * 0.6f, MathF.Sin(angle2) * s * 0.6f, 0);
            var p3 = pos + new Vector3(MathF.Cos(angle3) * s, MathF.Sin(angle3) * s, 0);

            _lineBatcher.AddLine(p1, p2, color);
            _lineBatcher.AddLine(p2, p3, color);
        }
    }

    // Particle icon (star/sparkle)
    private void DrawParticleIcon(Vector3 pos, float size, Color4 color)
    {
        float s = size * 0.5f;

        // 4-pointed star
        _lineBatcher.AddLine(pos + new Vector3(0, s, 0), pos + new Vector3(0, -s, 0), color);
        _lineBatcher.AddLine(pos + new Vector3(s, 0, 0), pos + new Vector3(-s, 0, 0), color);

        // Diagonal rays
        float d = s * 0.7f;
        _lineBatcher.AddLine(pos + new Vector3(d, d, 0), pos + new Vector3(-d, -d, 0), color);
        _lineBatcher.AddLine(pos + new Vector3(-d, d, 0), pos + new Vector3(d, -d, 0), color);
    }

    // Collision icon (shield shape)
    private void DrawCollisionIcon(Vector3 pos, float size, Color4 color)
    {
        float s = size * 0.5f;

        // Shield outline
        _lineBatcher.AddLine(pos + new Vector3(-s * 0.6f, s * 0.5f, 0), pos + new Vector3(0, s, 0), color);
        _lineBatcher.AddLine(pos + new Vector3(0, s, 0), pos + new Vector3(s * 0.6f, s * 0.5f, 0), color);
        _lineBatcher.AddLine(pos + new Vector3(s * 0.6f, s * 0.5f, 0), pos + new Vector3(s * 0.6f, -s * 0.2f, 0), color);
        _lineBatcher.AddLine(pos + new Vector3(s * 0.6f, -s * 0.2f, 0), pos + new Vector3(0, -s, 0), color);
        _lineBatcher.AddLine(pos + new Vector3(0, -s, 0), pos + new Vector3(-s * 0.6f, -s * 0.2f, 0), color);
        _lineBatcher.AddLine(pos + new Vector3(-s * 0.6f, -s * 0.2f, 0), pos + new Vector3(-s * 0.6f, s * 0.5f, 0), color);
    }

    // Model icon (mesh wireframe)
    private void DrawModelIcon(Vector3 pos, float size, Color4 color)
    {
        float s = size * 0.4f;

        // Simple tetrahedron
        var top = pos + new Vector3(0, s, 0);
        var fl = pos + new Vector3(-s * 0.7f, -s * 0.5f, s * 0.4f);
        var fr = pos + new Vector3(s * 0.7f, -s * 0.5f, s * 0.4f);
        var back = pos + new Vector3(0, -s * 0.5f, -s * 0.6f);

        _lineBatcher.AddLine(top, fl, color);
        _lineBatcher.AddLine(top, fr, color);
        _lineBatcher.AddLine(top, back, color);
        _lineBatcher.AddLine(fl, fr, color);
        _lineBatcher.AddLine(fr, back, color);
        _lineBatcher.AddLine(back, fl, color);
    }

    // Unknown/default icon (box with question mark pattern)
    private void DrawUnknownIcon(Vector3 pos, float size, Color4 color)
    {
        float s = size * 0.4f;
        _lineBatcher.AddCube(pos, s, color);

        // Question mark inside
        _lineBatcher.AddLine(pos + new Vector3(-s * 0.2f, s * 0.3f, 0), pos + new Vector3(0, s * 0.5f, 0), color);
        _lineBatcher.AddLine(pos + new Vector3(0, s * 0.5f, 0), pos + new Vector3(s * 0.2f, s * 0.3f, 0), color);
        _lineBatcher.AddLine(pos + new Vector3(s * 0.2f, s * 0.3f, 0), pos + new Vector3(0, 0, 0), color);
        _lineBatcher.AddLine(pos + new Vector3(0, -s * 0.3f, 0), pos + new Vector3(0, -s * 0.4f, 0), color);
    }

    /// Determines entity type from object name or properties
    public static EntityType DetermineEntityType(string objectName, bool hasModel, bool hasCollision)
    {
        if (hasModel) return EntityType.Model;
        if (hasCollision) return EntityType.Collision;

        var nameLower = objectName.ToLowerInvariant();

        if (nameLower.Contains("audio") || nameLower.Contains("sound") || nameLower.Contains("emitter") || nameLower.Contains("sfx"))
            return EntityType.AudioEmitter;
        if (nameLower.Contains("trigger") || nameLower.Contains("zone") || nameLower.Contains("area"))
            return EntityType.Trigger;
        if (nameLower.Contains("waypoint") || nameLower.Contains("path") || nameLower.Contains("nav"))
            return EntityType.Waypoint;
        if (nameLower.Contains("spawn") || nameLower.Contains("start") || nameLower.Contains("player"))
            return EntityType.Spawn;
        if (nameLower.Contains("camera") || nameLower.Contains("cam"))
            return EntityType.Camera;
        if (nameLower.Contains("light") || nameLower.Contains("lamp"))
            return EntityType.Light;
        if (nameLower.Contains("script") || nameLower.Contains("logic"))
            return EntityType.Script;
        if (nameLower.Contains("particle") || nameLower.Contains("fx") || nameLower.Contains("effect"))
            return EntityType.Particle;

        return EntityType.Unknown;
    }

    public void Dispose()
    {
        _lineBatcher?.Dispose();
        GC.SuppressFinalize(this);
    }
}
