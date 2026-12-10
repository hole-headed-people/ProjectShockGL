using System.Numerics;
using System.Reflection;
using ImGuiNET;
using ProjectShockGL;
using ProjectShockGL.Core;
using ProjectShockGL.Rendering;
using ProjectShockGL.Tools;
using Object = ProjectShockGL.Core.Object;

namespace ProjectShockGLEditor;

public static class Inspector
{
    private static Object _frameObject = null!;
    
    private static string _before = "";
    private static string _textureSearch = "";

    public static void Draw()
    {
        if (!ImGui.Begin("Inspector", ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize |
                ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings))
        {
            ImGui.End();
            
            return;
        }

        var obj = Selection.Object;
        
        if (Selection.Targets.Length > 1)
        {
            ImGui.TextUnformatted($"Selected objects: {Selection.Targets.Length}");
            ImGui.TextWrapped("Multiple-object editing is not available. Use the scene gizmo to move, rotate or scale the selection.");
            
            if (Selection.Details.Length == 0)
            {
                PrefabTools.DrawSave();
            }
            
            ImGui.End();
            
            return;
        }
        
        if (Selection.Targets.LastOrDefault() is { IsDetail: true } detailTarget)
        {
            DetailInspector.Draw(detailTarget);
            ImGui.End();
            
            return;
        }

        if (obj == null || obj.IsDestroyed)
        {
            ImGui.TextWrapped("Select an object in the scene or the Scene list.");
            ImGui.End();
            
            return;
        }
        
        _frameObject = obj;
        _before = InspectorState.Capture(obj);
        
        ImGui.PushID(obj.GetHashCode());
        ImGui.TextUnformatted("Transform");
        
        // Position
        var pos = obj.Transform.Position;
        
        if (ImGui.DragFloat3("Position", ref pos, 0.1f))
        {
            obj.Transform.Position = pos;
            Changed("Position");
        }

        Finish("Position");
        
        // Rotation
        var euler = QuaternionHelper.ToEulerDegrees(obj.Transform.Rotation);
        
        if (ImGui.DragFloat3("Rotation", ref euler, 0.1f))
        {
            obj.Transform.Rotation = QuaternionHelper.FromEulerDegrees(euler);
            Changed("Rotation");
        }

        Finish("Rotation");
        
        // Scale
        var scale = obj.Transform.Scale;
        
        if (ImGui.DragFloat3("Scale", ref scale, 0.1f))
        {
            obj.Transform.Scale = Vector3.Max(new Vector3(0.01f), scale);
            Changed("Scale");
        }
        
        Finish("Scale");
        
        var isActive = obj.IsActive;
        
        ImGui.BeginDisabled(obj.IsStatic);
        if (ImGui.Checkbox("IsActive", ref isActive))
        {
            obj.SetActive(isActive);
            Changed("IsActive", true);
        }
        ImGui.EndDisabled();


        if (obj is BrushBox brush)
        {
            var movable = brush.Movable;
            if (ImGui.Checkbox("Movable", ref movable))
            {
                brush.Movable = movable;
                Changed("Movable", true);
            }

            var simulatePhysics = brush.SimulatePhysics;
            if (ImGui.Checkbox("Simulate physics", ref simulatePhysics))
            {
                brush.SimulatePhysics = simulatePhysics;
                Changed("SimulatePhysics", true);
            }

            if (brush.GetComponent<Rigidbody>() is { IsDestroyed: false } brushBody)
            {
                DrawMass(brushBody);
            }

            ImGui.Separator();
            ImGui.TextUnformatted("Properties");
            
            var brushName = brush.Name;

            if (ImGui.InputText("Name", ref brushName, 128))
            {
                brush.Name = brushName;
                Changed("Name");
            }
            
            Finish("Name");
            
            var size = brush.Size;

            if (ImGui.DragFloat3("Size", ref size, 0.1f))
            {
                brush.Size = Vector3.Max(new Vector3(0.01f), size);
                Changed("Size");
            }
            
            Finish("Size");
            
            var density = brush.TextureScale;

            if (ImGui.DragFloat("Texture scale", ref density, 0.05f, 0.01f, 1000))
            {
                brush.TextureScale = Math.Clamp(density, 0.01f, 1000);
                Changed("TextureScale");
            }
            
            Finish("TextureScale");
            
            ImGui.TextUnformatted("Texture scale = repeats per world unit");
            
            if (ImGui.Button("Texture..."))
            {
                ObjectManipulator.Commit();
                UndoRedo.CommitPending();
                BrushTextureWindow.Open = true;
            }
            
            if (ImGui.BeginCombo("Texture", $"{brush.TextureName} ({brush.TextureFormat})"))
            {
                ImGui.SetNextItemWidth(-1);
                
                ImGui.InputTextWithHint("##textureSearch", "Search textures...", ref _textureSearch, 256);
                
                if ("WhitePixel".Contains(_textureSearch.Trim(), StringComparison.OrdinalIgnoreCase) &&
                    ImGui.Selectable("WhitePixel", brush.TextureName == "WhitePixel"))
                {
                    brush.TextureName = "WhitePixel";
                    Changed("Texture", true);
                }
                
                var directory = Path.Combine(Content.Path, "Textures");
                
                var textures = Directory.Exists(directory)
                    ? Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                        .Where(file => Path.GetExtension(file).ToLowerInvariant() is ".png" or ".jpg")
                        .Select(file => Path.GetRelativePath(directory, file).Replace('\\', '/')).ToArray()
                    : [];
                
                AssetFolders.Draw(textures, _textureSearch,
                    path => brush.TextureName.Replace('\\', '/') == path[..^Path.GetExtension(path).Length] &&
                        brush.TextureFormat == (Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase) ? TextureFormat.Png : TextureFormat.Jpeg),
                    path => Editor.Execute(() =>
                    {
                        var extension = Path.GetExtension(path);
                        var name = path[..^extension.Length];
                        var format = extension.Equals(".png", StringComparison.OrdinalIgnoreCase) ? TextureFormat.Png : TextureFormat.Jpeg;
                        _ = Content.LoadTexture(name, format) ?? throw new FileNotFoundException(path);
                        brush.TextureName = name;
                        brush.TextureFormat = format;
                        Changed("Texture", true);
                    }));
                
                ImGui.EndCombo();
            }
            
            var color = new Vector4(brush.Color.R, brush.Color.G, brush.Color.B, brush.Color.A);
            
            if (ImGui.ColorEdit4("Color", ref color))
            {
                brush.Color = new Color(color.X, color.Y, color.Z, color.W);
                
                Changed("Color");
            }
            
            Finish("Color");
            
            var lit = brush.Lit;

            if (ImGui.Checkbox("Lit", ref lit))
            {
                brush.Lit = lit;
                Changed("Lit", true);
            }
        }

