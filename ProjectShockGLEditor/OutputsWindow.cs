using System.Numerics;
using System.Reflection;
using ImGuiNET;
using ProjectShockGL;
using ProjectShockGL.Core;

namespace ProjectShockGLEditor;

public static class OutputsWindow
{
    private static Entity? _frameObject;
    
    private static string _before = "";
    
    private static bool _open;
    private static bool _focus;

    public static bool Open
    {
        get => _open;
        set
        {
            if (!value) FinishEditing();
            _open = value;
        }
    }

    public static void Show()
    {
        Open = true;
        _focus = true;
    }

    private static void FinishEditing()
    {
        if (_frameObject != null)
        {
            UndoRedo.CommitPending(_frameObject);
        }
        
        _frameObject = null;
    }

    public static void Draw()
    {
        if (!Open)
        {
            return;
        }
        
        ImGui.SetNextWindowSize(new Vector2(520, 600), ImGuiCond.FirstUseEver);

        if (_focus)
        {
            ImGui.SetNextWindowFocus();
        }
        
        _focus = false;
        
        var open = true;
        var visible = ImGui.Begin("Outputs", ref open);

        if (!open)
        {
            Open = false;
        }
        
        if (visible && open)
        {
            var entity = Selection.Targets.Length == 1 ? Selection.Object as Entity : null;
            
            if (entity == null || entity.IsDestroyed)
            {
                FinishEditing();
                ImGui.TextWrapped("Select one Entity in the scene or the Scene list to edit its Outputs.");
            }
            else
            {
                if (_frameObject != entity)
                {
                    FinishEditing();
                }
                
                _frameObject = entity;
                _before = InspectorState.Capture(entity);
                
                ImGui.TextUnformatted(string.IsNullOrWhiteSpace(entity.Name) ? entity.GetType().Name : entity.Name);
                
                ImGui.Separator();
                
                ImGui.PushID(entity.Guid.ToString());
                
                DrawOutputs(entity);
                
                ImGui.PopID();
            }
        }
        else
        {
            FinishEditing();
        }
        
        ImGui.End();
    }

    private static void DrawOutputs(Entity outputEntity)
    {
        var eventNames = GetOutputEventNames(outputEntity.GetType());
        var world = ProjectShockGL.Core.Game.Instance.World;
        var targetNames = outputEntity.Outputs.Count > 0 ? EditorChoices.GetObjectNames(world) : [];

        for (var i = 0; i < outputEntity.Outputs.Count; i++)
        {
            var output = outputEntity.Outputs[i];

            ImGui.PushID(i);
            
            var summary = $"{i + 1}. {output.Event} -> {output.TargetName}: {output.Input}";
            var expanded = ImGui.CollapsingHeader("###Output", ImGuiTreeNodeFlags.DefaultOpen);

            if (ImGui.IsItemToggledOpen())
            {
                UndoRedo.CommitPending(outputEntity);
            }
            
            if (!expanded)
            {
                var min = ImGui.GetItemRectMin();
                var max = ImGui.GetItemRectMax();
                
                var padding = ImGui.GetStyle().FramePadding;
                var drawList = ImGui.GetWindowDrawList();
                
                drawList.PushClipRect(min, max, true);
                drawList.AddText(min + new Vector2(ImGui.GetFontSize() + padding.X * 2, padding.Y),
                    ImGui.GetColorU32(ImGuiCol.Text), summary);
                
                drawList.PopClipRect();
                
                ImGui.PopID();
                
                continue;
            }

            var eventName = output.Event;
            
            if (ImGui.InputText("Event", ref eventName, 64))
            {
                output.Event = eventName;
                Changed($"Output/{i}/Event");
            }

            Finish($"Output/{i}/Event");

            if (EditorChoices.ChooseValue("##EventChoices", output.Event, eventNames) is { } eventChoice)
            {
                output.Event = eventChoice;
                Changed($"Output/{i}/Event", true);
            }

            var targetName = output.TargetName;
            
            if (ImGui.InputText("Target", ref targetName, 64))
            {
                output.TargetName = targetName;
                Changed($"Output/{i}/Target");
            }

            Finish($"Output/{i}/Target");

            if (EditorChoices.ChooseValue("##TargetChoices", output.TargetName, targetNames, searchable: true) is { } targetChoice)
            {
                output.TargetName = targetChoice;
                Changed($"Output/{i}/Target", true);
            }

            var target = world.Find(output.TargetName);

            if (target != null)
            {
                var inputNames = InputInvoker.GetInputNames(target.GetType());

                if (inputNames.Length > 0)
                {
                    var preview = string.IsNullOrEmpty(output.Input) ? "<None>" : output.Input;
                    
                    if (ImGui.BeginCombo("Input", preview))
                    {
                        if (ImGui.Selectable("<None>", string.IsNullOrEmpty(output.Input)))
                        {
                            output.Input = string.Empty;
                            Changed($"Output/{i}/Input", true);
                        }

                        foreach (var inputName in inputNames)
                        {
                            if (inputName == nameof(Entity.SetSimulatePhysics) && target is Entity { Rigidbody: null })
                            {
                                continue;
                            }

                            var selected = output.Input == inputName;
                            
                            if (ImGui.Selectable(inputName, selected))
                            {
                                output.Input = inputName;
                                Changed($"Output/{i}/Input", true);
                            }

                            if (selected)
                            {
                                ImGui.SetItemDefaultFocus();
                            }
                        }
                        
                        ImGui.EndCombo();
                    }
                }
                else
                {
                    var input = output.Input;

                    if (ImGui.InputText("Input", ref input, 64))
                    {
                        output.Input = input;
                        Changed($"Output/{i}/Input");
                    }
                    Finish($"Output/{i}/Input");
                }
            }
            else
            {
                var input = output.Input;

                if (ImGui.InputText("Input", ref input, 64))
                {
                    output.Input = input;
                    Changed($"Output/{i}/Input");
                }
                Finish($"Output/{i}/Input");
            }

            var parameter = output.Parameter;
            
            if (ImGui.InputText("Parameter", ref parameter, 64))
            {
                output.Parameter = parameter;
                Changed($"Output/{i}/Parameter");
            }

            Finish($"Output/{i}/Parameter");
            if (ImGui.Button("Remove"))
            {
                outputEntity.Outputs.RemoveAt(i);
                Changed("Outputs", true);
                i--;
            }

            ImGui.Separator();
            ImGui.PopID();
        }

        if (ImGui.Button("Add Output"))
        {
            outputEntity.Outputs.Add(new OutputData());
            Changed("Outputs", true);
        }
    }

    private static string[] GetOutputEventNames(Type type)
    {
        return type.GetCustomAttributes<OutputEventAttribute>(inherit: true)
            .Select(attribute => attribute.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    private static void Changed(string field, bool discrete = false)
    {
        var obj = _frameObject!;
        var after = InspectorState.Capture(obj);
        
        UndoRedo.RecordEdit(obj, field, _before, after, state => InspectorState.Apply(obj, state),
            editing: !discrete && ImGui.IsItemActive());
        
        _before = after;
        
        EditorLevelManager.RefreshDirty();
    }

    private static void Finish(string field)
    {
        var obj = _frameObject!;

        if (ImGui.IsItemDeactivated())
        {
            UndoRedo.RecordEdit(obj, field, _before, _before, state => InspectorState.Apply(obj, state), editing: false);
        }
    }
}