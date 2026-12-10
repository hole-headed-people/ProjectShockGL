using System.Numerics;
using ImGuiNET;
using NativeFileDialogNET;
using ProjectShockGL;
using ProjectShockGL.Rendering;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.OpenGL.Extensions.ImGui;
using Silk.NET.Windowing;

namespace ProjectShockGLEditor;

public static class Editor
{
    private const ImGuiWindowFlags PanelFlags = ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize |
                                                ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings;
    
    private static ImGuiController _imGui = null!;
    
    private static EditorClipboardBridge? _clipboard;
    
    private static IWindow _window = null!;
    private static Vector2 _windowSize;
    
    private static float _dirtyTimer;
    
    private static Task<SceneBuildRunner.Result>? _buildTask;
    private static string _buildOutput = "";
    
    private static bool _showBuildOutput;
    
    private static string? _buildLevel;
    private static string? _buildContent;
    private static string? _buildExecutable;
    
    private static string _status = "Ready";
    
    private static string? _error;
    
    private static Action? _pendingAction;
    
    private static bool _requestUnsavedPopup;
    private static bool _requestErrorPopup;
    
    private static bool _allowClose;
    private static bool _showEnvironment;
    private static bool _showGroups;

    public static Vector2 SceneMin => new(LeftWidth, 58);
    public static Vector2 SceneMax => new(_windowSize.X - RightWidth, _windowSize.Y - 28);
    private static float LeftWidth => MathF.Min(230, _windowSize.X * 0.23f);
    private static float RightWidth => MathF.Min(320, _windowSize.X * 0.28f);
    public static bool SceneHovered => InScene(Input.GetMousePosition());
    public static HashSet<string> HiddenEditorGroups { get; } = new(StringComparer.Ordinal);
    
    public static bool CanDuplicateSelection => Selection.Targets.Length > 0 && Selection.Targets.All(target =>
        target.IsDetail || target.Object is ProjectShockGL.Core.Geometry or ProjectShockGL.Core.Entity or ProjectShockGL.Core.BrushBox or ProjectShockGL.Core.Brush);
    public static void Initialize()
    {
        ProjectShockGL.UI.UIActionCatalog.RegisterAssembly(typeof(ProjectOxygenGL.Core.Game).Assembly);
        LightmapBakeWindow.Initialize();
        Application.LoadGl += OnLoad;
        Application.Load += EditorLevelManager.Initialize;
        Application.Load += SceneCamera.Initialize;
        Application.Load += EditorSession.Restore;
        Application.Update += OnUpdate;
        Application.BeforeRender += OnBeforeRender;
        Application.RenderOverlayBackground += OnRenderBackground;
        Application.RenderOverlay += OnRender;
        Application.AfterRender += OnAfterRender;
        Application.Resized += OnResized;
        Application.Unload += OnUnload;
        Application.Closing += OnWindowClosing;
    }

    private static void OnLoad(GL gl, IWindow window, IInputContext input)
    {
        _window = window;
        _windowSize = new Vector2(window.Size.X, window.Size.Y);
        _imGui = new ImGuiController(gl, window, input);
        
        var keyboard = input.Keyboards.FirstOrDefault();

        if (keyboard != null)
        {
            _clipboard = new EditorClipboardBridge(() => keyboard.ClipboardText, text => keyboard.ClipboardText = text);
        }
        
        UIEditor.Initialize(gl);
    }

    private static bool InScene(Vector2 point)
    {
        return point.X >= SceneMin.X && point.X < SceneMax.X && point.Y >= SceneMin.Y && point.Y < SceneMax.Y;
    }

