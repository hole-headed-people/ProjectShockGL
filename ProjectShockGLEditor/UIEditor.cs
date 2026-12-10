using System.Numerics;
using ImGuiNET;
using NativeFileDialogNET;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using ProjectShockGL;
using ProjectShockGL.Rendering;
using ProjectShockGL.Tools;
using ProjectShockGL.UI;
using Silk.NET.OpenGL;
using Canvas = ProjectShockGL.UI.Canvas;

namespace ProjectShockGLEditor;

public static class UIEditor
{
    private static readonly string[] Types = ["Widget", "Image", "Text", "Button", "TextScrollView", "HorizontalLayout", "VerticalLayout"];
    
    private static GL? _gl;
    
    private static uint _framebuffer;
    private static uint _texture;
    
    private static Vector2 _textureSize;
    private static Vector2 _previewOrigin;
    private static Vector2 _previewDisplay;
    private static Vector2 _previewPan;
    private static float _previewZoom = 1;
    private static bool _previewPanning;
    
    private static Canvas? _preview;
    
    private static UIAsset _asset = new() { Root = new WidgetData { Name = "Panel", Size = new Vector2(800, 600) } };
    private static WidgetData _selected = _asset.Root;
    
    private static string _name = "Screen";
    private static string? _path;
    private static string? _error;
    
    private static bool _rebuild = true;
    private static bool _dirty;
    
    private static Action? _pending;
    
    private static Vector2 _size = new(800, 600);
    
    private static readonly Dictionary<WidgetData, Widget> PreviewWidgets = [];
    
    private static WidgetData? _dragged;
    
    private static Vector2 _dragStartMouse;
    private static Vector2 _dragStartPosition;
    private static Vector2 _dragStartSize;
    private static Vector2 _resizeDirection;
    private static Vector2 _dragStartAnchor;
    private static Vector2 _dragStartPivot;
    private static Vector2 _dragParentSize;
    private static Vector2 _dragRectSize;
    private static RectHandle _rectHandle;

    private enum RectHandle { None, Anchor, Pivot }
    
    private static WidgetData? _hierarchySource;
    
    private static (WidgetData Source, WidgetData Target, int Placement)? _hierarchyDrop;
    
    private static readonly Vector2[] ResizeHandles =
    [
        new(-1, -1), new(0, -1), new(1, -1), new(1, 0),
        new(1, 1), new(0, 1), new(-1, 1), new(-1, 0)
    ];
    
    private static bool _dirtyBeforeDrag;
    private static bool _cancelledDrag;

    private sealed record Snapshot(string Json, string Selection);
    private sealed record Edit(Snapshot Before, Snapshot After);
    
    private static readonly Stack<Edit> UndoStack = [];
    private static readonly Stack<Edit> RedoStack = [];
    
    private static Edit? _pendingEdit;
    
    private static uint _editItem;
    private static uint _pendingItem;
    
    private static string _savedJson = SerializeAsset();

    private static string SerializeAsset() => JsonConvert.SerializeObject(_asset, JsonHelper.GetSettings());

    private static IEnumerable<(WidgetData Node, string Segment)> Nodes(WidgetData node)
    {
        if (node.ButtonImage != null)
        {
            yield return (node.ButtonImage, "Image");
        }

        if (node.ButtonText != null)
        {
            yield return (node.ButtonText, "Text");
        }

        if (node.Body != null)
        {
            yield return (node.Body, "Body");
        }

        for (var i = 0; i < node.Children.Count; i++)
        {
            yield return (node.Children[i], i.ToString());
        }
    }

    private static string SelectionPath(WidgetData node, WidgetData target, string path = "")
    {
        if (node == target)
        {
            return path;
        }
        
        foreach (var (child, segment) in Nodes(node))
        {
            var found = SelectionPath(child, target, path + "/" + segment);
            
            if (found != "#missing")
            {
                return found;
            }
        }
        
        return "#missing";
    }

    private static Snapshot Capture()
    {
        return new Snapshot(SerializeAsset(), SelectionPath(_asset.Root, _selected));
    }

    private static void Restore(Snapshot snapshot)
    {
        var asset = JsonConvert.DeserializeObject<UIAsset>(snapshot.Json, JsonHelper.GetSettings())!;
        var selected = asset.Root;

        foreach (var segment in snapshot.Selection.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            selected = Nodes(selected).FirstOrDefault(pair => pair.Segment == segment).Node ?? asset.Root;
        }
        
        _asset = asset;
        
        NormalizeRoot();
        
        _selected = selected;
        
        _dragged = null;
        
        PreviewWidgets.Clear();
        
        _rebuild = true;
        
        _dirty = snapshot.Json != _savedJson;
    }

    private static void CommitEdit()
    {
        if (_pendingEdit == null)
        {
            return;
        }
        
        if (_pendingEdit.Before.Json != _pendingEdit.After.Json)
        {
            UndoStack.Push(_pendingEdit);
            RedoStack.Clear();
        }
        
        _pendingEdit = null;
    }

    private static void RecordFrame(Snapshot before)
    {
        var after = Capture();

        if (_cancelledDrag)
        {
            _dirty = after.Json != _savedJson; 
            return;
        }
        
        if (before.Json != after.Json)
        {
            if (_pendingEdit != null && _pendingItem != _editItem)
            {
                CommitEdit();
            }
            
            _pendingEdit = new Edit(_pendingEdit?.Before ?? before, after);
            
            _pendingItem = _editItem;
        }

        if (_dragged == null && !ImGui.IsAnyItemActive())
        {
            CommitEdit();
        }
        
        _dirty = after.Json != _savedJson;
    }

    public static void Undo()
    {
        EndDrag(false);
        CommitEdit();

        if (!UndoStack.TryPop(out var edit))
        {
            return;
        }
        
        Restore(edit.Before);
        RedoStack.Push(edit);
    }

    public static void Redo()
    {
        EndDrag(false);
        CommitEdit();

        if (!RedoStack.TryPop(out var edit))
        {
            return;
        }
        
        Restore(edit.After);
        UndoStack.Push(edit);
    }

    private static WidgetData? FindParent(WidgetData node, WidgetData target)
    {
        foreach (var (child, _) in Nodes(node))
        {
            if (node.Children.Contains(child) && child == target)
            {
                return node;
            }
            
            var parent = FindParent(child, target);

            if (parent != null)
            {
                return parent;
            }
        }
        
        return null;
    }

    public static void DuplicateSelected()
    {
        if (_dragged != null)
        {
            return;
        }
        
        var parent = FindParent(_asset.Root, _selected);

        if (parent == null)
        {
            return;
        }
        
        CommitEdit();
        
        var before = Capture();
        
        var json = JsonConvert.SerializeObject(_selected, JsonHelper.GetSettings());
        
        var copy = JsonConvert.DeserializeObject<WidgetData>(json, JsonHelper.GetSettings())!;
        copy.RegenerateIds();
        
        var existingNames = new HashSet<string>(StringComparer.Ordinal);

        CollectNames(_asset.Root);
        
        var suffix = 1;
        var baseName = string.IsNullOrWhiteSpace(copy.Name) ? copy.Type : copy.Name;

        while (existingNames.Contains(baseName + "_" + suffix))
        {
            suffix++;
        }
        
        copy.Name = baseName + "_" + suffix;
        
        parent.Children.Insert(parent.Children.IndexOf(_selected) + 1, copy);
        
        _selected = copy;
        
        _rebuild = true;
        _dirty = true;
        
        UndoStack.Push(new Edit(before, Capture()));
        RedoStack.Clear();
        
        return;

        void CollectNames(WidgetData node)
        {
            existingNames.Add(node.Name);

            foreach (var (child, _) in Nodes(node))
            {
                CollectNames(child);
            }
        }
    }

    private static void ResetHistory()
    {
        UndoStack.Clear();
        RedoStack.Clear();
        
        _pendingEdit = null;
        _savedJson = SerializeAsset();
        
        _dirty = false;
    }

