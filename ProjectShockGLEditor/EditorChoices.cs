using ImGuiNET;
using ProjectShockGL;

namespace ProjectShockGLEditor;

internal static class EditorChoices
{
    private static string _targetSearch = "";

    internal static string[] GetObjectNames(World world)
    {
        return world.GetAllObjects(includePending: true)
            .Select(obj => obj.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    internal static string? ChooseValue(string id, string current, string[] choices, bool searchable = false, string searchHint = "Search targets...")
    {
        if (choices.Length == 0)
        {
            return null;
        }

        ImGui.SameLine();

        if (!ImGui.BeginCombo(id, "", ImGuiComboFlags.NoPreview))
        {
            return null;
        }

        if (searchable)
        {
            if (ImGui.IsWindowAppearing())
            {
                _targetSearch = "";
                ImGui.SetKeyboardFocusHere();
            }

            ImGui.SetNextItemWidth(220);
            ImGui.InputTextWithHint("##TargetSearch", searchHint, ref _targetSearch, 256);
        }

        var search = searchable ? _targetSearch.Trim() : "";
        var hasMatches = false;
        string? choice = null;

        foreach (var value in choices)
        {
            if (!value.Contains(search, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            hasMatches = true;
            
            var selected = value == current;

            if (ImGui.Selectable(value, selected) && !selected)
            {
                choice = value;
            }

            if (selected && !searchable)
            {
                ImGui.SetItemDefaultFocus();
            }
        }

        if (!hasMatches)
        {
            ImGui.TextDisabled("No matching targets");
        }

        ImGui.EndCombo();
        
        return choice;
    }

}