        if (obj is Brush convexBrush)
            DrawBrush(convexBrush);

        if (obj is Entity entity)
        {
            ImGui.Separator();
            ImGui.TextUnformatted("Properties");

            // Name
            var name = entity.Name;
            
            if (ImGui.InputText("Name", ref name, 64))
            {
                entity.Name = name;
                Changed("Name");
            }
            
            Finish("Name");
            
            //Properties
            if (entity.Rigidbody is { } body)
            {
                var simulatePhysics = body.IsEnabled;
                if (ImGui.Checkbox("Simulate physics", ref simulatePhysics))
                {
                    entity.SetSimulatePhysics(simulatePhysics);
                    Changed("SimulatePhysics", true);
                }

                DrawMass(body);
            }
            
            foreach (var prop in EditableProperties.Get(entity.GetType()))
            {
                if (entity is Light && prop.Name is nameof(Light.InnerAngle) or nameof(Light.OuterAngle))
                {
                    continue;
                }
                
                var value = prop.GetValue(entity)!;
                var type = prop.PropertyType;
                
                ImGui.PushID("Property/" + prop.Name);

                if (type == typeof(float))
                {
                    var f = (float)value;
                    
                    if (ImGui.DragFloat(prop.Name, ref f, 0.001f))
                    {
                        prop.SetValue(entity, f);
                        
                        Changed("Property/" + prop.Name, type == typeof(bool) || type.IsEnum);
                    }
                }
                else if (type == typeof(int))
                {
                    var i = (int)value;
                    
                    if (ImGui.DragInt(prop.Name, ref i))
                    {
                        prop.SetValue(entity, i);
                        
                        Changed("Property/" + prop.Name, type == typeof(bool) || type.IsEnum);
                    }
                }
                else if (type == typeof(bool))
                {
                    var b = (bool)value;
                    
                    if (ImGui.Checkbox(prop.Name, ref b))
                    {
                        prop.SetValue(entity, b);
                        
                        Changed("Property/" + prop.Name, type == typeof(bool) || type.IsEnum);
                    }
                }
                else if (type == typeof(string))
                {
                    var s = value as string ?? "";
                    var field = "Property/" + prop.Name;

                    if (!string.IsNullOrWhiteSpace(prop.GetCustomAttribute<EditableAttribute>()?.ContentDirectory))
                        ImGui.SetNextItemWidth(MathF.Max(30, ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(prop.Name).X - 44));
                    if (ImGui.InputText(prop.Name, ref s, (uint)Math.Max(256, s.Length + 128)))
                    {
                        prop.SetValue(entity, s);
                        Changed(field);
                    }

                    Finish(field);

                    if (prop.GetCustomAttribute<EditableAttribute>()?.ContentDirectory is { Length: > 0 } assetDirectory)
                    {
                        var root = Path.GetFullPath(Path.Combine(Content.Path, assetDirectory));
                        var contentRoot = Path.GetFullPath(Content.Path) + Path.DirectorySeparatorChar;
                        var names = root.StartsWith(contentRoot, StringComparison.OrdinalIgnoreCase) && Directory.Exists(root)
                            ? Directory.EnumerateFiles(root, prop.GetCustomAttribute<EditableAttribute>()!.ContentPattern, SearchOption.AllDirectories)
                                .Select(file => Path.ChangeExtension(Path.GetRelativePath(root, file), null)!.Replace('\\', '/'))
                                .Order(StringComparer.OrdinalIgnoreCase).ToArray()
                            : [];
                        if (EditorChoices.ChooseValue("##ContentAssetChoices", s, names, searchable: true, searchHint: "Search assets...") is { } assetChoice)
                        {
                            prop.SetValue(entity, assetChoice);
                            Changed(field, true);
                        }
                    }
                    if (prop.GetCustomAttribute<AudioGroupNameAttribute>(inherit: true) != null &&
                        EditorChoices.ChooseValue("##AudioGroupChoices", string.IsNullOrWhiteSpace(s) ? "Master" : s,
                            ProjectShockGL.Audio.Audio.Groups.Keys.Order(StringComparer.OrdinalIgnoreCase).ToArray(),
                            searchable: true, searchHint: "Search audio groups...") is { } groupChoice)
                    {
                        prop.SetValue(entity, groupChoice);
                        Changed(field, true);
                    }
                    if (prop.GetCustomAttribute<ObjectNameAttribute>(inherit: true) != null &&
                        EditorChoices.ChooseValue("##ObjectNameChoices", s, EditorChoices.GetObjectNames(entity.World), searchable: true) is { } choice)
                    {
                        prop.SetValue(entity, choice);
                        Changed(field, true);
                    }
                }
                else if (type == typeof(string[]))
                {
                    DrawStringArray(entity, prop, value as string[] ?? []);
                }
                else if (type == typeof(Vector3))
                {
                    var v = (Vector3)value;

                    if (ImGui.DragFloat3(prop.Name, ref v, 0.001f))
                    {
                        prop.SetValue(entity, v);
                        
                        Changed("Property/" + prop.Name, type == typeof(bool) || type.IsEnum);
                    }
                }
                else if (type == typeof(Color))
                {
                    var c = (Color)value;
                    var vec4 = new Vector4(c.R, c.G, c.B, c.A);

                    if (ImGui.ColorEdit4(prop.Name, ref vec4))
                    {
                        prop.SetValue(entity, new Color(vec4.X, vec4.Y, vec4.Z, vec4.W));
                        
                        Changed("Property/" + prop.Name, type == typeof(bool) || type.IsEnum);
                    }
                }
                else if (type.IsEnum)
                {
                    var names = Enum.GetNames(type);
                    var current = Array.IndexOf(names, value.ToString());

                    if (ImGui.Combo(prop.Name, ref current, names, names.Length))
                    {
                        prop.SetValue(entity, Enum.Parse(type, names[current]));
                        
                        Changed("Property/" + prop.Name, type == typeof(bool) || type.IsEnum);
                    }
                }
                
                if (type != typeof(string)) Finish("Property/" + prop.Name);
                
                ImGui.PopID();
            }
            
            if (entity is Light { Type: LightType.Spot } spot)
            {
                ImGui.Separator();
                
                ImGui.TextUnformatted("Spot cone (full angles, degrees)");
                
                var innerAngle = spot.InnerAngle;

                if (ImGui.SliderFloat("Inner angle", ref innerAngle, 0, 179))
                {
                    spot.InnerAngle = innerAngle;
                    
                    Changed("InnerAngle");
                }
                
                Finish("InnerAngle");
                
                var outerAngle = spot.OuterAngle;

                if (ImGui.SliderFloat("Outer angle", ref outerAngle, 0.1f, 179))
                {
                    spot.OuterAngle = outerAngle;
                    Changed("OuterAngle");
                }
                
                Finish("OuterAngle");
                
                ImGui.TextUnformatted("Yellow: outer | Cyan: inner | White: direction");
            }
            
        }