    [Flags]
    private enum Shortcut { None = 0, Undo = 1, Redo = 2, Duplicate = 4, Save = 8 }
    
    private static Shortcut _shortcuts;

    internal static void PollShortcuts()
    {
        if (!Open || !HasFocus || _pending != null)
        {
            return;
        }

        if (!Input.IsKey(Silk.NET.Input.Key.ControlLeft) && !Input.IsKey(Silk.NET.Input.Key.ControlRight))
        {
            return;
        }

        if (Input.IsKeyDown(Silk.NET.Input.Key.Z))
        {
            _shortcuts |= Shortcut.Undo;
        }

        if (Input.IsKeyDown(Silk.NET.Input.Key.Y))
        {
            _shortcuts |= Shortcut.Redo;
        }

        if (Input.IsKeyDown(Silk.NET.Input.Key.D))
        {
            _shortcuts |= Shortcut.Duplicate;
        }

        if (Input.IsKeyDown(Silk.NET.Input.Key.S))
        {
            _shortcuts |= Shortcut.Save;
        }
    }

    public static bool Open;
    public static bool IsDirty => _dirty;
    public static bool HasFocus { get; private set; }

    public static void Initialize(GL gl) => _gl = gl;

    public static void Toggle()
    {
        if (Open) RequestClose();
        else Open = true;
    }

    internal static void RequestClose()
    {
        EndDrag(true);
        CommitEdit();
        Request(() =>
        {
            if (_dirty)
            {
                Restore(new Snapshot(_savedJson, string.Empty));
                ResetHistory();
            }
            Open = false;
            HasFocus = false;
        });
    }

    private static void CompleteRequest()
    {
        var action = _pending;
        
        _pending = null;
        ImGui.CloseCurrentPopup();
        
        action?.Invoke();
    }

    public static bool AllowClose()
    {
        if (!_dirty)
        {
            return true;
        }
        
        Open = true;
        
        Request(() =>
        {
            EndDrag(false);
            CommitEdit();
            _savedJson = SerializeAsset();
            _dirty = false;
            Application.Quit();
        });
        
        return false;
    }

    private static void Changed()
    {
        _editItem = _dragged != null ? uint.MaxValue : ImGui.GetItemID();
        _dirty = true;
        _rebuild = true;
    }

    private static void Request(Action action)
    {
        if (_dirty)
        {
            _pending = action;
        }
        else
        {
            action();
        }
    }

    public static void Draw()
    {
        if (!Open)
        {
            EndDrag(true); 
            CommitEdit(); 
            
            HasFocus = false; 
            
            return;
        }
        
        var screen = ImGui.GetIO().DisplaySize;
        
        ImGui.SetNextWindowSize(screen * 0.94f, ImGuiCond.Appearing);
        ImGui.SetNextWindowPos(screen * 0.5f, ImGuiCond.Appearing, new Vector2(0.5f));
        
        var open = true;
        var visible = ImGui.Begin($"UI Editor — {_name}{(_dirty ? " *" : "")}###UI Editor", ref open);

        if (!open)
        {
            RequestClose();
        }
        
        if (!visible || !Open)
        {
            if (_pending != null)
            {
                ImGui.SetWindowCollapsed(false);
            }
            
            ImGui.End();
            return;
        }

        NormalizeRoot();
        HasFocus = ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
        
        if (ImGui.Button("New"))
        {
            Request(() => { _previewZoom = 1; _previewPan = Vector2.Zero; _previewPanning = false; _name = "Screen"; _path = null; _asset = new UIAsset(); _asset.Root.Size = _size; _selected = _asset.Root; ResetHistory(); _rebuild = true; });
        }
        
        ImGui.SameLine();
        if (ImGui.Button("Open"))
        {
            Request(Load);
        }
        
        ImGui.SameLine();

        if (ImGui.Button("Save"))
        {
            Save();
        }

        ImGui.SameLine();
        if (ImGui.Button("Save As"))
        {
            Save(saveAs: true);
        }
        
        ImGui.SameLine();

        ImGui.BeginDisabled(UndoStack.Count == 0 && _pendingEdit == null);

        if (ImGui.Button("Undo"))
        {
            Undo();
        }
        
        ImGui.EndDisabled();
        ImGui.SameLine();
        
        ImGui.BeginDisabled(RedoStack.Count == 0);

        if (ImGui.Button("Redo"))
        {
            Redo();
        }
        
        ImGui.EndDisabled();
        
        var shortcuts = _shortcuts;
        _shortcuts = Shortcut.None;
        
        var duplicateRequested = shortcuts.HasFlag(Shortcut.Duplicate);

        if (shortcuts.HasFlag(Shortcut.Undo))
        {
            Undo();
        }

        if (shortcuts.HasFlag(Shortcut.Redo))
        {
            Redo();
        }

        if (shortcuts.HasFlag(Shortcut.Save))
        {
            Save();
        }
        
        if (HasFocus && ImGui.GetIO().KeyCtrl && _pending == null)
        {
            if (!shortcuts.HasFlag(Shortcut.Undo) && ImGui.IsKeyPressed(ImGuiKey.Z))
            {
                Undo();
                ImGui.SetKeyboardFocusHere(-1);
            }

            if (ImGui.IsKeyPressed(ImGuiKey.D, false))
            {
                duplicateRequested = true;
            }
            
            if (!shortcuts.HasFlag(Shortcut.Redo) && ImGui.IsKeyPressed(ImGuiKey.Y))
            {
                Redo();
                ImGui.SetKeyboardFocusHere(-1);
            }
        }

        if (!shortcuts.HasFlag(Shortcut.Save) && HasFocus && ImGui.GetIO().KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.S))
        {
            Save();
        }
        
        ImGui.SetNextItemWidth(230);
        
        var size = _size;
        
        if (ImGui.InputFloat2("Preview size", ref size) && float.IsFinite(size.X) && float.IsFinite(size.Y)
            && size.X >= 1 && size.Y >= 1 && size.X <= 4096 && size.Y <= 4096)
        {
            _size = size;
            _rebuild = true;
        }

        if (_pending != null)
        {
            ImGui.OpenPopup("Unsaved UI screen");
        }
        