    private static void OnUpdate(float deltaTime)
    {
        if (_buildTask is { IsCompleted: true })
        {
            var result = _buildTask.GetAwaiter().GetResult();
            
            _buildTask = null;
            _buildOutput = result.Output;
            
            _showBuildOutput = true;
            
            if (result.Success)
            {
                Execute(() =>
                {
                    ScenePlayLauncher.Start(ScenePlayLauncher.BuildStartInfo(_buildExecutable!, _buildLevel!, _buildContent!));
                    _status = "Build succeeded. Playing: " + Path.GetFileName(_buildLevel);
                });
            }
            else
            {
                _status = "Build failed. See Build Output.";
            }
        }
        
        UIEditor.PollShortcuts();
        
        var io = ImGui.GetIO();
        
        if (!UIEditor.HasFocus && !io.WantCaptureKeyboard && !ObjectManipulator.IsDragging)
        {
            var control = Input.IsKey(Key.ControlLeft) || Input.IsKey(Key.ControlRight);
            
            if (control)
            {
                if (Input.IsKeyDown(Key.S))
                {
                    Execute(() => Save(Input.IsKey(Key.ShiftLeft) || Input.IsKey(Key.ShiftRight)));
                }

                if (Input.IsKeyDown(Key.O))
                {
                    RequestChange(Open);
                }

                if (Input.IsKeyDown(Key.N))
                {
                    RequestChange(EditorLevelManager.NewLevel);
                }

                if (Input.IsKeyDown(Key.Z))
                {
                    Execute(() => { UndoRedo.Undo(); EditorLevelManager.RefreshDirty(); });
                }

                if (Input.IsKeyDown(Key.Y))
                {
                    Execute(() => { UndoRedo.Redo(); EditorLevelManager.RefreshDirty(); });
                }
                if (Input.IsKeyDown(Key.D) && _pendingAction == null && _error == null)
                {
                    DuplicateSelection();
                }
            }
            else if (Input.IsKey(Key.AltLeft) || Input.IsKey(Key.AltRight))
            {
                if (SceneHovered && !io.WantCaptureMouse && !io.WantTextInput &&
                    !Input.IsMouseButton(MouseButton.Right) && _pendingAction == null && _error == null)
                {
                    if (Input.IsKeyDown(Key.G))
                    {
                        ResetSelectedTransform(ManipulationMode.Move);
                    }

                    if (Input.IsKeyDown(Key.R))
                    {
                        ResetSelectedTransform(ManipulationMode.Rotate);
                    }

                    if (Input.IsKeyDown(Key.T))
                    {
                        ResetSelectedTransform(ManipulationMode.Scale);
                    }

                    if (Input.IsKeyDown(Key.B))
                    {
                        ResetSelectedBrushSize();
                    }
                }
            }
            else if (SceneHovered && !Input.IsMouseButton(MouseButton.Right) && !ObjectManipulator.IsDragging)
            {
                if (Input.IsKeyDown(Key.G))
                {
                    ObjectManipulator.Mode = ManipulationMode.Move;
                }

                if (Input.IsKeyDown(Key.R))
                {
                    ObjectManipulator.Mode = ManipulationMode.Rotate;
                }

                if (Input.IsKeyDown(Key.T))
                {
                    ObjectManipulator.Mode = ManipulationMode.Scale;
                }

                if (Input.IsKeyDown(Key.B))
                {
                    ObjectManipulator.Mode = ManipulationMode.Resize;
                }
                
                if (!io.WantCaptureMouse && !io.WantTextInput && _pendingAction == null && _error == null)
                {
                    var step = float.IsFinite(SceneGrid.Step) ? SceneGrid.Step : 1f;

                    if (Input.IsKeyDown(Key.LeftBracket))
                    {
                        SceneGrid.Step = Math.Clamp(MathF.Round(step - .1f, 3), .01f, 100f);
                    }

                    if (Input.IsKeyDown(Key.RightBracket))
                    {
                        SceneGrid.Step = Math.Clamp(MathF.Round(step + .1f, 3), .01f, 100f);
                    }
                }

                if (Input.IsKeyDown(Key.Delete))
                {
                    DeleteSelection();
                }
            }
        }

        var sceneInput = SceneHovered && !io.WantCaptureMouse && !io.WantCaptureKeyboard &&
                         !ObjectManipulator.IsDragging && _pendingAction == null && _error == null;
        
        SceneCamera.Update(deltaTime, sceneInput);
        
        _dirtyTimer += deltaTime;
        
        if (_dirtyTimer >= 0.25f)
        {
            _dirtyTimer = 0;

            if (_error == null)
            {
                Execute(EditorLevelManager.RefreshDirty);
            }
        }
    }

    internal static void ResetSelectedTransform(ManipulationMode mode)
    {
        if (ObjectManipulator.IsDragging ||
            mode is not (ManipulationMode.Move or ManipulationMode.Rotate or ManipulationMode.Scale))
        {
            return;
        }
       
        UndoRedo.CommitPending();
        
        var targets = Selection.Targets;
        
        var before = targets.Select(target => TransformState.Capture(target.Transform)).ToArray();
        var after = before.Select(state => mode switch
        {
            ManipulationMode.Move => state with { Position = Vector3.Zero },
            ManipulationMode.Rotate => state with { Rotation = Quaternion.Identity },
            _ => state with { Scale = Vector3.One }
        }).ToArray();

        if (before.SequenceEqual(after))
        {
            return;
        }

        Apply(after);
        
        UndoRedo.Register(new PropertyChangeAction<TransformState[]>(Apply, before, after));
        
        return;

        void Apply(TransformState[] states)
        {
            for (var i = 0; i < targets.Length; i++)
            {
                targets[i].Apply(states[i]);
            }
            
            EditorLevelManager.RefreshDirty();
        }
    }

