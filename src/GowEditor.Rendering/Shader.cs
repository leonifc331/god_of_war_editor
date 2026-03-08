using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;

namespace GowEditor.Rendering;

public class ShaderProgram : IDisposable
{
    private static FileSystemWatcher? _globalWatcher;
    private static readonly List<ShaderProgram> _allShaders = new();
    private static System.Timers.Timer? _debounceTimer;
    private static readonly object _pendingReloadLock = new();
    private static bool _pendingReload = false;

    public int Handle { get; private set; }
    private readonly Dictionary<string, int> _uniformLocations = new();
    private string? _vertexPath;
    private string? _fragmentPath;
    private string _vertexSource;
    private string _fragmentSource;

    public event Action? OnReloaded;

    public ShaderProgram(string vertexSource, string fragmentSource)
    {
        _vertexSource = vertexSource;
        _fragmentSource = fragmentSource;
        CompileAndLink();
    }

    public static ShaderProgram FromFiles(string vertexPath, string fragmentPath)
    {
        var vertexSource = File.ReadAllText(vertexPath);
        var fragmentSource = File.ReadAllText(fragmentPath);

        var shader = new ShaderProgram(vertexSource, fragmentSource)
        {
            _vertexPath = vertexPath,
            _fragmentPath = fragmentPath
        };

        _allShaders.Add(shader);
        SetupGlobalHotReload();

        return shader;
    }

    private static void SetupGlobalHotReload()
    {
        if (_globalWatcher != null) return;

        // Find common shader directory from any shader path
        var shaderDir = _allShaders
            .Where(s => s._vertexPath != null)
            .Select(s => Path.GetDirectoryName(Path.GetDirectoryName(s._vertexPath)))
            .FirstOrDefault();

        if (shaderDir == null || !Directory.Exists(shaderDir))
            return;

        _globalWatcher = new FileSystemWatcher(shaderDir)
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName,
            Filter = "*.*",
            IncludeSubdirectories = true,
            EnableRaisingEvents = true
        };

        _debounceTimer = new System.Timers.Timer(200) { AutoReset = false };
        _debounceTimer.Elapsed += (s, e) => ReloadChangedShaders();

        _globalWatcher.Changed += (s, e) =>
        {
            if (e.FullPath.EndsWith(".vert") || e.FullPath.EndsWith(".frag"))
            {
                _debounceTimer?.Stop();
                _debounceTimer?.Start();
            }
        };

