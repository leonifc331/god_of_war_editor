using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.Common;
using OpenTK.Mathematics;
using OpenTK.Graphics.OpenGL4;
using ImGuiNET;
using GowEditor.Core;
using GowEditor.Core.Import;
using GowEditor.Core.Resources;
using GowEditor.Rendering;
using GowEditor.Serialization;
using GowEditor.Tabs;
using GowEditor.UI;
using GowEditor.Widgets;
using System.Runtime.InteropServices;
using ResourceTypeCategory = GowEditor.UI.ResourceTypeCategory;

namespace GowEditor;

/// Main editor window - simplified to delegate rendering to IEditorTab implementations.
/// Manages: WAD browser, tab switching, menus, dialogs, global shortcuts.
class EditorWindow : GameWindow
{
    private ImGuiController? _imGuiController;
    private Project? _project;
    private bool _isImporting = false;
    private bool _isLoading = true;
    private string _loadingMessage = "Loading...";
    private string _resourceSearchFilter = "";
    private bool _focusSearchBar = false;

    // Configuration
    private EditorConfig _config = new();

    // WAD selection
    private readonly WadResourceSelector _wadSelector = new();

    // Shared GPU resources across all 3D tabs
    private SharedRenderResources? _sharedRender;

    // New tab system - one instance per category type
    private readonly Dictionary<ResourceTypeCategory, IEditorTab> _categoryTabs = new();
    private IEditorTab? _activeTab;
    private ResourceTypeCategory? _activeCategory;

    // Assets tab cache
    private Dictionary<string, List<string>>? _cachedWadGroups;
    private int _cachedWadCount = -1;

    // Lazy WAD loading
    private GamePackageLoader? _packageLoader;
    private string? _loadingWadName;
    private volatile WadFile? _wadLoadResult;

    // Clipboard callbacks (prevent GC collection)
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private unsafe delegate byte* GetClipboardTextDelegate(IntPtr ctx);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private unsafe delegate void SetClipboardTextDelegate(IntPtr ctx, byte* text);
    private GetClipboardTextDelegate? _getClipboardFn;
    private SetClipboardTextDelegate? _setClipboardFn;
    private IntPtr _clipboardTextPtr;

    // GLTF Import state
    private bool _showGltfImportDialog = false;
    private string _gltfImportPath = "";
    private string _gltfObjectName = "imported";
    private string _gltfInstanceName = "goImported";
    private int _gltfTextureMode = 0; // 0=Palette256, 1=Direct32bpp
    private float _gltfScaleValue = 1.0f;
    private System.Numerics.Vector3 _gltfPosition = System.Numerics.Vector3.Zero;
    private System.Numerics.Vector3 _gltfRotation = System.Numerics.Vector3.Zero;
    private string _gltfImportStatus = "";
    private WadFile? _gltfTargetWad = null;
    private string _gltfPreviewedPath = "";
    private string[] _gltfTextureNames = Array.Empty<string>();
    private string[] _gltfMaterialNames = Array.Empty<string>();
    private int _gltfServerType = 0; // 0=Tri (0x1D), 1=STri (0x0E)
    private bool _gltfAllowExtendedPrecision = true;
    private bool _gltfUvShiftEnabled = true;
    private bool _gltfEnableBvh = true;
    private bool _gltfEnableGroupBbox = true;
    private bool _gltfPartitionEnabled = false;
    private int _gltfPartitionLevels = 3;
    // GLTF Export state
    private bool _showGltfExportDialog = false;
    private string _gltfExportPath = "";
    private string _gltfExportStatus = "";
    private GowGameObjectInstance? _gltfExportInstance = null;

    private bool _showGltfReplaceDialog = false;
    private string _gltfReplacePath = "";
    private string _gltfReplaceStatus = "";
    private GowGameObjectInstance? _gltfReplaceInstance = null;
    private bool _gltfReplaceSuccess = false;

    // Replace dialog: texture replacement state
    private GowEditor.Core.Replace.ModelReplacer.GltfReplacePreview? _gltfReplacePreview;
    private string _gltfReplacePreviewedPath = "";
    private int _gltfReplaceTextureMode = 0; // 0=Palette256, 1=Direct32bpp
    private bool _gltfReplaceNoTextures = false;
    private bool _gltfReplaceCullSphere = false;
    private bool _gltfReplaceCullSphereAvailable = false; // true for non-BVH non-animated meshes
    private bool _gltfReplaceCullSphereVisible = false;   // true for any non-BVH mesh

    // Collision GLTF export/replace state
    private bool _showCollisionGltfExportDialog = false;
    private string _collisionGltfExportPath = "";
    private string _collisionGltfExportStatus = "";
    private GowCollision? _collisionGltfExportCollision = null;

    private bool _showCollisionGltfReplaceDialog = false;
    private string _collisionGltfReplacePath = "";
    private string _collisionGltfReplaceStatus = "";
    private GowCollision? _collisionGltfReplaceCollision = null;

    // BallHull collision GLTF export/replace state (collision-only objects)
    private bool _showBallHullGltfExportDialog = false;
    private string _ballHullGltfExportPath = "";
    private string _ballHullGltfExportStatus = "";
    private GowGameObjectPrototype? _ballHullGltfExportProto = null;

    private bool _showBallHullGltfReplaceDialog = false;
    private string _ballHullGltfReplacePath = "";
    private string _ballHullGltfReplaceStatus = "";
    private GowGameObjectPrototype? _ballHullGltfReplaceProto = null;

    private readonly string? _initialGamePath;
    private string _gamePathInput = "";
    private bool _showWelcomeScreen = true;

    private static readonly string[] _fpsOptions = { "30", "60", "120", "144", "VSync" };
    private static readonly int[] _fpsValues = { 30, 60, 120, 144, 0 };
    private int _selectedFpsIndex = 4; // default VSync

    public EditorWindow(string? gamePath = null) : base(
        new GameWindowSettings { UpdateFrequency = 0 },
        new NativeWindowSettings
        {
            ClientSize = new Vector2i(1600, 900),
            Title = "God of War Editor v3",
            Flags = ContextFlags.ForwardCompatible,
            API = ContextAPI.OpenGL,
            APIVersion = new Version(4, 3)
        })
    {
        _initialGamePath = gamePath;
    }

    protected override void OnLoad()
    {
        base.OnLoad();

        _config = EditorConfig.Load("editor_config.json");
        VSync = VSyncMode.On;
        GL.Viewport(0, 0, FramebufferSize.X, FramebufferSize.Y);
        _imGuiController = new ImGuiController(ClientSize.X, ClientSize.Y, FramebufferSize.X, FramebufferSize.Y);
        SetupClipboard();

        CreateEmptyProject();
        InitializeEditorTabs();

        Console.WriteLine("God of War Editor v3 loaded successfully!");
        Console.WriteLine($"OpenGL version: {GL.GetString(StringName.Version)}");

        // If game path provided via CLI argument, start loading immediately
        if (!string.IsNullOrEmpty(_initialGamePath))
        {
            StartImportFromPath(_initialGamePath);
        }
        else if (!string.IsNullOrEmpty(_config.LastGamePath))
        {
            _gamePathInput = _config.LastGamePath;
            _showWelcomeScreen = true;
            _isLoading = false;
        }
        else
        {
            _showWelcomeScreen = true;
            _isLoading = false;
        }
    }

    private unsafe void SetupClipboard()
    {
        _getClipboardFn = (ctx) =>
        {
            var text = ClipboardString ?? "";
            if (_clipboardTextPtr != IntPtr.Zero)
                Marshal.FreeCoTaskMem(_clipboardTextPtr);
            _clipboardTextPtr = Marshal.StringToCoTaskMemUTF8(text);
            return (byte*)_clipboardTextPtr;
        };

        _setClipboardFn = (ctx, text) =>
        {
            ClipboardString = Marshal.PtrToStringUTF8((IntPtr)text) ?? "";
        };

        var platformIO = ImGui.GetPlatformIO();
        platformIO.Platform_GetClipboardTextFn = Marshal.GetFunctionPointerForDelegate(_getClipboardFn);
        platformIO.Platform_SetClipboardTextFn = Marshal.GetFunctionPointerForDelegate(_setClipboardFn);
    }

    private void CreateEmptyProject()
    {
        TwkHasher.Initialize();
        _project = new Project();
    }

    private void InitializeEditorTabs()
    {
        if (_project == null) return;

        _sharedRender = new SharedRenderResources();

        // Create one tab instance per category type
        var objectsTab = new ObjectsEditorTab(_project, _config, _sharedRender);
        _categoryTabs[ResourceTypeCategory.Level] = objectsTab;
        _categoryTabs[ResourceTypeCategory.Objects] = objectsTab;
        _categoryTabs[ResourceTypeCategory.Models] = new ModelEditorTab(_project, _config, _sharedRender);
        _categoryTabs[ResourceTypeCategory.Meshes] = new MeshEditorTab(_project, _config, _sharedRender);
        _categoryTabs[ResourceTypeCategory.Materials] = new MaterialEditorTab(_project, _config, _sharedRender);
        _categoryTabs[ResourceTypeCategory.Textures] = new TextureEditorTab(_project, _config, _sharedRender);

        _categoryTabs[ResourceTypeCategory.Tweaks] = new TweakEditorTab(_project, _config);
        _categoryTabs[ResourceTypeCategory.CombatFiles] = new AIEditorTab(_project, _config);
        _categoryTabs[ResourceTypeCategory.SoundBanks] = new SoundBankEditorTab(_project, _config);
        _categoryTabs[ResourceTypeCategory.Organization] = new WadEditorTab(_project, _config);

        objectsTab.OnExportGltfRequested = HandleExportGltfRequested;
        objectsTab.OnReplaceGltfRequested = HandleReplaceGltfRequested;
        objectsTab.OnExportCollisionGltfRequested = HandleExportCollisionGltfRequested;
        objectsTab.OnReplaceCollisionGltfRequested = HandleReplaceCollisionGltfRequested;
        objectsTab.OnExportBallHullGltfRequested = HandleExportBallHullGltfRequested;
        objectsTab.OnReplaceBallHullGltfRequested = HandleReplaceBallHullGltfRequested;
        objectsTab.OnImportGltfRequested = () =>
        {
            _showGltfImportDialog = true;
            _gltfImportStatus = "";
            _gltfTargetWad = _wadSelector.SelectedWad;
        };

        _wadSelector.WadChanged += OnWadChanged;
        _wadSelector.CategoryChanged += OnCategoryChanged;
    }