    internal static void ResetSelectedBrushSize()
    {
        if (ObjectManipulator.IsDragging)
        {
            return;
        }
        
        UndoRedo.CommitPending();
        
        var targets = Selection.Targets.Where(target => target.Object is ProjectShockGL.Core.BrushBox).ToArray();
        var before = targets.Select(target => ((ProjectShockGL.Core.BrushBox)target.Object!).Size).ToArray();
        
        if (before.All(size => size == Vector3.One)) 
        { 
            return;
        }
        
        var after = targets.Select(_ => Vector3.One).ToArray();

        Apply(after);
        
        UndoRedo.Register(new PropertyChangeAction<Vector3[]>(Apply, before, after));
        
        return;

        void Apply(Vector3[] sizes)
        {
            for (var i = 0; i < targets.Length; i++)
            {
                if (targets[i].Object is ProjectShockGL.Core.BrushBox { IsDestroyed: false } brush)
                    brush.Size = sizes[i];
            }
            EditorLevelManager.RefreshDirty();
        }
    }

    private static void OnBeforeRender(float deltaTime)
    {
        _imGui.Update(deltaTime);
    }

    private static void OnRenderBackground(Graphics graphics)
    {
        UIEditor.Render(graphics);
        SceneGrid.Render(graphics);
        SelectionBounds.Draw(graphics, _windowSize, SceneMin, SceneMax);
    }

    private static void OnRender(Graphics graphics)
    {
        ProjectShockGL.Core.Game.Instance.World.DebugRenderSelected(new DebugDraw(graphics), Selection.Objects);
        

        OutputLinks.Render(graphics, ProjectShockGL.Core.Game.Instance.World, Selection.Objects);
    }

    private static void OnAfterRender(float deltaTime)
    {
        LightmapBakeWindow.Update();
        if (_windowSize.X < 400 || _windowSize.Y < 200)
        {
            ObjectManipulator.Cancel();
            
            _imGui.Render();
            
            return;
        }
        
        DrawMenuBar();
        DrawToolbar();
        DrawSceneViewControls();
        DrawSceneHints();
        
        SceneStatistics.Draw(Application.RenderStatistics, _windowSize, SceneMin, SceneMax);

        SceneAxes.Draw(SceneMin, SceneMax, Camera.Active.Transform.Rotation);
        
        DrawHierarchy();
        
        if (_showGroups)
        {
            ImGui.SetNextWindowPos(new Vector2(0, 58 + (_windowSize.Y - 86) * 0.32f));
            ImGui.SetNextWindowSize(new Vector2(LeftWidth, (_windowSize.Y - 86) * 0.28f));
            
            if (ImGui.Begin("Groups", PanelFlags))
            {
                SceneGroups.Draw(ProjectShockGL.Core.Game.Instance.World.GetAllObjects(true));
            }
            
            ImGui.End();
        }

        ImGui.SetNextWindowPos(new Vector2(0, 58 + (_windowSize.Y - 86) * 0.60f));
        ImGui.SetNextWindowSize(new Vector2(LeftWidth, (_windowSize.Y - 86) * 0.40f));
        
        Palette.Draw();
        
        ImGui.SetNextWindowPos(new Vector2(_windowSize.X - RightWidth, 58));
        ImGui.SetNextWindowSize(new Vector2(RightWidth, _windowSize.Y - 86));
        
        Inspector.Draw();
        OutputsWindow.Draw();
        EnvironmentWindow.Draw(ref _showEnvironment);
        LightmapBakeWindow.Draw();
        UIEditor.Draw();
        EntityAssetEditor.Draw();
        AudioGroupsEditor.Draw();
        PostProcessingEditor.Draw();
        UserSettingsEditor.Draw();
        ParticleEditor.Draw();
        ShaderEditor.Draw();
        BrushTextureWindow.Draw(_windowSize, SceneMin, SceneMax);
        BrushSliceWindow.Draw();
        
        DrawStatus();
        DrawPopups();

        var mouse = ImGui.GetIO().MousePos;
        
        var allowScene = InScene(mouse) && !ImGui.GetIO().WantCaptureMouse &&
                         _pendingAction == null && _error == null &&
                         !ImGui.IsMouseDown(ImGuiMouseButton.Right) && !ImGui.IsMouseDown(ImGuiMouseButton.Middle);

        if (allowScene)
        {
            SceneCamera.Zoom(ImGui.GetIO().MouseWheel);
        }
        
        var owned = BrushSliceWindow.Open
            ? BrushSliceWindow.DrawScene(_windowSize, SceneMin, SceneMax, allowScene)
            : !BrushTextureWindow.Open && ObjectManipulator.Draw(_windowSize, SceneMin, SceneMax, allowScene);

        if (allowScene && !owned && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            if (BrushTextureWindow.Open)
            {
                BrushTextureWindow.PickAt(mouse, _windowSize);
            }
            else
            {
                ObjectPicker.PickAt(mouse, _windowSize, ImGui.GetIO().KeyShift || Input.IsKey(Key.ShiftLeft) || Input.IsKey(Key.ShiftRight));
            }
        }
        
        _imGui.Render();
    }