        if (obj is not Entity && obj is not BrushBox && obj is not Brush)
        {
            ImGui.Separator();
            ImGui.TextUnformatted("Properties");
        }
        if (obj.GetComponent<MeshComponent>() is { IsDestroyed: false } mesh)
        {
            var backfaceCulling = mesh.BackfaceCulling;
            if (ImGui.Checkbox("BackfaceCulling", ref backfaceCulling))
            {
                mesh.BackfaceCulling = backfaceCulling;
                Changed("BackfaceCulling", true);
            }
        }

        DrawSurfaces(obj);
        DrawCollisionLayers(obj);
        
        if (obj.Collider is { IsDestroyed: false } collider)
        {
            var friction = collider.Friction;
            
            if (ImGui.DragFloat("Friction", ref friction, 0.01f, 0f, float.MaxValue) && float.IsFinite(friction))
            {
                collider.Friction = Math.Max(0f, friction);
                Changed("Friction", false);
            }
            
            var surfaceType = collider.SurfaceType;
            
            ImGui.SetNextItemWidth(Math.Max(80, ImGui.GetContentRegionAvail().X - 145));
            
            if (ImGui.InputText("SurfaceType", ref surfaceType, 256))
            {
                collider.SurfaceType = surfaceType;
                
                Changed("SurfaceType", false);
            }
            
            ImGui.SameLine();
            ImGui.SetNextItemWidth(28);
            
            if (ImGui.BeginCombo("##SurfaceTypeChoices", "", ImGuiComboFlags.NoPreview))
            {
                var surfaces = new[] { "Default" }.Concat(Settings.GetString("Physics", "Surfaces", "")
                    .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                    .Distinct(StringComparer.Ordinal);
                
                foreach (var surface in surfaces)
                {
                    if (ImGui.Selectable(surface, collider.SurfaceType == surface) && collider.SurfaceType != surface)
                    {
                        collider.SurfaceType = surface;
                        Changed("SurfaceType", true);
                    }
                }
                
                ImGui.EndCombo();
            }
        }

        if (obj is Entity)
        {
            ImGui.Separator();

            if (ImGui.Button("Edit Outputs"))
            {
                OutputsWindow.Show();
            }
        }
        
        PrefabTools.DrawSave();

        if (obj is BrushBox convertBrush)
        {
            ImGui.SameLine();
            ImGui.BeginDisabled(ObjectManipulator.IsDragging);
            if (ImGui.Button("Convert to Brush"))
            {
                Editor.Execute(() => SceneObjects.ConvertToBrush(convertBrush));
                ImGui.EndDisabled();
                ImGui.PopID();
                ImGui.End();
                return;
            }
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip("Convert BrushBox, preserving its transform, face settings, mobility and physics.");

        }

        ImGui.Separator();

        if (ImGui.Button("Focus (F)"))
        {
            SceneCamera.Focus(obj);
        }
        
        ImGui.SameLine();

        ImGui.BeginDisabled(!Editor.CanDuplicateSelection || ObjectManipulator.IsDragging);
        
        var duplicate = ImGui.Button("Duplicate");
        
        ImGui.EndDisabled();
        
        if (duplicate)
        {
            Editor.DuplicateSelection();
            ImGui.PopID();
            ImGui.End();
            
            return;
        }

        ImGui.SameLine();
        
        if (ImGui.Button("Delete"))
        {
            Editor.DeleteSelection();
        }
        
        ImGui.PopID();
        ImGui.End();
    }
    