    private void OnWadChanged(WadFile? wad)
    {
        // Deactivate current tab when WAD changes
        _activeTab?.OnDeactivate();
        _activeTab = null;
        _activeCategory = null;
    }

    private void OnCategoryChanged(ResourceTypeCategory category)
    {
        var wad = _wadSelector.SelectedWad;
        if (wad == null) return;

        // Get appropriate tab for category
        IEditorTab? newTab = null;
        if (_categoryTabs.TryGetValue(category, out var tab))
        {
            newTab = tab;
        }

        if (newTab == _activeTab && _activeCategory == category)
        {
            return;
        }

        // Same tab instance, different category (e.g. Level <-> Objects)
        if (newTab == _activeTab && newTab is ObjectsEditorTab objTab)
        {
            objTab.Mode = category == ResourceTypeCategory.Level
                ? ObjectsEditorMode.Level
                : ObjectsEditorMode.Objects;
            _activeCategory = category;
            return;
        }

        // Deactivate old tab
        _activeTab?.OnDeactivate();

        // Activate new tab
        _activeTab = newTab;
        _activeCategory = category;

        // Set mode before activation for ObjectsEditorTab
        if (_activeTab is ObjectsEditorTab objTabNew)
        {
            objTabNew.Mode = category == ResourceTypeCategory.Level
                ? ObjectsEditorMode.Level
                : ObjectsEditorMode.Objects;
        }

        _activeTab?.OnActivate(wad);
    }

    private void StartImportFromPath(string gamePath)
    {
        _showWelcomeScreen = false;
        _isLoading = true;
        _loadingMessage = "Loading...";

        _config.LastGamePath = gamePath;

        Task.Run(() =>
        {
            ImportFromPath(gamePath);
            _isLoading = false;
        });
    }

    private void ImportFromPath(string gamePath)
    {
        // Dispose previous loader if reloading
        if (_packageLoader is IDisposable prevDisposable)
            prevDisposable.Dispose();
        _packageLoader = null;

        GamePackageLoader loader;
        try
        {
            loader = GamePackageLoader.FromPath(gamePath);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to create loader for {gamePath}: {ex.Message}");
            _loadingMessage = $"Failed: {ex.Message}";
            return;
        }

        _packageLoader = loader;

        // Only enumerate WAD names — don't parse any WAD data yet
        var packageFiles = loader.EnumerateFiles()
            .Where(f => f.Name.EndsWith(".WAD", StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var pf in packageFiles)
            _project!.AddPendingWad(pf.Name, pf);

        _cachedWadGroups = null;
        Console.WriteLine($"Found {packageFiles.Count} WAD files (lazy loading enabled)");
    }

    protected override void OnFileDrop(FileDropEventArgs e)
    {
        base.OnFileDrop(e);

        if (_isLoading || _isImporting) return;

        foreach (var path in e.FileNames)
        {
            if (Directory.Exists(path))
            {
                StartImportFromPath(path);
                return;
            }

            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext is ".wad" or ".toc" or ".bin")
            {
                if (_showWelcomeScreen)
                {
                    StartImportFromPath(path);
                }
                else
                {
                    _isImporting = true;
                    var wadPath = path;
                    Task.Run(() =>
                    {
                        ImportWadFile(wadPath);
                        _isImporting = false;
                    });
                }
                return;
            }
        }
    }

    private void ImportWadFile(string wadPath)
    {
        ImportWadFile(new DiskPackageFile(wadPath));
    }

    private void ImportWadFile(PackageFile packageFile)
    {
        if (_project == null) return;

        try
        {
            var log = LogContext.Root.Sub(packageFile.Name);
            var importer = new WadImporter(log, packageFile);
            var wad = importer.Import();

            _project.AddWadFile(wad);
            Console.WriteLine($"Imported {wad.Metadata.Name} ({wad.NamespaceCount} resources)");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error importing {packageFile.Name}: {ex.Message}");
        }
    }

    private void LoadWadOnDemand(string wadName)
    {
        if (_loadingWadName != null) return;

        var packageFile = _project?.TakePendingWad(wadName);
        if (packageFile == null) return;

        _loadingWadName = wadName;
        Task.Run(() =>
        {
            try
            {
                var log = LogContext.Root.Sub(packageFile.Name);
                var importer = new WadImporter(log, packageFile);
                _wadLoadResult = importer.Import();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error importing {packageFile.Name}: {ex.Message}");
                _loadingWadName = null;
            }
        });
    }

    protected override void OnResize(ResizeEventArgs e)
    {
        base.OnResize(e);
        GL.Viewport(0, 0, FramebufferSize.X, FramebufferSize.Y);
        _imGuiController?.WindowResized(ClientSize.X, ClientSize.Y, FramebufferSize.X, FramebufferSize.Y);
    }

    protected override void OnUpdateFrame(FrameEventArgs args)
    {
        base.OnUpdateFrame(args);

        ShaderProgram.ProcessPendingReloads();
        _config.CheckAutoSave((float)args.Time);

        // Pick up completed lazy WAD load on main thread
        var loadedWad = _wadLoadResult;
        if (loadedWad != null)
        {
            _wadLoadResult = null;
            _project!.AddWadFile(loadedWad);
            _cachedWadGroups = null;
            _wadSelector.SelectWad(loadedWad);
            _loadingWadName = null;
            TwkHasher.SaveNewStrings();
            Console.WriteLine($"Imported {loadedWad.Metadata.Name} ({loadedWad.NamespaceCount} resources)");
        }

        if (_imGuiController != null)
        {
            _imGuiController.WindowResized(ClientSize.X, ClientSize.Y, FramebufferSize.X, FramebufferSize.Y);
            UpdateImGuiInput();
            _imGuiController.Update((float)args.Time);

            // Update active tab
            _activeTab?.OnUpdate((float)args.Time);

            if (_project != null)
            {
                RenderUI();
            }
        }
    }

    private void UpdateImGuiInput()
    {
        var io = ImGui.GetIO();
        var mousePos = MouseState.Position;
        io.MousePos = new System.Numerics.Vector2(mousePos.X, mousePos.Y);

        io.MouseDown[0] = MouseState.IsButtonDown(OpenTK.Windowing.GraphicsLibraryFramework.MouseButton.Left);
        io.MouseDown[1] = MouseState.IsButtonDown(OpenTK.Windowing.GraphicsLibraryFramework.MouseButton.Right);
        io.MouseDown[2] = MouseState.IsButtonDown(OpenTK.Windowing.GraphicsLibraryFramework.MouseButton.Middle);
    }

    protected override void OnRenderFrame(FrameEventArgs args)
    {
        base.OnRenderFrame(args);

        GL.Viewport(0, 0, FramebufferSize.X, FramebufferSize.Y);
        GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

        _imGuiController?.Render();
        SwapBuffers();
    }

    private void RenderUI()
    {
        if (_isLoading)
        {
            ImGui.SetNextWindowPos(new System.Numerics.Vector2(ClientSize.X / 2 - 150, ClientSize.Y / 2 - 50));
            ImGui.SetNextWindowSize(new System.Numerics.Vector2(300, 100));
            ImGui.Begin("Loading", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove);
            ImGui.Text(_loadingMessage);
            ImGui.End();
            return;
        }

        if (_showWelcomeScreen)
        {
            RenderWelcomeScreen();
            return;
        }

        // Menu bar
        float menuBarHeight = 0;
        if (ImGui.BeginMainMenuBar())
        {
            RenderMainMenu();
            ImGui.Text($"  |  FPS: {ImGui.GetIO().Framerate:F1}  ");

            ImGui.SetNextItemWidth(70);
            if (ImGui.Combo("##fpslimit", ref _selectedFpsIndex, _fpsOptions, _fpsOptions.Length))
            {
                bool vsync = _selectedFpsIndex == _fpsOptions.Length - 1;
                VSync = vsync ? VSyncMode.On : VSyncMode.Off;
                UpdateFrequency = _fpsValues[_selectedFpsIndex];
            }

            // Right-aligned debug menu
            float rightOffset = ImGui.GetWindowWidth();
            float debugMenuWidth = ImGui.CalcTextSize("Debug").X + ImGui.GetStyle().FramePadding.X * 2 + ImGui.GetStyle().ItemSpacing.X;
            ImGui.SameLine(rightOffset - debugMenuWidth);
            if (ImGui.BeginMenu("Debug"))
            {
                ImGui.Checkbox("Debug Ray", ref _config.LevelEditor.ShowDebugRay);
                ImGui.Checkbox("Debug Bounds", ref _config.LevelEditor.ShowDebugBounds);
                ImGui.Checkbox("Gizmo Bound", ref _config.LevelEditor.ShowGizmoBound);
                ImGui.Checkbox("Triangle Hit Info", ref _config.LevelEditor.ShowTriangleHitInfo);
                ImGui.EndMenu();
            }

            menuBarHeight = ImGui.GetWindowSize().Y;
            ImGui.EndMainMenuBar();
        }

        ProcessKeyboardShortcuts();

        if (ImGui.IsKeyPressed(ImGuiKey.Slash, false) && !ImGui.GetIO().WantTextInput)
        {
            _focusSearchBar = true;
        }

        float statusBarHeight = 24;
        float mainPanelHeight = ClientSize.Y - menuBarHeight - statusBarHeight;

        // Main area covering everything below the menu bar
        ImGui.SetNextWindowPos(new System.Numerics.Vector2(0, menuBarHeight));
        ImGui.SetNextWindowSize(new System.Numerics.Vector2(ClientSize.X, mainPanelHeight));
        ImGui.Begin("##main", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize
            | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoCollapse
            | ImGuiWindowFlags.NoBringToFrontOnFocus);

        // Left panel - WAD browser
        SplitPanel.StartFixed("archives", _config.PanelSizes, SplitSide.Left, 300);
        RenderWadBrowser();
        SplitPanel.End();

        // Right panel - editor content
        if (SplitPanel.StartFill("editor"))
        {
            if (_wadSelector.SelectedWad != null)
            {
                RenderCategoryTabs();
                ImGui.Separator();

                if (_activeTab != null)
                {
                    _activeTab.OnRenderUI();
                }
                else
                {
                    ImGui.TextDisabled("Select a category tab above");
                }
            }
            else
            {
                ImGui.Text("Project Overview");
                ImGui.Separator();
                RenderProjectView(ImGui.GetContentRegionAvail());
            }
        }
        SplitPanel.End();

        ImGui.End();

        // Status bar - undo history
        RenderStatusBar(menuBarHeight + mainPanelHeight, statusBarHeight);

        // Dialogs
        if (_showGltfImportDialog)
        {
            RenderGltfImportDialog();
        }
        if (_showGltfExportDialog)
        {
            RenderGltfExportDialog();
        }
        if (_showGltfReplaceDialog)
        {
            RenderGltfReplaceDialog();
        }
        if (_showCollisionGltfExportDialog)
        {
            RenderCollisionGltfExportDialog();
        }
        if (_showCollisionGltfReplaceDialog)
        {
            RenderCollisionGltfReplaceDialog();
        }
        if (_showBallHullGltfExportDialog)
        {
            RenderBallHullGltfExportDialog();
        }
        if (_showBallHullGltfReplaceDialog)
        {
            RenderBallHullGltfReplaceDialog();
        }
        if (_isImporting)
        {
            ImGui.OpenPopup("Importing...");
            if (ImGui.BeginPopupModal("Importing...", ref _isImporting, ImGuiWindowFlags.AlwaysAutoResize))
            {
                ImGui.Text("Importing WAD file, please wait...");
                ImGui.EndPopup();
            }
        }
    }