    private static void OnResized(Vector2D<int> size)
    {
        _windowSize = new Vector2(size.X, size.Y);
    }

    private static void OnUnload()
    {
        EditorSession.Remember();
        
        ObjectManipulator.Cancel();
        LightmapBakeWindow.Dispose();
        UIEditor.Dispose();
        ParticleEditor.Dispose();
        ShaderEditor.Dispose();
        AudioGroupsEditor.Dispose();
        PostProcessingEditor.Dispose();
        ScenePlayLauncher.Dispose();
        UserSettingsEditor.Dispose();
        
        _clipboard?.Dispose();
        _clipboard = null;
        _imGui.Dispose();
    }

    private static bool OnWindowClosing()
    {
        if (!ShaderEditor.AllowClose())
        {
            return false;
        }

        if (!ParticleEditor.AllowClose())
        {
            return false;
        }

        if (!AudioGroupsEditor.AllowClose())
        {
            return false;
        }

        if (!PostProcessingEditor.AllowClose())
        {
            return false;
        }

        if (!UserSettingsEditor.AllowClose())
        {
            return false;
        }
        
        if (!EntityAssetEditor.AllowClose())
        {
            _allowClose = false;
            return false;
        }

        if (!UIEditor.AllowClose())
        {
            return false;
        }
        
        if (_allowClose)
        {
            return true;
        }
        
        var canClose = false;
        
        Execute(() =>
        {
            ObjectManipulator.Commit();
            EditorLevelManager.RefreshDirty();
            
            canClose = !EditorLevelManager.IsDirty;
            
            if (!canClose)
            {
                RequestChange(() => { _allowClose = true; Application.Quit(); });
            }
        });
        
        return canClose;
    }

    public static void Report(string message)
    {
        _status = message;
    }
    