    private static void DrawCollisionLayers(Object obj)
    {
        var layers = Layers.GetAll();
        var layerName = layers.FirstOrDefault(layer => layer.Value == obj.Layer).Key;
        var layerPreview = layerName ?? (obj.Layer == Layers.None ? "None" : $"0x{obj.Layer:X8}");

        if (ImGui.BeginCombo("Layer", layerPreview))
        {
            if (ImGui.Selectable("None##layer", obj.Layer == Layers.None))
            {
                obj.Layer = Layers.None;
                Changed(nameof(obj.Layer), true);
            }

            foreach (var (name, bit) in layers)
            {
                if (ImGui.Selectable(name, obj.Layer == bit))
                {
                    obj.Layer = bit;
                    Changed(nameof(obj.Layer), true);
                }
            }

            ImGui.EndCombo();
        }

        var maskPreview = obj.CollidesWith switch
        {
            Layers.None => "None",
            Layers.Everything => "Everything",
            _ => string.Join(", ", layers.Where(layer => (obj.CollidesWith & layer.Value) != 0)
                .Select(layer => layer.Key))
        };

        if (maskPreview.Length == 0)
        {
            maskPreview = $"0x{obj.CollidesWith:X8}";
        }

        if (!ImGui.BeginCombo("CollidesWith", maskPreview))
        {
            return;
        }

        if (ImGui.Button("Everything"))
        {
            obj.CollidesWith = Layers.Everything;
            Changed(nameof(obj.CollidesWith), true);
        }

        ImGui.SameLine();

        if (ImGui.Button("None"))
        {
            obj.CollidesWith = Layers.None;
            Changed(nameof(obj.CollidesWith), true);
        }

        foreach (var (name, bit) in layers)
        {
            var enabled = (obj.CollidesWith & bit) != 0;
            if (ImGui.Checkbox(name, ref enabled))
            {
                obj.CollidesWith = enabled ? obj.CollidesWith | bit : obj.CollidesWith & ~bit;
                Changed(nameof(obj.CollidesWith), true);
            }
        }

        ImGui.EndCombo();
    }

