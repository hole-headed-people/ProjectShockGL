using System.Numerics;
using ImGuiNET;
using ProjectShockGL.Core;

namespace ProjectShockGLEditor;

internal static class ShaderReference
{
    private static string _search = "";

    internal static string FormatStages(ShaderStage stages) => stages switch
    {
        ShaderStage.Vertex | ShaderStage.Pixel => "Vertex / Pixel",
        ShaderStage.Vertex => "Vertex",
        ShaderStage.Pixel => "Pixel",
        _ => "Unavailable"
    };

    internal static string FormatSignature(ShaderBuiltinFunction function, ShaderBuiltinSignature signature)
    {
        return $"{function.Name}({string.Join(", ", signature.Parameters)}): {signature.ReturnType}";
    }

    internal static ShaderBuiltinFunction[] FindFunctions(string query)
    {
        return ShaderBuiltinCatalog.Functions.Values.Where(entry =>
                Matches(query, entry.Name, entry.Description, FormatStages(entry.Stages), entry.Example.Source, entry.Example.Description) ||
                entry.Signatures.Any(signature => Matches(query, FormatSignature(entry, signature))))
            .OrderBy(entry => entry.Name, StringComparer.Ordinal).ToArray();
    }

    internal static ShaderBuiltinData[] FindData(string query)
    {
        return ShaderBuiltinCatalog.Data.Values.Where(entry =>
                Matches(query, entry.Name, entry.Type.ToString(), entry.Description, FormatStages(entry.Stages), entry.Example.Source, entry.Example.Description))
            .OrderBy(entry => entry.Name, StringComparer.Ordinal).ToArray();
    }

    private static bool Matches(string query, params string[] fields)
    {
        return fields.Any(field => field.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    internal static void Draw(ref bool open)
    {
        if (!open)
        {
            return;
        }
        
        ImGui.SetNextWindowSize(new Vector2(740, 650), ImGuiCond.FirstUseEver);
        
        if (ImGui.Begin("Shader Reference", ref open))
        {
            ImGui.SetNextItemWidth(-1);
            
            ImGui.InputTextWithHint("##Reference search", "Search names, types, signatures or descriptions", ref _search, 256);
            ImGui.TextWrapped("Functions and built-in data from ShaderBuiltinCatalog. Expand an entry for details and a complete example.");
            
            foreach (var (type, components) in ShaderBuiltinCatalog.Components)
                ImGui.TextWrapped(type + ": " + string.Join(" / ", components.Select(name => "." + name)) + " -> Float");
            ImGui.TextWrapped("Components work on values, parameters and function results. Select one component at a time; multi-component swizzles are not supported.");
            if (ImGui.BeginTabBar("Reference sections"))
            {
                if (ImGui.BeginTabItem("Functions"))
                {
                    ImGui.BeginChild("Function entries", new Vector2(0, 0));
                    
                    var entries = FindFunctions(_search);

                    if (entries.Length == 0)
                    {
                        ImGui.TextUnformatted("No matching functions.");
                    }
                    
                    foreach (var entry in entries)
                    {
                        ImGui.PushID(entry.Name);
                        
                        if (ImGui.CollapsingHeader(entry.Name + "    " + FormatStages(entry.Stages)))
                        {
                            ImGui.TextWrapped(entry.Description);
                            ImGui.TextUnformatted("Signatures:");

                            foreach (var signature in entry.Signatures)
                            {
                                ImGui.TextWrapped(FormatSignature(entry, signature));
                            }
                            
                            DrawExample(entry.Example);
                            
                            ImGui.Spacing();
                        }
                        
                        ImGui.PopID();
                    }
                    
                    ImGui.EndChild();
                    ImGui.EndTabItem();
                }
                
                if (ImGui.BeginTabItem("Built-in Data"))
                {
                    ImGui.BeginChild("Data entries", new Vector2(0, 0));
                    ImGui.TextWrapped("Ready-to-use values from the current render pass. Parameters declared in your asset belong to its Parameters section.");
                    
                    var entries = FindData(_search);

                    if (entries.Length == 0)
                    {
                        ImGui.TextUnformatted("No matching built-in data.");
                    }
                    
                    foreach (var entry in entries)
                    {
                        ImGui.PushID(entry.Name);
                        
                        if (ImGui.CollapsingHeader(entry.Name + ": " + entry.Type + "    " + FormatStages(entry.Stages)))
                        {
                            ImGui.TextWrapped(entry.Description);
                            DrawExample(entry.Example);
                            ImGui.Spacing();
                        }
                        
                        ImGui.PopID();
                    }
                    
                    ImGui.EndChild();
                    ImGui.EndTabItem();
                }
                
                ImGui.EndTabBar();
            }
        }
        
        ImGui.End();
    }

    private static void DrawExample(ShaderBuiltinExample example)
    {
        ImGui.Separator();
        
        ImGui.TextUnformatted("Example — " + FormatStages(example.Stage));
        
        ImGui.SameLine();

        if (ImGui.SmallButton("Copy example"))
        {
            ImGui.SetClipboardText(example.Source);
        }

        if (!string.IsNullOrWhiteSpace(example.Description))
        {
            ImGui.TextWrapped(example.Description);
        }
        
        var height = Math.Min(240, (example.Source.Count(c => c == '\n') + 1) * ImGui.GetTextLineHeight() + 16);
        
        ImGui.BeginChild("Example source", new Vector2(0, height), ImGuiChildFlags.Border,
            ImGuiWindowFlags.HorizontalScrollbar);
        ImGui.TextUnformatted(example.Source);
        ImGui.EndChild();
    }
}