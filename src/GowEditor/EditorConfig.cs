using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GowEditor;

public class Vector4Converter : JsonConverter<Vector4>
{
    public override Vector4 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException();

        float x = 0, y = 0, z = 0, w = 0;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
                return new Vector4(x, y, z, w);

            if (reader.TokenType != JsonTokenType.PropertyName)
                throw new JsonException();

            string propertyName = reader.GetString()!;
            reader.Read();

            switch (propertyName)
            {
                case "X": x = reader.GetSingle(); break;
                case "Y": y = reader.GetSingle(); break;
                case "Z": z = reader.GetSingle(); break;
                case "W": w = reader.GetSingle(); break;
            }
        }
        throw new JsonException();
    }

    public override void Write(Utf8JsonWriter writer, Vector4 value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteNumber("X", value.X);
        writer.WriteNumber("Y", value.Y);
        writer.WriteNumber("Z", value.Z);
        writer.WriteNumber("W", value.W);
        writer.WriteEndObject();
    }
}

public class EditorConfig
{
    public static EditorConfig Instance { get; private set; } = new();

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        IncludeFields = true,
        Converters = { new Vector4Converter() }
    };

    [JsonIgnore] private string _configPath = "editor_config.json";
    [JsonIgnore] private string _lastSavedJson = "";
    [JsonIgnore] private float _saveTimer;

    public Dictionary<string, float> PanelSizes { get; set; } = new();

    public string ExportDirectory = "";
    public string ExportSuffix = "";

    public string LastGamePath { get; set; } = "";

    public List<string> PathHistory { get; set; } = new();

    [JsonConverter(typeof(Vector4Converter))]
    public Vector4 BackgroundColor { get; set; } = new Vector4(81f/255f, 95f/255f, 112f/255f, 1.0f);

    public LevelEditorSettings LevelEditor { get; set; } = new();

    private string Serialize()
    {
        return JsonSerializer.Serialize(this, _jsonOptions);
    }

    public void CheckAutoSave(float deltaTime)
    {
        _saveTimer += deltaTime;
        if (_saveTimer < 1.0f) return;
        _saveTimer = 0;

        SaveIfChanged();
    }

    public void SaveIfChanged()
    {
        var json = Serialize();
        if (json == _lastSavedJson) return;

        File.WriteAllText(_configPath, json);
        _lastSavedJson = json;
    }

    public static EditorConfig Load(string path)
    {
        EditorConfig config;

        if (!File.Exists(path))
        {
            config = new EditorConfig();
        }
        else
        {
            try
            {
                var json = File.ReadAllText(path);
                config = JsonSerializer.Deserialize<EditorConfig>(json, _jsonOptions) ?? new EditorConfig();
            }
            catch
            {
                config = new EditorConfig();
            }
        }

        config._configPath = path;
        config._lastSavedJson = config.Serialize();
        Instance = config;
        return config;
    }
}

public class LevelEditorSettings
{
    public bool ShowModels = true;
    public bool ShowCollision = true;
    public bool ShowCollisionObject = true;
    public bool ShowCollisionCamera = true;
    public bool ShowCollisionSensor = true;
    public bool ShowCollisionSoundEmitter = true;
    public bool ShowCollisionRibSheet = true;
    public bool ShowCollisionDbgHdr = true;
    public bool ShowZones = false;
    public bool ShowEntities = false;
    public bool UseSkyRendering = true;
    public bool UseReflections = true;
    public bool ShowGrid = true;
    public bool ShowDebugRay = false;
    public bool ShowDebugBounds = false;
    public bool GizmoCenterOnBounds = true;
    public bool ShowGizmoBound = false;
    public bool ShowTriangleHitInfo = false;
    public int DebugMode = 0;
}