    private static void DrawMass(Rigidbody body)
    {
        var mass = body.Mass;
        
        if (ImGui.DragFloat("Mass", ref mass, 0.1f) && float.IsFinite(mass))
        {
            body.Mass = MathF.Max(0.001f, mass);
            Changed("RigidbodyMass");
        }

        Finish("RigidbodyMass");
        
        var damping = body.AngularDamping;
        
        if (ImGui.DragFloat("Angular Damping", ref damping, 0.01f) && float.IsFinite(damping))
        {
            body.AngularDamping = MathF.Max(0f, damping);
            Changed("RigidbodyAngularDamping");
        }
        
        Finish("RigidbodyAngularDamping");
        
        ImGui.TextUnformatted("Constraints");
        
        DrawConstraintRow(body, "Freeze Position", RigidbodyConstraints.FreezePositionX);
        DrawConstraintRow(body, "Freeze Rotation", RigidbodyConstraints.FreezeRotationX);
    }

    private static void DrawConstraintRow(Rigidbody body, string label, RigidbodyConstraints firstAxis)
    {
        ImGui.PushID(label);
        ImGui.TextUnformatted(label);
        
        for (var axis = 0; axis < 3; axis++)
        {
            ImGui.SameLine();
            
            var flag = (RigidbodyConstraints)((int)firstAxis << axis);
            var enabled = (body.Constraints & flag) != 0;
            
            if (ImGui.Checkbox(((char)('X' + axis)).ToString(), ref enabled))
            {
                body.Constraints = enabled ? body.Constraints | flag : body.Constraints & ~flag;
                Changed("RigidbodyConstraints", true);
            }
        }
        
        ImGui.PopID();
    }