        Console.WriteLine($"[Shader] Hot-reload active: {shaderDir}");
    }

    private static void ReloadChangedShaders()
    {
        // Mark all shaders for reload (called from background thread)
        lock (_pendingReloadLock)
        {
            _pendingReload = true;
        }
    }

    /// Call this from your main render loop to process pending shader reloads
    /// MUST be called from the OpenGL thread!
    public static void ProcessPendingReloads()
    {
        bool shouldReload;
        lock (_pendingReloadLock)
        {
            shouldReload = _pendingReload;
            _pendingReload = false;
        }

        if (shouldReload)
        {
            foreach (var shader in _allShaders.ToList())
            {
                shader.TryReload();
            }
        }
    }

    private void CompileAndLink()
    {
        var vertexShader = CompileShader(ShaderType.VertexShader, _vertexSource);
        var fragmentShader = CompileShader(ShaderType.FragmentShader, _fragmentSource);

        int oldHandle = Handle;
        Handle = GL.CreateProgram();
        GL.AttachShader(Handle, vertexShader);
        GL.AttachShader(Handle, fragmentShader);
        GL.LinkProgram(Handle);

        GL.GetProgram(Handle, GetProgramParameterName.LinkStatus, out int success);
        if (success == 0)
        {
            var infoLog = GL.GetProgramInfoLog(Handle);
            GL.DeleteProgram(Handle);
            Handle = oldHandle;
            throw new Exception($"Shader program link failed: {infoLog}");
        }

        GL.DetachShader(Handle, vertexShader);
        GL.DetachShader(Handle, fragmentShader);
        GL.DeleteShader(vertexShader);
        GL.DeleteShader(fragmentShader);

        if (oldHandle != 0)
        {
            GL.DeleteProgram(oldHandle);
        }

        _uniformLocations.Clear();
    }

    public bool TryReload()
    {
        if (_vertexPath == null || _fragmentPath == null)
            return false;

        try
        {
            // Retry reading files (editors often write in stages)
            string vertSource = "";
            string fragSource = "";

            for (int attempt = 0; attempt < 3; attempt++)
            {
                Thread.Sleep(50);

                try
                {
                    vertSource = File.ReadAllText(_vertexPath);
                    fragSource = File.ReadAllText(_fragmentPath);

                    // Check if files have content
                    if (!string.IsNullOrWhiteSpace(vertSource) && !string.IsNullOrWhiteSpace(fragSource))
                    {
                        break; // Success!
                    }
                }
                catch (IOException)
                {
                    // File locked, retry
                    if (attempt == 2) throw;
                }
            }

            // Final validation
            if (string.IsNullOrWhiteSpace(vertSource) || string.IsNullOrWhiteSpace(fragSource))
            {
                Console.WriteLine($"✗ Shader reload skipped: Files are empty");
                return false;
            }

            // Store and compile
            _vertexSource = vertSource;
            _fragmentSource = fragSource;
            CompileAndLink();
            OnReloaded?.Invoke();
            Console.WriteLine($"✓ Shader reloaded: {Path.GetFileName(_vertexPath)}");
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"✗ Shader reload failed: {ex.Message}");
            return false;
        }
    }

    private int CompileShader(ShaderType type, string source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            throw new Exception($"Shader source is empty for {type}");
        }

        var shader = GL.CreateShader(type);
        GL.ShaderSource(shader, source);
        GL.CompileShader(shader);

        GL.GetShader(shader, ShaderParameter.CompileStatus, out int success);
        if (success == 0)
        {
            var infoLog = GL.GetShaderInfoLog(shader);
            throw new Exception($"Shader compilation failed ({type}): {infoLog}");
        }

        return shader;
    }

    public void Use()
    {
        GL.UseProgram(Handle);
    }

    public int GetUniformLocation(string name)
    {
        if (_uniformLocations.TryGetValue(name, out int location))
            return location;

        location = GL.GetUniformLocation(Handle, name);
        _uniformLocations[name] = location;
        return location;
    }

    public void SetMatrix4(string name, Matrix4 matrix)
    {
        var location = GetUniformLocation(name);
        GL.UniformMatrix4(location, false, ref matrix);
    }

    public void SetVector2(string name, Vector2 vector)
    {
        var location = GetUniformLocation(name);
        GL.Uniform2(location, vector);
    }

    public void SetVector2Array(string name, Vector2[] vectors)
    {
        var location = GetUniformLocation(name);
        var data = new float[vectors.Length * 2];
        for (int i = 0; i < vectors.Length; i++)
        {
            data[i * 2] = vectors[i].X;
            data[i * 2 + 1] = vectors[i].Y;
        }
        GL.Uniform2(location, vectors.Length, data);
    }

    public void SetVector3(string name, Vector3 vector)
    {
        var location = GetUniformLocation(name);
        GL.Uniform3(location, vector);
    }

    public void SetVector4(string name, Vector4 vector)
    {
        var location = GetUniformLocation(name);
        GL.Uniform4(location, vector);
    }

    public void SetInt(string name, int value)
    {
        var location = GetUniformLocation(name);
        GL.Uniform1(location, value);
    }

    public void SetFloat(string name, float value)
    {
        var location = GetUniformLocation(name);
        GL.Uniform1(location, value);
    }

    public void Dispose()
    {
        _allShaders.Remove(this);
        GL.DeleteProgram(Handle);
        GC.SuppressFinalize(this);
    }
}