    public static void Execute(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            _error = ex.GetBaseException().Message;
            _requestErrorPopup = true;
            _status = "Operation failed";
            
            Log.PrintError("Editor action failed.", ex);
        }
    }

    private static void RequestChange(Action action)
    {
        Execute(() =>
        {
            ObjectManipulator.Commit();
            EditorLevelManager.RefreshDirty();
            
            if (!EditorLevelManager.IsDirty)
            {
                action(); return;
            }
            
            _pendingAction = action;
            _requestUnsavedPopup = true;
        });
    }

    private static bool Save(bool saveAs = false)
    {
        var path = EditorLevelManager.CurrentPath;
        
        if (saveAs || path == null)
        {
            using var dialog = new NativeFileDialog().SaveFile().AddFilter("Level Files", "level");
            var result = dialog.Open(out string? selected, DefaultDirectory(), EditorLevelManager.DisplayName);

            if (result != DialogResult.Okay || string.IsNullOrWhiteSpace(selected))
            {
                return false;
            }
            
            path = Path.HasExtension(selected) ? selected : selected + ".level";
        }
        
        EditorLevelManager.SaveCurrentLevel(path);
        
        _status = $"Saved: {path}";
        
        return true;
    }

    private static void BuildAndPlayCurrentLevel()
    {
        if (_buildTask != null || ScenePlayLauncher.IsRunning)
        {
            return;
        }
        
        var project = Settings.GetPath("Play", "ProjectPath", "");

        if (string.IsNullOrWhiteSpace(project) || !File.Exists(project))
        {
            throw new InvalidOperationException("Set [Play] ProjectPath in EditorSettings.ini to the game's .csproj.");
        }
        
        var executable = Settings.GetPath("Play", "Executable", "");

        if (string.IsNullOrWhiteSpace(executable))
        {
            throw new InvalidOperationException("Set [Play] Executable in EditorSettings.ini to the game exe produced by the build.");
        }
        
        ObjectManipulator.Commit();
        UndoRedo.CommitPending();

        if (!Save())
        {
            return;
        }
        
        _buildLevel = EditorLevelManager.CurrentPath!;
        _buildContent = Content.Path;
        _buildExecutable = executable;
        
        _status = "Building game...";
        _buildOutput = "Building game...";
        
        _showBuildOutput = true;
        
        var configuration = Settings.GetString("Play", "BuildConfiguration", "Debug");
        
        _buildTask = Task.Run(() => SceneBuildRunner.Build(project, configuration));
    }

    private static void PlayCurrentLevel()
    {
        if (ScenePlayLauncher.IsRunning)
        {
            return;
        }
        
        var executable = ScenePlayLauncher.CheckExecutable(Settings.GetPath("Play", "Executable", ""));
        
        ObjectManipulator.Commit();
        UndoRedo.CommitPending();

        if (!Save())
        {
            return;
        }
        
        var start = ScenePlayLauncher.BuildStartInfo(executable, EditorLevelManager.CurrentPath!, Content.Path);
        ScenePlayLauncher.Start(start);
        
        _status = $"Playing: {EditorLevelManager.DisplayName}";
    }

    private static string DefaultDirectory()
    {
        if (EditorLevelManager.CurrentPath != null)
        {
            return Path.GetDirectoryName(EditorLevelManager.CurrentPath)!;
        }
        
        var directory = Path.Combine(Content.Path, "Levels");
        Directory.CreateDirectory(directory);
        
        return directory;
    }

    private static void Open()
    {
        using var dialog = new NativeFileDialog().AddFilter("Level Files", "level");
        var result = dialog.Open(out string? path, DefaultDirectory(), "");
        
        if (result != DialogResult.Okay || string.IsNullOrWhiteSpace(path))
        {
            return;
        }
        
        EditorLevelManager.OpenLevel(path);
        
        _status = $"Opened: {path}";
    }

    public static void DuplicateSelection()
    {
        if (!CanDuplicateSelection || ObjectManipulator.IsDragging)
        {
            return;
        }
        
        Execute(() =>
        {
            var count = Selection.Details.Length > 0 ? SceneSelection.Duplicate() : SceneObjects.Duplicate(Selection.Objects).Length;
            _status = $"Duplicated: {count} item(s)";
        });
    }

    public static void DeleteSelection()
    {
        var selected = Selection.Targets;
        
        if (selected.Length == 0)
        {
            return;
        }
        
        Execute(() =>
        {
            if (selected.Any(target => target.IsDetail))
            {
                SceneSelection.Delete();
            }
            else
            {
                SceneObjects.Delete(Selection.Objects);
            }
            
            _status = $"Deleted: {selected.Length} item(s)";
        });
    }

    private static void DrawHierarchy()
    {
        ImGui.SetNextWindowPos(new Vector2(0, 58));
        ImGui.SetNextWindowSize(new Vector2(LeftWidth, (_windowSize.Y - 86) * (_showGroups ? 0.32f : 0.60f)));
        
        if (ImGui.Begin("Scene", PanelFlags))
        {
            SceneFolders.Draw();
        }
        
        ImGui.End();
    }

    private static void DrawMenuBar()
    {
        if (!ImGui.BeginMainMenuBar())
        {
            return;
        }
        
        if (ImGui.BeginMenu("File"))
        {
            if (ImGui.MenuItem("New", "Ctrl+N"))
            {
                RequestChange(EditorLevelManager.NewLevel);
            }

            if (ImGui.MenuItem("Open...", "Ctrl+O"))
            {
                RequestChange(Open);
            }
            
            ImGui.Separator();

            if (ImGui.MenuItem("Save", "Ctrl+S"))
            {
                Execute(() => Save());
            }

            if (ImGui.MenuItem("Save As...", "Ctrl+Shift+S"))
            {
                Execute(() => Save(true));
            }
            
            ImGui.Separator();

            if (ImGui.MenuItem("Exit"))
            {
                RequestChange(() => { _allowClose = true; Application.Quit(); });
            }
            
            ImGui.EndMenu();
        }
        if (ImGui.BeginMenu("Edit"))
        {
            if (ImGui.MenuItem("Undo", "Ctrl+Z", false, UndoRedo.CanUndo))
            {
                Execute(() => { UndoRedo.Undo(); EditorLevelManager.RefreshDirty(); });
            }

            if (ImGui.MenuItem("Redo", "Ctrl+Y", false, UndoRedo.CanRedo))
            {
                Execute(() => { UndoRedo.Redo(); EditorLevelManager.RefreshDirty(); });
            }

            if (ImGui.MenuItem("Duplicate selection", "Ctrl+D", false, CanDuplicateSelection && !ObjectManipulator.IsDragging))
            {
                DuplicateSelection();
            }

            if (ImGui.MenuItem("Delete selection", "Delete", false, Selection.Targets.Length > 0))
            {
                DeleteSelection();
            }
            
            if (ImGui.MenuItem("Texture", "", BrushTextureWindow.Open))
            {
                ObjectManipulator.Commit();
                UndoRedo.CommitPending();
                BrushShapeEditor.SetMode(BrushShapeMode.Object);
                BrushTextureWindow.Open = !BrushTextureWindow.Open;
            }

            if (ImGui.MenuItem("Slice Brush", "", BrushSliceWindow.Open,
                    Selection.Targets.Length == 1 && Selection.Object is ProjectShockGL.Core.Brush))
                BrushSliceWindow.Show();

            if (ImGui.MenuItem("Outputs", "", OutputsWindow.Open))
            {
                OutputsWindow.Open = !OutputsWindow.Open;
            }

            if (ImGui.MenuItem("Entity Asset Editor", "", EntityAssetEditor.Open))
            {
                EntityAssetEditor.Toggle();
            }

            if (ImGui.MenuItem("Audio Groups Editor", "", AudioGroupsEditor.Open))
            {
                AudioGroupsEditor.Toggle();
            }

            if (ImGui.MenuItem("Post Processing Editor", "", PostProcessingEditor.Open))
            {
                PostProcessingEditor.Toggle();
            }

            if (ImGui.MenuItem("UserSettings Editor", "", UserSettingsEditor.Open))
            {
                UserSettingsEditor.Toggle();
            }

            if (ImGui.MenuItem("Particle Editor", "", ParticleEditor.Open))
            {
                ParticleEditor.Toggle();
            }

            if (ImGui.MenuItem("Shader Editor", "", ShaderEditor.Open))
            {
                ShaderEditor.Toggle();
            }

            if (ImGui.MenuItem("UI Editor", "", UIEditor.Open))
            {
                UIEditor.Toggle();
            }

            if (ImGui.MenuItem("Bake Lighting", "", LightmapBakeWindow.Open))
            {
                LightmapBakeWindow.Open = !LightmapBakeWindow.Open;
            }
            
            if (ImGui.MenuItem("Environment", "", _showEnvironment))
            {
                _showEnvironment = !_showEnvironment;
            }
            
            ImGui.EndMenu();
        }
        
        if (ImGui.BeginMenu("View"))
        {
            if (ImGui.MenuItem("Groups", "", _showGroups))
            {
                _showGroups = !_showGroups;
            }

            if (ImGui.MenuItem("Statistics", "", SceneStatistics.Show))
            {
                SceneStatistics.Show = !SceneStatistics.Show;
            }

            if (ImGui.MenuItem("Post processing", "", PostProcessSettings.Enabled))
            {
                PostProcessSettings.Enabled = !PostProcessSettings.Enabled;
            }

            var grid = SceneGrid.Show;

            if (ImGui.MenuItem("Grid", "", grid))
            {
                SceneGrid.Show = !grid;
            }
            
            ImGui.EndMenu();
        }
        
        ImGui.TextUnformatted($"   {EditorLevelManager.DisplayName}{(EditorLevelManager.IsDirty ? " *" : "")}");
        ImGui.EndMainMenuBar();
    }

    private static void DrawToolbar()
    {
        ImGui.SetNextWindowPos(new Vector2(0, 24));
        ImGui.SetNextWindowSize(new Vector2(_windowSize.X, 34));
        
        if (ImGui.Begin("##toolbar", PanelFlags | ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar))
        {
            ImGui.BeginDisabled(ObjectManipulator.IsDragging);
            
            foreach (var mode in Enum.GetValues<ManipulationMode>())
            {
                if (mode != ManipulationMode.Move)
                {
                    ImGui.SameLine();
                }
                
                var hotkey = mode switch { ManipulationMode.Move => "G", ManipulationMode.Rotate => "R", ManipulationMode.Scale => "T", _ => "B" };

                if (ImGui.RadioButton($"{mode} ({hotkey})", ObjectManipulator.Mode == mode))
                {
                    ObjectManipulator.Mode = mode;
                }
            }
            
            ImGui.SameLine();
            
            if (Selection.Targets.Length == 1 && Selection.Object is ProjectShockGL.Core.Brush)
            {
                if (ImGui.Button("Slice")) BrushSliceWindow.Show();
                ImGui.SameLine();
                foreach (var shapeMode in Enum.GetValues<BrushShapeMode>())
                {
                    if (ImGui.RadioButton(shapeMode.ToString(), BrushShapeEditor.Mode == shapeMode))
                    {
                        BrushSliceWindow.Cancel();
                        BrushShapeEditor.SetMode(shapeMode);
                    }
                    ImGui.SameLine();
                }
            }
            var local = ObjectManipulator.Local;

            if (ImGui.Checkbox("Local", ref local))
            {
                ObjectManipulator.Local = local;
            }
            
            ImGui.SameLine();
            
            var snap = ObjectManipulator.SnapEnabled;

            if (ImGui.Checkbox("Snap", ref snap))
            {
                ObjectManipulator.SnapEnabled = snap;
            }
            
            ImGui.SameLine();
            ImGui.SetNextItemWidth(70);
            
            var step = SceneGrid.Step;

            if (ImGui.InputFloat("Move step", ref step))
            {
                SceneGrid.Step = float.IsFinite(step) ? Math.Clamp(step, 0.01f, 100) : 1;
            }
            
            ImGui.SameLine();
            ImGui.SetNextItemWidth(60);
            
            var angle = ObjectManipulator.RotationStep;

            if (ImGui.InputFloat("Angle", ref angle))
            {
                ObjectManipulator.RotationStep = float.IsFinite(angle) ? Math.Clamp(angle, 1, 180) : 15;
            }
            
            ImGui.EndDisabled();
            
            ImGui.SameLine();
            var preview = Application.EditorPreview;

            if (ImGui.RadioButton("Lit", !preview.Unlit))
            {
                preview.Unlit = false;
            }
            
            ImGui.SameLine();

            if (ImGui.RadioButton("Unlit", preview.Unlit))
            {
                preview.Unlit = true;
            }
            
            ImGui.SameLine();
            
            var environmentEnabled = preview.EnvironmentEnabled;

            if (ImGui.Checkbox("Environment", ref environmentEnabled))
            {
                preview.EnvironmentEnabled = environmentEnabled;
            }
            ImGui.SameLine();
            
            var playing = ScenePlayLauncher.IsRunning;
            
            ImGui.BeginDisabled(playing || _buildTask != null || ObjectManipulator.IsDragging || _pendingAction != null || _error != null);

            if (ImGui.Button(playing ? "Playing..." : "Play"))
            {
                Execute(PlayCurrentLevel);
            }
            
            ImGui.SameLine();

            if (ImGui.Button(_buildTask != null ? "Building..." : "Build & Play"))
            {
                Execute(BuildAndPlayCurrentLevel);
            }
            
            ImGui.EndDisabled();
            

        }
        
        ImGui.End();
    }

    private static void DrawSceneViewControls()
    {
        if (UIEditor.Open || ParticleEditor.Open || ShaderEditor.Open)
        {
            return;
        }

        ImGui.SetNextWindowPos(SceneMin + new Vector2(10, 10));
        ImGui.SetNextWindowBgAlpha(0.75f);
        
        if (ImGui.Begin("##sceneViewControls", PanelFlags | ImGuiWindowFlags.NoTitleBar |
                ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoScrollbar |
                ImGuiWindowFlags.NoFocusOnAppearing))
        {
            ImGui.BeginDisabled(ObjectManipulator.IsDragging);
            ImGui.SetNextItemWidth(110);
            
            var viewMode = (int)SceneCamera.ViewMode;

            if (ImGui.Combo("##sceneViewMode", ref viewMode, new[] { "Perspective", "Top", "Front", "Side" }, 4))
            {
                SceneCamera.SetView((SceneViewMode)viewMode);
            }
            
            ImGui.EndDisabled();

            if (ImGui.Button("Camera", new Vector2(110, 0)))
            {
                ImGui.OpenPopup("Camera settings");
            }
            
            if (ImGui.BeginPopup("Camera settings"))
            {
                var speed = SceneCamera.Speed;

                if (ImGui.SliderFloat("Camera speed", ref speed, 1, 30))
                {
                    SceneCamera.Speed = speed;
                }
                
                var sensitivity = SceneCamera.MouseSensitivity;

                if (ImGui.SliderFloat("Mouse sensitivity", ref sensitivity, 0.02f, 1))
                {
                    SceneCamera.MouseSensitivity = sensitivity;
                }
            
                ImGui.EndPopup();
            }
        }
        ImGui.End();
    }
    private static void DrawSceneHints()
    {
        if (UIEditor.Open || ParticleEditor.Open || ShaderEditor.Open)
        {
            return;
        }
        
        var draw = ImGui.GetBackgroundDrawList();
        
        var padding = ImGui.GetStyle().WindowPadding;
        var position = SceneMin + new Vector2(140 + padding.X * 2, 10 + padding.Y);
        
        var text = SceneCamera.ViewMode == SceneViewMode.Perspective
            ? "Shift: select multiple | Ctrl: snap | Esc: cancel\nRMB + WASD/QE: camera | F: focus"
            : "Shift: select multiple | Ctrl: snap | Esc: cancel\nMMB: pan | Wheel: zoom | F: focus";
        
        if (Selection.Targets.Length == 1 && Selection.Object is ProjectShockGL.Core.Brush &&
            BrushShapeEditor.Mode != BrushShapeMode.Object && !BrushTextureWindow.Open)
            text = $"Brush {BrushShapeEditor.Mode}: click points / face centres | drag arrows\n" + text;
        if (ObjectManipulator.Local && BrushShapeEditor.Mode == BrushShapeMode.Faces &&
            Selection.Targets.Length == 1 && Selection.Object is ProjectShockGL.Core.Brush && !BrushTextureWindow.Open)
            text = "Local: N = averaged face normal\n" + text;
        if (BrushTextureWindow.Open)
            text = "Texture: click a BrushBox / Brush face\n" + text;
        if (BrushSliceWindow.Open) text = BrushSliceWindow.Hint + "\n" + text;
        var size = ImGui.CalcTextSize(text);
        
        draw.PushClipRect(SceneMin, SceneMax, true);
        
        draw.AddRectFilled(position - new Vector2(5), position + size + new Vector2(5), 0xAA202020, 4);
        draw.AddText(position, 0xFFE0E0E0, text);
        
        draw.PopClipRect();
    }
    
    private static void DrawStatus()
    {
        ImGui.SetNextWindowPos(new Vector2(0, _windowSize.Y - 28));
        ImGui.SetNextWindowSize(new Vector2(_windowSize.X, 28));

        if (ImGui.Begin("##status", PanelFlags | ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar))
        {
            ImGui.TextUnformatted(_status);
        }
        
        ImGui.End();
    }

    private static void DrawBuildOutput()
    {
        if (!_showBuildOutput)
        {
            return;
        }
        
        ImGui.SetNextWindowSize(new Vector2(850, 450), ImGuiCond.FirstUseEver);
        
        if (ImGui.Begin("Build Output", ref _showBuildOutput))
        {
            if (ImGui.Button("Copy"))
            {
                ImGui.SetClipboardText(_buildOutput);
            }
            
            ImGui.BeginChild("Build log", new Vector2(0, 0), ImGuiChildFlags.None, ImGuiWindowFlags.HorizontalScrollbar);
            ImGui.TextUnformatted(_buildOutput);
            ImGui.EndChild();
        }
        
        ImGui.End();
    }
    private static void DrawPopups()
    {
        DrawBuildOutput();
        
        if (_requestUnsavedPopup)
        {
            ImGui.OpenPopup("Unsaved changes"); 
            _requestUnsavedPopup = false;
        }
        
        if (ImGui.BeginPopupModal("Unsaved changes", ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.TextUnformatted("Save changes before continuing?");

            if (ImGui.Button("Save"))
            {
                Execute(() => { if (Save()) CompletePending(); });
            }
            
            ImGui.SameLine();

            if (ImGui.Button("Discard"))
            {
                Execute(CompletePending);
            }
            
            ImGui.SameLine();

            if (ImGui.Button("Cancel"))
            {
                _pendingAction = null; ImGui.CloseCurrentPopup();
            }
            
            ImGui.EndPopup();
        }

        if (_requestErrorPopup)
        {
            ImGui.OpenPopup("Editor error"); 
            _requestErrorPopup = false;
        }
        
        var errorSize = Vector2.Min(new Vector2(560, 280), ImGui.GetIO().DisplaySize * 0.9f);
        ImGui.SetNextWindowSize(errorSize, ImGuiCond.Appearing);

        if (ImGui.BeginPopupModal("Editor error"))
        {
            if (ImGui.BeginChild("##errorMessage", new Vector2(0, -ImGui.GetFrameHeightWithSpacing())))
            {
                ImGui.PushTextWrapPos(0);
                ImGui.TextUnformatted(_error ?? "");
                ImGui.PopTextWrapPos();
            }

            ImGui.EndChild();

            if (ImGui.Button("OK"))
            {
                _error = null; ImGui.CloseCurrentPopup();
            }
            
            ImGui.EndPopup();
        }
    }

    private static void CompletePending()
    {
        var action = _pendingAction;
        
        _pendingAction = null;
        
        ImGui.CloseCurrentPopup();
        
        action?.Invoke();
    }
}