    private static void DrawStringArray(Entity entity, PropertyInfo property, string[] entries)
    {
        var options = property.GetCustomAttribute<EditableAttribute>()!;
        var field = "Property/" + property.Name;
        
        ImGui.TextUnformatted(property.Name);

        for (var index = 0; index < entries.Length; index++)
        {
            ImGui.PushID(index);
            
            var text = entries[index] ?? "";
            var rowField = $"{field}/{index}";
            var reservedWidth = string.IsNullOrWhiteSpace(options.ContentDirectory) ? 28f : 62f;
            
            ImGui.SetNextItemWidth(MathF.Max(30f, ImGui.GetContentRegionAvail().X - reservedWidth));
            
            if (ImGui.InputText("##Entry", ref text, 256))
            {
                SetEntry(text);
                Changed(rowField);
            }

            Finish(rowField);

            if (options.ContentDirectory is { Length: > 0 } directory)
            {
                ImGui.SameLine();
                
                if (ImGui.BeginCombo("##Asset", "", ImGuiComboFlags.NoPreview))
                {
                    var root = Path.Combine(Content.Path, directory);
                    
                    if (Directory.Exists(root))
                    {
                        foreach (var file in Directory.EnumerateFiles(root, options.ContentPattern, SearchOption.AllDirectories)
                                     .Order(StringComparer.OrdinalIgnoreCase))
                        {
                            var name = Path.ChangeExtension(Path.GetRelativePath(root, file), null)!.Replace('\\', '/');
                            
                            if (ImGui.Selectable(name, name == text))
                            {
                                SetEntry(name);
                                Changed(field, true);
                            }
                        }
                    }

                    ImGui.EndCombo();
                }
            }

            ImGui.SameLine();
            var remove = ImGui.SmallButton("X");
            ImGui.PopID();
            
            if (remove)
            {
                property.SetValue(entity, entries.Where((_, entryIndex) => entryIndex != index).ToArray());
                Changed(field, true);
                return;
            }

            void SetEntry(string value)
            {
                entries = (string[])entries.Clone();
                entries[index] = value;
                property.SetValue(entity, entries);
            }
        }

        ImGui.BeginDisabled(entries.Length >= options.MaxEntries);
        
        if (ImGui.SmallButton("Add"))
        {
            property.SetValue(entity, entries.Append("").ToArray());
            Changed(field, true);
        }

        ImGui.EndDisabled();
    }

    private static void DrawBrush(Brush brush)
    {
        var movable = brush.Movable;
        if (ImGui.Checkbox("Movable", ref movable))
        {
            brush.Movable = movable;
            Changed("Movable", true);
        }
        var simulatePhysics = brush.SimulatePhysics;
        if (ImGui.Checkbox("Simulate physics", ref simulatePhysics))
        {
            brush.SimulatePhysics = simulatePhysics;
            Changed("SimulatePhysics", true);
        }
        if (brush.GetComponent<Rigidbody>() is { IsDestroyed: false } body) DrawMass(body);
        ImGui.Separator();
        ImGui.TextUnformatted("Properties");
        
        var name = brush.Name;

        if (ImGui.InputText("Name", ref name, 128))
        {
            brush.Name = name; 
            Changed("Name");
        }
        
        Finish("Name");
        
        var data = brush.CaptureData();
        
        ImGui.TextUnformatted($"{data.Vertices.Length} vertices, {data.Faces.Length} faces");
        
        var density = data.TextureScale;
        
        if (ImGui.DragFloat2("Texture scale", ref density, 0.05f, 0.01f, 1000))
        {
            brush.SetData(brush.CaptureData() with { TextureScale = Vector2.Clamp(density, new(.01f), new(1000)) });
            Changed("TextureScale");
        }
        
        Finish("TextureScale");
        
        if (ImGui.BeginCombo("Texture", $"{data.Texture} ({data.TextureFormat})"))
        {
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##textureSearch", "Search textures...", ref _textureSearch, 256);
            
            if ("WhitePixel".Contains(_textureSearch.Trim(), StringComparison.OrdinalIgnoreCase) &&
                ImGui.Selectable("WhitePixel", data.Texture == "WhitePixel"))
            {
                brush.SetData(brush.CaptureData() with { Texture = "WhitePixel", TextureFormat = TextureFormat.Jpeg });
                Changed("Texture", true);
            }
            
            var directory = Path.Combine(Content.Path, "Textures");
            var textures = Directory.Exists(directory)
                ? Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                    .Where(file => Path.GetExtension(file).ToLowerInvariant() is ".png" or ".jpg")
                    .Select(file => Path.GetRelativePath(directory, file).Replace('\\', '/')).ToArray() : [];
            
            AssetFolders.Draw(textures, _textureSearch,
                path => data.Texture.Replace('\\', '/') == path[..^Path.GetExtension(path).Length] &&
                    data.TextureFormat == (Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase) ? TextureFormat.Png : TextureFormat.Jpeg),
                path => Editor.Execute(() =>
                {
                    var extension = Path.GetExtension(path);
                    var texture = path[..^extension.Length];
                    var format = extension.Equals(".png", StringComparison.OrdinalIgnoreCase) ? TextureFormat.Png : TextureFormat.Jpeg;
                    _ = Content.LoadTexture(texture, format) ?? throw new FileNotFoundException(path);
                    brush.SetData(brush.CaptureData() with { Texture = texture, TextureFormat = format });
                    Changed("Texture", true);
                }));
            
            ImGui.EndCombo();
        }
        
