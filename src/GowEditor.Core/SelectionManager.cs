namespace GowEditor.Core;

/// Manages selection state for the editor
/// Supports single and multi-selection of resources
public class SelectionManager
{
    private HashSet<Guid> _selectedIds = new();
    private Guid? _primarySelection = null;

    public event Action? SelectionChanged;

    /// Selects a resource. If addToSelection is true, adds to existing selection.
    /// Otherwise, replaces the current selection.
    public void Select(Guid id, bool addToSelection = false)
    {
        if (!addToSelection)
            _selectedIds.Clear();

        _selectedIds.Add(id);
        _primarySelection = id;
        SelectionChanged?.Invoke();
    }

    /// Clears all selections
    public void Clear()
    {
        if (_selectedIds.Count > 0)
        {
            _selectedIds.Clear();
            _primarySelection = null;
            SelectionChanged?.Invoke();
        }
    }

}