        if (ImGui.BeginPopupModal("Unsaved UI screen", ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.TextUnformatted("Save changes to this UI screen?");
            if (ImGui.Button("Save"))
            {
                Save();
                if (!_dirty) CompleteRequest();
            }
            ImGui.SameLine();
            
            if (ImGui.Button("Discard"))
            {
                CompleteRequest();
            }
            
            ImGui.SameLine();
            
            if (ImGui.Button("Cancel"))
            {
                _pending = null; 
                ImGui.CloseCurrentPopup();
            }
            
            if (_error != null) ImGui.TextWrapped(_error);
            ImGui.EndPopup();
        }

        _cancelledDrag = false;
        
        var beforeEdit = Capture();
        
        if (_error != null)
        {
            ImGui.TextWrapped(_error);
        }
        
        var width = ImGui.GetContentRegionAvail().X;
        var treeWidth = Math.Min(240f, width * 0.2f);
        var inspectorWidth = Math.Min(340f, width * 0.28f);
        var previewWidth = Math.Max(1f, width - treeWidth - inspectorWidth - ImGui.GetStyle().ItemSpacing.X * 2);
        
        ImGui.BeginChild("UI left panels", new Vector2(treeWidth, -1));
        
        var leftHeight = ImGui.GetContentRegionAvail().Y;
        
        ImGui.BeginChild("Hierarchy", new Vector2(0, Math.Max(1, leftHeight * 0.65f)), ImGuiChildFlags.Border);
        ImGui.TextUnformatted("Hierarchy");
        
        Tree(_asset.Root, "Root");
        
        ImGui.BeginDisabled(FindParent(_asset.Root, _selected) == null || _dragged != null);

        if (ImGui.Button("Duplicate"))
        {
            duplicateRequested = true;
        }
        
        ImGui.EndDisabled();
        
        if (_selected != _asset.Root && ImGui.Button("Delete widget"))
        {
            if (Remove(_asset.Root, _selected))
            {
                _selected = _asset.Root; 
                Changed();
            }
        }
        
        ImGui.EndChild();
        
        ImGui.BeginChild("Widgets", Vector2.Zero, ImGuiChildFlags.Border);
        
        ImGui.TextUnformatted("Widgets");

        foreach (var type in Types)
        {
            if (ImGui.Button(type))
            {
                _selected.Children.Add(Create(type)); 
                Changed();
            }
        }
        
        ImGui.EndChild();
        ImGui.EndChild();
        
        ImGui.SameLine();

        ImGui.BeginChild("UI preview", new Vector2(previewWidth, -1), ImGuiChildFlags.Border, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        
        if (_texture != 0)
        {
            if (ImGui.Button("Fit"))
            {
                _previewZoom = 1;
                _previewPan = Vector2.Zero;
                _previewPanning = false;
            }

            var available = Vector2.Max(Vector2.One, ImGui.GetContentRegionAvail());
            var viewportOrigin = ImGui.GetCursorScreenPos();
            var scale = Math.Max(0.01f, Math.Min(available.X / _size.X, available.Y / _size.Y));
            ImGui.InvisibleButton("##previewCanvas", available,
                ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
            var hovered = ImGui.IsItemHovered();
            var io = ImGui.GetIO();
            if (_dragged == null)
            {
                if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) _previewPanning = true;
                if (!ImGui.IsMouseDown(ImGuiMouseButton.Right) ||
                    !ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows)) _previewPanning = false;
                if (_previewPanning)
                {
                    _previewPan += io.MouseDelta;
                    ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
                }
                if (hovered && !_previewPanning && io.MouseWheel != 0)
                {
                    var zoom = Math.Clamp(_previewZoom * MathF.Pow(1.2f, io.MouseWheel), .1f, 10f);
                    var local = io.MousePos - viewportOrigin;
                    _previewPan = local - (local - _previewPan) * (zoom / _previewZoom);
                    _previewZoom = zoom;
                }
            }

            var display = _size * (scale * _previewZoom);
            var origin = viewportOrigin + _previewPan;
            _previewOrigin = origin;
            _previewDisplay = display;
            var drawList = ImGui.GetWindowDrawList();
            drawList.PushClipRect(viewportOrigin, viewportOrigin + available, true);
            drawList.AddImage((nint)_texture, origin, origin + display,
                new Vector2(0, 1), new Vector2(1, 0));

            var mouse = (io.MousePos - origin) / display * _size;
            var hoveredHandle = hovered && !_previewPanning ? FindResizeHandle(io.MousePos) : Vector2.Zero;
            var hoveredPoint = hovered && !_previewPanning ? FindRectHandle(io.MousePos) : RectHandle.None;
            if (hoveredPoint != RectHandle.None) hoveredHandle = Vector2.Zero;
            if (hoveredPoint != RectHandle.None || _dragged != null && _rectHandle != RectHandle.None)
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            var cursorDirection = _dragged != null ? _resizeDirection : hoveredHandle;
            
            if (cursorDirection != Vector2.Zero)
            {
                var cursor = cursorDirection.X == 0 ? ImGuiMouseCursor.ResizeNS
                    : cursorDirection.Y == 0 ? ImGuiMouseCursor.ResizeEW
                    : cursorDirection.X == cursorDirection.Y ? ImGuiMouseCursor.ResizeNWSE : ImGuiMouseCursor.ResizeNESW;
                ImGui.SetMouseCursor(cursor);
            }
            
            if (hovered && !_previewPanning && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                var hit = hoveredHandle != Vector2.Zero || hoveredPoint != RectHandle.None ? _selected : Pick(_asset.Root, mouse);
                
                if (hit != null)
                {
                    _selected = hit;
                    _dragged = hit == _asset.Root || hit.FillCanvas || LayoutControlled(hit) ? null : hit;
                    _dragStartMouse = mouse;
                    _dragStartPosition = hit.Position;
                    _dragStartSize = hit.Size;
                    _dragStartAnchor = hit.Anchor;
                    _dragStartPivot = hit.Pivot;
                    _rectHandle = hoveredPoint;
                    if (PreviewWidgets.TryGetValue(hit, out var draggedWidget))
                    {
                        _dragRectSize = draggedWidget.Rect.Size;
                        _dragParentSize = draggedWidget.Parent?.Rect.Size ?? _size;
                    }
                    _resizeDirection = hoveredHandle;
                    _dirtyBeforeDrag = _dirty;
                }
            }

            if (_dragged != null)
            {
                if (ImGui.IsKeyPressed(ImGuiKey.Escape) ||
                    !ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows))
                {
                    EndDrag(true);
                }
                else if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
                {
                    MoveDrag(mouse);
                }
                else
                {
                    EndDrag(false);
                }
            }

            if (PreviewWidgets.TryGetValue(_selected, out var widget) && widget.Visible)
            {
                var min = origin + widget.Rect.AbsolutePosition / _size * display;
                var max = min + widget.Rect.Size / _size * display;
                
                var draw = ImGui.GetWindowDrawList();
                
                draw.PushClipRect(origin, origin + display, true);
                draw.AddRect(min, max, 0xFF40CCFF, 0, ImDrawFlags.None, 2);
                if (CanResize(_selected))
                {
                    foreach (var direction in ResizeHandles)
                    {
                        var handle = min + (max - min) * (direction + Vector2.One) * 0.5f;
                        draw.AddRectFilled(handle - new Vector2(4), handle + new Vector2(4), 0xFF40CCFF);
                    }
                }
                draw.PopClipRect();
                DrawRectHandles(draw);
            }
            drawList.PopClipRect();
        }
        
        ImGui.EndChild();
        ImGui.SameLine();
        
        ImGui.BeginChild("UI properties", new Vector2(inspectorWidth, -1), ImGuiChildFlags.Border);
        
        DrawProperties(_selected);
        
        ImGui.EndChild();
        
        RecordFrame(beforeEdit);

        if (duplicateRequested)
        {
            DuplicateSelected();
        }
        
