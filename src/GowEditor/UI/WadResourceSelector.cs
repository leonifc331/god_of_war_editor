using GowEditor.Core;

namespace GowEditor.UI;

/// Resource type categories for organizing WAD resources in the UI
public enum ResourceTypeCategory
{
    All,           // Show all resources (no filter)
    Level,         // Level editor: full scene with contexts/instances
    Objects,       // Objects editor: single instance preview
    Models,        // GowModel
    Meshes,        // GowMesh
    Materials,     // GowMaterial
    Textures,      // GowTexture
    Graphics,      // GowGfx (raw pixel data)
    Animations,    // GowAnimation
    Collision,     // GowCollision
    Entities,      // GowEntity
    Scripts,       // GowScript
    SoundBanks,    // GowSoundBank
    Tweaks,        // GowTweak
    CombatFiles,   // GowCombatFile
    Organization,  // WAD structure/tag management (special tab)
    Other          // Uncategorized
}

/// Manages WAD and resource selection state with events for UI coordination
public class WadResourceSelector
{
    private WadFile? _selectedWad;
    private ResourceTypeCategory _selectedCategory = ResourceTypeCategory.All;

    ///Currently selected WAD file
    public WadFile? SelectedWad => _selectedWad;

    ///Currently selected resource type category/tab
    public ResourceTypeCategory SelectedCategory => _selectedCategory;

    // Events for UI coordination
    public event Action<WadFile?>? WadChanged;
    public event Action<ResourceTypeCategory>? CategoryChanged;
    public event Action<Resource?>? ResourceSelected;

    /// Select a WAD file. Resets category and resource selection.
    public void SelectWad(WadFile? wad)
    {
        if (_selectedWad == wad) return;

        _selectedWad = wad;
        _selectedCategory = ResourceTypeCategory.All;
        WadChanged?.Invoke(wad);
        CategoryChanged?.Invoke(_selectedCategory);
        ResourceSelected?.Invoke(null);
    }

    /// Select a resource type category/tab
    public void SelectCategory(ResourceTypeCategory category)
    {
        if (_selectedCategory == category) return;

        _selectedCategory = category;
        // Don't clear resource selection - keep showing it if still valid

        CategoryChanged?.Invoke(category);
    }

    /// Get display name for a category
    public static string GetCategoryDisplayName(ResourceTypeCategory category)
    {
        return category switch
        {
            ResourceTypeCategory.All => "All",
            ResourceTypeCategory.Level => "Level",
            ResourceTypeCategory.Objects => "Objects",
            ResourceTypeCategory.Models => "Models",
            ResourceTypeCategory.Meshes => "Meshes",
            ResourceTypeCategory.Materials => "Materials",
            ResourceTypeCategory.Textures => "Textures",
            ResourceTypeCategory.Graphics => "Graphics",
            ResourceTypeCategory.Animations => "Animations",
            ResourceTypeCategory.Collision => "Collision",
            ResourceTypeCategory.Entities => "Entities",
            ResourceTypeCategory.Scripts => "Scripts",
            ResourceTypeCategory.SoundBanks => "Sounds",
            ResourceTypeCategory.Tweaks => "Tweaks",
            ResourceTypeCategory.CombatFiles => "AI",
            ResourceTypeCategory.Organization => "WAD",
            ResourceTypeCategory.Other => "Other",
            _ => category.ToString()
        };
    }

    /// Map category to resource group name
    /// Note: Scene category is special - it combines Contexts and Instances
    public static string GetGroupNameForCategory(ResourceTypeCategory category)
    {
        return category switch
        {
            ResourceTypeCategory.Graphics => "Graphics",
            ResourceTypeCategory.Textures => "Textures",
            ResourceTypeCategory.Materials => "Materials",
            ResourceTypeCategory.Meshes => "Meshes",
            ResourceTypeCategory.Models => "Models",
            ResourceTypeCategory.Level => "Objects",
            ResourceTypeCategory.Objects => "Objects",
            ResourceTypeCategory.Collision => "Collision",
            ResourceTypeCategory.Animations => "Animations",
            ResourceTypeCategory.Tweaks => "Tweaks",
            ResourceTypeCategory.CombatFiles => "Combat Files",
            ResourceTypeCategory.Entities => "Entities",
            ResourceTypeCategory.SoundBanks => "Sound Banks",
            ResourceTypeCategory.Scripts => "Scripts",
            ResourceTypeCategory.Other => "Other",
            _ => "Other"
        };
    }
}