        var color = new Vector4(data.Color.R, data.Color.G, data.Color.B, data.Color.A);
        
        if (ImGui.ColorEdit4("Color", ref color))
        {
            brush.SetData(brush.CaptureData() with { Color = new(color.X, color.Y, color.Z, color.W) });
            Changed("Color");
        }
        
        Finish("Color");
        
        var lit = data.Lit;
        
        if (ImGui.Checkbox("Lit", ref lit))
        {
            brush.SetData(brush.CaptureData() with { Lit = lit });
            Changed("Lit", true);
        }
        
        if (ImGui.Button("Texture..."))
        {
            ObjectManipulator.Commit();
            UndoRedo.CommitPending();
            BrushTextureWindow.Open = true;
        }
        
        var culling = data.BackfaceCulling;
        
        if (ImGui.Checkbox("BackfaceCulling", ref culling))
        {
            brush.SetData(brush.CaptureData() with { BackfaceCulling = culling });
            Changed("BackfaceCulling", true);
        }
    }

    private static void DrawSurfaces(Object obj)
    {
        if (obj is BrushBox brush)
        {
            DrawSurface("Brush", brush.SurfaceMode, brush.AlphaCutoff,
                value => brush.SurfaceMode = value, value => brush.AlphaCutoff = value);
            return;
        }
        if (obj is Brush convexBrush)
        {
            var data = convexBrush.CaptureData();
            
            DrawSurface("Brush", data.SurfaceMode, data.AlphaCutoff,
                value => convexBrush.SetData(convexBrush.CaptureData() with { SurfaceMode = value }),
                value => convexBrush.SetData(convexBrush.CaptureData() with { AlphaCutoff = value }));
            return;
        }
        
        var components = RenderSurfaceData.Components(obj).ToArray();
        
        for (var index = 0; index < components.Length; index++)
        {
            var component = components[index];
            
            ImGui.PushID("Surface/" + index);
            ImGui.TextUnformatted(component.GetType().Name);
            
            DrawSurface("Surface/" + index, component.SurfaceMode, component.AlphaCutoff,
                value => component.SurfaceMode = value, value => component.AlphaCutoff = value);
            
            ImGui.PopID();
        }
    }

    private static void DrawSurface(string field, SurfaceMode mode, float cutoff, Action<SurfaceMode> setMode, Action<float> setCutoff)
    {
        var index = (int)mode;
        
        if (ImGui.Combo("SurfaceMode", ref index, new[] { "Opaque", "Cutout", "Transparent" }, 3))
        {
            setMode((SurfaceMode)index);
            Changed(field + "/Mode", true);
            mode = (SurfaceMode)index;
        }
        
        if (mode == SurfaceMode.Cutout)
        {
            if (ImGui.DragFloat("AlphaCutoff", ref cutoff, 0.01f, 0, 1))
            {
                setCutoff(Math.Clamp(cutoff, 0, 1));
                Changed(field + "/AlphaCutoff");
            }
            
            Finish(field + "/AlphaCutoff");
        }
    }

    private static void Changed(string field, bool discrete = false)
    {
        var obj = _frameObject;
        var after = InspectorState.Capture(obj);
        
        UndoRedo.RecordEdit(obj, field, _before, after, state => InspectorState.Apply(obj, state),
            editing: !discrete && ImGui.IsItemActive());
        
        _before = after;
    }

    private static void Finish(string field)
    {
        var obj = _frameObject;
        
        if (ImGui.IsItemDeactivated())
        {
            UndoRedo.RecordEdit(obj, field, _before, _before,
                state => InspectorState.Apply(obj, state), editing: false);
        }
    }
}