    private void RenderStatusBar(float y, float height)
    {
        if (_project == null) return;

        ImGui.SetNextWindowPos(new System.Numerics.Vector2(0, y));
        ImGui.SetNextWindowSize(new System.Numerics.Vector2(ClientSize.X, height));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new System.Numerics.Vector2(4, 2));
        ImGui.Begin("##statusbar", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize
            | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoCollapse
            | ImGuiWindowFlags.NoBringToFrontOnFocus);

        var history = _project.Commands.History;
        int count = Math.Min(history.Count, 15);

        ImGui.TextDisabled("History:");
        ImGui.SameLine();

        if (history.Count == 0)
        {
            ImGui.TextDisabled("(empty)");
        }
        else
        {
            for (int n = 0; n < count; n++)
            {
                int i = history.Count - 1 - n;
                if (n > 0) ImGui.SameLine();

                var desc = history[i].Description;
                if (desc.Length > 22)
                    desc = desc[..20] + "..";

                float alpha = n == 0 ? 1.0f : 0.5f + 0.5f * (1.0f - (float)n / (count - 1));
                ImGui.PushStyleColor(ImGuiCol.Button, new System.Numerics.Vector4(0.25f, 0.35f, 0.5f, alpha));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new System.Numerics.Vector4(0.35f, 0.45f, 0.6f, alpha));
                ImGui.SmallButton($"{desc}##undo_{i}");
                ImGui.PopStyleColor(2);
            }
        }

        ImGui.End();
        ImGui.PopStyleVar();
    }

    private void RenderMainMenu()
    {
        if (ImGui.BeginMenu("Edit"))
        {
            bool canUndo = _project!.Commands.CanUndo;
            if (!canUndo) ImGui.BeginDisabled();
            if (ImGui.MenuItem("Undo", "Ctrl+Z"))
            {
                _project.Commands.Undo();
            }
            if (!canUndo) ImGui.EndDisabled();
            ImGui.EndMenu();
        }
    }

    private void RenderCategoryTabs()
    {
        if (_wadSelector.SelectedWad == null) return;

        if (ImGui.BeginTabBar("CategoryTabs", ImGuiTabBarFlags.FittingPolicyScroll))
        {
            foreach (var category in _categoryTabs.Keys)
            {
                // Hide Level tab when WAD has no contexts
                if (category == ResourceTypeCategory.Level)
                {
                    var wad = _wadSelector.SelectedWad;
                    if (wad != null && wad.GetResourceCountByGroup("Contexts") == 0)
                        continue;
                }

                var displayName = WadResourceSelector.GetCategoryDisplayName(category);
                int count = GetCategoryResourceCount(category);

                var label = count > 0 ? $"{displayName} ({count})" : displayName;

                if (ImGui.BeginTabItem($"{label}###{category}"))
                {
                    if (_wadSelector.SelectedCategory != category)
                    {
                        _wadSelector.SelectCategory(category);
                    }
                    ImGui.EndTabItem();
                }
            }
            ImGui.EndTabBar();
        }
    }

    private int GetCategoryResourceCount(ResourceTypeCategory category)
    {
        var wad = _wadSelector.SelectedWad;
        if (wad == null) return 0;

        return category switch
        {
            ResourceTypeCategory.Organization => 0,
            ResourceTypeCategory.Level =>
                wad.GetResourceCountByGroup("Contexts") +
                wad.GetResourceCountByGroup("Instances"),
            ResourceTypeCategory.Objects =>
                wad.GetResourceCountByGroup("Instances") +
                wad.GetResourceCountByGroup("Objects"),
            ResourceTypeCategory.Tweaks => wad.TweakStore.Count,
            _ => wad.GetResourceCountByGroup(WadResourceSelector.GetGroupNameForCategory(category))
        };
    }

    private void ProcessKeyboardShortcuts()
    {
        var io = ImGui.GetIO();
        if (io.WantTextInput) return;

        // Undo
        if (io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.Z))
        {
            if (_project != null && _project.Commands.CanUndo)
            {
                _project.Commands.Undo();
            }
        }

        // Forward keyboard input to active tab
        ForwardKeyboardToActiveTab();
    }

    private void ForwardKeyboardToActiveTab()
    {
        if (_activeTab == null) return;

        var keysToCheck = new[]
        {
            ImGuiKey.Q, ImGuiKey.W, ImGuiKey.E, ImGuiKey.R, ImGuiKey.F, ImGuiKey.Escape
        };

        foreach (var key in keysToCheck)
        {
            if (ImGui.IsKeyPressed(key, false))
            {
                _activeTab.OnKeyboardInput(key, true);
            }
        }
    }

    private void RenderWadBrowser()
    {
        // Search input
        ImGui.SetNextItemWidth(-1);
        if (_focusSearchBar)
        {
            ImGui.SetKeyboardFocusHere();
            _focusSearchBar = false;
        }
        ImGui.InputTextWithHint("##resourceSearch", "Search resources... (press / to focus)", ref _resourceSearchFilter, 256);
        ImGui.Separator();

        float buttonSectionHeight = _wadSelector.SelectedWad != null ? 60 : 0;
        float availableHeight = ImGui.GetContentRegionAvail().Y - buttonSectionHeight;

        ImGui.BeginChild("AssetTree", new System.Numerics.Vector2(0, availableHeight), ImGuiChildFlags.None);

        RenderWadList();

        ImGui.EndChild();

    }

    private void RenderWadList()
    {
        var allNames = _project!.GetAllWadNames().ToList();
        if (_cachedWadGroups == null || _cachedWadCount != allNames.Count)
        {
            _cachedWadGroups = allNames
                .GroupBy(n => n.Length >= 4 ? n.Substring(0, 4) : n)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList());
            _cachedWadCount = allNames.Count;
        }

        foreach (var group in _cachedWadGroups)
        {
            string groupPrefix = group.Key;
            var namesInGroup = group.Value;

            if (namesInGroup.Count == 1)
            {
                ImGui.Indent();
                RenderWadListEntry(namesInGroup[0]);
                ImGui.Unindent();
                continue;
            }

            if (ImGui.TreeNodeEx($"{groupPrefix} ({namesInGroup.Count})###{groupPrefix}", ImGuiTreeNodeFlags.SpanAvailWidth))
            {
                foreach (var name in namesInGroup)
                    RenderWadListEntry(name);
                ImGui.TreePop();
            }
        }
    }

    private void RenderWadListEntry(string wadName)
    {
        bool isLoaded = _project!.IsWadLoaded(wadName);
        bool isLoading = _loadingWadName == wadName;
        bool isSelected = _wadSelector.SelectedWad?.Name == wadName;

        if (isLoading)
        {
            ImGui.TextDisabled($"{wadName} (loading...)");
        }
        else if (isLoaded)
        {
            if (ImGui.Selectable(wadName, isSelected))
            {
                var wad = _project.GetAllWadFiles().FirstOrDefault(w => w.Name == wadName);
                if (wad != null)
                    _wadSelector.SelectWad(wad);
            }
            if (ImGui.IsItemHovered())
            {
                var wad = _project.GetAllWadFiles().First(w => w.Name == wadName);
                var groups = wad.GetAvailableGroups().ToList();
                ImGui.SetTooltip($"{wad.NamespaceCount} resources\n{groups.Count} groups");
            }
        }
        else
        {
            ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(0.6f, 0.6f, 0.6f, 1f));
            if (ImGui.Selectable(wadName, false))
            {
                LoadWadOnDemand(wadName);
            }
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered())
            {
                var size = _project.GetPendingWadFileSize(wadName);
                ImGui.SetTooltip($"Click to load ({size:N0} bytes)");
            }
        }
    }

    private void RenderProjectView(System.Numerics.Vector2 contentSize)
    {
        ImGui.BeginChild("ProjectView", contentSize);

        ImGui.Text("God of War Editor");
        ImGui.Separator();
        ImGui.Spacing();

        var wads = _project!.GetAllWadFiles().ToList();
        var allNames = _project.GetAllWadNames().ToList();
        int pendingCount = allNames.Count - wads.Count;
        ImGui.Text($"WADs: {allNames.Count} total ({wads.Count} loaded{(pendingCount > 0 ? $", {pendingCount} pending" : "")})");

        if (allNames.Count > 0)
        {
            int totalResources = wads.Sum(w => w.AllResourceIds.Count());
            ImGui.Text($"Total Resources: {totalResources}");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            if (ImGui.BeginTable("##WadSummary", 3, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY, new System.Numerics.Vector2(0, 300)))
            {
                ImGui.TableSetupColumn("WAD");
                ImGui.TableSetupColumn("Resources");
                ImGui.TableSetupColumn("Contexts");
                ImGui.TableSetupScrollFreeze(0, 1);
                ImGui.TableHeadersRow();

                foreach (var wad in wads)
                {
                    ImGui.TableNextRow();
                    ImGui.TableSetColumnIndex(0);
                    if (ImGui.Selectable(wad.Name, false, ImGuiSelectableFlags.SpanAllColumns))
                    {
                        _wadSelector.SelectWad(wad);
                    }
                    ImGui.TableSetColumnIndex(1);
                    ImGui.Text(wad.NamespaceCount.ToString());
                    ImGui.TableSetColumnIndex(2);
                    ImGui.Text(wad.GetResourceCountByGroup("Contexts").ToString());
                }

                ImGui.EndTable();
            }
        }

        if (allNames.Count == 0)
        {
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.Text("Open game files directory:");
            PathInputWithHistory.Render("Game Files Directory", ref _gamePathInput,
                PathInputWithHistory.DialogMode.OpenFolder, null, "gamePath");

            ImGui.Spacing();

            bool pathValid = !string.IsNullOrEmpty(_gamePathInput) &&
                (Directory.Exists(_gamePathInput) || File.Exists(_gamePathInput));

            if (!pathValid) ImGui.BeginDisabled();
            if (ImGui.Button("Load", new System.Numerics.Vector2(120, 0)))
            {
                StartImportFromPath(_gamePathInput);
            }
            if (!pathValid) ImGui.EndDisabled();

            ImGui.Spacing();
            ImGui.TextDisabled("Select a directory containing WAD files, or drag and drop it onto this window.");
        }
        else
        {
        }

        ImGui.EndChild();
    }

    private void RenderWelcomeScreen()
    {
        float winW = 500, winH = 250;
        ImGui.SetNextWindowPos(new System.Numerics.Vector2(ClientSize.X / 2 - winW / 2, ClientSize.Y / 2 - winH / 2), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new System.Numerics.Vector2(winW, winH));
        ImGui.Begin("God of War Editor", ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoCollapse);

        ImGui.Text("Select a game files directory or a specific file to open.");
        ImGui.Spacing();
        ImGui.TextDisabled("Supported inputs:");
        ImGui.TextDisabled("  - Directory containing .WAD files (scanned recursively)");
        ImGui.TextDisabled("  - Individual .WAD, .TOC, or .BIN file");
        ImGui.TextDisabled("You can also drag and drop onto this window.");
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        PathInputWithHistory.Render("Game Files Directory", ref _gamePathInput,
            PathInputWithHistory.DialogMode.OpenFolder, null, "gamePath");

        ImGui.Spacing();

        bool pathValid = !string.IsNullOrEmpty(_gamePathInput) &&
            (Directory.Exists(_gamePathInput) || File.Exists(_gamePathInput));

        if (!pathValid) ImGui.BeginDisabled();
        if (ImGui.Button("Load", new System.Numerics.Vector2(120, 0)))
        {
            StartImportFromPath(_gamePathInput);
        }
        if (!pathValid) ImGui.EndDisabled();

        ImGui.End();
    }


    private void HandleExportGltfRequested(GowGameObjectInstance instance)
    {
        _gltfExportInstance = instance;
        _gltfExportPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            $"{instance.Metadata.Name ?? "export"}.glb");
        _gltfExportStatus = "";
        _showGltfExportDialog = true;
    }

    private void RenderGltfExportDialog()
    {
        ImGui.SetNextWindowSize(new System.Numerics.Vector2(500, 220), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowPos(new System.Numerics.Vector2(ClientSize.X / 2 - 250, ClientSize.Y / 2 - 110), ImGuiCond.FirstUseEver);

        if (ImGui.Begin("Export to GLTF", ref _showGltfExportDialog))
        {
            if (_gltfExportInstance != null)
            {
                ImGui.Text($"Instance: {_gltfExportInstance.Metadata.Name}");
                var proto = _gltfExportInstance.Prototype.Value;
                if (proto != null)
                    ImGui.Text($"Prototype: {proto.PrototypeData.Name}");
            }
            ImGui.Separator();

            PathInputWithHistory.Render("Output Path", ref _gltfExportPath,
                PathInputWithHistory.DialogMode.SaveFile, "glb", "gltf_export");

            ImGui.Spacing();

            if (!string.IsNullOrEmpty(_gltfExportStatus))
            {
                ImGui.TextColored(
                    _gltfExportStatus.StartsWith("Error") ? new System.Numerics.Vector4(1, 0.3f, 0.3f, 1) : new System.Numerics.Vector4(0.3f, 1, 0.3f, 1),
                    _gltfExportStatus);
            }

            ImGui.Separator();

            if (ImGui.Button("Export") && !string.IsNullOrEmpty(_gltfExportPath) && _gltfExportInstance != null)
            {
                try
                {
                    var inst = _gltfExportInstance;
                    var proto = inst.Prototype.Value;
                    var model = proto?.Model.Value;
                    if (proto == null || model == null)
                    {
                        _gltfExportStatus = "Error: instance has no prototype or model";
                    }
                    else
                    {
                        var meshes = model.Meshes;
                        if (meshes.Count == 0)
                        {
                            _gltfExportStatus = "Error: model has no meshes";
                        }
                        else
                        {
                            // Collect entities from prototype's group (entities are siblings of prototype, not instance)
                            var entities = new List<GowEditor.Core.Resources.GowEntityData>();
                            foreach (var entityRes in proto.EntityResources)
                                if (entityRes != null) entities.AddRange(entityRes.Entities);

                            GowEditor.Core.Export.GltfExporter.Export(
                                meshes[0]!,
                                model,
                                proto,
                                inst.Metadata.Name ?? "export",
                                _gltfExportPath,
                                entities.Count > 0 ? entities : null);
                            var entityInfo = entities.Count > 0 ? $" ({entities.Count} entities)" : "";
                            _gltfExportStatus = $"Exported to {_gltfExportPath}{entityInfo}";
                        }
                    }
                }
                catch (Exception ex)
                {
                    _gltfExportStatus = $"Error: {ex.Message}";
                    Console.WriteLine($"GLTF export error: {ex}");
                }
            }

            ImGui.SameLine();
            if (ImGui.Button("Cancel"))
            {
                _showGltfExportDialog = false;
                _gltfExportInstance = null;
            }

            ImGui.End();
        }
    }

    private void HandleReplaceGltfRequested(GowGameObjectInstance instance)
    {
        _gltfReplaceInstance = instance;
        _gltfReplacePath = "";
        _gltfReplaceStatus = "";
        _gltfReplaceSuccess = false;
        _gltfReplacePreview = null;
        _gltfReplacePreviewedPath = "";
        _gltfReplaceTextureMode = 0;
        _gltfReplaceNoTextures = false;
        _gltfReplaceCullSphere = false;

        // Determine if cull sphere replacement is available
        // MESH Flags bit 0x10 = BVH sphere tree → cannot replace cull sphere
        // Non-BVH without animations → fully available
        // Non-BVH with animations → visible but disabled (not yet implemented)
        // BVH → visible but disabled (uses BVH tree, not single cull sphere)
        var meshData = instance.Prototype.Value?.Model.Value?.Meshes.FirstOrDefault()?.MeshData;
        bool hasBvh = meshData != null && (meshData.Flags & 0x10) != 0;
        bool hasAnimations = instance.Prototype.Value?.Model.Value?.Animations.Count > 0;
        _gltfReplaceCullSphereVisible = meshData != null;
        _gltfReplaceCullSphereAvailable = meshData != null && !hasBvh && !hasAnimations;

        _showGltfReplaceDialog = true;
    }

    private void RenderGltfReplaceDialog()
    {
        ImGui.SetNextWindowSize(new System.Numerics.Vector2(550, 420), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowPos(new System.Numerics.Vector2(ClientSize.X / 2 - 275, ClientSize.Y / 2 - 210), ImGuiCond.FirstUseEver);

        if (ImGui.Begin("Replace Mesh from GLTF", ref _showGltfReplaceDialog))
        {
            if (_gltfReplaceInstance != null)
            {
                ImGui.Text($"Instance: {_gltfReplaceInstance.Metadata.Name}");
                var proto = _gltfReplaceInstance.Prototype.Value;
                if (proto != null)
                    ImGui.Text($"Prototype: {proto.PrototypeData.Name}");
            }
            ImGui.Separator();

            PathInputWithHistory.Render("GLTF Path", ref _gltfReplacePath,
                PathInputWithHistory.DialogMode.OpenFile, "glb,gltf", "gltf_replace");

            // Preview material info when path changes
            if (!string.IsNullOrEmpty(_gltfReplacePath) && File.Exists(_gltfReplacePath)
                && _gltfReplacePreviewedPath != _gltfReplacePath)
            {
                try
                {
                    var model = _gltfReplaceInstance?.Prototype.Value?.Model.Value;
                    if (model != null)
                    {
                        _gltfReplacePreview = GowEditor.Core.Replace.ModelReplacer.PreviewReplace(
                            _gltfReplacePath, model);
                    }
                }
                catch (Exception ex)
                {
                    _gltfReplacePreview = null;
                    Console.WriteLine($"Preview error: {ex.Message}");
                }
                _gltfReplacePreviewedPath = _gltfReplacePath;
            }

            // Replacement options
            if (_gltfReplacePreview?.Slots != null && _gltfReplacePreview.Value.Slots.Length > 0)
            {
                ImGui.Spacing();
                ImGui.Text("Replacement Options:");

                // Cull sphere checkbox
                if (_gltfReplaceCullSphereVisible)
                {
                    if (_gltfReplaceCullSphereAvailable)
                    {
                        ImGui.Checkbox("Replace bounding cull sphere", ref _gltfReplaceCullSphere);
                        if (ImGui.IsItemHovered())
                            ImGui.SetTooltip("Recompute cull sphere from new geometry.");
                    }
                    else
                    {
                        bool disabledVal = false;
                        ImGui.BeginDisabled();
                        ImGui.Checkbox("Replace bounding cull sphere", ref disabledVal);
                        ImGui.EndDisabled();
                        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        {
                            var meshFlags = _gltfReplaceInstance?.Prototype.Value?.Model.Value?.Meshes.FirstOrDefault()?.MeshData?.Flags ?? 0;
                            if ((meshFlags & 0x10) != 0)
                                ImGui.SetTooltip("Not available for BVH meshes (MESH flags bit 0x10).\nUses sphere tree, not single cull sphere.");
                            else
                                ImGui.SetTooltip("Not yet implemented for animated meshes.\nAnimation bounding spheres require per-frame analysis.");
                        }
                    }
                }

                // Texture replacement
                if (ImGui.Checkbox("Do not replace textures", ref _gltfReplaceNoTextures))
                {
                    // When toggled on, uncheck all individual slots
                    if (_gltfReplaceNoTextures)
                    {
                        var s = _gltfReplacePreview.Value.Slots;
                        for (int i = 0; i < s.Length; i++)
                            s[i].ReplaceTexture = false;
                    }
                }

                if (_gltfReplaceNoTextures) ImGui.BeginDisabled();

                ImGui.Combo("Texture Format", ref _gltfReplaceTextureMode,
                    new[] { "Palette 256 colors (PSMT8)", "Direct 32bpp (PSMCT32)" }, 2);

                ImGui.Spacing();

                var slots = _gltfReplacePreview.Value.Slots;
                for (int i = 0; i < slots.Length; i++)
                {
                    bool replace = slots[i].ReplaceTexture;
                    bool hasTexture = slots[i].HasGltfTexture;

                    if (!hasTexture) ImGui.BeginDisabled();
                    if (ImGui.Checkbox($"{slots[i].OriginalName}##texreplace{i}", ref replace))
                    {
                        slots[i].ReplaceTexture = replace;
                    }
                    if (!hasTexture) ImGui.EndDisabled();

                    ImGui.SameLine();
                    if (hasTexture)
                    {
                        var gltfName = slots[i].GltfMaterialName;
                        if (!string.IsNullOrEmpty(gltfName) && gltfName != slots[i].OriginalName)
                            ImGui.TextColored(new System.Numerics.Vector4(0.3f, 1, 0.3f, 1), $"<- {gltfName}");
                        else
                            ImGui.TextColored(new System.Numerics.Vector4(0.3f, 1, 0.3f, 1), "(has texture)");
                    }
                    else
                        ImGui.TextDisabled("(no texture in GLTF)");
                }

                if (_gltfReplaceNoTextures) ImGui.EndDisabled();
            }

            ImGui.Spacing();

            if (!string.IsNullOrEmpty(_gltfReplaceStatus))
            {
                ImGui.TextColored(
                    _gltfReplaceStatus.StartsWith("Error") ? new System.Numerics.Vector4(1, 0.3f, 0.3f, 1) : new System.Numerics.Vector4(0.3f, 1, 0.3f, 1),
                    _gltfReplaceStatus);
            }

            ImGui.Separator();

            if (ImGui.Button("Replace") && !string.IsNullOrEmpty(_gltfReplacePath) && _gltfReplaceInstance != null)
            {
                try
                {
                    var inst = _gltfReplaceInstance;
                    var proto = inst.Prototype.Value;
                    var model = proto?.Model.Value;
                    if (proto == null || model == null)
                    {
                        _gltfReplaceStatus = "Error: instance has no prototype or model";
                    }
                    else if (model.Meshes.Count == 0 || model.Meshes[0]?.MeshData == null)
                    {
                        _gltfReplaceStatus = "Error: model has no meshes";
                    }
                    else
                    {
                        // Build replace options from UI state
                        GowEditor.Core.Replace.ModelReplacer.ReplaceOptions? replaceOptions = null;
                        bool[] ? texReplaceFlags = null;
                        bool anyTexReplace = false;
                        if (_gltfReplacePreview?.Slots != null)
                        {
                            var slots = _gltfReplacePreview.Value.Slots;
                            texReplaceFlags = new bool[slots.Length];
                            for (int i = 0; i < slots.Length; i++)
                            {
                                texReplaceFlags[i] = slots[i].ReplaceTexture;
                                if (texReplaceFlags[i]) anyTexReplace = true;
                            }
                        }

                        if (anyTexReplace || _gltfReplaceCullSphere)
                        {
                            replaceOptions = new GowEditor.Core.Replace.ModelReplacer.ReplaceOptions
                            {
                                ReplaceTextures = anyTexReplace ? texReplaceFlags : null,
                                TextureMode = _gltfReplaceTextureMode == 0
                                    ? GowEditor.Core.Import.TextureImportMode.Palette256
                                    : GowEditor.Core.Import.TextureImportMode.Direct32bpp,
                                ReplaceCullSphere = _gltfReplaceCullSphere,
                            };
                        }

                        var mesh = model.Meshes[0]!;

                        // Snapshot state for undo before Replace modifies textures in-place
                        var oldMeshData = mesh.MeshData;
                        var oldDmaBuilder = mesh.DmaBuilder;
                        var oldTextures = new List<(GowEditor.Core.Resources.GowGfx gfx, GowEditor.Serialization.Gfx oldData,
                            GowEditor.Core.Resources.GowGfx? pal, GowEditor.Serialization.Gfx? oldPalData, Guid texId)>();
                        if (replaceOptions?.ReplaceTextures != null)
                        {
                            for (int i = 0; i < model.Materials.Count && i < replaceOptions.Value.ReplaceTextures.Length; i++)
                            {
                                if (!replaceOptions.Value.ReplaceTextures[i]) continue;
                                var matTex = model.Materials[i];
                                if (matTex?.Textures.Count > 0 && matTex.Textures[0] != null)
                                {
                                    var tex = matTex.Textures[0]!;
                                    var gfx = tex.Gfx.Value;
                                    var pal = tex.Pal.Value;
                                    if (gfx != null)
                                        oldTextures.Add((gfx, gfx.GfxData, pal, pal?.GfxData, tex.Id));
                                }
                            }
                        }
                        var oldCollisionShapes = new List<(GowEditor.Core.Resources.GowCollision coll, GowEditor.Core.Resources.ICollisionShape? shape)>();
                        foreach (var coll in proto.Collisions)
                        {
                            if (coll?.Shape is GowEditor.Core.Resources.CollisionBallHull)
                                oldCollisionShapes.Add((coll, coll.Shape));
                        }
                        var oldEntityMatrices = new List<(GowEditor.Core.Resources.GowEntity entityRes, GowEditor.Core.Resources.GowEntityData entity, System.Numerics.Matrix4x4 matrix)>();

                        var result = GowEditor.Core.Replace.ModelReplacer.Replace(
                            mesh.MeshData, model, proto, _gltfReplacePath, replaceOptions);

                        mesh.MeshData = result.NewMeshData;
                        mesh.DmaBuilder = GowEditor.Serialization.DmaVifBuilder.Default;
                        mesh.Metadata.IsDirty = true;
                        mesh.GeometryDirty = true;

                        // Invalidate GPU texture cache for replaced textures on active tab's renderer
                        if (replaceOptions?.ReplaceTextures != null && _activeTab != null)
                        {
                            for (int i = 0; i < model.Materials.Count && i < replaceOptions.Value.ReplaceTextures.Length; i++)
                            {
                                if (!replaceOptions.Value.ReplaceTextures[i]) continue;
                                var mat = model.Materials[i];
                                if (mat?.Textures.Count > 0 && mat.Textures[0] != null)
                                    _sharedRender?.TextureManager.InvalidateTexture(mat.Textures[0]!.Id);
                            }
                        }

                        // Apply collision replacements
                        if (result.ReplacedCollisions != null)
                        {
                            foreach (var (cdvName, newBallHull) in result.ReplacedCollisions)
                            {
                                foreach (var coll in proto.Collisions)
                                {
                                    if (coll?.Metadata.Name == cdvName &&
                                        coll.Shape is GowEditor.Core.Resources.CollisionBallHull)
                                    {
                                        coll.Shape = newBallHull;
                                        coll.Metadata.IsDirty = true;
                                        break;
                                    }
                                }
                            }
                        }

                        // Apply entity position updates
                        if (result.EntityUpdates != null)
                        {
                            int entityUpdateCount = 0;
                            foreach (var update in result.EntityUpdates)
                            {
                                foreach (var entityRes in proto.EntityResources)
                                {
                                    if (entityRes == null) continue;
                                    var entity = entityRes.Entities.FirstOrDefault(e => e.UniqueId == update.UniqueId);
                                    if (entity != null && update.NewMatrix.HasValue)
                                    {
                                        oldEntityMatrices.Add((entityRes, entity, entity.Matrix));
                                        entity.Matrix = update.NewMatrix.Value;
                                        entityRes.Metadata.IsDirty = true;
                                        entityUpdateCount++;
                                    }
                                }
                            }
                            if (entityUpdateCount > 0)
                                result.Warnings.Add($"Updated {entityUpdateCount} entity positions");
                        }

                        // Push undo command for the entire GLTF replace operation
                        var capturedSharedRender = _sharedRender;
                        _project!.Commands.Push("Replace mesh from GLTF", () =>
                        {
                            mesh.MeshData = oldMeshData;
                            mesh.DmaBuilder = oldDmaBuilder;
                            mesh.Metadata.IsDirty = true;
                            mesh.GeometryDirty = true;

                            foreach (var (gfx, oldData, pal, oldPalData, texId) in oldTextures)
                            {
                                gfx.GfxData = oldData;
                                gfx.Metadata.IsDirty = true;
                                if (pal != null && oldPalData != null)
                                {
                                    pal.GfxData = oldPalData;
                                    pal.Metadata.IsDirty = true;
                                }
                                capturedSharedRender?.TextureManager.InvalidateTexture(texId);
                            }

                            foreach (var (coll, oldShape) in oldCollisionShapes)
                            {
                                coll.Shape = oldShape;
                                coll.Metadata.IsDirty = true;
                            }

                            foreach (var (entityRes, entity, oldMatrix) in oldEntityMatrices)
                            {
                                entity.Matrix = oldMatrix;
                                entityRes.Metadata.IsDirty = true;
                            }
                        });

                        var warningText = result.Warnings.Count > 0
                            ? $" ({result.Warnings.Count} warnings)"
                            : "";
                        _gltfReplaceStatus = $"Replaced successfully{warningText}";
                        _gltfReplaceSuccess = true;

                        foreach (var warning in result.Warnings)
                            Console.WriteLine($"Replace warning: {warning}");
                    }
                }
                catch (Exception ex)
                {
                    _gltfReplaceStatus = $"Error: {ex.Message}";
                    _gltfReplaceSuccess = false;
                    Console.WriteLine($"GLTF replace error: {ex}");
                }
            }

            ImGui.SameLine();
            if (ImGui.Button("Cancel"))
            {
                _showGltfReplaceDialog = false;
                _gltfReplaceInstance = null;
            }

            if (_gltfReplaceSuccess && _gltfReplaceInstance != null)
            {
                ImGui.Spacing();
                ImGui.Separator();
                ImGui.Spacing();

                if (ImGui.Button("Export WAD"))
                {
                    try
                    {
                        var mesh = _gltfReplaceInstance.Prototype.Value?.Model.Value?.Meshes[0];
                        if (mesh != null)
                        {
                            var wad = _project?.GetWadForResource(mesh.Id);
                            if (wad != null)
                            {
                                var log = LogContext.Root.Sub("replace_export");
                                var ctx = new WadExportContext { Log = log, Wad = wad };
                                ctx.CollectDependencies(wad.NamespaceResources);
                                ctx.ValidateAgainstWad();

                                if (ctx.HasErrors)
                                {
                                    var errors = string.Join("; ", ctx.Issues.Select(i => i.Message));
                                    _gltfReplaceStatus = $"Export failed: {errors}";
                                }
                                else
                                {
                                    if (string.IsNullOrEmpty(_config.ExportDirectory))
                                    {
                                        _gltfReplaceStatus = "Select an export directory in WAD tab first.";
                                    }
                                    else
                                    {
                                        string wadName = Path.GetFileNameWithoutExtension(wad.SourcePath);
                                        string exportFileName = wadName + _config.ExportSuffix + ".WAD";
                                        string exportDir = Path.GetFullPath(_config.ExportDirectory.StartsWith('~')
                                            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                                                _config.ExportDirectory[1..].TrimStart('/'))
                                            : _config.ExportDirectory);
                                        string exportPath = Path.Combine(exportDir, exportFileName);

                                        var exporter = new WadExporter(ctx);
                                        exporter.ExportToFile(exportPath);
                                        _gltfReplaceStatus = $"WAD exported to: {exportPath}";
                                    }
                                }
                            }
                            else
                            {
                                _gltfReplaceStatus = "Error: could not find WAD for mesh";
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _gltfReplaceStatus = $"Export error: {ex.Message}";
                        Console.WriteLine($"WAD export error: {ex}");
                    }
                }
            }

            ImGui.End();
        }
    }

    private void HandleExportCollisionGltfRequested(GowCollision collision)
    {
        _collisionGltfExportCollision = collision;
        _collisionGltfExportPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            $"{collision.Metadata.Name ?? "collision"}.glb");
        _collisionGltfExportStatus = "";
        _showCollisionGltfExportDialog = true;
    }

    private void RenderCollisionGltfExportDialog()
    {
        ImGui.SetNextWindowSize(new System.Numerics.Vector2(500, 200), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowPos(new System.Numerics.Vector2(ClientSize.X / 2 - 250, ClientSize.Y / 2 - 100), ImGuiCond.FirstUseEver);

        if (ImGui.Begin("Export Collision to GLTF", ref _showCollisionGltfExportDialog))
        {
            if (_collisionGltfExportCollision != null)
                ImGui.Text($"Collision: {_collisionGltfExportCollision.Metadata.Name} ({_collisionGltfExportCollision.ShapeName})");

            ImGui.Separator();
            PathInputWithHistory.Render("Output Path", ref _collisionGltfExportPath,
                PathInputWithHistory.DialogMode.SaveFile, "glb", "collision_gltf_export");

            if (!string.IsNullOrEmpty(_collisionGltfExportStatus))
            {
                ImGui.TextColored(
                    _collisionGltfExportStatus.StartsWith("Error")
                        ? new System.Numerics.Vector4(1, 0.3f, 0.3f, 1)
                        : new System.Numerics.Vector4(0.3f, 1, 0.3f, 1),
                    _collisionGltfExportStatus);
            }

            ImGui.Separator();
            if (ImGui.Button("Export") && !string.IsNullOrEmpty(_collisionGltfExportPath) &&
                _collisionGltfExportCollision?.Shape is CollisionRibSheet ribSheet)
            {
                try
                {
                    GowEditor.Core.Export.CollisionGltfExporter.ExportRibSheet(ribSheet, _collisionGltfExportPath);
                    _collisionGltfExportStatus = $"Exported to {_collisionGltfExportPath}";
                }
                catch (Exception ex)
                {
                    _collisionGltfExportStatus = $"Error: {ex.Message}";
                    Console.WriteLine($"Collision GLTF export error: {ex}");
                }
            }

            ImGui.SameLine();
            if (ImGui.Button("Cancel"))
            {
                _showCollisionGltfExportDialog = false;
                _collisionGltfExportCollision = null;
            }

            ImGui.End();
        }
    }

    private void HandleReplaceCollisionGltfRequested(GowCollision collision)
    {
        _collisionGltfReplaceCollision = collision;
        _collisionGltfReplacePath = "";
        _collisionGltfReplaceStatus = "";
        _showCollisionGltfReplaceDialog = true;
    }

    private void RenderCollisionGltfReplaceDialog()
    {
        ImGui.SetNextWindowSize(new System.Numerics.Vector2(500, 250), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowPos(new System.Numerics.Vector2(ClientSize.X / 2 - 250, ClientSize.Y / 2 - 125), ImGuiCond.FirstUseEver);

        if (ImGui.Begin("Replace Collision from GLTF", ref _showCollisionGltfReplaceDialog))
        {
            if (_collisionGltfReplaceCollision != null)
                ImGui.Text($"Collision: {_collisionGltfReplaceCollision.Metadata.Name} ({_collisionGltfReplaceCollision.ShapeName})");

            ImGui.Separator();
            PathInputWithHistory.Render("GLTF Path", ref _collisionGltfReplacePath,
                PathInputWithHistory.DialogMode.OpenFile, "glb,gltf", "collision_gltf_replace");

            if (!string.IsNullOrEmpty(_collisionGltfReplaceStatus))
            {
                ImGui.TextColored(
                    _collisionGltfReplaceStatus.StartsWith("Error")
                        ? new System.Numerics.Vector4(1, 0.3f, 0.3f, 1)
                        : new System.Numerics.Vector4(0.3f, 1, 0.3f, 1),
                    _collisionGltfReplaceStatus);
            }

            ImGui.Separator();
            if (ImGui.Button("Replace") && !string.IsNullOrEmpty(_collisionGltfReplacePath) &&
                _collisionGltfReplaceCollision?.Shape is CollisionRibSheet originalRibSheet)
            {
                try
                {
                    var result = GowEditor.Core.Replace.CollisionRibSheetReplacer.Replace(
                        originalRibSheet, _collisionGltfReplacePath);

                    _collisionGltfReplaceCollision.Shape = result.NewRibSheet;
                    _collisionGltfReplaceCollision.Metadata.IsDirty = true;

                    var warningText = result.Warnings.Count > 0
                        ? $"\nWarnings:\n{string.Join("\n", result.Warnings)}"
                        : "";
                    _collisionGltfReplaceStatus = $"Replaced: {result.NewRibSheet.Triangles.Length} tris, " +
                        $"{result.NewRibSheet.Vertices.Length} verts, " +
                        $"{result.NewRibSheet.Zones.Length} zones{warningText}";
                }
                catch (Exception ex)
                {
                    _collisionGltfReplaceStatus = $"Error: {ex.Message}";
                    Console.WriteLine($"Collision GLTF replace error: {ex}");
                }
            }

            ImGui.SameLine();
            if (ImGui.Button("Cancel"))
            {
                _showCollisionGltfReplaceDialog = false;
                _collisionGltfReplaceCollision = null;
            }

            ImGui.End();
        }
    }

    private void HandleExportBallHullGltfRequested(GowGameObjectPrototype proto)
    {
        _ballHullGltfExportProto = proto;
        _ballHullGltfExportPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            $"{proto.PrototypeData.Name}_collision.glb");
        _ballHullGltfExportStatus = "";
        _showBallHullGltfExportDialog = true;
    }

    private void RenderBallHullGltfExportDialog()
    {
        ImGui.SetNextWindowPos(new System.Numerics.Vector2(ClientSize.X / 2 - 250, ClientSize.Y / 2 - 100), ImGuiCond.FirstUseEver);
        if (ImGui.Begin("Export Collision to GLTF", ref _showBallHullGltfExportDialog))
        {
            if (_ballHullGltfExportProto != null)
                ImGui.Text($"Object: {_ballHullGltfExportProto.PrototypeData.Name}");

            PathInputWithHistory.Render("Output Path", ref _ballHullGltfExportPath,
                PathInputWithHistory.DialogMode.SaveFile, "glb", "ballhull_gltf_export");

            if (!string.IsNullOrEmpty(_ballHullGltfExportStatus))
                ImGui.TextColored(
                    _ballHullGltfExportStatus.StartsWith("Error")
                        ? new System.Numerics.Vector4(1, 0, 0, 1)
                        : new System.Numerics.Vector4(0, 1, 0, 1),
                    _ballHullGltfExportStatus);

            if (ImGui.Button("Export") && !string.IsNullOrEmpty(_ballHullGltfExportPath) && _ballHullGltfExportProto != null)
            {
                try
                {
                    GowEditor.Core.Export.GltfExporter.ExportCollisionOnly(_ballHullGltfExportProto, _ballHullGltfExportPath);
                    _ballHullGltfExportStatus = $"Exported to {_ballHullGltfExportPath}";
                }
                catch (Exception ex)
                {
                    _ballHullGltfExportStatus = $"Error: {ex.Message}";
                    Console.WriteLine($"BallHull GLTF export error: {ex}");
                }
            }

            ImGui.SameLine();
            if (ImGui.Button("Cancel"))
            {
                _showBallHullGltfExportDialog = false;
                _ballHullGltfExportProto = null;
            }

            ImGui.End();
        }
    }

    private void HandleReplaceBallHullGltfRequested(GowGameObjectPrototype proto)
    {
        _ballHullGltfReplaceProto = proto;
        _ballHullGltfReplacePath = "";
        _ballHullGltfReplaceStatus = "";
        _showBallHullGltfReplaceDialog = true;
    }

    private void RenderBallHullGltfReplaceDialog()
    {
        ImGui.SetNextWindowPos(new System.Numerics.Vector2(ClientSize.X / 2 - 250, ClientSize.Y / 2 - 125), ImGuiCond.FirstUseEver);
        if (ImGui.Begin("Replace Collision from GLTF", ref _showBallHullGltfReplaceDialog))
        {
            if (_ballHullGltfReplaceProto != null)
                ImGui.Text($"Object: {_ballHullGltfReplaceProto.PrototypeData.Name}");

            PathInputWithHistory.Render("GLTF Path", ref _ballHullGltfReplacePath,
                PathInputWithHistory.DialogMode.OpenFile, "glb,gltf", "ballhull_gltf_replace");

            if (!string.IsNullOrEmpty(_ballHullGltfReplaceStatus))
                ImGui.TextColored(
                    _ballHullGltfReplaceStatus.StartsWith("Error")
                        ? new System.Numerics.Vector4(1, 0, 0, 1)
                        : new System.Numerics.Vector4(0, 1, 0, 1),
                    _ballHullGltfReplaceStatus);

            if (ImGui.Button("Replace") && !string.IsNullOrEmpty(_ballHullGltfReplacePath) && _ballHullGltfReplaceProto != null)
            {
                try
                {
                    var result = GowEditor.Core.Replace.ModelReplacer.ReplaceCollisionOnly(
                        _ballHullGltfReplaceProto, _ballHullGltfReplacePath);

                    foreach (var (cdvName, newBallHull) in result.ReplacedCollisions)
                    {
                        foreach (var coll in _ballHullGltfReplaceProto.Collisions)
                        {
                            if (coll?.Metadata.Name == cdvName &&
                                coll.Shape is GowEditor.Core.Resources.CollisionBallHull)
                            {
                                coll.Shape = newBallHull;
                                coll.Metadata.IsDirty = true;
                                break;
                            }
                        }
                    }

                    var statusParts = new List<string>();
                    foreach (var w in result.Warnings) statusParts.Add(w);
                    _ballHullGltfReplaceStatus = string.Join("; ", statusParts);
                }
                catch (Exception ex)
                {
                    _ballHullGltfReplaceStatus = $"Error: {ex.Message}";
                    Console.WriteLine($"BallHull GLTF replace error: {ex}");
                }
            }

            ImGui.SameLine();
            if (ImGui.Button("Cancel"))
            {
                _showBallHullGltfReplaceDialog = false;
                _ballHullGltfReplaceProto = null;
            }

            ImGui.End();
        }
    }

    private void RenderGltfImportDialog()
    {
        ImGui.SetNextWindowSize(new System.Numerics.Vector2(550, 550), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowPos(new System.Numerics.Vector2(ClientSize.X / 2 - 275, ClientSize.Y / 2 - 275), ImGuiCond.FirstUseEver);

        if (ImGui.Begin("Import GLTF/GLB", ref _showGltfImportDialog))
        {
            // Target WAD selection
            ImGui.Text("Target WAD:");
            if (_project != null)
            {
                var wads = _project.GetAllWadFiles().ToList();
                var wadNames = wads.Select(w => w.Name).ToArray();
                int selectedIdx = _gltfTargetWad != null ? wads.IndexOf(_gltfTargetWad) : -1;
                if (selectedIdx < 0)
                {
                    selectedIdx = 0;
                    if (wads.Count > 0) _gltfTargetWad = wads[0];
                }
                if (ImGui.Combo("##targetwad", ref selectedIdx, wadNames, wadNames.Length))
                {
                    _gltfTargetWad = wads[selectedIdx];
                }
            }

            ImGui.Separator();

            // File path
            PathInputWithHistory.Render("GLTF/GLB Path", ref _gltfImportPath,
                PathInputWithHistory.DialogMode.OpenFile, "gltf,glb", "gltfImport");

            ImGui.Spacing();

            // Object name
            ImGui.InputText("Object Name", ref _gltfObjectName, 20);
            ImGui.InputText("Instance Name", ref _gltfInstanceName, 24);

            // Texture mode
            ImGui.Combo("Texture Format", ref _gltfTextureMode,
                new[] { "Palette 256 colors (PSMT8)", "Direct 32bpp (PSMCT32)" }, 2);

            // Server type for non-skinned primitives
            ImGui.Combo("Server Type", ref _gltfServerType,
                new[] { "0x1D Tri (Static)", "0x0E STri (Dynamic)" }, 2);

            ImGui.Checkbox("Extended Precision (32-bit UV/Position)", ref _gltfAllowExtendedPrecision);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Auto-upgrade UV/Position to 32-bit per VIF chunk when 16-bit would overflow.\nRequired for large meshes with UV > 8.0 or positions > 2048.");

            ImGui.Checkbox("UV Island Shift", ref _gltfUvShiftEnabled);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Shift UV islands by integer amounts to fit GS texel limit (+-2047).\nSafe with REPEAT wrap mode. Reduces need for 32-bit UVs.");

            ImGui.BeginDisabled();
            ImGui.Checkbox("Per-Part BVH Culling (broken)", ref _gltfEnableBvh);
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip("BROKEN: BVH tree layout and coordinate space do not match game format.\nBuild BVH sphere tree for per-part frustum culling (bit 0x10 in mesh flags).");
            ImGui.EndDisabled();
            if (_gltfEnableBvh)
            {
                ImGui.Indent();
                ImGui.BeginDisabled();
                ImGui.Checkbox("Spatial Partition (broken)", ref _gltfPartitionEnabled);
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGui.SetTooltip("BROKEN: Split static mesh into grid cells for per-part BVH.");
                if (_gltfPartitionEnabled)
                {
                    ImGui.SameLine();
                    ImGui.SetNextItemWidth(100);
                    ImGui.SliderInt("Levels", ref _gltfPartitionLevels, 2, 4);
                }
                ImGui.EndDisabled();
                ImGui.Unindent();
            }

            ImGui.BeginDisabled();
            ImGui.Checkbox("Per-Primitive Group BBox (broken)", ref _gltfEnableGroupBbox);
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip("BROKEN: BBoxes are computed in wrong coordinate space.\nShould be in combined-transform space: (vertex + STROW/16) * upper3x3.");
            ImGui.EndDisabled();

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Text("Transform:");

            ImGui.DragFloat3("Position", ref _gltfPosition, 0.1f);
            ImGui.DragFloat3("Rotation (rad)", ref _gltfRotation, 0.01f);
            ImGui.DragFloat("Scale", ref _gltfScaleValue, 0.01f, 0.001f, 1000f);

            ImGui.Spacing();
            ImGui.Separator();

            // Preview info + texture/material naming
            if (!string.IsNullOrEmpty(_gltfImportPath) && File.Exists(_gltfImportPath))
            {
                ImGui.TextColored(new System.Numerics.Vector4(0.3f, 1, 0.3f, 1), "File found");

                // Parse GLTF for preview when path changes
                if (_gltfPreviewedPath != _gltfImportPath)
                {
                    // Derive default names from filename (lowercase, no extension)
                    var baseName = Path.GetFileNameWithoutExtension(_gltfImportPath).ToLowerInvariant();
                    _gltfObjectName = baseName;
                    _gltfInstanceName = "go" + baseName;

                    try
                    {
                        var preview = GltfParser.Parse(_gltfImportPath);
                        _gltfTextureNames = preview.Textures.Select(t => t.Name).ToArray();
                        _gltfMaterialNames = preview.Materials.Select(m => m.Name).ToArray();
                        _gltfPreviewedPath = _gltfImportPath;
                    }
                    catch
                    {
                        _gltfTextureNames = Array.Empty<string>();
                        _gltfMaterialNames = Array.Empty<string>();
                        _gltfPreviewedPath = _gltfImportPath;
                    }
                }

                // Texture name overrides
                if (_gltfTextureNames.Length > 0)
                {
                    ImGui.Spacing();
                    if (ImGui.TreeNode($"Textures ({_gltfTextureNames.Length})###texnames"))
                    {
                        for (int i = 0; i < _gltfTextureNames.Length; i++)
                        {
                            ImGui.InputText($"##tex{i}", ref _gltfTextureNames[i], 20);
                        }
                        ImGui.TreePop();
                    }
                }

                // Material name overrides
                if (_gltfMaterialNames.Length > 0)
                {
                    if (ImGui.TreeNode($"Materials ({_gltfMaterialNames.Length})###matnames"))
                    {
                        for (int i = 0; i < _gltfMaterialNames.Length; i++)
                        {
                            ImGui.InputText($"##mat{i}", ref _gltfMaterialNames[i], 20);
                        }
                        ImGui.TreePop();
                    }
                }
            }
            else if (!string.IsNullOrEmpty(_gltfImportPath))
            {
                ImGui.TextColored(new System.Numerics.Vector4(1, 0.3f, 0.3f, 1), "File not found");
                _gltfPreviewedPath = "";
            }

            if (!string.IsNullOrEmpty(_gltfImportStatus))
            {
                var color = _gltfImportStatus.StartsWith("Error")
                    ? new System.Numerics.Vector4(1, 0.3f, 0.3f, 1)
                    : new System.Numerics.Vector4(0.3f, 1, 0.3f, 1);
                ImGui.TextColored(color, _gltfImportStatus);
            }

            ImGui.Spacing();

            bool canImport = !string.IsNullOrEmpty(_gltfImportPath) && File.Exists(_gltfImportPath)
                && !string.IsNullOrEmpty(_gltfObjectName) && _gltfTargetWad != null;

            if (!canImport) ImGui.BeginDisabled();
            if (ImGui.Button("Import"))
            {
                try
                {
                    // Build name override dictionaries from edited names
                    Dictionary<int, string>? texOverrides = null;
                    if (_gltfTextureNames.Length > 0)
                    {
                        texOverrides = new Dictionary<int, string>();
                        for (int i = 0; i < _gltfTextureNames.Length; i++)
                            texOverrides[i] = _gltfTextureNames[i];
                    }
                    Dictionary<int, string>? matOverrides = null;
                    if (_gltfMaterialNames.Length > 0)
                    {
                        matOverrides = new Dictionary<int, string>();
                        for (int i = 0; i < _gltfMaterialNames.Length; i++)
                            matOverrides[i] = _gltfMaterialNames[i];
                    }

                    var options = new GltfImporter.ImportOptions
                    {
                        FilePath = _gltfImportPath,
                        ObjectName = _gltfObjectName,
                        InstanceName = _gltfInstanceName,
                        TextureMode = _gltfTextureMode == 0 ? TextureImportMode.Palette256 : TextureImportMode.Direct32bpp,
                        Position = _gltfPosition,
                        Rotation = _gltfRotation,
                        Scale = _gltfScaleValue,
                        TextureNameOverrides = texOverrides,
                        MaterialNameOverrides = matOverrides,
                        ServerType = _gltfServerType == 0 ? (ushort)0x1D : (ushort)0x0E,
                        DmaBuilder = GowEditor.Serialization.DmaVifBuilder.Default,
                        AllowExtendedPrecision = _gltfAllowExtendedPrecision,
                        UvShiftEnabled = _gltfUvShiftEnabled,
                        PartitionLevels = (_gltfEnableBvh && _gltfPartitionEnabled) ? _gltfPartitionLevels : 0,
                        EnableBvh = _gltfEnableBvh,
                        EnableGroupBbox = _gltfEnableGroupBbox,
                    };

                    var result = GltfImporter.Import(options);
                    var newResources = GltfImporter.InsertIntoWad(_gltfTargetWad!, result);

                    // Register newly created resources in the project's global resource manager
                    foreach (var resource in newResources)
                        _project!.Resources.Add(resource);

                    _gltfImportStatus = $"Imported '{result.ObjectName}' ({result.ResourceCount} resources)";
                    _gltfTargetWad!.InvalidateCaches();
                    _cachedWadGroups = null;

                    // Refresh the active tab if it's viewing the same WAD
                    if (_activeTab != null && _activeTab.CurrentWad == _gltfTargetWad)
                    {
                        _activeTab.OnDeactivate();
                        _activeTab.OnActivate(_gltfTargetWad);
                    }
                }
                catch (Exception ex)
                {
                    _gltfImportStatus = $"Error: {ex.Message}";
                    Console.WriteLine($"[GLTF Import] Error: {ex}");
                }
            }
            if (!canImport) ImGui.EndDisabled();

            ImGui.SameLine();
            if (ImGui.Button("Close"))
            {
                _showGltfImportDialog = false;
            }

            ImGui.End();
        }
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        _imGuiController?.PressChar((char)e.Unicode);
    }

    protected override void OnKeyDown(KeyboardKeyEventArgs e)
    {
        base.OnKeyDown(e);
        var io = ImGui.GetIO();
        io.AddKeyEvent(TranslateKey(e.Key), true);
        UpdateKeyModifiers(io, e.Key, true);
    }

    protected override void OnKeyUp(KeyboardKeyEventArgs e)
    {
        base.OnKeyUp(e);
        var io = ImGui.GetIO();
        io.AddKeyEvent(TranslateKey(e.Key), false);
        UpdateKeyModifiers(io, e.Key, false);
    }

    private static void UpdateKeyModifiers(ImGuiIOPtr io, OpenTK.Windowing.GraphicsLibraryFramework.Keys key, bool pressed)
    {
        if (key is OpenTK.Windowing.GraphicsLibraryFramework.Keys.LeftControl or OpenTK.Windowing.GraphicsLibraryFramework.Keys.RightControl)
            io.AddKeyEvent(ImGuiKey.ModCtrl, pressed);
        else if (key is OpenTK.Windowing.GraphicsLibraryFramework.Keys.LeftShift or OpenTK.Windowing.GraphicsLibraryFramework.Keys.RightShift)
            io.AddKeyEvent(ImGuiKey.ModShift, pressed);
        else if (key is OpenTK.Windowing.GraphicsLibraryFramework.Keys.LeftAlt or OpenTK.Windowing.GraphicsLibraryFramework.Keys.RightAlt)
            io.AddKeyEvent(ImGuiKey.ModAlt, pressed);
        else if (key is OpenTK.Windowing.GraphicsLibraryFramework.Keys.LeftSuper or OpenTK.Windowing.GraphicsLibraryFramework.Keys.RightSuper)
            io.AddKeyEvent(ImGuiKey.ModSuper, pressed);
    }

    private static ImGuiKey TranslateKey(OpenTK.Windowing.GraphicsLibraryFramework.Keys key)
    {
        return key switch
        {
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.Tab => ImGuiKey.Tab,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.Left => ImGuiKey.LeftArrow,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.Right => ImGuiKey.RightArrow,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.Up => ImGuiKey.UpArrow,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.Down => ImGuiKey.DownArrow,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.PageUp => ImGuiKey.PageUp,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.PageDown => ImGuiKey.PageDown,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.Home => ImGuiKey.Home,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.End => ImGuiKey.End,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.Insert => ImGuiKey.Insert,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.Delete => ImGuiKey.Delete,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.Backspace => ImGuiKey.Backspace,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.Space => ImGuiKey.Space,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.Enter => ImGuiKey.Enter,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.Escape => ImGuiKey.Escape,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.LeftShift => ImGuiKey.LeftShift,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.LeftControl => ImGuiKey.LeftCtrl,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.LeftAlt => ImGuiKey.LeftAlt,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.RightShift => ImGuiKey.RightShift,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.RightControl => ImGuiKey.RightCtrl,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.RightAlt => ImGuiKey.RightAlt,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.A => ImGuiKey.A,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.B => ImGuiKey.B,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.C => ImGuiKey.C,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.D => ImGuiKey.D,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.E => ImGuiKey.E,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.F => ImGuiKey.F,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.G => ImGuiKey.G,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.H => ImGuiKey.H,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.I => ImGuiKey.I,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.J => ImGuiKey.J,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.K => ImGuiKey.K,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.L => ImGuiKey.L,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.M => ImGuiKey.M,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.N => ImGuiKey.N,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.O => ImGuiKey.O,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.P => ImGuiKey.P,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.Q => ImGuiKey.Q,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.R => ImGuiKey.R,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.S => ImGuiKey.S,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.T => ImGuiKey.T,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.U => ImGuiKey.U,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.V => ImGuiKey.V,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.W => ImGuiKey.W,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.X => ImGuiKey.X,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.Y => ImGuiKey.Y,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.Z => ImGuiKey.Z,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.F1 => ImGuiKey.F1,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.F2 => ImGuiKey.F2,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.F3 => ImGuiKey.F3,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.F4 => ImGuiKey.F4,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.F5 => ImGuiKey.F5,
            OpenTK.Windowing.GraphicsLibraryFramework.Keys.Slash => ImGuiKey.Slash,
            _ => ImGuiKey.None
        };
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        _imGuiController?.MouseScroll(new System.Numerics.Vector2(e.OffsetX, e.OffsetY));
    }

    protected override void OnUnload()
    {
        base.OnUnload();

        _config.SaveIfChanged();

        if (_packageLoader is IDisposable loaderDisposable)
            loaderDisposable.Dispose();
        _packageLoader = null;

        // Dispose all tabs (before shared resources, since tabs reference them)
        // Use Distinct() since the same tab instance may be registered under multiple categories
        foreach (var tab in _categoryTabs.Values.Distinct())
        {
            tab.Dispose();
        }
        _categoryTabs.Clear();

        _sharedRender?.Dispose();
        _sharedRender = null;

        if (_clipboardTextPtr != IntPtr.Zero)
        {
            Marshal.FreeCoTaskMem(_clipboardTextPtr);
            _clipboardTextPtr = IntPtr.Zero;
        }

        _imGuiController?.Dispose();
    }
}