        if (_hierarchyDrop is { } drop)
        {
            _hierarchyDrop = null;

            try
            {
                MoveWidget(drop.Source, drop.Target, drop.Placement);
            }
            catch (Exception error)
            {
                _error = error.Message;
            }
        }

        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            _hierarchySource = null;
        }
        
        ImGui.End();
    }

    private static void Bind(WidgetData data, Widget widget, Dictionary<WidgetData, Widget>? map = null)
    {
        map ??= PreviewWidgets;
        map[data] = widget;
        
        var offset = 0;
        
        if (widget is ProjectShockGL.UI.Button button)
        {
            if (data.ButtonImage != null)
            {
                Bind(data.ButtonImage, widget.Children[0], map);
            }

            if (data.ButtonText != null)
            {
                Bind(data.ButtonText, button.Text, map);
            }
            
            offset = 2;
        }
        else if (widget is TextScrollView scroll)
        {
            if (data.Body != null)
            {
                Bind(data.Body, scroll.Body, map);
            }
            
            offset = 1;
        }

        for (var i = 0; i < data.Children.Count; i++)
        {
            Bind(data.Children[i], widget.Children[offset + i], map);
        }
    }

    private static WidgetData? Pick(WidgetData data, Vector2 position)
    {
        if (!PreviewWidgets.TryGetValue(data, out var widget) || !widget.Visible || widget.IsDestroyed)
            return null;
        
        var contains = widget.Rect.Contains(position);

        if (data.Type == "TextScrollView" && !contains)
        {
            return null;
        }
        
        var children = data.Children.OrderBy(child => child.SortOrder).ToArray();
        for (var i = children.Length - 1; i >= 0; i--)
        {
            var hit = Pick(children[i], position);
            
            if (hit != null)
            {
                return hit;
            }
        }
        
        return contains ? data : null;
    }

    private static void MoveDrag(Vector2 mouse)
    {
        if (_dragged == null)
        {
            return;
        }
        
        var delta = mouse - _dragStartMouse;

        if (!float.IsFinite(delta.X) || !float.IsFinite(delta.Y))
        {
            return;
        }
        
        if (_rectHandle != RectHandle.None)
        {
            var extent = _rectHandle == RectHandle.Anchor ? _dragParentSize : _dragRectSize;
            var normalized = new Vector2(extent.X > 0 ? delta.X / extent.X : 0,
                extent.Y > 0 ? delta.Y / extent.Y : 0);
            var start = _rectHandle == RectHandle.Anchor ? _dragStartAnchor : _dragStartPivot;
            var value = Vector2.Clamp(start + normalized, Vector2.Zero, Vector2.One);
            var adjustedPosition = _rectHandle == RectHandle.Anchor
                ? _dragStartPosition - (value - start) * extent
                : _dragStartPosition + (value - start) * extent;
            if (value == (_rectHandle == RectHandle.Anchor ? _dragged.Anchor : _dragged.Pivot) &&
                adjustedPosition == _dragged.Position) return;
            if (_rectHandle == RectHandle.Anchor) _dragged.Anchor = value;
            else _dragged.Pivot = value;
            _dragged.Position = adjustedPosition;
            Changed();
            return;
        }
        var size = _dragStartSize;
        var shift = Vector2.Zero;
        
        if (_resizeDirection.X != 0)
        {
            size.X = Math.Max(1f, _dragStartSize.X + delta.X * _resizeDirection.X);
            
            if (_resizeDirection.X < 0)
            {
                shift.X = _dragStartSize.X - size.X;
            }
        }
        
        if (_resizeDirection.Y != 0)
        {
            size.Y = Math.Max(1f, _dragStartSize.Y + delta.Y * _resizeDirection.Y);

            if (_resizeDirection.Y < 0)
            {
                shift.Y = _dragStartSize.Y - size.Y;
            }
        }
        
        var position = _resizeDirection == Vector2.Zero
            ? _dragStartPosition + delta
            : _dragStartPosition + shift + (size - _dragStartSize) * _dragged.Pivot;

        if (position == _dragged.Position && size == _dragged.Size)
        {
            return;
        }
        
        _dragged.Position = position;
        _dragged.Size = size;
        
        Changed();
    }

    private static bool LayoutControlled(WidgetData data) => !data.FillCanvas &&
        FindParent(_asset.Root, data)?.Type is "HorizontalLayout" or "VerticalLayout";

    private static bool CanResize(WidgetData data)
    {
        if (data == _asset.Root || data.FillCanvas || LayoutControlled(data) ||
            !PreviewWidgets.TryGetValue(data, out var widget))
        {
            return false;
        }
        
        return widget.Parent is not ProjectShockGL.UI.Button
            && !(widget.Parent is TextScrollView scroll && scroll.Body == widget);
    }

    private static Vector2 RectHandlePoint(RectHandle handle)
    {
        var widget = PreviewWidgets[_selected];
        var parent = widget.Parent;
        var position = handle == RectHandle.Anchor
            ? (parent?.Rect.AbsolutePosition ?? Vector2.Zero) + (parent?.Rect.Size ?? _size) * _selected.Anchor
            : widget.Rect.AbsolutePosition + widget.Rect.Size * _selected.Pivot;
        return _previewOrigin + position / _size * _previewDisplay;
    }

    private static Vector2 RectHandleCenter(RectHandle handle)
    {
        // Separate labelled grips stay accessible when Anchor and Pivot coincide.
        var offset = handle == RectHandle.Anchor ? new Vector2(18, 12) : new Vector2(42, 12);
        return RectHandlePoint(handle) + offset;
    }

    private static RectHandle FindRectHandle(Vector2 mouse)
    {
        if (!CanResize(_selected) || !PreviewWidgets[_selected].Visible) return RectHandle.None;
        foreach (var handle in new[] { RectHandle.Anchor, RectHandle.Pivot })
        {
            if (Vector2.DistanceSquared(mouse, RectHandleCenter(handle)) <= 64) return handle;
        }
        return RectHandle.None;
    }

    private static void DrawRectHandles(ImDrawListPtr draw)
    {
        if (!CanResize(_selected)) return;
        foreach (var handle in new[] { RectHandle.Anchor, RectHandle.Pivot })
        {
            var point = RectHandlePoint(handle);
            var center = RectHandleCenter(handle);
            var color = handle == RectHandle.Anchor ? 0xFF70E090u : 0xFFFFA070u;
            draw.AddLine(point, center, color);
            draw.AddCircle(point, 3, color);
            draw.AddCircleFilled(center, 8, 0xFF252525);
            draw.AddCircle(center, 8, color);
            var label = handle == RectHandle.Anchor ? "A" : "P";
            draw.AddText(center - ImGui.CalcTextSize(label) * .5f, color, label);
        }
    }

    private static Vector2 FindResizeHandle(Vector2 mouse)
    {
        if (!CanResize(_selected) || !PreviewWidgets.TryGetValue(_selected, out var widget) || !widget.Visible)
        {
            return Vector2.Zero;
        }
        
        var min = _previewOrigin + widget.Rect.AbsolutePosition / _size * _previewDisplay;
        var size = widget.Rect.Size / _size * _previewDisplay;
        var closest = 49f;
        var result = Vector2.Zero;
        
        foreach (var direction in ResizeHandles)
        {
            var center = min + size * (direction + Vector2.One) * 0.5f;
            var distance = Vector2.DistanceSquared(mouse, center);
            
            if (distance < closest)
            {
                closest = distance;
                result = direction;
            }
        }
        
        return result;
    }
    
    private static void EndDrag(bool cancel)
    {
        if (cancel && _dragged != null)
        {
            _cancelledDrag = true;
            
            _dragged.Position = _dragStartPosition;
            _dragged.Size = _dragStartSize;
            _dragged.Anchor = _dragStartAnchor;
            _dragged.Pivot = _dragStartPivot;
            _dirty = _dirtyBeforeDrag;
            
            _rebuild = true;
            
            if (_pendingEdit != null && _pendingItem == uint.MaxValue)
            {
                _pendingEdit = _pendingEdit with { After = Capture() };
                CommitEdit();
            }
        }
        
        _dragged = null;
    }
    private static WidgetData Create(string type)
    {
        var data = new WidgetData { Type = type, Name = type };
        
        if (type == "Text")
        {
            data.HitTestVisible = false;
            data.Font = "NotoSans-Regular";
            data.Properties["Content"] = "Text";
        }
        
        if (type == "Button")
        {
            data.ButtonImage = Create("Image");
            data.ButtonImage.HitTestVisible = false;
            data.ButtonText = Create("Text");
            data.ButtonText.Properties["Content"] = "Button";
            data.ButtonText.Properties["HorizontalAlignment"] = (int)HorizontalAlignment.Center;
            data.ButtonText.Properties["VerticalAlignment"] = (int)VerticalAlignment.Center;
        }

        if (type == "TextScrollView")
        {
            data.Body = Create("Text");
        }
        
        return data;
    }

    private static bool CanDrop(WidgetData source, WidgetData target, int placement)
    {
        if (source == target || FindParent(_asset.Root, source) == null)
        {
            return false;
        }

        if (SelectionPath(source, target) != "#missing")
        {
            return false;
        }
        
        // Built-in roles remain attached to their owner.
        if (target != _asset.Root && FindParent(_asset.Root, target) == null)
        {
            return false;
        }
        
        return placement == 0 || FindParent(_asset.Root, target) != null;
    }

    internal static bool MoveWidget(WidgetData source, WidgetData target, int placement)
    {
        if (_dragged != null || !CanDrop(source, target, placement))
        {
            return false;
        }
        
        var oldParent = FindParent(_asset.Root, source)!;
        var newParent = placement == 0 ? target : FindParent(_asset.Root, target)!;
        
        var oldIndex = oldParent.Children.IndexOf(source);
        var index = placement == 0 ? newParent.Children.Count
            : newParent.Children.IndexOf(target) + (placement > 0 ? 1 : 0);

        if (oldParent == newParent && oldIndex < index)
        {
            index--;
        }

        if (oldParent == newParent && oldIndex == index)
        {
            return false;
        }

        var position = source.Position;
        
        if (oldParent != newParent && !source.FillCanvas)
        {
            var canvas = new Canvas();
            canvas.Resize(_size);

            try
            {
                var root = _asset.Instantiate(canvas, enableActions: false);
                canvas.Update(0);

                var map = new Dictionary<WidgetData, Widget>();

                Bind(_asset.Root, root, map);

                position = map[source].Rect.AbsolutePosition - map[newParent].Rect.AbsolutePosition
                                                             - map[newParent].Rect.Size * source.Anchor +
                           source.Size * source.Pivot;
            }
            finally
            {
                canvas.Destroy();
            }
        }
        
        CommitEdit();
        
        var before = Capture();
        
        oldParent.Children.RemoveAt(oldIndex);
        newParent.Children.Insert(index, source);
        
        source.Position = position;
        
        _selected = source;
        
        _rebuild = true;
        _dirty = true;
        
        UndoStack.Push(new Edit(before, Capture()));
        RedoStack.Clear();
        
        return true;
    }

    private static void HierarchyDragDrop(WidgetData data)
    {
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        
        if (FindParent(_asset.Root, data) != null && ImGui.BeginDragDropSource())
        {
            _hierarchySource = data;
            
            ImGui.SetDragDropPayload("UI_WIDGET", IntPtr.Zero, 0);
            ImGui.TextUnformatted(data.Name);
            ImGui.EndDragDropSource();
        }

        if (_hierarchySource == null)
        {
            return;
        }
        
        var fraction = (ImGui.GetIO().MousePos.Y - min.Y) / Math.Max(1, max.Y - min.Y);
        var placement = fraction < 0.25f ? -1 : fraction > 0.75f ? 1 : 0;

        if (!CanDrop(_hierarchySource, data, placement) || !ImGui.BeginDragDropTarget())
        {
            return;
        }
        
        ImGui.AcceptDragDropPayload("UI_WIDGET");
        ImGui.SetTooltip(placement == 0 ? "Make child" : placement < 0 ? "Place before" : "Place after");
        
        if (placement != 0)
        {
            var y = placement < 0 ? min.Y : max.Y;
            
            ImGui.GetWindowDrawList().AddLine(new Vector2(min.X, y), new Vector2(max.X, y), 0xFF40CCFF, 2);
        }

        if (ImGui.IsMouseReleased(ImGuiMouseButton.Left))
        {
            _hierarchyDrop = (_hierarchySource, data, placement);
        }
        
        ImGui.EndDragDropTarget();
    }

    private static void Tree(WidgetData data, string path)
    {
        ImGui.PushID(path);
        
        var flags = ImGuiTreeNodeFlags.OpenOnArrow | ImGuiTreeNodeFlags.DefaultOpen;

        if (_selected == data)
        {
            flags |= ImGuiTreeNodeFlags.Selected;
        }
        
        var expanded = ImGui.TreeNodeEx($"{data.Name} ({data.Type})", flags);

        if (ImGui.IsItemClicked())
        {
            _selected = data;
        }
        
        HierarchyDragDrop(data);
        
        if (expanded)
        {
            if (data.ButtonImage != null)
            {
                Tree(data.ButtonImage, path + "/Image");
            }

            if (data.ButtonText != null)
            {
                Tree(data.ButtonText, path + "/Text");
            }

            if (data.Body != null)
            {
                Tree(data.Body, path + "/Body");
            }

            for (var i = 0; i < data.Children.Count; i++)
            {
                Tree(data.Children[i], path + "/" + i);
            }
            
            ImGui.TreePop();
        }
        
        ImGui.PopID();
    }

    private static bool Remove(WidgetData root, WidgetData target)
    {
        if (root.Children.Remove(target))
        {
            return true;
        }
        
        return root.Children.Any(child => Remove(child, target))
            || (root.ButtonImage != null && Remove(root.ButtonImage, target))
            || (root.ButtonText != null && Remove(root.ButtonText, target))
            || (root.Body != null && Remove(root.Body, target));
    }

    private static void NormalizeRoot()
    {
        _asset.Root.Position = Vector2.Zero;
        _asset.Root.Anchor = Vector2.Zero;
        _asset.Root.Pivot = Vector2.Zero;
        _asset.Root.Size = _size;
    }

    private static void DrawProperties(WidgetData data)
    {
        var name = data.Name;

        if (ImGui.InputText("Name", ref name, 256, ImGuiInputTextFlags.NoUndoRedo))
        {
            data.Name = name; 
            Changed();
        }
        
        var sortOrder = data.SortOrder;
        
        if (ImGui.InputInt("Sort order", ref sortOrder))
        {
            data.SortOrder = sortOrder;
            Changed();
        }

        var fillCanvas = data == _asset.Root || data.FillCanvas;
        
        ImGui.BeginDisabled(data == _asset.Root);
        
        if (ImGui.Checkbox("Fill Canvas", ref fillCanvas))
        {
            data.FillCanvas = fillCanvas;
            Changed();
        }
        
        ImGui.EndDisabled();
        ImGui.BeginDisabled(data == _asset.Root || data.FillCanvas);
        
        var position = data.Position;

        ImGui.BeginDisabled(LayoutControlled(data));
        
        if (ImGui.DragFloat2("Position", ref position))
        {
            data.Position = position; 
            Changed();
        }
        
        ImGui.EndDisabled();
        
        var size = data.Size;

        if (ImGui.DragFloat2("Size", ref size, 1, 0, 10000))
        {
            data.Size = Vector2.Max(Vector2.Zero, size); 
            Changed();
        }
        
        ImGui.BeginDisabled(LayoutControlled(data));
        
        var anchor = data.Anchor;

        if (ImGui.DragFloat2("Anchor", ref anchor, 0.01f))
        {
            data.Anchor = anchor; 
            Changed();
        }
        
        var pivot = data.Pivot;

        if (ImGui.DragFloat2("Pivot", ref pivot, 0.01f))
        {
            data.Pivot = pivot; 
            Changed();
        }
        
        ImGui.EndDisabled();
        ImGui.EndDisabled();
        
        if (LayoutControlled(data))
        {
            ImGui.TextWrapped("Parent layout controls placement. Size is the preferred size; cross-axis size is overridden when StretchChildren is enabled.");
        }
        
        var visible = data.Visible;

        if (ImGui.Checkbox("Visible", ref visible))
        {
            data.Visible = visible; 
            Changed();
        }
        
        var enabled = data.IsEnabled;

        if (ImGui.Checkbox("Enabled", ref enabled))
        {
            data.IsEnabled = enabled; 
            Changed();
        }
        
        var hit = data.HitTestVisible;

        if (ImGui.Checkbox("Hit test", ref hit))
        {
            data.HitTestVisible = hit; 
            Changed();
        }

        switch (data.Type)
        {
            case "Image":
                ColorField(data, "Color", Color.White);
                data.Texture = Resource("Texture", data.Texture);
                
                var format = (int)data.TextureFormat;
                
                if (ImGui.Combo("Format", ref format, "Png\0Jpeg\0"))
                {
                    data.TextureFormat = (TextureFormat)format; 
                    Changed();
                }
                
                data.Atlas = Resource("Atlas", data.Atlas);
                data.Region = Resource("Region", data.Region);
                DrawImageShader(data);
                
                EnumField(data, "DrawMode", "Simple\0Sliced\0Tiled\0");
                
                if ((data.Properties.Value<int?>("DrawMode") ?? 0) == (int)ImageDrawMode.Tiled)
                {
                    var tileScale = data.Properties.Value<float?>("TileScale") ?? 1;
                    if (ImGui.DragFloat("Tile scale", ref tileScale, .01f, .001f, 1000))
                    {
                        data.Properties["TileScale"] = Math.Max(.001f, tileScale);
                        Changed();
                    }
                }
                if ((data.Properties.Value<int?>("DrawMode") ?? 0) == (int)ImageDrawMode.Sliced)
                {
                    var border = data.Properties["Border"]?.ToObject<Vector4>() ?? Vector4.Zero;
                    
                    if (ImGui.DragFloat4("Border (L T R B)", ref border, 1, 0, float.MaxValue))
                    {
                        data.Properties["Border"] = JObject.FromObject(Vector4.Max(border, Vector4.Zero));
                        Changed();
                    }
                    
                    var borderScale = data.Properties.Value<float?>("BorderScale") ?? 1;
                    
                    if (ImGui.DragFloat("Border scale", ref borderScale, .01f, .001f, 1000))
                    {
                        data.Properties["BorderScale"] = Math.Max(.001f, borderScale);
                        Changed();
                    }
                    
                    BoolField(data, "FillCenter", true);
                    EnumField(data, "EdgeMode", "Stretch\0Tile\0");
                    
                    if (data.Properties.Value<bool?>("FillCenter") ?? true)
                    {
                        EnumField(data, "CenterMode", "Stretch\0Tile\0");
                    }
                }
                
                break;
            case "Text":
                var text = data.Properties.Value<string>("Content") ?? "";

                if (ImGui.InputTextMultiline("Text", ref text, 16384, new Vector2(-1, 90), ImGuiInputTextFlags.NoUndoRedo))
                {
                    data.Properties["Content"] = text; 
                    Changed();
                }
                
                data.Font = Resource("Font", data.Font);
                
                var pixels = data.FontSize;

                if (ImGui.InputInt("Font size", ref pixels))
                {
                    data.FontSize = Math.Clamp(pixels, 1, 512); 
                    Changed();
                }
                
                EnumField(data, "Filter", "Linear\0Nearest\0");
                
                ColorField(data, "Color", Color.White);
                BoolField(data, "WordWrap", true);
                BoolField(data, "ClipToRect", true);
                EnumField(data, "HorizontalAlignment", "Left\0Center\0Right\0");
                EnumField(data, "VerticalAlignment", "Top\0Center\0Bottom\0");
                
                break;
            case "Button":
                
                ColorField(data, "NormalColor", Color.White);
                ColorField(data, "HoverColor", Color.LightGray);
                ColorField(data, "PressedColor", Color.Gray);
                ColorField(data, "DisabledColor", Color.DarkGray);
                DrawClickActions(data);
                
                break;
            case "TextScrollView":
                var step = data.Properties.Value<float?>("WheelStep") ?? 40f;
                
                if (ImGui.DragFloat("Wheel step", ref step, 1, 0, 1000))
                {
                    data.Properties["WheelStep"] = step; 
                    
                    Changed();
                }
                
                break;
        }

        if (data.Type is "HorizontalLayout" or "VerticalLayout")
        {
            ImGui.TextWrapped("Padding: Left, Top, Right, Bottom. StretchChildren fills the cross axis.");
        }
        
        DrawEditableProperties(data);
    }

    private static void DrawImageShader(WidgetData data)
    {
        ImGui.Separator();
        var previous = data.ShaderAsset;
        data.ShaderAsset = Resource("ShaderAsset", data.ShaderAsset);
        if (previous != data.ShaderAsset) data.ShaderParameters.Clear();
        if (data.ShaderAsset == null) return;
        try
        {
            var asset = Content.LoadShaderAsset(data.ShaderAsset);
            if (asset.Surface != ProjectShockGL.Core.ShaderSurface.Unlit)
            {
                ImGui.TextWrapped("Image requires Surface = Unlit. Fog is disabled for UI.");
                return;
            }
            ImGui.TextWrapped("Unlit / no fog. Image Color multiplies the shader result. Enable an override to change a default.");
            if (data.ShaderParameters.Count > 0 && ImGui.SmallButton("Reset shader overrides"))
            {
                data.ShaderParameters.Clear();
                Changed();
            }
            foreach (var (name, declaration) in asset.Parameters)
            {
                ImGui.PushID("Shader/" + name);
                try
                {
                    var overridden = data.ShaderParameters.TryGetValue(name, out var raw);
                    if (ImGui.Checkbox(name + " (" + declaration.Type + ")", ref overridden))
                    {
                        if (overridden) data.ShaderParameters[name] = declaration.DefaultValue!;
                        else data.ShaderParameters.Remove(name);
                        raw = declaration.DefaultValue;
                        Changed();
                    }
                    var value = raw ?? declaration.DefaultValue;
                    object? normalized = null;
                    if (declaration.Type != ProjectShockGL.Core.ShaderAssetParameterType.Texture)
                        normalized = ShaderAssetBinding.ConvertParameters(asset,
                            new Dictionary<string, object> { [name] = value! }).Values.Single().Value;
                    ImGui.BeginDisabled(!overridden);
                    try
                    {
                        object? edited = value;
                        var changed = false;
                        switch (declaration.Type)
                        {
                            case ProjectShockGL.Core.ShaderAssetParameterType.Bool:
                                var flag = (int)normalized! != 0;
                                changed = ImGui.Checkbox("Value", ref flag); edited = flag; break;
                            case ProjectShockGL.Core.ShaderAssetParameterType.Int:
                                var integer = (int)normalized!;
                                changed = ImGui.InputInt("Value", ref integer); edited = integer; break;
                            case ProjectShockGL.Core.ShaderAssetParameterType.Float:
                                var number = (float)normalized!;
                                changed = ImGui.InputFloat("Value", ref number) && float.IsFinite(number); edited = number; break;
                            case ProjectShockGL.Core.ShaderAssetParameterType.Vector2:
                                var vector2 = (Vector2)normalized!;
                                changed = ImGui.DragFloat2("Value", ref vector2, .01f) && float.IsFinite(vector2.X) && float.IsFinite(vector2.Y);
                                edited = new JArray(vector2.X, vector2.Y); break;
                            case ProjectShockGL.Core.ShaderAssetParameterType.Vector3:
                                var vector3 = (Vector3)normalized!;
                                changed = ImGui.DragFloat3("Value", ref vector3, .01f) && float.IsFinite(vector3.X) && float.IsFinite(vector3.Y) && float.IsFinite(vector3.Z);
                                edited = new JArray(vector3.X, vector3.Y, vector3.Z); break;
                            case ProjectShockGL.Core.ShaderAssetParameterType.Color:
                                var color = (Vector4)normalized!;
                                changed = ImGui.ColorEdit4("Value", ref color) && float.IsFinite(color.X) && float.IsFinite(color.Y) && float.IsFinite(color.Z) && float.IsFinite(color.W);
                                edited = new JArray(color.X, color.Y, color.Z, color.W); break;
                            case ProjectShockGL.Core.ShaderAssetParameterType.Texture:
                                var texture = value is JValue j ? j.Value<string>() ?? "" : value as string ?? "";
                                changed = ImGui.InputText("Texture", ref texture, 512, ImGuiInputTextFlags.NoUndoRedo);
                                edited = texture; break;
                        }
                        if (changed)
                        {
                            data.ShaderParameters[name] = edited!;
                            Changed();
                        }
                    }
                    finally { ImGui.EndDisabled(); }
                }
                finally { ImGui.PopID(); }
            }
        }
        catch (Exception error) { ImGui.TextWrapped(error.GetBaseException().Message); }
    }
    private static void DrawEditableProperties(WidgetData data)
    {
        var properties = WidgetData.GetAdditionalEditableProperties(data.GetWidgetType()).ToArray();
        
        if (properties.Length == 0)
        {
            return;
        }

        ImGui.Separator();
        ImGui.TextUnformatted("Properties");
        
        var defaults = Activator.CreateInstance(data.GetWidgetType())!;
        var serializer = JsonSerializer.Create(JsonHelper.GetSettings());
        
        foreach (var property in properties)
        {
            ImGui.PushID("Editable/" + property.Name);
            
            try
            {
                var type = property.PropertyType;
                var value = data.Properties.TryGetValue(property.Name, out var token)
                    ? token.ToObject(type, serializer) : property.GetValue(defaults);
                
                object? edited = value;
                var changed = false;
                
                if (type == typeof(string))
                {
                    var field = (string?)value ?? "";
                    changed = ImGui.InputText(property.Name, ref field, 16384, ImGuiInputTextFlags.NoUndoRedo);
                    edited = field;
                }
                else if (type == typeof(bool))
                {
                    var field = (bool)value!;
                    changed = ImGui.Checkbox(property.Name, ref field);
                    edited = field;
                }
                else if (type == typeof(int))
                {
                    var field = (int)value!;
                    changed = ImGui.InputInt(property.Name, ref field);
                    edited = field;
                }
                else if (type == typeof(float))
                {
                    var field = (float)value!;
                    changed = ImGui.InputFloat(property.Name, ref field) && float.IsFinite(field);
                    edited = field;
                }
                else if (type == typeof(double))
                {
                    var field = (double)value!;
                    changed = ImGui.InputDouble(property.Name, ref field) && double.IsFinite(field);
                    edited = field;
                }
                else if (type == typeof(Vector2))
                {
                    var field = (Vector2)value!;
                    changed = ImGui.DragFloat2(property.Name, ref field, .1f) && float.IsFinite(field.X) && float.IsFinite(field.Y);
                    edited = field;
                }
                else if (type == typeof(Vector3))
                {
                    var field = (Vector3)value!;
                    changed = ImGui.DragFloat3(property.Name, ref field, .1f) && float.IsFinite(field.X) && float.IsFinite(field.Y) && float.IsFinite(field.Z);
                    edited = field;
                }
                else if (type == typeof(Vector4) || type == typeof(Color))
                {
                    var field = value is Color color ? new Vector4(color.R, color.G, color.B, color.A) : (Vector4)value!;
                    changed = type == typeof(Color) ? ImGui.ColorEdit4(property.Name, ref field) : ImGui.DragFloat4(property.Name, ref field, .1f);
                    changed &= float.IsFinite(field.X) && float.IsFinite(field.Y) && float.IsFinite(field.Z) && float.IsFinite(field.W);
                    edited = type == typeof(Color) ? (object)new Color(field.X, field.Y, field.Z, field.W) : field;
                }
                else if (type.IsEnum)
                {
                    if (ImGui.BeginCombo(property.Name, value?.ToString() ?? ""))
                    {
                        foreach (var item in Enum.GetValues(type))
                        {
                            if (ImGui.Selectable(item.ToString(), Equals(item, value)))
                            {
                                edited = item;
                                changed = true;
                            }
                        }
                        ImGui.EndCombo();
                    }
                }
                else
                {
                    ImGui.TextDisabled(property.Name + ": unsupported type " + type.Name);
                }

                if (changed)
                {
                    property.SetValue(defaults, edited);
                    data.Properties[property.Name] = property.GetValue(defaults) is { } actual
                        ? JToken.FromObject(actual, serializer) : JValue.CreateNull();
                    Changed();
                }
            }
            catch (Exception error)
            {
                ImGui.TextWrapped(property.Name + ": " + error.GetBaseException().Message);
            }
            finally
            {
                ImGui.PopID();
            }
        }
    }
    private static void DrawClickActions(WidgetData data)
    {
        ImGui.Separator();
        ImGui.TextUnformatted("Click / Actions");
        
        if (ImGui.Button("Add action"))
        {
            data.ClickActions.Add(new UIActionCall { TargetId = data.Id });
            Changed();
        }

        var choices = new List<(WidgetData Node, string Label)>();
        
        void Collect(WidgetData node, string path)
        {
            var name = string.IsNullOrWhiteSpace(node.Name) ? node.Type : node.Name;
            path = path.Length == 0 ? name : path + "/" + name;
            
            choices.Add((node, path + " [" + node.Type + "]"));
            
            foreach (var (child, _) in Nodes(node))
            {
                Collect(child, path);
            }
        }
        
        Collect(_asset.Root, "");
        
        for (var i = 0; i < data.ClickActions.Count; i++)
        {
            var action = data.ClickActions[i];
            
            ImGui.PushID("ClickAction/" + i);
            ImGui.TextUnformatted($"Action {i + 1}");
            ImGui.SameLine();
            
            if (ImGui.SmallButton("Remove"))
            {
                data.ClickActions.RemoveAt(i);
                Changed();
                ImGui.PopID();
                
                break;
            }
            
            ImGui.SameLine();
            
            ImGui.BeginDisabled(i == 0);
            var up = ImGui.SmallButton("Up");
            ImGui.EndDisabled();
            
            ImGui.SameLine();
            
            ImGui.BeginDisabled(i == data.ClickActions.Count - 1);
            
            var down = ImGui.SmallButton("Down");
            
            ImGui.EndDisabled();
            
            if (up || down)
            {
                var other = up ? i - 1 : i + 1;
                (data.ClickActions[i], data.ClickActions[other]) = (data.ClickActions[other], data.ClickActions[i]);
                Changed();
                
                ImGui.PopID();
                
                break;
            }

            var target = choices.FirstOrDefault(choice => choice.Node.Id == action.TargetId);
            var label = action.Target == UIActionTarget.Global ? "Global actions" :
                target.Node == null ? "<Missing widget>" : target.Label;
            
            if (ImGui.BeginCombo("Target", label))
            {
                void SelectTarget(UIActionTarget kind, Guid id)
                {
                    action.Target = kind;
                    action.TargetId = id;
                    action.Method = "";
                    action.Parameter = null;
                    Changed();
                }

                if (ImGui.Selectable("Global actions", action.Target == UIActionTarget.Global))
                {
                    SelectTarget(UIActionTarget.Global, Guid.Empty);
                }
                
                foreach (var choice in choices)
                {
                    ImGui.PushID(choice.Node.Id.ToString());
                    
                    if (ImGui.Selectable(choice.Label,
                            action.Target == UIActionTarget.Widget && action.TargetId == choice.Node.Id))
                    {
                        SelectTarget(UIActionTarget.Widget, choice.Node.Id);
                    }
                    
                    ImGui.PopID();
                }
                
                ImGui.EndCombo();
            }

            // Resolve again because the target may have changed in this frame.
            target = choices.FirstOrDefault(choice => choice.Node.Id == action.TargetId);
            var methods = action.Target == UIActionTarget.Global ? UIActionCatalog.GetGlobalMethods() :
                target.Node == null ? [] : UIActionCatalog.GetWidgetMethods(target.Node.GetWidgetType());
            
            var selected = methods.FirstOrDefault(method => method.Id == action.Method);
            var methodLabel = selected?.Label ?? (string.IsNullOrEmpty(action.Method) ? "<Select method>" : "<Missing method>");
            
            if (ImGui.BeginCombo("Method", methodLabel))
            {
                foreach (var method in methods)
                {
                    ImGui.PushID(method.Id);
                    
                    if (ImGui.Selectable(method.Label, method.Id == action.Method))
                    {
                        action.Method = method.Id;
                        action.Parameter = method.DefaultParameter();
                        
                        Changed();
                    }
                    
                    ImGui.PopID();
                }
                
                ImGui.EndCombo();
            }
            
            selected = methods.FirstOrDefault(method => method.Id == action.Method);
            
            DrawActionParameter(action, selected);

            if (selected == null && !string.IsNullOrEmpty(action.Method))
            {
                ImGui.TextWrapped("Method is unavailable. Rebuild the game library or select another method.");
            }
            
            ImGui.Separator();
            ImGui.PopID();
        }
    }

    private static void DrawActionParameter(UIActionCall action, UIActionMethod? method)
    {
        var type = method?.ParameterType;
        if (type == null)
        {
            return;
        }
        
        // Keep invalid imported data visible rather than throwing while drawing the Inspector.
        if (type == typeof(string))
        {
            var value = action.Parameter?.Type == JTokenType.String ? action.Parameter.Value<string>()! : "";
            
            if (ImGui.InputText("Parameter (string)", ref value, 4096, ImGuiInputTextFlags.NoUndoRedo))
            {
                action.Parameter = new JValue(value);
                Changed();
            }
        }
        else if (type == typeof(bool))
        {
            var value = action.Parameter?.Type == JTokenType.Boolean && action.Parameter.Value<bool>();
            if (ImGui.Checkbox("Parameter (bool)", ref value))
            {
                action.Parameter = new JValue(value);
                Changed();
            }
        }
        else if (type == typeof(int))
        {
            var value = action.Parameter?.Type == JTokenType.Integer &&
                long.TryParse(action.Parameter.ToString(), out var number) && number is >= int.MinValue and <= int.MaxValue ? (int)number : 0;
            if (ImGui.InputInt("Parameter (int)", ref value))
            {
                action.Parameter = new JValue(value);
                Changed();
            }
        }
        else
        {
            var value = action.Parameter?.Type is JTokenType.Float or JTokenType.Integer ? action.Parameter.Value<float>() : 0;
            if (!float.IsFinite(value)) value = 0;
            if (ImGui.InputFloat("Parameter (float)", ref value) && float.IsFinite(value))
            {
                action.Parameter = new JValue(value);
                Changed();
            }
        }
    }
    private static string? Resource(string label, string? value)
    {
        var text = value ?? "";
        
        if (ImGui.InputText(label, ref text, 512, ImGuiInputTextFlags.NoUndoRedo))
        {
            Changed();
        }
        
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static void BoolField(WidgetData data, string name, bool fallback)
    {
        var value = data.Properties.Value<bool?>(name) ?? fallback;

        if (ImGui.Checkbox(name, ref value))
        {
            data.Properties[name] = value; 
            
            Changed();
        }
    }

    private static void EnumField(WidgetData data, string name, string items)
    {
        var value = data.Properties.Value<int?>(name) ?? 0;
        
        if (ImGui.Combo(name, ref value, items))
        {
            data.Properties[name] = value; 
            
            Changed();
        }
    }

    private static void ColorField(WidgetData data, string name, Color fallback)
    {
        var color = data.Properties[name]?.ToObject<Color>(JsonSerializer.Create(JsonHelper.GetSettings())) ?? fallback;
        var vector = new Vector4(color.R, color.G, color.B, color.A);
        
        if (ImGui.ColorEdit4(name, ref vector))
        {
            data.Properties[name] = JToken.FromObject(new Color(vector.X, vector.Y, vector.Z, vector.W),
                JsonSerializer.Create(JsonHelper.GetSettings()));
            
            Changed();
        }
    }

    private static string UIDirectory()
    {
        var directory = Path.GetFullPath(Path.Combine(Content.Path, "UI"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static string AssetName(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var relative = Path.GetRelativePath(UIDirectory(), fullPath);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith("../")
            || relative.StartsWith(@"..\") || !Path.GetExtension(relative).Equals(".json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a JSON file inside the project's Content/UI folder.");
        return relative[..^5].Replace('\\', '/');
    }

    private static void Load()
    {
        try
        {
            using var dialog = new NativeFileDialog().AddFilter("UI JSON", "json");
            var result = dialog.Open(out string? path, UIDirectory(), "");
            if (result != DialogResult.Okay || string.IsNullOrWhiteSpace(path)) return;
            var name = AssetName(path);
            var loaded = Content.LoadWidgetAsset(name);
            var validation = new Canvas();
            
            validation.Resize(_size);

            try
            {
                loaded.Instantiate(validation, enableActions: false);
            }
            finally
            {
                validation.Destroy();
            }
            
            _name = name;
            _path = Path.GetFullPath(path);
            _asset = loaded;
            _previewZoom = 1;
            _previewPan = Vector2.Zero;
            _previewPanning = false;
            NormalizeRoot();
            _selected = loaded.Root;
            
            ResetHistory();
            
            _rebuild = true;
            _error = null;
        }
        catch (Exception error) { _error = error.Message; }
    }

    private static void Save(bool saveAs = false)
    {
        try
        {
            var path = saveAs ? null : _path;
            if (path == null)
            {
                using var dialog = new NativeFileDialog().SaveFile().AddFilter("UI JSON", "json");
                var folder = _path == null ? UIDirectory() : Path.GetDirectoryName(_path)!;
                var result = dialog.Open(out path, folder, Path.GetFileName(_name) + ".json");
                if (result != DialogResult.Okay || string.IsNullOrWhiteSpace(path)) return;
                if (!Path.HasExtension(path)) path += ".json";
            }
            var name = AssetName(path);
            CommitEdit();
            NormalizeRoot();
            Content.SaveWidgetAsset(name, _asset);
            _path = Path.GetFullPath(path);
            _name = name;

            _savedJson = SerializeAsset();

            _dirty = false;
            _error = null;
        }
        catch (Exception error)
        {
            _error = error.Message;
        }
    }

    public static void Render(Graphics graphics)
    {
        if (!Open || _gl == null)
        {
            return;
        }
        
        if (_rebuild)
        {
            var next = new Canvas();
            
            next.Resize(_size);

            try
            {
                var root = _asset.Instantiate(next, enableActions: false);
                next.Update(0);

                _preview?.Destroy();
                _preview = next;

                PreviewWidgets.Clear();
                Bind(_asset.Root, root);

                _error = null;
            }
            catch (Exception error)
            {
                next.Destroy(); 
                _error = error.Message;
            }
            
            _rebuild = false;
        }

        if (_preview == null)
        {
            return;
        }
        
        var gl = _gl;
        gl.GetInteger(GetPName.DrawFramebufferBinding, out int previous);
        
        var viewport = new int[4];
        gl.GetInteger(GetPName.Viewport, viewport.AsSpan());
        
        if (_framebuffer == 0)
        {
            _framebuffer = gl.GenFramebuffer();
            _texture = gl.GenTexture();
        }
        try
        {
            gl.BindTexture(TextureTarget.Texture2D, _texture);
            
            if (_textureSize != _size)
            {
                gl.TexImage2D<byte>(TextureTarget.Texture2D, 0, InternalFormat.Rgba, (uint)_size.X, (uint)_size.Y,
                    0, PixelFormat.Rgba, PixelType.UnsignedByte, new byte[(int)_size.X * (int)_size.Y * 4]);
                _textureSize = _size;
            }
            
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)GLEnum.Linear);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)GLEnum.Linear);
            
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, _framebuffer);
            gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, _texture, 0);

            if (gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete)
            {
                throw new InvalidOperationException("UI preview framebuffer is incomplete.");
            }
            
            gl.Viewport(0, 0, (uint)_size.X, (uint)_size.Y);
            // Clear the preview through the UI renderer to preserve the world's clear color.
            
            graphics.BeginUI(_size);

            try
            {
                graphics.DrawUIRect(Vector2.Zero, _size, new Color(0.12f, 0.12f, 0.12f));
                _preview.Draw(graphics);
            }
            finally
            {
                graphics.EndUI();
            }
        }
        finally
        {
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)previous);
            gl.Viewport(viewport[0], viewport[1], (uint)viewport[2], (uint)viewport[3]);
        }
    }

    public static void Dispose()
    {
        _preview?.Destroy();
        _preview = null;

        if (_gl == null)
        {
            return;
        }

        if (_texture != 0)
        {
            _gl.DeleteTexture(_texture);
        }

        if (_framebuffer != 0)
        {
            _gl.DeleteFramebuffer(_framebuffer);
        }
        
        _texture = _framebuffer = 0;
    }
}
