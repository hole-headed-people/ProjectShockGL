using Camera = ProjectShockGL.Rendering.Camera;
using System.Numerics;
using CameraEntity = ProjectShockGL.Placeables.CameraEntity;
using CameraCaptureEntity = ProjectShockGL.Placeables.CameraCaptureEntity;
using MonitorEntity = ProjectShockGL.Placeables.Monitor;
using Newtonsoft.Json;
using ProjectShockGL;
using ProjectShockGL.Core;
using Color = ProjectShockGL.Rendering.Color;
using ProjectShockGL.Tools;
using ProjectShockGLEditor;
using GameObject = ProjectShockGL.Core.Object;
using Game = ProjectShockGL.Core.Game;
using Environment = ProjectShockGL.Environment;

if (args.Contains("--launch-probe") || System.Environment.GetEnvironmentVariable("SHOCK_PLAY_PROBE_OUTPUT") != null)
{
    Settings.Initialize();
    Content.Initialize(null!);
    var output = System.Environment.GetEnvironmentVariable("SHOCK_PLAY_PROBE_OUTPUT") ?? args[Array.IndexOf(args, "--probe-output") + 1];
    var level = Settings.GetString("Game", "StartupLevel", "");
    var loaded = Content.LoadLevel(level) ?? throw new Exception("The launched process could not load its requested level.");
    File.WriteAllText(output, JsonConvert.SerializeObject(new
    {
        Level = level, Content = Content.Path, WorkingDirectory = Directory.GetCurrentDirectory(),
        loaded.KillY, Count = loaded.Placeables.Length
    }));
    var deadline = DateTime.UtcNow.AddSeconds(10);
    while (!File.Exists(output + ".release") && DateTime.UtcNow < deadline) Thread.Sleep(10);
    return;
}
var testRoot = Path.Combine(AppContext.BaseDirectory, "EditorCheckData", Guid.NewGuid().ToString("N"));
var saveDirectory = Path.Combine(testRoot, $"SaveCheck-{Guid.NewGuid():N}");
var buildCheckRoot = Path.Combine(Path.GetTempPath(), "Shock build check " + Guid.NewGuid());
Directory.CreateDirectory(buildCheckRoot);
var buildCheckProject = Path.Combine(buildCheckRoot, "Check.csproj");
File.WriteAllText(buildCheckProject, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>");
File.WriteAllText(Path.Combine(buildCheckRoot, "Check.cs"), "public class Check { }");
var goodBuild = SceneBuildRunner.Build(buildCheckProject, "Debug").GetAwaiter().GetResult();
if (!goodBuild.Success) throw new Exception(goodBuild.Output);
File.WriteAllText(Path.Combine(buildCheckRoot, "Check.cs"), "invalid C# source");
var badBuild = SceneBuildRunner.Build(buildCheckProject, "Debug").GetAwaiter().GetResult();
if (badBuild.Success || !badBuild.Output.Contains("error")) throw new Exception("Build failure was not captured.");
var missingBuild = SceneBuildRunner.Build("", "Debug").GetAwaiter().GetResult();
if (missingBuild.Success) throw new Exception("Missing project accepted.");
Console.WriteLine("PASS: Background game build captures successful and failed compilation, paths with spaces and missing projects");
var settingsPath = Path.Combine(AppContext.BaseDirectory, "DefaultSettings.ini");
var gameSettings = $"[Game]\nName=EditorChecks\nClass=CheckGame, EditorChecks\nSaveDirectory={saveDirectory}\n[Content]\nCustomPath={testRoot}\n[Localization]\nTables=TextChecks\nLanguage=en\n";
Directory.CreateDirectory(Path.Combine(testRoot, "Entities"));
Directory.CreateDirectory(Path.Combine(testRoot, "Geometry"));
File.WriteAllText(settingsPath, gameSettings);
File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "DefaultSettings.ini"), "\n[Layers]\n0=Default\n");
File.WriteAllText(Path.Combine(testRoot, "Entities", "Check.json"),
    "{\"Class\":\"CheckEntity, EditorChecks\",\"Parameters\":{}}");
File.WriteAllText(Path.Combine(testRoot, "Entities", "Broken.json"),
    "{\"Class\":\"BrokenEntity, EditorChecks\",\"Parameters\":{}}");
File.WriteAllText(Path.Combine(testRoot, "Entities", "Rejecting.json"),
    "{\"Class\":\"RejectingEntity, EditorChecks\",\"Parameters\":{}}");
File.WriteAllText(Path.Combine(testRoot, "Entities", "Light.json"),
    "{\"Class\":\"ProjectShockGL.Core.Light, ProjectShockGL\",\"Parameters\":{}}");
File.WriteAllText(Path.Combine(testRoot, "Geometry", "Box.json"),
    "{\"Model\":\"Missing\",\"Texture\":\"Missing\",\"ColliderType\":\"Box\",\"Size\":[1,1,1]}");
foreach (var (cameraAssetName, cameraAssetType) in new[] { ("Camera", typeof(CameraEntity)), ("CameraCapture", typeof(CameraCaptureEntity)), ("Monitor", typeof(MonitorEntity)) })
{
    File.WriteAllText(Path.Combine(testRoot, "Entities", cameraAssetName + ".json"),
        JsonConvert.SerializeObject(new EntityData { Class = cameraAssetType.AssemblyQualifiedName! }));
}
Directory.CreateDirectory(Path.Combine(testRoot, "Localization"));
File.WriteAllText(Path.Combine(testRoot, "Localization", "TextChecks.json"),
    """{"Languages":{"en":{"Translations":{"Next":["Next"],"Prev":["Previous"]}},"ru":{"Translations":{"Next":["Следующий"],"Prev":["Предыдущий"]}}}}""");
Settings.Initialize();
Content.Initialize(null!); // Fixture assets deliberately contain no GPU resources.
Game.Initialize();
((CheckGame)Game.Instance).LoadForTest();

Run("Shader document preserves source, supports existing Save and Save As, drafts and safe close state", () =>
{
    var directory=Path.Combine(testRoot,"ShaderDocuments");
    var document=new ShaderAssetDocument(directory);
    Check(!document.IsDirty && document.FilePath==null);
    document.Text+="\n// User comment: цвет\n";
    Check(document.IsDirty);
    var path=Path.Combine(directory,"Original.shader");
    document.Save(path);
    Check(!document.IsDirty && File.ReadAllText(path)==document.Text && document.FilePath==path);
    document.Text+="// retained formatting\n";
    document.Save(document.FilePath!);
    Check(File.ReadAllText(path).EndsWith("// retained formatting\n"));
    var copy=Path.Combine(directory,"Copy.shader");
    document.Save(copy);
    Check(document.FilePath==copy && !document.IsDirty);
    document.Text="Surface = Broken\nOutputs\n Emission = Missing";
    document.Save(copy); // Saving a draft must not require successful compilation.
    document.New();Check(document.FilePath==null && !document.IsDirty);
    document.Open(copy);Check(document.Text.Contains("Broken") && !document.IsDirty);
    document.Text="edited";document.DiscardChanges();Check(document.Text.Contains("Broken")&&!document.IsDirty);
    var before=document.Text;
    Throws(()=>document.Open(Path.Combine(directory,"Missing.shader")));
    Check(document.Text==before && document.FilePath==copy);
    Throws(()=>document.Save(Path.Combine(testRoot,"Outside.shader")));
    Throws(()=>document.Save(Path.Combine(directory,"Wrong.frag")));
    Throws(()=>document.Text=new string('x',ShaderAssetDocument.MaximumLength+1));
    Check(document.Text==before && document.FilePath==copy);
});
Run("Shader function documents support New/Open/Save/Save As and unsaved validation", () =>
{
    var directory=Path.Combine(testRoot,"LibraryDocuments");
    var document=new ShaderAssetDocument(directory);
    document.New(ShaderDocumentKind.FunctionLibrary);
    Check(document.IsFunctionLibrary && document.Extension==".shaderfunctions" && document.FilePath==null && !document.IsDirty);
    var unsavedPath=document.SourceName;
    var libraries=ShaderFunctionLibraries.LoadDirectory(directory,unsavedPath,document.Text);
    libraries.Validate();
    Check(!Directory.Exists(directory) && libraries.FunctionNames.Contains("MyFunction"));
    document.Text+="\n// русский комментарий\n";
    var original=Path.Combine(directory,"Nested","Shared.shaderfunctions");
    document.Save(original);
    Check(document.FilePath==original && !document.IsDirty && File.ReadAllText(original)==document.Text);
    document.Text+="// changed\n";
    document.Save(document.FilePath!);
    Check(File.ReadAllText(original).EndsWith("// changed\n"));
    var copy=Path.Combine(directory,"Copy.shaderfunctions");
    document.Save(copy);
    Check(document.FilePath==copy && !document.IsDirty && File.ReadAllText(copy)==document.Text);
    document.New();
    Check(!document.IsFunctionLibrary && document.Extension==".shader");
    document.Open(original);
    Check(document.IsFunctionLibrary && document.FilePath==original);
    var before=document.Text;
    Throws(()=>document.Save(Path.Combine(directory,"Wrong.shader")));
    Throws(()=>document.Open(Path.Combine(directory,"Missing.shaderfunctions")));
    Check(document.IsFunctionLibrary && document.FilePath==original && document.Text==before);
    document.Text="Functions\n Broken(): Float\n {\n return Missing\n }\n";
    document.Save(original); // Draft saving remains independent of Compile.
    document.New();
    document.Open(original);
    Check(document.IsFunctionLibrary && document.Text.Contains("Missing") && !document.IsDirty);
    // The in-memory version replaces, rather than adds to, the broken file.
    File.Delete(copy);
    var corrected="Functions\n Corrected(): Float\n {\n return 1.0\n }\n";
    ShaderFunctionLibraries.LoadDirectory(directory,document.SourceName,corrected).Validate();
    Check(File.ReadAllText(original).Contains("Missing"));
    Throws(()=>ShaderFunctionLibraries.LoadDirectory(directory,Path.Combine(testRoot,"Outside.shaderfunctions"),corrected));
    Throws(()=>ShaderFunctionLibraries.LoadDirectory(directory,sourcePath:original));
    document.Text=corrected;
    document.DiscardChanges();
    Check(document.Text.Contains("Missing") && !document.IsDirty);
});
Run("Image shader JSON preserves typed overrides and rejects Lit/invalid parameters without needing GPU", () =>
{
    var directory=Path.Combine(Content.Path,"Shaders");
    Directory.CreateDirectory(directory);
    var shaderName="EditorImageShader";
    File.WriteAllText(Path.Combine(directory,shaderName+".shader"),"""
Surface = Unlit
Fog = On
Parameters
 Gain: Float = 1
 Flag: Bool = false
 Index: Int = 0
 Shift: Vector2 = Vector2(0, 0)
 Axis: Vector3 = Vector3(0, 0, 0)
 Tint: Color = White
 ExtraTexture: Texture
Outputs
 BaseColor = Color(1)
""");
    var canvas=new ProjectShockGL.UI.Canvas();
    try
    {
        var image=canvas.Add<ProjectShockGL.UI.Image>();
        image.ShaderAsset=Content.LoadShaderAsset(shaderName);
        image.ShaderParameters.Set("Gain",.25f);
        image.ShaderParameters.Set("Flag",true);
        image.ShaderParameters.Set("Index",2);
        image.ShaderParameters.Set("Shift",new Vector2(.1f,.2f));
        image.ShaderParameters.Set("Axis",new Vector3(1,2,3));
        image.ShaderParameters.Set("Tint",new Color(.2f,.4f,.6f,.8f));
        image.ShaderParameters.Set("ExtraTexture","Other");
        var asset=ProjectShockGL.UI.UIAsset.Capture(image);
        Check(asset.Root.ShaderAsset==shaderName && asset.Root.ShaderParameters.Count==7);
        var json=JsonConvert.SerializeObject(asset,JsonHelper.GetSettings());
        var loaded=JsonConvert.DeserializeObject<ProjectShockGL.UI.UIAsset>(json,JsonHelper.GetSettings())!;
        var restored=(ProjectShockGL.UI.Image)loaded.Instantiate(canvas);
        Check(ReferenceEquals(restored.ShaderAsset,image.ShaderAsset));
        var values=restored.ShaderParameters.Values.ToDictionary(p=>p.Key,p=>p.Value);
        Check((float)values["Gain"]==.25f && (int)values["Flag"]==1 && (int)values["Index"]==2);
        Check((Vector2)values["Shift"]==new Vector2(.1f,.2f) && (Vector3)values["Axis"]==new Vector3(1,2,3));
        Check((Vector4)values["Tint"]==new Vector4(.2f,.4f,.6f,.8f) && (string)values["ExtraTexture"]=="Other");
        Throws(()=>image.ShaderAsset=ShaderAsset.Parse("Surface = Lit"));
        loaded.Root.ShaderParameters["Gain"]="invalid";
        Throws(()=>loaded.Instantiate(canvas));
        loaded.Root.ShaderParameters=new() { ["Unknown"]=1 };
        Throws(()=>loaded.Instantiate(canvas));
        var legacy=new ProjectShockGL.UI.UIAsset { Root=new() { Type="Image" } };
        Check(((ProjectShockGL.UI.Image)legacy.Instantiate(canvas)).ShaderAsset==null);
        loaded.Root.ShaderAsset=null;
        Throws(()=>loaded.Instantiate(canvas));
        image.ShaderAsset=null;
        Check(ProjectShockGL.UI.UIAsset.Capture(image).Root.ShaderParameters.Count==0);
    }
    finally { canvas.Destroy(); }
});
Run("Game launch arguments override startup and Content for one process without rewriting settings", () =>
{
    var directory = Path.Combine(testRoot, "Launch Content");
    Directory.CreateDirectory(directory);
    var before = File.ReadAllText(settingsPath);
    var parsed = GameLaunchArguments.Parse(["--smoke-test", "--level", "Levels/Rooms/Комната 1.level", "--content", directory]);
    Check(parsed.Level == "Rooms/Комната 1" && parsed.ContentDirectory == directory);
    Throws(() => GameLaunchArguments.Parse(["--level"]));
    Throws(() => GameLaunchArguments.Parse(["--level", "../Outside"]));
    Throws(() => GameLaunchArguments.Parse(["--level", "One", "--level", "Two"]));
    Throws(() => GameLaunchArguments.Parse(["--content", Path.Combine(directory, "Missing")]));
    try
    {
        Settings.Initialize(arguments: ["--level", "Rooms/Комната 1.level", "--content", directory]);
        Check(Settings.GetString("Game", "StartupLevel", "Original") == "Rooms/Комната 1");
        Check(Settings.GetPath("Content", "CustomPath", "") == directory);
        Check(Settings.GetSection("Game")["StartupLevel"] == "Rooms/Комната 1");
        Settings.Initialize(isEditor: true, arguments: []);
        var editorLevel = Settings.GetString("Game", "StartupLevel", "Original");
        Settings.Initialize(isEditor: true, arguments: ["--level", "Ignored"]);
        Check(Settings.GetString("Game", "StartupLevel", "Original") == editorLevel);
        Check(File.ReadAllText(settingsPath) == before);
    }
    finally { Settings.Initialize(arguments: []); }
    Check(Settings.GetString("Game", "StartupLevel", "Original") == "Original");
});

Run("Play launches a built process with the saved level and original Content and blocks duplicate runs", () =>
{
    var directory = Path.Combine(testRoot, "Play Content With Spaces");
    var level = Path.Combine(directory, "Levels", "Rooms", "Комната 1.level");
    Directory.CreateDirectory(Path.GetDirectoryName(level)!);
    File.WriteAllText(level, JsonConvert.SerializeObject(new Level { KillY = -123 }, JsonHelper.GetSettings()));
    var originalExe = Path.Combine(AppContext.BaseDirectory, "EditorChecks.exe");
    var executable = Path.Combine(AppContext.BaseDirectory, "PlayProbe-" + Guid.NewGuid().ToString("N") + ".exe");
    var output = Path.Combine(directory, "Result.json");
    File.Copy(originalExe, executable);
    try
    {
        var start = ScenePlayLauncher.BuildStartInfo(executable, level, directory);
        Check(start.FileName == executable && start.WorkingDirectory == AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        Check(start.ArgumentList.SequenceEqual(new[] { "--level", "Rooms/Комната 1", "--content", directory }));
        Check(!start.UseShellExecute && start.CreateNoWindow);
        Throws(() => ScenePlayLauncher.BuildStartInfo(executable, Path.Combine(testRoot, "Outside.level"), directory));
        Throws(() => ScenePlayLauncher.CheckExecutable(""));
        Throws(() => ScenePlayLauncher.CheckExecutable(Path.Combine(directory, "Missing.exe")));
        start.ArgumentList.Add("--launch-probe");
        start.ArgumentList.Add("--probe-output");
        start.ArgumentList.Add(output);
        ScenePlayLauncher.Start(start);
        Check(ScenePlayLauncher.IsRunning);
        Throws(() => ScenePlayLauncher.Start(start));
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!File.Exists(output) && ScenePlayLauncher.IsRunning && DateTime.UtcNow < deadline) Thread.Sleep(10);
        Check(File.Exists(output));
        var result = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(output));
        Check(result.Value<string>("Level") == "Rooms/Комната 1" && result.Value<string>("Content") == directory);
        Check(result.Value<string>("WorkingDirectory") == Path.GetDirectoryName(executable));
        Check(result.Value<float>("KillY") == -123);
        File.WriteAllText(output + ".release", "");
        while (ScenePlayLauncher.IsRunning && DateTime.UtcNow < deadline) Thread.Sleep(10);
        Check(!ScenePlayLauncher.IsRunning);
    }
    finally
    {
        File.WriteAllText(output + ".release", "");
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (ScenePlayLauncher.IsRunning && DateTime.UtcNow < deadline) Thread.Sleep(10);
        ScenePlayLauncher.Dispose();
        if (File.Exists(executable)) File.Delete(executable);
    }
});

Run("Post processing documents save copies, reload cached profiles, retain legacy data and reject failed writes", () =>
{
    var folder = Path.Combine(testRoot, "PostProcessProfiles");
    var document = new PostProcessDocument(folder);
    Check(document.Profile.Mode == PostProcessMode.Effects && !document.IsDirty && document.FilePath == null);
    document.Profile.Effects.Bloom.Enabled = true;
    document.Profile.Effects.Bloom.Intensity = .8f;
    Check(document.IsDirty);
    var first = Path.Combine(folder, "First.json");
    var copy = Path.Combine(folder, "Copy.json");
    document.Save(first);
    Check(!document.IsDirty && document.FilePath == first);
    var cached = Content.LoadPostProcessProfile("First")!;
    document.Profile.Effects.Bloom.Intensity = .3f;
    document.Save(document.FilePath!);
    Check(!ReferenceEquals(cached, Content.LoadPostProcessProfile("First")));
    Check(Content.LoadPostProcessProfile("First")!.Effects.Bloom.Intensity == .3f);
    document.Save(copy);
    document.Profile.Effects.Bloom.Intensity = .7f;
    document.Save(document.FilePath!);
    Check(document.FilePath == copy && PostProcessProfile.Read(copy).Effects.Bloom.Intensity == .7f);
    Check(PostProcessProfile.Read(first).Effects.Bloom.Intensity == .3f);
    document.Profile.Effects.Bloom.Intensity = .9f;
    document.Discard();
    Check(!document.IsDirty && document.Profile.Effects.Bloom.Intensity == .7f && document.FilePath == copy);
    var oldText = File.ReadAllText(copy);
    document.Profile.Mode = (PostProcessMode)99;
    try { document.Save(copy); Check(false); } catch (InvalidDataException) { }
    Check(File.ReadAllText(copy) == oldText && document.IsDirty);
    document.Discard();
    try { document.Save(Path.Combine(testRoot, "Outside.json")); Check(false); } catch (InvalidDataException) { }
    var legacy = Path.Combine(folder, "Legacy.json");
    File.WriteAllText(legacy, """
        {"Enabled":false,"VertexShader":"CustomVertex","FragmentShader":"CustomFragment",
         "Parameters":{"uStrength":0.75,"uTint":[0.1,0.2,0.3,1]}}
        """);
    document.Open(legacy);
    Check(document.Profile.Mode == PostProcessMode.Shader && !document.Profile.Enabled && !document.IsDirty);
    document.Save(copy);
    var restored = PostProcessProfile.Read(copy);
    Check(restored.Mode == PostProcessMode.Shader && restored.VertexShader == "CustomVertex" && restored.FragmentShader == "CustomFragment");
    Check(Newtonsoft.Json.Linq.JToken.DeepEquals(Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(legacy))["Parameters"],
        Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(copy))["Parameters"]));
    File.WriteAllText(Path.Combine(folder, "Broken.json"), "{\"Effects\":null}");
    var before = document.Profile;
    try { document.Open(Path.Combine(folder, "Broken.json")); Check(false); } catch (InvalidDataException) { }
    Check(ReferenceEquals(before, document.Profile) && document.FilePath == copy);
    document.New();
    Check(document.FilePath == null && !document.IsDirty && document.Profile.Mode == PostProcessMode.Effects);
});

Run("Particle velocity lifetime is additive, follows birth rotation and does not accumulate into base velocity",()=>
{
    var world=new World();var owner=world.Spawn<GameObject>();
    owner.Transform.Rotation=Quaternion.CreateFromAxisAngle(Vector3.UnitY,MathF.PI/2);
    var particles=owner.AddComponent<ParticleSystemComponent>();
    particles.EmissionMode=ParticleEmissionMode.Burst;particles.BurstCount=1;
    particles.Velocity=Vector3.Zero;particles.Acceleration=new Vector3(0,2,0);particles.Lifetime=5;
    particles.VelocityOverLifetime=true;
    particles.VelocityCurve=[new(0,new Vector3(2,0,0)),new(1,new Vector3(2,0,0))];
    object Particle() => ((System.Collections.IList)typeof(ParticleSystemComponent).GetField("_particles",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(particles)!)[0]!;
    Vector3 Value(string name) {var value=Particle();return (Vector3)value.GetType().GetField(name)!.GetValue(value)!;}
    world.Update(1);
    Check(Vector3.Distance(Value("Position"),new Vector3(0,1,-2))<.001f);
    Check(Vector3.Distance(Value("Velocity"),new Vector3(0,2,0))<.001f);
    owner.Transform.Rotation=Quaternion.Identity;
    world.Update(1);
    Check(Vector3.Distance(Value("Position"),new Vector3(0,4,-4))<.002f);
    particles.Clear();particles.VelocityOverLifetime=false;particles.Noise=true;
    particles.NoiseStrength=new Vector3(1,2,3);particles.NoiseFrequency=0;particles.NoiseScrollSpeed=0;
    particles.Acceleration=Vector3.Zero;particles.Play();
    world.Update(1);var first=Value("Position");world.Update(1);
    Check(Vector3.Distance(Value("Position"),first*2)<.001f && Value("Velocity")==Vector3.Zero);
    particles.Noise=false;var previous=Value("Position");world.Update(.1f);
    Check(Vector3.Distance(Value("Position"),previous)<.0001f);
    world.Clear();
});

Run("Particle noise is smooth and bounded, stable across frame rates, and motion settings roundtrip without changing old assets",()=>
{
    for(var i=0;i<200;i++)
    {
        var point=new Vector3(i*.13f,i*.23f,i*.37f);
        var value=ParticleMotion.Noise(point);
        Check(Math.Abs(value.X)<=1.00001f && Math.Abs(value.Y)<=1.00001f && Math.Abs(value.Z)<=1.00001f);
        Check(Vector3.Distance(value,ParticleMotion.Noise(point+new Vector3(.0001f)))<.01f);
    }
    Vector3 Simulate(float step,int frames)
    {
        var world=new World();var owner=world.Spawn<GameObject>();var particles=owner.AddComponent<ParticleSystemComponent>();
        particles.EmissionMode=ParticleEmissionMode.Burst;particles.BurstCount=1;particles.Lifetime=5;
        particles.Velocity=new Vector3(1,.3f,0);particles.Noise=true;particles.NoiseFrequency=.7f;particles.NoiseScrollSpeed=1.23f;
        world.Update(0);
        var list=(System.Collections.IList)typeof(ParticleSystemComponent).GetField("_particles",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(particles)!;
        var particle=list[0]!;particle.GetType().GetField("NoiseSeed")!.SetValue(particle,new Vector3(12,34,56));list[0]=particle;
        for(var i=0;i<frames;i++) world.Update(step);
        particle=list[0]!;var result=(Vector3)particle.GetType().GetField("Position")!.GetValue(particle)!;
        world.Clear();return result;
    }
    Check(Vector3.Distance(Simulate(1f/30,30),Simulate(1f/120,120))<.03f);
    var legacy=JsonConvert.DeserializeObject<ParticleAsset>("{\"Texture\":null}",JsonHelper.GetSettings())!;
    Check(!legacy.Noise && !legacy.VelocityOverLifetime);
    var curve=new[]{new ParticleVelocityKey(0,Vector3.Zero),new ParticleVelocityKey(1,new Vector3(1,-2,3))};
    Check(ParticleMotion.EvaluateVelocity(curve,.5f)==new Vector3(.5f,-1,1.5f));
    var asset=new ParticleAsset {Texture=null,VelocityOverLifetime=true,VelocityCurve=curve,Noise=true,
        NoiseStrength=new Vector3(.2f,.3f,.4f),NoiseFrequency=2,NoiseScrollSpeed=.5f};
    var name="Checks/Motion-"+Guid.NewGuid().ToString("N");Content.SaveParticle(name,asset);
    var component=new ParticleSystemComponent();component.Apply(Content.LoadParticle(name)!);
    var captured=ParticleAsset.Capture(component);
    Check(captured.Noise && captured.VelocityOverLifetime && captured.NoiseFrequency==2 && captured.VelocityCurve.SequenceEqual(curve));
    curve[0]=new ParticleVelocityKey(0,Vector3.One);
    Check(component.VelocityCurve[0].Velocity==Vector3.Zero);
    Throws(()=>component.NoiseFrequency=-1);Throws(()=>component.NoiseStrength=new Vector3(float.NaN));
    Throws(()=>component.VelocityCurve=[new(0,Vector3.Zero),new(0,Vector3.One)]);
    var doc=new ParticleAssetDocument();doc.Set("Noise",true);doc.Set("VelocityOverLifetime",true);doc.Set("VelocityCurve",captured.VelocityCurve);
    Check(doc.Asset.Noise && doc.Asset.VelocityOverLifetime);
});
Run("Particle StopAction waits for the last particle and affects its owner once per playback", () =>
{
    var editor = typeof(Application).GetProperty(nameof(Application.IsEditor))!;
    var previous = Application.IsEditor;
    editor.SetValue(null, false);
    try
    {
        foreach (var action in Enum.GetValues<ParticleStopAction>())
        {
            var world = new World();
            var owner = world.Spawn<GameObject>();
            var particles = owner.AddComponent<ParticleSystemComponent>();
            particles.PlayOnStart = false;
            particles.EmissionMode = ParticleEmissionMode.Burst;
            particles.BurstCount = 2;
            particles.Lifetime = .2f;
            particles.StopAction = action;
            world.Update(.05f);
            particles.Stop(); world.Update(.05f);
            Check(owner.IsActive && !owner.IsDestroyed); // No completed playback yet.
            particles.Play();
            world.Update(.1f);
            particles.Play();
            world.Update(.11f);
            Check(owner.IsActive && !owner.IsDestroyed && particles.ParticleCount == 2);
            world.Update(.1f);
            Check(action == ParticleStopAction.Destroy ? owner.IsDestroyed : !owner.IsDestroyed);
            Check(action != ParticleStopAction.Disable || !owner.IsActive);
            if (action == ParticleStopAction.None) Check(owner.IsActive && !particles.IsPlaying);
            if (action == ParticleStopAction.Disable)
            {
                owner.SetActive(true);
                world.Update(.1f);
                Check(owner.IsActive); // Completion is not repeated when the owner is reactivated.
                particles.Play(); world.Update(.3f);
                Check(!owner.IsActive);
            }
            world.Clear();
        }
        foreach (var action in new[] { ParticleStopAction.Disable, ParticleStopAction.Destroy })
        {
            var world = new World();
            var owner = world.Spawn<GameObject>();
            var particles = owner.AddComponent<ParticleSystemComponent>();
            particles.Lifetime = .2f;
            particles.Rate = 20;
            particles.StopAction = action;
            world.Update(.05f);
            Check(particles.ParticleCount > 0);
            particles.Stop();
            world.Update(.1f);
            Check(owner.IsActive && !owner.IsDestroyed);
            world.Update(.15f);
            Check(action == ParticleStopAction.Destroy ? owner.IsDestroyed : !owner.IsActive);
            world.Clear();
        }
        {
            var world = new World();
            var owner = world.Spawn<GameObject>();
            var particles = owner.AddComponent<ParticleSystemComponent>();
            particles.StopAction = ParticleStopAction.Destroy;
            particles.Rate = 0;
            world.Update(.1f);
            Check(owner.IsActive && !owner.IsDestroyed); // An empty but playing continuous system is not complete.
            particles.Stop();
            world.Update(0);
            Check(!owner.IsDestroyed);
            world.Update(.1f);
            Check(owner.IsDestroyed);
            world.Clear();
        }
        {
            var world = new World();
            var owner = world.Spawn<GameObject>();
            var particles = owner.AddComponent<ParticleSystemComponent>();
            particles.EmissionMode = ParticleEmissionMode.Burst;
            particles.StopAction = ParticleStopAction.Destroy;
            particles.Play(); particles.Stop(); particles.Clear();
            world.Update(.5f);
            Check(!owner.IsDestroyed);
            particles.BurstCount = 0;
            particles.Play(); world.Update(.1f);
            Check(owner.IsDestroyed);
            world.Clear();
        }
    }
    finally { editor.SetValue(null, previous); }
});

Run("Particle StopAction persists through assets and is suppressed in editor simulation", () =>
{
    var asset = new ParticleAsset { Texture = null, StopAction = ParticleStopAction.Destroy };
    var component = new ParticleSystemComponent();
    component.Apply(asset);
    Check(component.StopAction == ParticleStopAction.Destroy && ParticleAsset.Capture(component).StopAction == ParticleStopAction.Destroy);
    Check(JsonConvert.DeserializeObject<ParticleAsset>("{}", JsonHelper.GetSettings())!.StopAction == ParticleStopAction.None);
    var document = new ParticleAssetDocument();
    document.Set(nameof(ParticleAsset.StopAction), ParticleStopAction.Disable);
    var path = Path.Combine(document.DirectoryPath, "__StopActionCheck.json");
    document.Save(path);
    document.New(); document.Open(path);
    Check(document.Asset.StopAction == ParticleStopAction.Disable);
    Check(File.ReadAllText(path).Contains("Disable"));
    File.Delete(path);
    Throws(() => component.StopAction = (ParticleStopAction)99);
    Throws(() => new ParticleAsset { StopAction = (ParticleStopAction)99 }.Validate());
    var editor = typeof(Application).GetProperty(nameof(Application.IsEditor))!;
    var previous = Application.IsEditor;
    editor.SetValue(null, true);
    try
    {
        var world = new World();
        var owner = world.Spawn<GameObject>();
        var particles = owner.AddComponent<ParticleSystemComponent>();
        particles.StopAction = ParticleStopAction.Destroy;
        particles.EmissionMode = ParticleEmissionMode.Burst;
        particles.Lifetime = .1f;
        particles.Play(); particles.Update(.2f);
        Check(!owner.IsDestroyed && owner.IsActive && particles.ParticleCount == 0);
        world.Clear();
    }
    finally { editor.SetValue(null, previous); }
});

Run("Particle Burst emits once on Play, honors capacity, expires without repeating and preserves Continuous defaults",()=>
{
    var world=new World();
    var owner=world.Spawn<GameObject>();
    var particles=owner.AddComponent<ParticleSystemComponent>();
    particles.EmissionMode=ParticleEmissionMode.Burst;
    particles.BurstCount=7;
    particles.Rate=0;
    particles.MaxParticles=10;
    particles.Lifetime=3;
    world.Update(.1f);
    Check(particles.ParticleCount==7 && particles.IsPlaying);
    world.Update(.5f);
    Check(particles.ParticleCount==7);
    world.Update(4);
    Check(particles.ParticleCount==0 && !particles.IsPlaying);
    world.Update(1);
    Check(particles.ParticleCount==0);
    particles.Play();Check(particles.ParticleCount==7);
    particles.Play();Check(particles.ParticleCount==10);
    particles.Stop();world.Update(.1f);
    Check(particles.ParticleCount==10 && !particles.IsPlaying);
    particles.Clear();Check(particles.ParticleCount==0);
    particles.BurstCount=0;particles.Play();
    Check(particles.ParticleCount==0 && !particles.IsPlaying);
    Throws(()=>particles.BurstCount=-1);
    Throws(()=>particles.EmissionMode=(ParticleEmissionMode)999);
    world.Clear();
    var legacy=JsonConvert.DeserializeObject<ParticleAsset>("{\"Texture\":null,\"Rate\":4}",JsonHelper.GetSettings())!;
    Check(legacy.EmissionMode==ParticleEmissionMode.Continuous);
    var asset=new ParticleAsset{Texture=null,EmissionMode=ParticleEmissionMode.Burst,BurstCount=23};
    var name="Checks/Burst-"+Guid.NewGuid().ToString("N");
    Content.SaveParticle(name,asset);
    var component=new ParticleSystemComponent();component.Apply(Content.LoadParticle(name)!);
    Check(component.EmissionMode==ParticleEmissionMode.Burst && component.BurstCount==23);
    Check(ParticleAsset.Capture(component).BurstCount==23);
    var doc=new ParticleAssetDocument();doc.Set("EmissionMode",ParticleEmissionMode.Burst);doc.Set("BurstCount",12);
    Check(doc.Asset.EmissionMode==ParticleEmissionMode.Burst && doc.Asset.BurstCount==12);
    Throws(()=>doc.Set("BurstCount",-1));
    Check(doc.Asset.BurstCount==12);
});
Run("ParticleEmitter selected shapes follow position rotation and asset offset without inheriting scale",()=>
{
    var emitter=new ProjectShockGL.Placeables.ParticleEmitter();
    emitter.Transform.Position=new Vector3(10,20,30);
    emitter.Transform.Rotation=Quaternion.CreateFromAxisAngle(Vector3.UnitY,MathF.PI/2);
    emitter.Transform.Scale=new Vector3(100);
    var offset=Vector3.UnitX;
    Vector3 Local(Vector3 point)=>Vector3.Transform(point-emitter.Transform.Position,Quaternion.Inverse(emitter.Transform.Rotation))-offset;
    var box=emitter.GetShapeLines(new ParticleAsset{Shape=ParticleShape.Box,BoxSize=new Vector3(2,4,6),Offset=offset}).ToArray();
    Check(box.Length==12);
    foreach(var point in box.SelectMany(line=>new[]{line.From,line.To}))
    {
        var local=Local(point);
        Check(Math.Abs(Math.Abs(local.X)-1)<.0001f && Math.Abs(Math.Abs(local.Y)-2)<.0001f && Math.Abs(Math.Abs(local.Z)-3)<.0001f);
    }
    var sphere=emitter.GetShapeLines(new ParticleAsset{Shape=ParticleShape.Sphere,Radius=2,Offset=offset}).ToArray();
    Check(sphere.Length==144 && sphere.All(line=>Math.Abs(Local(line.From).Length()-2)<.0001f));
    var cone=emitter.GetShapeLines(new ParticleAsset{Shape=ParticleShape.Cone,Radius=1,ConeAngle=30,Velocity=Vector3.UnitY,Lifetime=2,Offset=offset}).ToArray();
    Check(cone.Length==101);
    Check(Vector3.Distance(Local(cone[^1].To),new Vector3(0,0,-2))<.0001f);
    Check(emitter.GetShapeLines(new ParticleAsset{Shape=ParticleShape.Point,Offset=offset}).Count()==3);
});
Run("Particle blend modes default to Alpha, roundtrip JSON and apply/capture through the editor without accepting invalid modes",()=>
{
    var old=JsonConvert.DeserializeObject<ParticleAsset>("{\"Texture\":null}",JsonHelper.GetSettings())!;
    Check(old.BlendMode==ProjectShockGL.Rendering.ParticleBlendMode.Alpha);
    var doc=new ParticleAssetDocument();
    var component=new ParticleSystemComponent();
    foreach(var mode in Enum.GetValues<ProjectShockGL.Rendering.ParticleBlendMode>())
    {
        doc.Set("BlendMode",mode);
        doc.Set("Texture",null);
        component.Apply(doc.Asset);
        Check(component.BlendMode==mode);
        var name="Checks/Blend-"+Guid.NewGuid().ToString("N");
        Content.SaveParticle(name,ParticleAsset.Capture(component));
        Check(Content.LoadParticle(name)!.BlendMode==mode);
        Check(JsonConvert.SerializeObject(doc.Asset,JsonHelper.GetSettings()).Contains(mode.ToString()));
    }
    Throws(()=>component.BlendMode=(ProjectShockGL.Rendering.ParticleBlendMode)99);
    Throws(()=>doc.Set("BlendMode",99));
    Check(component.BlendMode==ProjectShockGL.Rendering.ParticleBlendMode.Multiply && doc.Asset.BlendMode==ProjectShockGL.Rendering.ParticleBlendMode.Multiply);
});
Run("Particle appearance ranges and lifetime keys preserve old JSON, validate data and copy independently",()=>
{
    var legacy=JsonConvert.DeserializeObject<ParticleAsset>("{\"Texture\":null,\"Size\":0.75,\"Lifetime\":6}",JsonHelper.GetSettings())!;
    legacy.Validate();
    Check(legacy.StartSize==null && legacy.StartLifetime==null && !legacy.SizeOverLifetime && !legacy.ColorOverLifetime);
    var component=new ParticleSystemComponent();component.Apply(legacy);
    Check(component.Size==.75f && component.Lifetime==6 && component.StartRotation==new ParticleRange(0,0));
    var curve=new[]{new ParticleCurveKey(0,0),new ParticleCurveKey(.5f,2),new ParticleCurveKey(1,1)};
    var colors=new[]{new ParticleColorKey(0,new Color(1,0,0,0)),new ParticleColorKey(1,new Color(0,0,1,1))};
    Check(ParticleAppearance.EvaluateSize(curve,.25f)==1 && ParticleAppearance.EvaluateSize(curve,2)==1);
    var mid=ParticleAppearance.EvaluateColor(colors,.5f);
    Check(mid.R==.5f && mid.B==.5f && mid.A==.5f);
    component.SizeCurve=curve;component.ColorGradient=colors;
    curve[0]=new ParticleCurveKey(0,99);
    colors[0]=new ParticleColorKey(0,Color.White);
    Check(component.SizeCurve[0].Value==0 && component.ColorGradient[0].Color.A==0);
    var exposed=component.SizeCurve;exposed[0]=new ParticleCurveKey(0,55);
    Check(component.SizeCurve[0].Value==0);
    var asset=new ParticleAsset
    {
        Texture=null,StartSize=new ParticleRange(.1f,.8f),StartLifetime=new ParticleRange(1,4),
        StartRotation=new ParticleRange(-180,180),RotationSpeed=new ParticleRange(-30,30),
        SizeOverLifetime=true,ColorOverLifetime=true,SizeCurve=component.SizeCurve,ColorGradient=component.ColorGradient
    };
    var name="Checks/Appearance-"+Guid.NewGuid().ToString("N");
    Content.SaveParticle(name,asset);
    var loaded=Content.LoadParticle(name)!;component.Apply(loaded);
    var captured=ParticleAsset.Capture(component);
    Check(captured.StartSize==asset.StartSize && captured.StartLifetime==asset.StartLifetime && captured.RotationSpeed==asset.RotationSpeed);
    Check(captured.SizeCurve.SequenceEqual(asset.SizeCurve) && captured.ColorGradient.SequenceEqual(asset.ColorGradient));
    loaded.SizeCurve[0]=new ParticleCurveKey(0,88);
    Check(component.SizeCurve[0].Value==0);
    Throws(()=>component.StartSize=new ParticleRange(2,1));
    Throws(()=>component.StartLifetime=new ParticleRange(0,1));
    Throws(()=>component.StartRotation=new ParticleRange(float.NaN,1));
    Throws(()=>component.SizeCurve=[new(.5f,1),new(.5f,2)]);
    Throws(()=>component.ColorGradient=[]);
    var document=new ParticleAssetDocument();
    document.Set("StartSize",new ParticleRange(.3f,.9f));
    document.Set("SizeOverLifetime",true);
    document.Set("SizeCurve",asset.SizeCurve);
    Check(document.Asset.StartSize==new ParticleRange(.3f,.9f) && document.Asset.SizeOverLifetime);
    Throws(()=>document.Set("SizeCurve",new[]{new ParticleCurveKey(-1,1)}));
    Check(document.Asset.SizeCurve.SequenceEqual(asset.SizeCurve));
});

Run("Particles sample lifetime size and rotation once per birth and preserve individual values while moving",()=>
{
    var world=new World();
    var owner=world.Spawn<GameObject>();
    var particles=owner.AddComponent<ParticleSystemComponent>();
    particles.Rate=100;
    particles.StartSize=new ParticleRange(.1f,2);
    particles.StartLifetime=new ParticleRange(2,4);
    particles.StartRotation=new ParticleRange(0,360);
    particles.RotationSpeed=new ParticleRange(-90,90);
    world.Update(1);
    var list=(System.Collections.IList)typeof(ParticleSystemComponent).GetField("_particles",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(particles)!;
    var sizes=new HashSet<float>();
    foreach(var particle in list)
    {
        float Value(string field)=>(float)particle!.GetType().GetField(field)!.GetValue(particle)!;
        Check(Value("Lifetime")>=2 && Value("Lifetime")<=4);
        Check(Value("StartSize")>=.1f && Value("StartSize")<=2);
        Check(Value("Rotation")>=0 && Value("Rotation")<=360);
        Check(Value("RotationSpeed")>=-90 && Value("RotationSpeed")<=90);
        sizes.Add(Value("StartSize"));
    }
    Check(list.Count==100 && sizes.Count>90);
    particles.Stop();
    particles.StartLifetime=new ParticleRange(.1f,.1f);
    world.Update(.1f);
    Check(list.Count==100);
    world.Update(5);
    Check(particles.ParticleCount==0);
    world.Clear();
});
RunScene("Editor Play saves current level changes before launching the game process", () =>
{
    var editorSettings = Path.Combine(AppContext.BaseDirectory, "EditorSettings.ini");
    var oldSettings = File.Exists(editorSettings) ? File.ReadAllText(editorSettings) : null;
    var executable = Path.Combine(AppContext.BaseDirectory, "PlayProbe-" + Guid.NewGuid().ToString("N") + ".exe");
    var output = Path.Combine(testRoot, "PlaySavedResult.json");
    var variable = System.Environment.GetEnvironmentVariable("SHOCK_PLAY_PROBE_OUTPUT");
    File.Copy(Path.Combine(AppContext.BaseDirectory, "EditorChecks.exe"), executable);
    try
    {
        File.WriteAllText(editorSettings, "[Settings]\nDefaultPath=DefaultSettings.ini\n[Play]\nExecutable=" + executable + "\n");
        Settings.Initialize(isEditor: true, arguments: []);
        var level = Path.Combine(testRoot, "Levels", "PlaySaved.level");
        Directory.CreateDirectory(Path.GetDirectoryName(level)!);
        Game.Instance.World.KillY = -10;
        EditorLevelManager.SaveCurrentLevel(level);
        Game.Instance.World.KillY = -456;
        EditorLevelManager.RefreshDirty();
        Check(EditorLevelManager.IsDirty);
        System.Environment.SetEnvironmentVariable("SHOCK_PLAY_PROBE_OUTPUT", output);
        typeof(Editor).GetMethod("PlayCurrentLevel", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, null);
        Check(!EditorLevelManager.IsDirty && ScenePlayLauncher.IsRunning);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!File.Exists(output) && ScenePlayLauncher.IsRunning && DateTime.UtcNow < deadline) Thread.Sleep(10);
        Check(File.Exists(output));
        var result = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(output));
        Check(result.Value<string>("Level") == "PlaySaved" && result.Value<float>("KillY") == -456);
        Check(result.Value<string>("Content") == Content.Path);
    }
    finally
    {
        System.Environment.SetEnvironmentVariable("SHOCK_PLAY_PROBE_OUTPUT", variable);
        File.WriteAllText(output + ".release", "");
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (ScenePlayLauncher.IsRunning && DateTime.UtcNow < deadline) Thread.Sleep(10);
        ScenePlayLauncher.Dispose();
        if (File.Exists(executable)) File.Delete(executable);
        if (oldSettings == null) File.Delete(editorSettings); else File.WriteAllText(editorSettings, oldSettings);
        Settings.Initialize(arguments: []);
    }
});

RunScene("ParticleEmitter persists its asset through Inspector Undo, maps and prefabs and exposes Play Stop Clear Inputs", () =>
{
    var particleName="Checks/Emitter-"+Guid.NewGuid().ToString("N");
    Content.SaveParticle(particleName,new ParticleAsset { Texture=null,Rate=10,Lifetime=3 });
    Content.SaveParticle(particleName+"-off",new ParticleAsset { Texture=null,Rate=10,PlayOnStart=false });
    File.WriteAllText(Path.Combine(testRoot,"Entities","ParticleEmitterCheck.json"),
        JsonConvert.SerializeObject(new EntityData { Class=typeof(ProjectShockGL.Placeables.ParticleEmitter).AssemblyQualifiedName! }));
    var emitter=(ProjectShockGL.Placeables.ParticleEmitter)SceneObjects.Create(PlaceableType.Entity,"ParticleEmitterCheck");
    emitter.ParticleAsset=particleName;
    UndoRedo.Clear();
    RecordInspector(emitter,"Particle asset",()=>emitter.ParticleAsset=particleName+"-off");
    UndoRedo.Undo();
    Check(emitter.ParticleAsset==particleName);
    UndoRedo.Redo();
    Check(emitter.ParticleAsset==particleName+"-off");
    emitter.ParticleAsset=particleName;
    var property=typeof(ProjectShockGL.Placeables.ParticleEmitter).GetProperty("ParticleAsset")!;
    Check(property.GetCustomAttributes(typeof(EditableAttribute),true).Cast<EditableAttribute>().Single().ContentDirectory=="Particles");
    var inputs=InputInvoker.GetInputNames(emitter.GetType());
    Check(inputs.Contains("Play") && inputs.Contains("Stop") && inputs.Contains("Clear"));
    var map=Path.Combine(testRoot,"particle-emitter.level");
    EditorLevelManager.SaveCurrentLevel(map);
    var placement=EditorLevelManager.CaptureLevel([emitter]).Placeables.Single();
    var template=JsonConvert.DeserializeObject<Placeable>(JsonConvert.SerializeObject(placement,JsonHelper.GetSettings()),JsonHelper.GetSettings())!;
    var copy=(ProjectShockGL.Placeables.ParticleEmitter)Prefab.Instantiate(template,Game.Instance.World);
    Check(copy.ParticleAsset==particleName && !copy.Particles.IsPlaying);
    EditorLevelManager.OpenLevel(map);
    var loaded=Game.Instance.World.Find<ProjectShockGL.Placeables.ParticleEmitter>()!;
    Check(loaded.ParticleAsset==particleName && !loaded.Particles.IsPlaying && loaded.Particles.ParticleCount==0);
    typeof(Application).GetProperty(nameof(Application.IsEditor))!.SetValue(null,false);
    Game.Instance.World.Update(.5f);
    Check(loaded.Particles.IsPlaying && loaded.Particles.ParticleCount==5);
    InputInvoker.Invoke(loaded,"Stop","");
    Game.Instance.World.Update(.5f);
    Check(!loaded.Particles.IsPlaying && loaded.Particles.ParticleCount==5);
    InputInvoker.Invoke(loaded,"Clear","");
    Check(loaded.Particles.ParticleCount==0);
    InputInvoker.Invoke(loaded,"Play","");
    Game.Instance.World.Update(.5f);
    Check(loaded.Particles.IsPlaying && loaded.Particles.ParticleCount==5);
    loaded.SetActive(false);
    Game.Instance.World.Update(4);
    Check(loaded.Particles.ParticleCount==5);
    loaded.SetActive(true);
    var component=loaded.Particles;
    Game.Instance.World.Destroy(loaded);
    Check(component.IsDestroyed && component.ParticleCount==0);
});

Run("ParticleEmitter handles empty assets, pre-Start Stop, disabled autoplay and editor-only placement without simulation", () =>
{
    var name="Checks/EmitterStartup-"+Guid.NewGuid().ToString("N");
    Content.SaveParticle(name,new ParticleAsset { Texture=null,PlayOnStart=false });
    Content.SaveParticle(name+"-auto",new ParticleAsset { Texture=null,PlayOnStart=true });
    var world=new World();
    try
    {
        var empty=world.Spawn<ProjectShockGL.Placeables.ParticleEmitter>();
        var stopped=world.Spawn<ProjectShockGL.Placeables.ParticleEmitter>();
        stopped.ParticleAsset=name+"-auto";
        stopped.Stop();
        var off=world.Spawn<ProjectShockGL.Placeables.ParticleEmitter>();
        off.ParticleAsset=name;
        world.Update(1,simulate:false);
        Check(!off.Particles.IsPlaying && off.Particles.ParticleCount==0);
        world.Update(1);
        Check(!empty.Particles.IsPlaying && empty.Particles.ParticleCount==0);
        Check(!off.Particles.IsPlaying && !stopped.Particles.IsPlaying);
        off.Play();world.Update(.5f);
        Check(off.Particles.ParticleCount==5);
        Throws(()=>off.ParticleAsset=name+"-missing");
        Check(off.ParticleAsset==name && off.Particles.ParticleCount==5);
    }
    finally {world.Clear();}
});
Run("Particle editor documents preserve drafts, save copies, reload files and reject invalid edits without losing state", () =>
{
    var document = new ParticleAssetDocument();
    Check(!document.IsDirty && document.FilePath == null);
    document.Set("Shape", ParticleShape.Box);
    document.Set("BoxSize", new Vector3(2,3,4));
    document.Set("Color", new Color(.2f,.3f,.4f,.5f));
    Check(document.IsDirty);
    var path = Path.Combine(testRoot,"Particles","Editor",Guid.NewGuid().ToString("N")+".json");
    document.Save(path);
    Check(!document.IsDirty && document.FilePath == path);
    var original=File.ReadAllText(path);
    document.Set("Rate",35f);
    var copy=Path.Combine(Path.GetDirectoryName(path)!,"Copy.json");
    document.Save(copy);
    Check(!document.IsDirty && document.FilePath==copy && File.ReadAllText(path)==original);
    document.Open(path);
    Check(document.Asset.Rate==10 && document.Asset.BoxSize==new Vector3(2,3,4));
    Throws(()=>document.Set("Lifetime",0f));
    Check(!document.IsDirty && document.Asset.Lifetime==3);
    document.Set("Rate",17f);
    var bad=Path.Combine(Path.GetDirectoryName(path)!,"Bad.json");
    File.WriteAllText(bad,"{\"Shape\":999}");
    Throws(()=>document.Open(bad));
    Check(document.Asset.Rate==17 && document.IsDirty && document.FilePath==path);
    Throws(()=>document.Save(Path.Combine(testRoot,"Outside.json")));
    Check(document.FilePath==path && document.IsDirty);
    document.New();
    Check(!document.IsDirty && document.Asset.Shape==ParticleShape.Point && document.FilePath==null);
});
Run("Particle initial velocity ranges preserve legacy settings and outward samples follow the shape centre", () =>
{
    var legacy = JsonConvert.DeserializeObject<ParticleAsset>("""
        {"Texture":null,"Shape":"Cone","Velocity":[0,0,3],"Radius":0,"ConeAngle":0}
        """, JsonHelper.GetSettings())!;
    var component = new ParticleSystemComponent();
    component.Apply(legacy);
    Check(component.InitialDirection == ParticleInitialDirection.Direction && component.StartSpeed == null);
    Check(component.SampleEmission() == (Vector3.Zero, new Vector3(0, 0, -3)));
    component.Shape = ParticleShape.Point;
    component.Velocity = new Vector3(2, 3, 4);
    Check(component.SampleEmission().Velocity == component.Velocity);
    component.StartSpeed = new ParticleRange(2, 5);
    for (var i = 0; i < 200; i++)
    {
        var velocity = component.SampleEmission().Velocity;
        Check(velocity.Length() >= 1.9999f && velocity.Length() <= 5.0001f);
        Check(Vector3.Dot(Vector3.Normalize(velocity), Vector3.Normalize(component.Velocity)) > .99999f);
    }
    component.Velocity = Vector3.Zero;
    component.StartSpeed = new ParticleRange(3, 3);
    Check(component.SampleEmission().Velocity == new Vector3(0, 0, -3));
    component.Shape = ParticleShape.Cone;
    component.ConeAngle = 30;
    for (var i = 0; i < 200; i++)
    {
        var velocity = component.SampleEmission().Velocity;
        Check(Math.Abs(velocity.Length() - 3) < .0001f && -velocity.Z / 3 >= MathF.Cos(MathF.PI / 6) - .0001f);
    }
    component.InitialDirection = ParticleInitialDirection.Outward;
    component.Radius = 2;
    foreach (var shape in new[] { ParticleShape.Box, ParticleShape.Sphere, ParticleShape.Cone })
    {
        component.Shape = shape;
        component.BoxSize = new Vector3(2, 4, 6);
        component.StartSpeed = new ParticleRange(2, 5);
        var meanSpeed = 0f;
        for (var i = 0; i < 1000; i++)
        {
            var sample = component.SampleEmission();
            var speed = sample.Velocity.Length();
            meanSpeed += speed / 1000;
            Check(speed >= 1.9999f && speed <= 5.0001f);
            Check(Vector3.Dot(Vector3.Normalize(sample.Position), sample.Velocity / speed) > .99999f);
        }
        Check(Math.Abs(meanSpeed - 3.5f) < .15f);
    }
    component.Shape = ParticleShape.Point;
    component.StartSpeed = new ParticleRange(3, 3);
    var mean = Vector3.Zero;
    for (var i = 0; i < 3000; i++)
    {
        var velocity = component.SampleEmission().Velocity;
        Check(Math.Abs(velocity.Length() - 3) < .0001f);
        mean += velocity / 9000;
    }
    Check(mean.Length() < .08f);
    component.Shape = ParticleShape.Sphere;
    component.Radius = 0;
    Check(Math.Abs(component.SampleEmission().Velocity.Length() - 3) < .0001f);
    component.StartSpeed = new ParticleRange(0, 0);
    Check(component.SampleEmission().Velocity == Vector3.Zero);
    Throws(() => component.StartSpeed = new ParticleRange(-1, 2));
    Throws(() => component.StartSpeed = new ParticleRange(4, 2));
    Throws(() => component.StartSpeed = new ParticleRange(float.NaN, 2));
    Throws(() => component.InitialDirection = (ParticleInitialDirection)99);
    Throws(() => new ParticleAsset { InitialDirection = (ParticleInitialDirection)99 }.Validate());
});

Run("Outward particles use the offset centre and owner rotation without inheriting scale and roundtrip through assets", () =>
{
    var world = new World();
    var owner = world.Spawn<GameObject>();
    owner.Transform.Position = new Vector3(10, 20, 30);
    owner.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, .7f);
    owner.Transform.Scale = new Vector3(100);
    var component = owner.AddComponent<ParticleSystemComponent>();
    var asset = new ParticleAsset
    {
        Texture = null, InitialDirection = ParticleInitialDirection.Outward, StartSpeed = new ParticleRange(3, 3),
        Shape = ParticleShape.Sphere, Radius = 2, Offset = new Vector3(4, 5, 6),
        EmissionMode = ParticleEmissionMode.Burst, BurstCount = 100
    };
    component.Apply(asset);
    component.Play();
    var centre = owner.Transform.Position + Vector3.Transform(asset.Offset, owner.Transform.Rotation);
    var particles = (System.Collections.IList)typeof(ParticleSystemComponent).GetField("_particles", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(component)!;
    foreach (var particle in particles)
    {
        var position = (Vector3)particle!.GetType().GetField("Position")!.GetValue(particle)!;
        var velocity = (Vector3)particle.GetType().GetField("Velocity")!.GetValue(particle)!;
        var delta = position - centre;
        Check(delta.Length() <= 2.0001f && Math.Abs(velocity.Length() - 3) < .0001f);
        Check(Vector3.Dot(Vector3.Normalize(delta), Vector3.Normalize(velocity)) > .99999f);
    }
    var captured = ParticleAsset.Capture(component);
    Check(captured.InitialDirection == ParticleInitialDirection.Outward && captured.StartSpeed == new ParticleRange(3, 3));
    const string name = "__OutwardParticleCheck";
    Content.SaveParticle(name, captured);
    var loaded = Content.LoadParticle(name)!;
    Check(loaded.InitialDirection == ParticleInitialDirection.Outward && loaded.StartSpeed == new ParticleRange(3, 3));
    var document = new ParticleAssetDocument();
    document.Open(Path.Combine(document.DirectoryPath, name + ".json"));
    document.Set(nameof(ParticleAsset.StartSpeed), new ParticleRange(2, 6));
    document.Save();
    var json = File.ReadAllText(document.FilePath!);
    Check(json.Contains("Outward") && JsonConvert.DeserializeObject<ParticleAsset>(json, JsonHelper.GetSettings())!.StartSpeed == new ParticleRange(2, 6));
    File.Delete(document.FilePath!);
    world.Clear();
});

Run("Particle shapes sample centered boxes, uniform sphere volumes/surfaces and cone disks/directions", () =>
{
    var component = new ParticleSystemComponent { Velocity = new Vector3(0, 0, 2) };
    Check(component.SampleEmission() == (Vector3.Zero, component.Velocity));
    component.Shape = ParticleShape.Box;
    component.BoxSize = new Vector3(2,4,6);
    var mean = Vector3.Zero;
    for (var i = 0; i < 4000; i++)
    {
        var point = component.SampleEmission().Position;
        Check(Math.Abs(point.X) <= 1 && Math.Abs(point.Y) <= 2 && Math.Abs(point.Z) <= 3);
        mean += point / 4000;
    }
    Check(mean.Length() < .15f);
    component.Shape = ParticleShape.Sphere;
    component.Radius = 2;
    var meanRadiusSquared = 0f;
    for (var i = 0; i < 4000; i++)
    {
        var point = component.SampleEmission().Position;
        Check(point.LengthSquared() <= 4.00001f);
        meanRadiusSquared += point.LengthSquared() / 4000;
    }
    Check(Math.Abs(meanRadiusSquared - 2.4f) < .15f);
    component.SphereSurface = true;
    for (var i = 0; i < 100; i++) Check(Math.Abs(component.SampleEmission().Position.Length() - 2) < .00001f);
    component.Shape = ParticleShape.Cone;
    component.ConeAngle = 30;
    for (var i = 0; i < 1000; i++)
    {
        var sample = component.SampleEmission();
        Check(sample.Position.Z == 0 && sample.Position.LengthSquared() <= 4.00001f);
        Check(Math.Abs(sample.Velocity.Length() - 2) < .00001f && -sample.Velocity.Z / 2 >= MathF.Cos(MathF.PI / 6) - .00001f);
    }
    component.Radius = 0;
    component.ConeAngle = 0;
    Check(component.SampleEmission() == (Vector3.Zero, new Vector3(0,0,-2)));
    Throws(() => component.Shape = (ParticleShape)999);
    Throws(() => component.BoxSize = new Vector3(-1));
    Throws(() => component.Radius = float.NaN);
    Throws(() => component.ConeAngle = 90);
});

Run("Particle shape birth uses owner rotation and offset but ignores owner scale", () =>
{
    var world = new World();
    var obj = world.Spawn<GameObject>();
    obj.Transform.Position = new Vector3(10,20,30);
    obj.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);
    obj.Transform.Scale = new Vector3(100);
    var component = obj.AddComponent<ParticleSystemComponent>();
    component.Shape = ParticleShape.Cone;
    component.Radius = 0;
    component.ConeAngle = 0;
    component.Rate = 1;
    component.Offset = Vector3.UnitX;
    component.Velocity = new Vector3(0,0,2);
    world.Update(1);
    var particles = (System.Collections.IList)typeof(ParticleSystemComponent).GetField("_particles", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(component)!;
    var particle = particles[0]!;
    var position = (Vector3)particle.GetType().GetField("Position")!.GetValue(particle)!;
    var velocity = (Vector3)particle.GetType().GetField("Velocity")!.GetValue(particle)!;
    Check(Vector3.Distance(position, obj.Transform.Position + Vector3.Transform(Vector3.UnitX, obj.Transform.Rotation)) < .0001f);
    Check(Vector3.Distance(velocity, Vector3.Transform(new Vector3(0,0,-2), obj.Transform.Rotation)) < .0001f);
    world.Clear();
});

Run("Particle assets roundtrip through Content, validate before overwrite, refresh cache and copy settings independently", () =>
{
    var name = "Checks/Particles-" + Guid.NewGuid().ToString("N");
    var asset = new ParticleAsset
    {
        Texture = null, Shape = ParticleShape.Box, BoxSize = new Vector3(2,3,4), Radius = 2,
        SphereSurface = true, ConeAngle = 35, Rate = 20, Lifetime = 7, Size = .3f, MaxParticles = 100,
        PlayOnStart = false, Velocity = new Vector3(1,2,3), Acceleration = new Vector3(0,-1,0),
        Offset = Vector3.One, Color = new Color(.1f,.2f,.3f,.4f), RenderOrder = 5
    };
    Content.SaveParticle(name, asset);
    var loaded = Content.LoadParticle(name)!;
    Check(ReferenceEquals(loaded, Content.LoadParticle(name.Replace('/', '\\'))));
    Check(loaded.Shape == ParticleShape.Box && loaded.BoxSize == asset.BoxSize && loaded.Color.Equals(asset.Color));
    var component = new ParticleSystemComponent();
    component.Apply(loaded);
    component.BoxSize = new Vector3(10);
    Check(loaded.BoxSize == new Vector3(2,3,4));
    var captured = ParticleAsset.Capture(component);
    Check(captured.BoxSize == new Vector3(10) && captured.Rate == 20 && captured.RenderOrder == 5 && captured.Texture == null);
    var json = JsonConvert.SerializeObject(loaded, JsonHelper.GetSettings());
    Check(json.Contains("Box"));
    var path = Path.Combine(testRoot, "Particles", name + ".json");
    var previous = File.ReadAllText(path);
    Throws(() => Content.SaveParticle(name, new ParticleAsset { Lifetime = 0 }));
    Check(File.ReadAllText(path) == previous && ReferenceEquals(loaded, Content.LoadParticle(name)));
    Throws(() => component.Apply(new ParticleAsset { Radius = -1 }));
    Check(component.Rate == 20 && component.BoxSize == new Vector3(10));
    Throws(() => Content.SaveParticle("../Outside", asset));
    Content.SaveParticle(name, captured);
    Check(!ReferenceEquals(loaded, Content.LoadParticle(name)) && Content.LoadParticle(name)!.BoxSize == new Vector3(10));
    var minimal = JsonConvert.DeserializeObject<ParticleAsset>("{}", JsonHelper.GetSettings())!;
    minimal.Validate();
    Check(minimal.Shape == ParticleShape.Point && minimal.Rate == 10);
    Check(Content.LoadParticle(name + "-missing") == null);
    var badName = name + "-bad";
    var badPath = Path.Combine(testRoot, "Particles", badName + ".json");
    File.WriteAllText(badPath, "{\"Shape\":999}");
    Throws(() => Content.LoadParticle(badName));
    File.WriteAllText(badPath, "{\"Texture\":null,\"Shape\":\"Sphere\"}");
    Check(Content.LoadParticle(badName)!.Shape == ParticleShape.Sphere);
});
Run("Particles emit independently of frame rate, move in world space, expire, stop, clear and respect owner lifecycle", () =>
{
    var world = new World();
    var obj = world.Spawn<GameObject>();
    var particles = obj.AddComponent<ParticleSystemComponent>();
    particles.Rate = 4;
    particles.Lifetime = 2;
    particles.Velocity = new Vector3(2, 0, 0);
    world.Update(.5f);
    Check(particles.IsPlaying && particles.ParticleCount == 2);
    Vector3 Position(int index)
    {
        var list = (System.Collections.IList)typeof(ParticleSystemComponent).GetField("_particles", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(particles)!;
        var particle = list[index]!;
        return (Vector3)particle.GetType().GetField("Position")!.GetValue(particle)!;
    }
    particles.Stop();
    var start = Position(0);
    obj.Transform.Position = new Vector3(100, 0, 0);
    world.Update(.25f);
    Check(particles.ParticleCount == 2 && Vector3.Distance(Position(0), start + new Vector3(.5f, 0, 0)) < .0001f);
    var frozen = Position(0);
    world.Update(0);
    Check(Position(0) == frozen);
    obj.SetActive(false);
    world.Update(.25f);
    Check(Position(0) == frozen);
    obj.SetActive(true);
    world.Update(3);
    Check(particles.ParticleCount == 0 && !particles.IsPlaying);
    particles.Play();
    particles.MaxParticles = 2;
    world.Update(1);
    Check(particles.ParticleCount == 2);
    particles.Clear();
    Check(particles.IsPlaying && particles.ParticleCount == 0);
    particles.Rate = 3;
    world.Update(.1f);
    world.Update(.1f);
    world.Update(.1f);
    Check(particles.ParticleCount == 0);
    world.Update(.1f);
    Check(particles.ParticleCount == 1);
    particles.MaxParticles = 0;
    Check(particles.ParticleCount == 0);
    particles.MaxParticles = 10;
    particles.Clear();
    particles.Rate = 2;
    particles.Lifetime = .6f;
    world.Update(10);
    Check(particles.ParticleCount == 2);
    Throws(() => particles.Rate = float.PositiveInfinity);
    Throws(() => particles.Lifetime = 0);
    Throws(() => particles.Velocity = new Vector3(float.NaN));
    world.Clear();
    Check(particles.IsDestroyed && !particles.IsPlaying && particles.ParticleCount == 0);
});

Run("Stopping particles before Start prevents autoplay and editor updates do not simulate them", () =>
{
    var world = new World();
    var obj = world.Spawn<GameObject>();
    var particles = obj.AddComponent<ParticleSystemComponent>();
    particles.Stop();
    world.Update(1, simulate: false);
    Check(!particles.IsPlaying && particles.ParticleCount == 0);
    world.Update(1);
    Check(!particles.IsPlaying && particles.ParticleCount == 0);
    particles.Play();
    world.Update(.5f);
    Check(particles.ParticleCount == 5);
    world.Clear();
});
Run("UI action assembly registration refreshes cached globals without duplicates and preserves external actions", () =>
{
    var before = ProjectShockGL.UI.UIActionCatalog.GetGlobalMethods();
    ProjectShockGL.UI.UIActionCatalog.RegisterAssembly(typeof(ProjectOxygenGL.Core.Game).Assembly);
    var after = ProjectShockGL.UI.UIActionCatalog.GetGlobalMethods();
    Check(!ReferenceEquals(before, after));
    Check(after.Any(method => method.Name == "Game/SetPaused"));
    Check(after.Any(method => method.Name == "Game/UnPause"));
    ProjectShockGL.UI.UIActionCatalog.RegisterAssembly(typeof(ProjectOxygenGL.Core.Game).Assembly);
    ProjectShockGL.UI.UIActionCatalog.RegisterAssembly(typeof(RegisteredActionCheck).Assembly);
    var methods = ProjectShockGL.UI.UIActionCatalog.GetGlobalMethods();
    var action = methods.Single(method => method.Name == "Check/Registered action");
    Check(methods.Select(method => method.Id).Distinct().Count() == methods.Count);
    RegisteredActionCheck.Value = 0;
    action.Invoke(null, new Newtonsoft.Json.Linq.JValue(42));
    Check(RegisteredActionCheck.Value == 42);
    try
    {
        ProjectShockGL.UI.UIActionCatalog.RegisterAssembly(null!);
        throw new Exception("Null registration was accepted.");
    }
    catch (ArgumentNullException) { }
});
Run("Text localization works after Add and JSON, follows language changes and releases event handlers", () =>
{
    ProjectShockGL.Localization.LocalizationManager.Initialize();
    var manager = typeof(ProjectShockGL.Localization.LocalizationManager);
    var languageEvent = manager.GetField("LanguageChanged", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    int Listeners(ProjectShockGL.UI.Text text) => ((Delegate?)languageEvent.GetValue(null))?.GetInvocationList().Count(d => ReferenceEquals(d.Target, text)) ?? 0;
    var canvas = new ProjectShockGL.UI.Canvas();
    try
    {
        var text = canvas.Add<ProjectShockGL.UI.Text>();
        text.Localize = true;
        text.Key = "Next";
        text.Table = "TextChecks";
        Check(text.Content == "Next" && Listeners(text) == 1);
        text.Key = "Prev";
        Check(text.Content == "Previous" && Listeners(text) == 1);
        ProjectShockGL.Localization.LocalizationManager.SetLanguage("ru");
        Check(text.Content == "Предыдущий");
        text.Localize = false;
        text.Content = "Manual";
        Check(Listeners(text) == 0);
        ProjectShockGL.Localization.LocalizationManager.SetLanguage("en");
        Check(text.Content == "Manual");
        text.Localize = true;
        Check(text.Content == "Previous" && Listeners(text) == 1);
        text.Table = "Missing";
        Check(text.Content == "Prev");
        text.Table = "TextChecks";
        Check(text.Content == "Previous");

        var json = """{"Root":{"Type":"Text","Properties":{"Localize":true,"Key":"Next","Table":"TextChecks","Content":"Fallback"}}}""";
        var asset = JsonConvert.DeserializeObject<ProjectShockGL.UI.UIAsset>(json, JsonHelper.GetSettings())!;
        var loaded = (ProjectShockGL.UI.Text)asset.Instantiate(canvas);
        Check(loaded.Content == "Next" && Listeners(loaded) == 1);
        ProjectShockGL.Localization.LocalizationManager.SetLanguage("ru");
        Check(loaded.Content == "Следующий");
        var captured = ProjectShockGL.UI.UIAsset.Capture(loaded);
        var copy = (ProjectShockGL.UI.Text)JsonConvert.DeserializeObject<ProjectShockGL.UI.UIAsset>(
            JsonConvert.SerializeObject(captured, JsonHelper.GetSettings()), JsonHelper.GetSettings())!.Instantiate(canvas);
        Check(copy.Content == "Следующий");
        loaded.Destroy();
        Check(Listeners(loaded) == 0);
        loaded.Localize = false;
        loaded.Localize = true;
        Check(Listeners(loaded) == 0);
        text.Destroy();
        Check(Listeners(text) == 0);

        var editorFlag = typeof(Application).GetProperty(nameof(Application.IsEditor))!;
        var wasEditor = Application.IsEditor;
        try
        {
            editorFlag.SetValue(null, true);
            var preview = (ProjectShockGL.UI.Text)asset.Instantiate(canvas);
            Check(preview.Content == "Fallback" && Listeners(preview) == 0);
            ProjectShockGL.Localization.LocalizationManager.SetLanguage("en");
            Check(preview.Content == "Fallback");
            preview.Destroy();
        }
        finally { editorFlag.SetValue(null, wasEditor); }
    }
    finally
    {
        canvas.Destroy();
        ProjectShockGL.Localization.LocalizationManager.SetLanguage("en");
    }
});
Run("Editable widget properties include inherited values, roundtrip JSON and exclude existing fields and unsafe accessors", () =>
{
    var names = ProjectShockGL.UI.WidgetData.GetAdditionalEditableProperties(typeof(EditableWidgetCheck)).Select(p => p.Name).ToArray();
    Check(names.Contains("Amount") && names.Contains("Caption") && names.Contains("Tint"));
    Check(!names.Contains("Name") && !names.Contains("Content") && !names.Contains("Hidden") && !names.Contains("Global") && !names.Contains("Item"));
    var source = new EditableWidgetCheck { Amount = 2.5f, Caption = "Привет", Tint = Color.Red, Content = "Body" };
    var data = ProjectShockGL.UI.WidgetData.CaptureProperties(source);
    var json = JsonConvert.SerializeObject(data, JsonHelper.GetSettings());
    var loaded = JsonConvert.DeserializeObject<Newtonsoft.Json.Linq.JObject>(json, JsonHelper.GetSettings())!;
    var target = new EditableWidgetCheck();
    ProjectShockGL.UI.WidgetData.ApplyProperties(target, loaded);
    Check(target.Amount == 2.5f && target.Caption == "Привет" && target.Tint.R == 1 && target.Content == "Body");
    Check(data.Properties().Count(p => p.Name == "Content") == 1);
    ProjectShockGL.UI.WidgetData.ApplyProperties(target, new Newtonsoft.Json.Linq.JObject());
    Check(target.Amount == 2.5f);
});
Run("Object.World refers to its actual owner during Create and supports local spawn/find/destroy", () =>
{
    var world = new World();
    try
    {
        var obj = world.Spawn<WorldAccessProbe>();
        Check(ReferenceEquals(obj.World, world) && ReferenceEquals(obj.WorldAtCreate, world));
        Check(obj.Spawned != null && ReferenceEquals(obj.Spawned.World, world));
        Check(obj.World.Find("CreatedInsideCreate") == obj.Spawned);
        obj.World.Destroy(obj.Spawned);
        Check(obj.Spawned!.IsDestroyed);
        Throws(() => _ = obj.Spawned.World);
        var removed = (HashSet<Guid>)typeof(World).GetProperty("RemovedSaveableObjects", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(world)!;
        var removals = removed.ToHashSet();
        Throws(() => world.Spawn<FailingWorldAccessProbe>());
        Check(removed.SetEquals(removals));
        world.Destroy(obj);
        Throws(() => _ = obj.World);
        Throws(() => _ = new GameObject().World);
    }
    finally { world.Clear(); }
});
Run("AttachTo preserves world pose, follows rotations without scale, supports chains and detaches without jumps", () =>
{
    var world = new World();
    try
    {
        var parent = world.Spawn<GameObject>(); parent.Name = "Box";
        parent.Transform.Position = new Vector3(3, 1, 4);
        parent.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, .7f);
        parent.Transform.Scale = new Vector3(3, 0, -2);
        var child = world.Spawn<GameObject>();
        child.Transform.Position = new Vector3(5, 3, 1);
        child.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, .3f);
        child.Transform.Scale = new Vector3(2, 3, 4);
        var position = child.Transform.Position; var rotation = child.Transform.Rotation;
        var local = Vector3.Transform(position - parent.Transform.Position, Quaternion.Inverse(parent.Transform.Rotation));
        var localRotation = Quaternion.Inverse(parent.Transform.Rotation) * rotation;
        child.AttachTo(parent);
        Check(child.AttachmentTarget == parent && child.Transform.Position == position && child.Transform.Rotation == rotation);
        parent.Transform.Position += Vector3.One;
        Check(Vector3.Distance(child.Transform.Position, position + Vector3.One) < .0001f);
        parent.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, .5f);
        Check(Vector3.Distance(child.Transform.Position, parent.Transform.Position + Vector3.Transform(local, parent.Transform.Rotation)) < .0001f);
        Check(Math.Abs(Quaternion.Dot(child.Transform.Rotation, parent.Transform.Rotation * localRotation)) > .9999f);
        position = child.Transform.Position;
        parent.Transform.Scale = new Vector3(100);
        Check(child.Transform.Position == position && child.Transform.Scale == new Vector3(2, 3, 4));
        child.Transform.Position = new Vector3(7, 8, 9);
        child.Transform.Rotation = Quaternion.Identity;
        var grandchild = world.Spawn<GameObject>();
        grandchild.Transform.Position = child.Transform.Position + Vector3.UnitY;
        grandchild.AttachTo(child);
        parent.Transform.Position += Vector3.UnitX;
        Check(Vector3.Distance(child.Transform.Position, new Vector3(8, 8, 9)) < .0001f);
        Check(Vector3.Distance(grandchild.Transform.Position, new Vector3(8, 9, 9)) < .0001f);
        var other = world.Spawn<GameObject>(); other.Name = "Other";
        position = child.Transform.Position; rotation = child.Transform.Rotation;
        InputInvoker.Invoke(child, "AttachTo", "Other");
        Check(child.AttachmentTarget == other && child.Transform.Position == position && child.Transform.Rotation == rotation);
        other.SetActive(false);
        other.Transform.Position += Vector3.UnitZ;
        Check(Vector3.Distance(child.Transform.Position, position + Vector3.UnitZ) < .0001f && child.IsActive);
        InputInvoker.Invoke(child, "Detach", "");
        position = child.Transform.Position;
        other.Transform.Position += Vector3.One;
        Check(child.AttachmentTarget == null && child.Transform.Position == position);
        child.AttachTo(parent);
        position = child.Transform.Position;
        world.Destroy(parent);
        Check(child.AttachmentTarget == null && !child.IsDestroyed && child.Transform.Position == position &&
            grandchild.AttachmentTarget == child);
        world.Destroy(child);
        Check(grandchild.AttachmentTarget == null && !grandchild.IsDestroyed);
    }
    finally { world.Clear(); }
});

Run("Attachments reject cycles, other worlds, static children and enabled Rigidbody without breaking existing links", () =>
{
    var world = new World(); var otherWorld = new World();
    try
    {
        var a = world.Spawn<GameObject>(); a.Name = "A";
        var b = world.Spawn<GameObject>(); var c = world.Spawn<GameObject>();
        b.AttachTo(a); c.AttachTo(b);
        Throws(() => a.AttachTo(c));
        Throws(() => b.AttachTo(b));
        Throws(() => b.AttachTo(otherWorld.Spawn<GameObject>()));
        Check(b.AttachmentTarget == a && c.AttachmentTarget == b);
        InputInvoker.Invoke(b, "AttachTo", "Missing");
        Check(b.AttachmentTarget == a);
        Throws(() => b.IsStatic = true);
        var stationary = world.Spawn<GameObject>(); stationary.IsStatic = true;
        Throws(() => stationary.AttachTo(a));
        Throws(() => b.AddComponent<Rigidbody>());
        Check(b.GetComponent<Rigidbody>() == null && b.AttachmentTarget == a);
        var moving = world.Spawn<GameObject>();
        var body = moving.AddComponent<Rigidbody>();
        Throws(() => moving.AttachTo(a));
        body.IsEnabled = false; moving.AttachTo(a);
        Throws(() => body.IsEnabled = true);
        Check(!body.IsEnabled && moving.AttachmentTarget == a);
        moving.Detach(); body.IsEnabled = true;
        Check(body.IsEnabled);
    }
    finally { world.Clear(); otherWorld.Clear(); }
});

Run("A camera attached to a Bepu box follows the current physics pose before camera synchronization", () =>
{
    var world = new World();
    var active = ProjectShockGL.Rendering.Camera.Active;
    try
    {
        var box = world.Spawn<GameObject>();
        box.Transform.Position = new Vector3(0, 5, 0);
        box.AddComponent<BoxCollider>();
        var body = box.AddComponent<Rigidbody>();
        body.AngularVelocity = Vector3.UnitZ;
        var cameraOwner = world.Spawn<GameObject>();
        cameraOwner.Transform.Position = new Vector3(0, 6, 0);
        var camera = cameraOwner.AddComponent<CameraComponent>();
        cameraOwner.AttachTo(box);
        world.Update(0);
        for (var i = 0; i < 30; i++) Physics.Update(1f / 60);
        var expected = box.Transform.Position + Vector3.Transform(Vector3.UnitY, box.Transform.Rotation);
        Check(box.Transform.Position.Y < 5 && Vector3.Distance(cameraOwner.Transform.Position, expected) < .0001f);
        Check(Math.Abs(Quaternion.Dot(box.Transform.Rotation, Quaternion.Identity)) < .999f);
        typeof(ProjectShockGL.Rendering.Camera).GetMethod("SynchronizeComponents",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, null);
        Check(Vector3.Distance(camera.Camera.Transform.Position, expected) < .0001f &&
            Math.Abs(Quaternion.Dot(camera.Camera.Transform.Rotation, box.Transform.Rotation)) > .9999f);
        Check(ProjectShockGL.Rendering.Camera.Active == active);
    }
    finally { world.Clear(); }
});

RunScene("Runtime attachment links are not saved in map properties", () =>
{
    var parent = SceneObjects.Create(PlaceableType.Entity, "Check");
    var child = SceneObjects.Create(PlaceableType.Entity, "Check");
    child.Transform.Position = Vector3.One;
    child.AttachTo(parent);
    var path = Path.Combine(testRoot, "without-attachments.level");
    EditorLevelManager.SaveCurrentLevel(path);
    Check(!File.ReadAllText(path).Contains("AttachmentTarget"));
    EditorLevelManager.OpenLevel(path);
    Check(Game.Instance.World.GetAllObjects(true).All(obj => obj.AttachmentTarget == null));
});
Run("Saveable defaults exclude geometry and players without excluding other characters", () =>
{
    Check(!new GameObject().Saveable && !new BrushBox().Saveable);
    Check(new ProjectOxygenGL.Core.Character().Saveable);
    Check(!new ProjectOxygenGL.Core.Player().Saveable && !new EditorChecks.PlayerCharacterFixture().Saveable);

    var entity = new Entity();
    Check(entity.Saveable);
    entity.Saveable = false;
    Check(!entity.Saveable);

    GameObject geometry = new Geometry();
    geometry.Saveable = false;
    Check(!geometry.Saveable);
    try
    {
        geometry.Saveable = true;
    }
    catch (InvalidOperationException)
    {
        Check(!geometry.Saveable);
        return;
    }

    throw new Exception("Geometry accepted Saveable = true.");
});

Run("Relative save directories resolve inside the game's LocalAppData folder", () =>
{
    var getPath = typeof(SaveManager).GetMethod("GetDefaultPath",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    var localAppData = System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);

    try
    {
        File.WriteAllText(settingsPath, gameSettings.Replace($"SaveDirectory={saveDirectory}", "SaveDirectory=Progress/Saves"));
        Settings.Initialize();
        Check((string)getPath.Invoke(null, null)! == Path.Combine(localAppData, "EditorChecks", "Progress", "Saves", "Game.save"));

        File.WriteAllText(settingsPath, gameSettings.Replace($"SaveDirectory={saveDirectory}", "SaveDirectory=../OtherGame"));
        Settings.Initialize();
        Throws(() => getPath.Invoke(null, null));
    }
    finally
    {
        File.WriteAllText(settingsPath, gameSettings);
        Settings.Initialize();
    }
});

Run("SaveManager keeps slot snapshots separate and reports results without changing levels", () =>
{
    var directory = saveDirectory;
    var save = Path.Combine(directory, "Game.save");
    string? newSave = null;
    var activeLevel = new Level();
    LevelManager.Load(activeLevel);
    var world = Game.Instance.World;
    var existing = world.Spawn<GameObject>();
    var door = Guid.NewGuid();
    var removed = Guid.NewGuid();
    var events = new List<string>();
    var initial = SaveManager.GetData();
    var doorState = new SavedObjectState
    {
        Position = new Vector3(1, 2, 3),
        Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1),
        Scale = new Vector3(2, 3, 4),
        IsActive = false
    };
    doorState.Set("Progress", 42);
    initial.Levels["A"] = new() { [door] = doorState };

    void Saving()
    {
        events.Add("Saving");
        SaveManager.GetData().Levels["B"] = new() { [removed] = new() { IsDestroyed = true } };
    }
    void Saved(SaveResult result) => events.Add($"Saved {result}");
    void Loaded(LoadResult result) => events.Add($"Loaded {result}");

    SaveManager.Saving += Saving;
    SaveManager.Saved += Saved;
    SaveManager.Loaded += Loaded;

    try
    {
        Check(SaveManager.GetSlots().Count == 0 && !Directory.Exists(directory));
        SaveManager.Save();
        Check(File.Exists(save) && events.SequenceEqual(new[] { "Saving", "Saved Success" }));
        Check(SaveManager.GetSlots().Single().Id == "Game");

        initial.Levels.Clear();
        SaveManager.Load();
        var loaded = SaveManager.GetData();
        var state = loaded.Levels["A"][door];
        Check(!ReferenceEquals(initial, loaded) && loaded.Levels.Count == 2);
        Check(state.Position == doorState.Position && state.Rotation == doorState.Rotation && state.Scale == doorState.Scale);
        Check(!state.IsActive && state.Get("Progress", -1) == 42 && state.Get("Missing", 17) == 17);
        Check(loaded.Levels["B"][removed].IsDestroyed && events[^1] == "Loaded Success");

        File.WriteAllText(save, "{\"Levels\":null}");
        SaveManager.Load();
        Check(ReferenceEquals(SaveManager.GetData(), loaded) && events[^1] == "Loaded Failed");

        File.WriteAllText(save, JsonConvert.SerializeObject(new { Level = "A", Objects = loaded.Levels["A"] },
            JsonHelper.GetSettings()));
        SaveManager.Load();
        Check(SaveManager.GetData().Levels["A"][door].Get("Progress", -1) == 42 && events[^1] == "Loaded Success");

        var newId = SaveManager.CreateSlot();
        newSave = Path.Combine(directory, newId + ".save");
        Check(!File.Exists(newSave) && SaveManager.GetSlots().Count == 1);

        SaveManager.GetData().Levels["A"][door].Set("Progress", 60);
        SaveManager.Save();
        var slots = SaveManager.GetSlots();
        Check(slots.Count == 2 && slots.Any(slot => slot.Id == newId &&
            slot.LastWriteTimeUtc == File.GetLastWriteTimeUtc(newSave)));

        SaveManager.SelectSlot("Game");
        Check(SaveManager.GetData().Levels["A"][door].Get<int>("Progress") == 60);
        Throws(() => SaveManager.SelectSlot("../Game"));
        SaveManager.Load();
        Check(SaveManager.GetData().Levels["A"][door].Get<int>("Progress") == 42);

        SaveManager.SelectSlot(newId);
        SaveManager.Load();
        Check(SaveManager.GetData().Levels["A"][door].Get<int>("Progress") == 60);
        SaveManager.GetData().Levels["A"][door].Set("Progress", 75);
        SaveManager.Save();
        Check(SaveManager.GetSlots().Count == 2);
        SaveManager.Load();
        Check(SaveManager.GetData().Levels["A"][door].Get<int>("Progress") == 75);
        Check(ReferenceEquals(LevelManager.ActiveLevel, activeLevel) && world.GetAllObjects(true).Contains(existing));
    }
    finally
    {
        SaveManager.Saving -= Saving;
        SaveManager.Saved -= Saved;
        SaveManager.Loaded -= Loaded;
        SaveManager.GetData().Levels.Clear();
        LevelManager.Unload();
        File.Delete(save);
        if (newSave != null)
        {
            File.Delete(newSave);
        }
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory);
        }
    }
});

Run("SaveHelper restores the active map by GUID before Start and keeps other maps separate", () =>
{
    var name = $"SaveHelper-{Guid.NewGuid():N}";
    var levelA = name + "-A";
    var levelB = name + "-B";
    var menuLevel = name + "-Menu";
    var levelsDirectory = Path.Combine(testRoot, "Levels");
    Directory.CreateDirectory(levelsDirectory);
    var mapA = Path.Combine(levelsDirectory, levelA + ".level");
    var mapB = Path.Combine(levelsDirectory, levelB + ".level");
    var menuMap = Path.Combine(levelsDirectory, menuLevel + ".level");
    var definition = Path.Combine(testRoot, "Entities", name + ".json");
    var door = Guid.NewGuid();
    var inactive = Guid.NewGuid();
    var removed = Guid.NewGuid();
    var ignored = Guid.NewGuid();
    var world = Game.Instance.World;
    var levels = SaveManager.GetData().Levels;

    Placeable Placement(Guid id, string objectName) => new()
    {
        Guid = id, Type = PlaceableType.Entity, Path = name, Name = objectName
    };

    try
    {
        File.WriteAllText(definition, "{\"Class\":\"SaveCheckEntity, EditorChecks\",\"Parameters\":{}}");
        EditorLevelManager.SaveLevel(new Level { Placeables = [
            Placement(door, "door"), Placement(inactive, "inactive"), Placement(removed, "removed"),
            Placement(ignored, "ignored")
        ] }, mapA);
        EditorLevelManager.SaveLevel(new Level { Placeables = [Placement(door, "door")] }, mapB);
        EditorLevelManager.SaveLevel(new Level { SaveLevelState = false, Placeables = [Placement(door, "door")] }, menuMap);

        LevelManager.Load(levelA);
        world.Update(0);
        var source = (SaveCheckEntity)world.Find("door")!;
        source.Progress = 42;
        source.Transform.Position = new Vector3(1, 2, 3);
        source.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1);
        source.Transform.Scale = new Vector3(2, 3, 4);
        world.Find("inactive")!.SetActive(false);
        world.Find("removed")!.Destroy();
        world.Find("ignored")!.Saveable = false;
        world.Update(0);
        SaveHelper.CaptureLevel();
        Check(levels[levelA].Count == 3 && levels[levelA][removed].IsDestroyed && !levels[levelA].ContainsKey(ignored));

        LevelManager.Load(levelB);
        SaveHelper.RestoreLevel();
        var otherDoor = (SaveCheckEntity)world.Find("door")!;
        Check(otherDoor.Progress == 0);
        otherDoor.Progress = 7;
        SaveHelper.CaptureLevel();

        LevelManager.Load(levelA);
        SaveHelper.RestoreLevel();
        var restored = (SaveCheckEntity)world.Find("door")!;
        var restoredInactive = (SaveCheckEntity)world.Find("inactive")!;
        Check(restored.Guid == door && restored.Progress == 42 && restored.ProgressAtStart == null);
        Check(restored.Transform.Position == source.Transform.Position &&
            restored.Transform.Rotation == source.Transform.Rotation && restored.Transform.Scale == source.Transform.Scale);
        Check(!restoredInactive.IsActive && world.Find("removed") == null && world.Find("ignored") != null);
        world.Update(0);
        Check(restored.ProgressAtStart == 42 && restoredInactive.ProgressAtStart == null);
        SaveHelper.CaptureLevel();
        Check(levels[levelA][removed].IsDestroyed);

        LevelManager.Load(levelB);
        SaveHelper.RestoreLevel();
        Check(((SaveCheckEntity)world.Find("door")!).Progress == 7);

        var oxygenGame = new SessionCheckGame();
        typeof(Game).GetProperty(nameof(Game.World))!.SetValue(oxygenGame, world);
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var oxygenType = typeof(ProjectOxygenGL.Core.Game);
        var onUnloading = oxygenType.GetMethod("OnLevelUnloading", flags)!.CreateDelegate<Action<Level>>(oxygenGame);
        var onLoaded = oxygenType.GetMethod("OnLevelLoaded", flags)!.CreateDelegate<Action<Level>>(oxygenGame);
        var onSaving = oxygenType.GetMethod("OnSaving", flags)!.CreateDelegate<Action>(oxygenGame);
        var onSaveLoaded = oxygenType.GetMethod("OnSaveLoaded", flags)!.CreateDelegate<Action<LoadResult>>(oxygenGame);
        int? progressAtBeginPlay = null;
        Vector3? playerPositionAtBeginPlay = null;
        Quaternion? playerRotationAtBeginPlay = null;
        oxygenGame.BeginPlay += () =>
        {
            progressAtBeginPlay = ((SaveCheckEntity)world.Find("door")!).Progress;
            playerPositionAtBeginPlay = oxygenGame.GetPlayerCharacter()?.Transform.Position;
            playerRotationAtBeginPlay = oxygenGame.GetPlayerCharacter()?.Transform.Rotation;
        };
        var slot = SaveManager.CreateSlot();
        var save = Path.Combine(saveDirectory, slot + ".save");

        LevelManager.Unloading += onUnloading;
        LevelManager.Loaded += onLoaded;
        SaveManager.Saving += onSaving;
        SaveManager.Loaded += onSaveLoaded;
        try
        {
            File.WriteAllText(settingsPath, gameSettings.Replace("[Game]\n",
                "[Game]\nStateClass=SessionCheckState, EditorChecks\n" +
                "PlayerCharacterClass=SessionCheckCharacter, EditorChecks\n"));
            Settings.Initialize();
            ((SaveCheckEntity)world.Find("door")!).Progress = 11;
            LevelManager.Load(levelA);
            Check(levels[levelB][door].Get<int>("Progress") == 11 && progressAtBeginPlay == 42);
            Check(!File.Exists(save));

            ((SaveCheckEntity)world.Find("door")!).Progress = 55;
            var character = oxygenGame.GetPlayerCharacter()!;
            var position = new Vector3(8, 4, 2);
            var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1);
            character.Transform.Position = position;
            character.Transform.Rotation = rotation;
            oxygenGame.Score = 73;
            SaveManager.Save();
            Check(File.Exists(save) && levels[levelA][door].Get<int>("Progress") == 55);
            Check(SaveManager.GetData().GetGameState(typeof(SessionCheckState)) is SessionCheckState { Score: 73 } saved &&
                saved.Level == levelA && saved.PlayerPosition == position && saved.PlayerRotation == rotation);

            ((SaveCheckEntity)world.Find("door")!).Progress = 99;
            character.Transform.Position = Vector3.Zero;
            oxygenGame.Score = 0;
            SaveManager.Load();
            Check(LevelManager.ActiveLevelName == levelA && progressAtBeginPlay == 55 && oxygenGame.Score == 73);
            Check(playerPositionAtBeginPlay == position && playerRotationAtBeginPlay == rotation);
            var restoredCharacter = (SessionCheckCharacter)oxygenGame.GetPlayerCharacter()!;
            Check(restoredCharacter.PositionAtStart == null);
            world.Update(0);
            Check(restoredCharacter.PositionAtStart == position && restoredCharacter.RotationAtStart == rotation);

            var loadedLevels = SaveManager.GetData().Levels;
            loadedLevels[menuLevel] = new() { [door] = new SavedObjectState { IsDestroyed = true } };
            LevelManager.Load(menuLevel);
            Check(!world.SaveLevelState && world.Find("door") != null && progressAtBeginPlay == 0);
            loadedLevels.Remove(menuLevel);
            ((SaveCheckEntity)world.Find("door")!).Progress = 99;
            SaveManager.Save();
            Check(!loadedLevels.ContainsKey(menuLevel) && loadedLevels[levelA][door].Get<int>("Progress") == 55);
            LevelManager.Load(levelA);
            Check(world.SaveLevelState && !loadedLevels.ContainsKey(menuLevel) && progressAtBeginPlay == 55);
        }
        finally
        {
            SaveManager.Loaded -= onSaveLoaded;
            LevelManager.Unloading -= onUnloading;
            LevelManager.Loaded -= onLoaded;
            SaveManager.Saving -= onSaving;
            SaveManager.GetData().Levels.Remove(levelA);
            SaveManager.GetData().Levels.Remove(levelB);
            SaveManager.GetData().SetGameState(null);
            File.WriteAllText(settingsPath, gameSettings);
            Settings.Initialize();
            File.Delete(save);
            if (Directory.Exists(saveDirectory))
            {
                Directory.Delete(saveDirectory);
            }
        }
    }
    finally
    {
        LevelManager.Unload();
        levels.Remove(levelA);
        levels.Remove(levelB);
        File.Delete(mapA);
        File.Delete(mapB);
        File.Delete(menuMap);
        File.Delete(definition);
    }
});

Run("SaveHelper recreates prefab members, entity assets and spawned classes with their original GUIDs", () =>
{
    var name = $"DynamicSave-{Guid.NewGuid():N}";
    var levelsDirectory = Path.Combine(testRoot, "Levels");
    var map = Path.Combine(levelsDirectory, name + ".level");
    var asset = Path.Combine(testRoot, "Entities", name + ".json");
    var prefab = Content.GetPrefabPath(name);
    var singlePrefab = Content.GetPrefabPath(name + "-Single");
    var slot = SaveManager.CreateSlot();
    var save = Path.Combine(saveDirectory, slot + ".save");
    var world = Game.Instance.World;

    Directory.CreateDirectory(levelsDirectory);
    Directory.CreateDirectory(Path.GetDirectoryName(prefab)!);

    try
    {
        EditorLevelManager.SaveLevel(new Level(), map);
        File.WriteAllText(asset, "{\"Class\":\"SaveCheckEntity, EditorChecks\",\"Parameters\":{}}");
        var member = new Placeable
        {
            Type = PlaceableType.Entity, Path = name, Name = "prefab-door",
            Properties = new() { [nameof(SaveCheckEntity.TemplateValue)] = 13 }
        };
        File.WriteAllText(prefab, JsonConvert.SerializeObject(new PrefabData { Placeables = [
            new Placeable { Type = PlaceableType.BrushBox, Name = "brush" }, member
        ] }, JsonHelper.GetSettings()));
        File.WriteAllText(singlePrefab, JsonConvert.SerializeObject(member, JsonHelper.GetSettings()));

        LevelManager.Load(name);
        var members = Prefab.InstantiateAll(name, world);
        var brush = (BrushBox)members[0];
        brush.Saveable = true;
        var door = (SaveCheckEntity)members[1];
        door.Progress = 42;
        door.Name = "runtime-door";
        door.Transform.Position = new Vector3(3, 2, 1);
        var single = (SaveCheckEntity)Prefab.Instantiate(name + "-Single", world);
        single.SetActive(false);
        var deleted = Prefab.Instantiate(name + "-Single", world);
        deleted.Destroy();
        var entity = (SaveCheckEntity)Entity.Create(name, world)!;
        entity.Progress = 7;
        var raw = world.Spawn<SaveCheckEntity>(Vector3.One, Quaternion.Identity);
        raw.Name = "spawned-in-code";
        raw.Progress = 11;
        var typed = (SaveCheckEntity)world.Spawn<GameObject>(typeof(SaveCheckEntity))!;
        typed.Progress = 15;
        typed.SetActive(false);
        var transient = world.Spawn<SaveCheckEntity>();
        transient.Saveable = false;
        SaveHelper.CaptureLevel();
        SaveManager.Save();
        Check(File.Exists(save));

        LevelManager.Load(name);
        SaveManager.Load();
        SaveHelper.RestoreLevel();
        SaveHelper.RestoreLevel();

        var objects = world.GetAllObjects(true).ToDictionary(obj => obj.Guid);
        var restoredDoor = (SaveCheckEntity)objects[door.Guid];
        Check(objects.Count == 6 && !objects.ContainsKey(deleted.Guid) && !objects.ContainsKey(transient.Guid));
        Check(restoredDoor.Name == door.Name && restoredDoor.TemplateValue == 13 &&
            restoredDoor.Progress == 42 && restoredDoor.Transform.Position == door.Transform.Position);
        Check(objects[brush.Guid] is BrushBox { Saveable: true } && !objects[single.Guid].IsActive);
        Check(((SaveCheckEntity)objects[entity.Guid]).Progress == 7 && restoredDoor.ProgressAtStart == null);
        var restoredRaw = (SaveCheckEntity)objects[raw.Guid];
        var restoredTyped = (SaveCheckEntity)objects[typed.Guid];
        Check(restoredRaw.GuidAtCreate == raw.Guid && restoredRaw.Name == raw.Name &&
            restoredRaw.Transform.Position == Vector3.One && restoredRaw.Progress == 11 && restoredRaw.ProgressAtStart == null);
        Check(restoredTyped.GuidAtCreate == typed.Guid && restoredTyped.Progress == 15 && !restoredTyped.IsActive);
        world.Update(0);
        Check(restoredDoor.ProgressAtStart == 42);
        Check(restoredRaw.ProgressAtStart == 11 && restoredTyped.ProgressAtStart == null);

        SaveHelper.CaptureLevel();
        Check(SaveManager.GetData().Levels[name][door.Guid].SpawnSource?.PrefabMemberIndex == 1);
        Check(SaveManager.GetData().Levels[name][raw.Guid].SpawnSource?.ClassName == typeof(SaveCheckEntity).AssemblyQualifiedName);
        Check(SaveManager.GetData().Levels[name][deleted.Guid].IsDestroyed);
    }
    finally
    {
        LevelManager.Unload();
        SaveManager.GetData().Levels.Remove(name);
        File.Delete(map);
        File.Delete(asset);
        File.Delete(prefab);
        File.Delete(singlePrefab);
        File.Delete(save);
        if (Directory.Exists(saveDirectory))
        {
            Directory.Delete(saveDirectory);
        }
    }
});

Run("Projection and ray agree for a perspective camera", () =>
{
    var size = new Vector2(1280, 768);
    var vp = Matrix4x4.CreateLookAt(new Vector3(3, 2, 5), Vector3.Zero, Vector3.UnitY) *
             Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, size.X / size.Y, 0.1f, 100);
    var point = new Vector3(0.3f, -0.2f, 0);
    Check(GizmoMath.Project(point, vp, size, out var pixel));
    Check(GizmoMath.ScreenRay(pixel, size, vp, out var origin, out var direction));
    Check(GizmoMath.RayPlane(origin, direction, Vector3.Zero, Vector3.UnitZ, out var hit));
    Check(Vector3.Distance(point, hit) < 0.001f);
    Check(!GizmoMath.Project(new Vector3(6, 4, 10), vp, size, out _));
});

Run("Orthographic rays, degenerate handles and parallel planes are stable", () =>
{
    var size = new Vector2(800, 600);
    var vp = Matrix4x4.CreateLookAt(new Vector3(0, 0, 5), Vector3.Zero, Vector3.UnitY) *
             Matrix4x4.CreateOrthographic(8, 6, 0.1f, 100);
    Check(GizmoMath.ScreenRay(new Vector2(500, 200), size, vp, out var origin, out var direction));
    Check(GizmoMath.RayPlane(origin, direction, Vector3.Zero, Vector3.UnitZ, out var hit));
    Check(Vector3.Distance(hit, new Vector3(1, 1, 0)) < 0.001f);
    Check(!GizmoMath.RayPlane(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitY, out _));
    Check(GizmoMath.SegmentDistance(Vector2.One, Vector2.Zero, Vector2.Zero) > 1);
    Check(!GizmoMath.ScreenRay(Vector2.Zero, Vector2.Zero, vp, out _, out _));
});

Run("Rotation supports all axes and snapping has predictable steps", () =>
{
    Check(MathF.Abs(GizmoMath.SignedAngle(Vector3.UnitY, Vector3.UnitZ, Vector3.UnitX) - MathF.PI / 2) < 0.001f);
    Check(MathF.Abs(GizmoMath.SignedAngle(Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY) - MathF.PI / 2) < 0.001f);
    Check(MathF.Abs(GizmoMath.SignedAngle(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ) - MathF.PI / 2) < 0.001f);
    Check(GizmoMath.Snap(1.24f, 0.5f) == 1 && GizmoMath.Snap(-1.24f, 0.5f) == -1);
});

Run("A transform edit undoes/redoes as one action and new edits clear redo", () =>
{
    UndoRedo.Clear();
    var obj = new GameObject();
    var before = TransformState.Capture(obj.Transform);
    obj.Transform.Position = Vector3.One;
    obj.Transform.Rotation = Quaternion.CreateFromYawPitchRoll(0.2f, 0.4f, 0.6f);
    obj.Transform.Scale = new Vector3(2, 3, 4);
    var after = TransformState.Capture(obj.Transform);
    UndoRedo.Register(new PropertyChangeAction<TransformState>(value => value.Apply(obj.Transform), before, after));
    UndoRedo.Undo();
    Check(TransformState.Capture(obj.Transform) == before);
    UndoRedo.Redo();
    Check(TransformState.Capture(obj.Transform) == after);
    UndoRedo.Undo();
    UndoRedo.Register(new PropertyChangeAction<int>(_ => { }, 0, 1));
    Check(!UndoRedo.CanRedo);
    UndoRedo.Clear();
});

Run("Dragging each translation arrow follows its world axis and supports undo", () =>
{
    var size = new Vector2(1280, 768);
    var eye = new Vector3(5, 4, 6);
    var forward = Vector3.Normalize(-eye);
    var vp = Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY) *
             Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, size.X / size.Y, 0.1f, 100);
    var axes = new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };
    ObjectManipulator.Mode = ManipulationMode.Move;
    ObjectManipulator.Local = false;
    for (var i = 0; i < axes.Length; i++)
    {
        UndoRedo.Clear();
        var target = new GameObject();
        target.Transform.Position = new Vector3(0.2f, 0.3f, -0.1f);
        var before = TransformState.Capture(target.Transform);
        Check(GizmoMath.Project(before.Position + axes[i], vp, size, out var start));
        Check(GizmoMath.Project(before.Position + axes[i] * 1.6f, vp, size, out var end));
        ObjectManipulator.BeginDrag(target, i, start, 2, forward, vp, size);
        Check(ObjectManipulator.IsDragging);
        ObjectManipulator.ApplyDrag(end, vp, size, false);
        Check(Vector3.Distance(target.Transform.Position, before.Position + axes[i] * 0.6f) < 0.002f);
        ObjectManipulator.Commit();
        UndoRedo.Undo();
        Check(TransformState.Capture(target.Transform) == before);
        UndoRedo.Redo();
        Check(Vector3.Distance(target.Transform.Position, before.Position + axes[i] * 0.6f) < 0.002f);
    }
    UndoRedo.Clear();
});

Run("Rotation rings rotate around X, Y and Z without frame-time dependence", () =>
{
    var size = new Vector2(1280, 768);
    var eye = new Vector3(5, 4, 6);
    var vp = Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY) *
             Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, size.X / size.Y, 0.1f, 100);
    var axes = new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };
    var from = new[] { Vector3.UnitY, Vector3.UnitZ, Vector3.UnitX };
    var to = new[] { Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY };
    ObjectManipulator.Mode = ManipulationMode.Rotate;
    ObjectManipulator.Local = false;
    for (var i = 0; i < 3; i++)
    {
        var target = new GameObject();
        Check(GizmoMath.Project(from[i], vp, size, out var start));
        Check(GizmoMath.Project(to[i], vp, size, out var end));
        ObjectManipulator.BeginDrag(target, i, start, 1, Vector3.Normalize(-eye), vp, size);
        Check(ObjectManipulator.IsDragging);
        ObjectManipulator.ApplyDrag(end, vp, size, false);
        var expected = Quaternion.CreateFromAxisAngle(axes[i], MathF.PI / 2);
        Check(MathF.Abs(Quaternion.Dot(target.Transform.Rotation, expected)) > 0.9999f);
        ObjectManipulator.Cancel();
        Check(target.Transform.Rotation == Quaternion.Identity);
    }
});

Run("Scale handles use local axes; uniform scale and cancel preserve the original transform", () =>
{
    var size = new Vector2(1280, 768);
    var eye = new Vector3(5, 4, 6);
    var vp = Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY) *
             Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, size.X / size.Y, 0.1f, 100);
    var target = new GameObject();
    target.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.4f);
    target.Transform.Scale = new Vector3(2, 3, 4);
    var before = TransformState.Capture(target.Transform);
    var axis = Vector3.Transform(Vector3.UnitX, before.Rotation);
    ObjectManipulator.Mode = ManipulationMode.Scale;
    Check(GizmoMath.Project(axis, vp, size, out var start));
    Check(GizmoMath.Project(axis * 2, vp, size, out var end));
    ObjectManipulator.BeginDrag(target, 0, start, 2, Vector3.Normalize(-eye), vp, size);
    Check(ObjectManipulator.IsDragging);
    ObjectManipulator.ApplyDrag(end, vp, size, false);
    Check(Vector3.Distance(target.Transform.Scale, new Vector3(3, 3, 4)) < 0.002f);
    ObjectManipulator.Cancel();
    Check(TransformState.Capture(target.Transform) == before);
    ObjectManipulator.BeginDrag(target, 3, Vector2.Zero, 2, Vector3.Normalize(-eye), vp, size);
    ObjectManipulator.ApplyDrag(new Vector2(100, 0), vp, size, false);
    Check(Vector3.Distance(target.Transform.Scale, before.Scale * MathF.E) < 0.002f);
    ObjectManipulator.Cancel();
    ObjectManipulator.Mode = ManipulationMode.Move;
});

Run("Repeated scene clicks cycle by distance, tolerate small movement, wrap and preserve Ctrl selection", () =>
{
    var world = Game.Instance.World;
    world.Clear();
    Selection.Object = null;
    var camera = ProjectShockGL.Rendering.Camera.Active;
    var originalTransform = TransformState.Capture(camera.Transform);
    var originalAspect = camera.AspectRatio;
    var originalOrthographic = camera.Orthographic;
    try
    {
        camera.Transform.Position = Vector3.Zero;
        camera.Transform.Rotation = Quaternion.Identity;
        camera.AspectRatio = 800f / 600f;
        camera.Orthographic = false;
        var far = world.Spawn<GameObject>();
        far.Transform.Position = new Vector3(0, 0, -7);
        var near = world.Spawn<GameObject>();
        near.Transform.Position = new Vector3(0, 0, -3);
        var middle = world.Spawn<GameObject>();
        middle.Transform.Position = new Vector3(0, 0, -5);
        var size = new Vector2(800, 600);
        var center = size * .5f;

        void Click(Vector2 offset, bool ctrl = false) => ObjectPicker.PickAt(center + offset, size, ctrl);
        Click(Vector2.Zero); Check(Selection.Object == near);
        Click(new Vector2(2, 1)); Check(Selection.Object == middle);
        Click(new Vector2(-2, 1)); Check(Selection.Object == far);
        Click(Vector2.Zero); Check(Selection.Object == near);
        Click(Vector2.Zero); Check(Selection.Object == middle);
        Click(new Vector2(6, 0)); Check(Selection.Object == near);
        Click(new Vector2(6, 0)); Check(Selection.Object == middle);

        Click(new Vector2(6, 0), true);
        Check(Selection.Contains(near) && Selection.Contains(middle) && Selection.Objects.Length == 2);
        Click(new Vector2(6, 0), true);
        Check(!Selection.Contains(near) && Selection.Object == middle);
        Click(new Vector2(6, 0)); Check(Selection.Object == near);

        camera.Transform.Position = new Vector3(.01f, 0, 0);
        Click(new Vector2(6, 0)); Check(Selection.Object == near);
        Selection.Object = far;
        Click(new Vector2(6, 0)); Check(Selection.Object == near);

        middle.SetActive(false);
        Click(new Vector2(6, 0)); Check(Selection.Object == near);
        Click(new Vector2(6, 0)); Check(Selection.Object == far);
        far.Destroy();
        Click(new Vector2(6, 0)); Check(Selection.Object == near);
        ObjectPicker.PickAt(Vector2.Zero, size);
        Check(Selection.Object == null);
        Click(Vector2.Zero); Check(Selection.Object == near);
    }
    finally
    {
        originalTransform.Apply(camera.Transform);
        camera.AspectRatio = originalAspect;
        camera.Orthographic = originalOrthographic;
        Selection.Object = null;
        world.Clear();
    }
});
Run("Content loads cached Detail descriptions without GPU resources and rejects malformed assets", () =>
{
    var directory = Path.Combine(testRoot, "Details", "Tests");
    Directory.CreateDirectory(directory);
    File.WriteAllText(Path.Combine(directory, "Grass.json"),
        "{\"Mesh\":\"Nature/Grass\",\"Texture\":\"Nature/Grass\",\"TextureFormat\":\"Png\",\"Color\":[0.2,0.4,0.6,1]}");
    var asset = Content.LoadDetail("Tests/Grass")!;
    Check(asset.Mesh == "Nature/Grass" && asset.TextureFormat == TextureFormat.Png &&
          asset.Lit && asset.BackfaceCulling && asset.Color.G == .4f);
    Check(ReferenceEquals(asset, Content.LoadDetail("Tests\\Grass")));
    Check(Content.LoadDetail("Tests/Missing") == null);
    Throws(() => Content.LoadDetail("../Grass"));
    Throws(() => Content.LoadDetail(Path.Combine(testRoot, "Grass")));
    var invalidPath = Path.Combine(directory, "Invalid.json");
    foreach (var json in new[] { "null", "{", "{}", "{\"Mesh\":\"../Cube\"}",
        "{\"Mesh\":\"Cube\",\"TextureFormat\":999}" })
    {
        File.WriteAllText(invalidPath, json);
        try { Content.LoadDetail("Tests/Invalid"); throw new Exception("Invalid Detail accepted"); }
        catch (InvalidDataException error) { Check(error.Message.Contains(invalidPath)); }
    }
    File.WriteAllText(invalidPath, "{\"Mesh\":\"Cube\"}");
    Check(Content.LoadDetail("Tests/Invalid")!.Texture == "WhitePixel");
});

Run("Detail collection copies groups, tracks edits, validates identity and freezes only for runtime", () =>
{
    var world = new World();
    var groups = new[] { "group-a" };
    var placement = new DetailPlacement
    {
        AssetPath = "Tests/Grass", Position = new Vector3(1, 2, 3),
        Scale = new Vector3(-1, 2, 3), EditorGroups = groups
    };
    var stored = world.Details.Add(placement);
    groups[0] = "changed";
    Check(world.Details.Count == 1 && world.GetAllObjects(true).Length == 0 &&
          stored.EditorGroups.Single() == "group-a" && stored.Id == placement.Id);
    Throws(() => ((IList<string>)stored.EditorGroups)[0] = "changed");
    Throws(() => world.Details.Add(placement));
    Throws(() => world.Details.Add(new DetailPlacement { AssetPath = "Tests/Grass", Scale = Vector3.Zero }));
    Throws(() => world.Details.Add(new DetailPlacement { AssetPath = "Tests/Grass", Id = Guid.Empty }));
    Throws(() => world.Details.Add(new DetailPlacement { AssetPath = "Tests/Grass", Rotation = default }));
    Throws(() => world.Details.Add(new DetailPlacement { AssetPath = "Tests/Grass", Position = new Vector3(float.NaN) }));
    var revision = world.Details.Revision;
    world.Details.Update(new DetailPlacement { Id = stored.Id, AssetPath = stored.AssetPath, Position = Vector3.One });
    Check(world.Details.Revision > revision && world.Details.Find(stored.Id)!.Position == Vector3.One);
    Check(stored.Position == new Vector3(1, 2, 3));
    world.Update(0);
    Throws(() => world.Details.Add(new DetailPlacement { AssetPath = "Tests/Grass" }));
    Throws(() => world.Details.Update(placement));
    Throws(() => world.Details.Remove(stored.Id));
    Throws(() => world.Details.Clear());
    var editor = typeof(Application).GetProperty(nameof(Application.IsEditor))!;
    var wasEditor = Application.IsEditor;
    try
    {
        editor.SetValue(null, true);
        Check(world.Details.Remove(stored.Id));
        world.Details.Add(placement);
        world.Details.Update(new DetailPlacement { Id = placement.Id, AssetPath = placement.AssetPath, Scale = new Vector3(2) });
        Check(world.Details[0].Scale == new Vector3(2));
    }
    finally
    {
        editor.SetValue(null, wasEditor);
        world.Clear();
    }
    Check(world.Details.Count == 0);
    world.Details.Add(placement);
    world.Clear();
});

RunScene("Transform reset commands affect mixed selections atomically and keep untouched axes and brush size", () =>
{
    var brush = (BrushBox)SceneObjects.Create(PlaceableType.BrushBox);
    brush.Size = new Vector3(3, 4, 5);
    var entity = SceneObjects.Create(PlaceableType.Entity, "Check");
    var world = Game.Instance.World;
    var id = world.Details.Add(new DetailPlacement { AssetPath = "Tests/Grass", Position = new Vector3(6, 7, 8),
        Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, .7f), Scale = new Vector3(2, 3, 4) }).Id;
    brush.Transform.Position = entity.Transform.Position = new Vector3(1, 2, 3);
    brush.Transform.Rotation = entity.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, .5f);
    brush.Transform.Scale = entity.Transform.Scale = new Vector3(2, 3, 4);
    Selection.SetTargets([EditorSelectionTarget.ForObject(brush), EditorSelectionTarget.ForObject(entity), EditorSelectionTarget.ForDetail(world, id)]);
    foreach (var mode in new[] { ManipulationMode.Move, ManipulationMode.Rotate, ManipulationMode.Scale })
    {
        UndoRedo.Clear();
        var before = Selection.Targets.Select(target => TransformState.Capture(target.Transform)).ToArray();
        Editor.ResetSelectedTransform(mode);
        var after = Selection.Targets.Select(target => TransformState.Capture(target.Transform)).ToArray();
        for (var i = 0; i < after.Length; i++)
        {
            Check(mode == ManipulationMode.Move ? after[i].Position == Vector3.Zero : after[i].Position == before[i].Position);
            Check(mode == ManipulationMode.Rotate ? after[i].Rotation == Quaternion.Identity : after[i].Rotation == before[i].Rotation);
            Check(mode == ManipulationMode.Scale ? after[i].Scale == Vector3.One : after[i].Scale == before[i].Scale);
        }
        Check(brush.Size == new Vector3(3, 4, 5));
        Editor.ResetSelectedTransform(mode); // Repeating an already applied reset adds no history.
        UndoRedo.Undo();
        Check(Selection.Targets.Select(target => TransformState.Capture(target.Transform)).SequenceEqual(before) && !UndoRedo.CanUndo);
        UndoRedo.Redo();
        Check(Selection.Targets.Select(target => TransformState.Capture(target.Transform)).SequenceEqual(after));
        UndoRedo.Undo();
    }
});

RunScene("Brush size reset ignores other objects and keeps transforms with atomic history across deletion", () =>
{
    var first = (BrushBox)SceneObjects.Create(PlaceableType.BrushBox);
    var second = (BrushBox)SceneObjects.Create(PlaceableType.BrushBox);
    var entity = SceneObjects.Create(PlaceableType.Entity, "Check");
    first.Size = new Vector3(3, 4, 5);
    second.Size = new Vector3(6, 7, 8);
    first.Transform.Position = new Vector3(4, 5, 6);
    first.Transform.Scale = new Vector3(2, 3, 4);
    first.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, .6f);
    Selection.Set([first, entity, second]);
    UndoRedo.Clear();
    var transforms = Selection.Objects.Select(obj => TransformState.Capture(obj.Transform)).ToArray();
    Editor.ResetSelectedBrushSize();
    Check(first.Size == Vector3.One && second.Size == Vector3.One);
    Check(Selection.Objects.Select(obj => TransformState.Capture(obj.Transform)).SequenceEqual(transforms));
    Editor.ResetSelectedBrushSize();
    UndoRedo.Undo();
    Check(first.Size == new Vector3(3, 4, 5) && second.Size == new Vector3(6, 7, 8) && !UndoRedo.CanUndo);
    UndoRedo.Redo();
    Check(first.Size == Vector3.One && second.Size == Vector3.One);
    var guid = first.Guid;
    SceneObjects.Delete(first);
    UndoRedo.Undo();
    var restored = (BrushBox)Game.Instance.World.GetAllObjects(true).Single(obj => obj.Guid == guid);
    UndoRedo.Undo();
    Check(restored.Size == new Vector3(3, 4, 5) && second.Size == new Vector3(6, 7, 8));
    UndoRedo.Redo();
    Check(restored.Size == Vector3.One && second.Size == Vector3.One);
    Selection.Object = entity;
    UndoRedo.Clear();
    Editor.ResetSelectedBrushSize();
    Check(!UndoRedo.CanUndo);
});

RunScene("Details survive editor map capture, JSON roundtrip and dirty tracking without entering prefab captures", () =>
{
    var world = Game.Instance.World;
    var placement = world.Details.Add(new DetailPlacement
    {
        AssetPath = "Tests/Grass", Position = new Vector3(2, 3, 4),
        Rotation = Quaternion.CreateFromYawPitchRoll(.3f, .2f, .1f),
        Scale = new Vector3(2, 3, 4), EditorGroups = new[] { "detail-group" }
    });
    SceneGroups.Load([new EditorGroupData { Id = "detail-group", Name = "Decorations" }]);
    EditorLevelManager.Initialize();
    var snapshot = EditorLevelManager.CaptureCurrentLevel();
    Check(snapshot.Placeables.Length == 0 && snapshot.Details.Length == 1 &&
          EditorLevelManager.CaptureLevel(Array.Empty<GameObject>()).Details.Length == 0);
    world.Details.Update(new DetailPlacement
    {
        Id = placement.Id, AssetPath = placement.AssetPath, Position = Vector3.One, EditorGroups = placement.EditorGroups
    });
    EditorLevelManager.RefreshDirty();
    Check(EditorLevelManager.IsDirty && snapshot.Details[0].Position == new Vector3(2, 3, 4));
    var path = Path.Combine(testRoot, "detail-roundtrip.level");
    EditorLevelManager.SaveCurrentLevel(path);
    Check(!EditorLevelManager.IsDirty);
    EditorLevelManager.OpenLevel(path);
    var loaded = world.Details.Single();
    Check(loaded.Id == placement.Id && loaded.AssetPath == "Tests/Grass" && loaded.Position == Vector3.One &&
          loaded.EditorGroups.Single() == "detail-group" && world.GetAllObjects(true).Length == 0);
    Check(!EditorLevelManager.IsDirty);
    var data = EditorLevelManager.ReadLevel(path);
    Check(data.Details.Single().Id == placement.Id);
    var levels = Path.Combine(testRoot, "Levels");
    Directory.CreateDirectory(levels);
    File.Copy(path, Path.Combine(levels, "DetailsViaContent.level"), true);
    Check(Content.LoadLevel("DetailsViaContent")!.Details.Single().Id == placement.Id);
});

Run("Details load before Loaded, reject invalid maps atomically and disappear on legacy load or unload", () =>
{
    var world = Game.Instance.World;
    var placement = new DetailPlacement { AssetPath = "Tests/Grass", Position = new Vector3(4, 5, 6) };
    var level = new Level { Details = [placement] };
    Action<Level> loaded = _ =>
    {
        Check(world.Details.Count == 1 && world.Details[0].Id == placement.Id);
        Throws(() => world.Details.Add(new DetailPlacement { AssetPath = "Tests/Grass" }));
    };
    LevelManager.Loaded += loaded;
    try { LevelManager.Load(level); }
    finally { LevelManager.Loaded -= loaded; }
    Check(world.Details[0].Position == placement.Position && world.GetAllObjects(true).Length == 0);
    var colliders = Physics.OverlapSphereAll(Vector3.Zero, 100, Layers.Everything).Length;
    var unloading = 0;
    Action<Level> onUnloading = _ => unloading++;
    LevelManager.Unloading += onUnloading;
    try
    {
        Throws(() => LevelManager.Load(new Level
        {
            Placeables = [new Placeable { Type = PlaceableType.Entity, Path = "Check" }],
            Details = [placement, new DetailPlacement { AssetPath = "Tests/Missing" }]
        }));
        Check(ReferenceEquals(LevelManager.ActiveLevel, level) && unloading == 0 &&
              world.Details.Count == 1 && world.Details[0].Id == placement.Id);
        Check(Physics.OverlapSphereAll(Vector3.Zero, 100, Layers.Everything).Length == colliders);
        Throws(() => LevelManager.Load(new Level { Details = [placement, placement] }));
        Throws(() => LevelManager.Load(new Level { Details = null! }));
        Throws(() => LevelManager.Load(new Level { Details = [null!] }));
        Throws(() => LevelManager.Load(new Level { Details = [new DetailPlacement { AssetPath = "Tests/Grass", Scale = Vector3.Zero }] }));
        Check(ReferenceEquals(LevelManager.ActiveLevel, level) && world.Details.Count == 1 && unloading == 0);
    }
    finally { LevelManager.Unloading -= onUnloading; }
    LevelManager.Unload();
    Check(world.Details.Count == 0);
    LevelManager.Load(level);
    var legacy = JsonConvert.DeserializeObject<Level>("{\"Placeables\":[]}", JsonHelper.GetSettings())!;
    LevelManager.Load(legacy);
    Check(world.Details.Count == 0 && legacy.Details.Length == 0);
    LevelManager.Unload();
});
RunScene("Details participate in scene picking, repeated-click cycling, Ctrl selection and hidden groups", () =>
{
    Check(Content.GetAllDetailNames().Contains("Tests/Grass"));
    var world = Game.Instance.World;
    var first = world.Details.Add(new DetailPlacement
    {
        AssetPath = "Tests/Grass", Position = new Vector3(0, 0, -3), EditorGroups = new[] { "detail-pick-hidden" }
    });
    var far = world.Details.Add(new DetailPlacement { AssetPath = "Tests/Grass", Position = new Vector3(0, 0, -5) });
    var near = world.Spawn<GameObject>(); near.Transform.Position = new Vector3(0, 0, -2);
    var camera = ProjectShockGL.Rendering.Camera.Active;
    var transform = TransformState.Capture(camera.Transform);
    var aspect = camera.AspectRatio; var orthographic = camera.Orthographic;
    try
    {
        camera.Transform.Position = Vector3.Zero; camera.Transform.Rotation = Quaternion.Identity;
        camera.AspectRatio = 4f / 3; camera.Orthographic = false;
        var size = new Vector2(800, 600);
        void Click(bool ctrl = false) => ObjectPicker.PickAt(size / 2, size, ctrl);
        Selection.Object = null;
        Click(); Check(Selection.Object == near);
        Click(); Check(Selection.Detail?.Id == first.Id && Selection.Objects.Length == 0);
        Click(); Check(Selection.Detail?.Id == far.Id);
        Click(); Check(Selection.Object == near);
        Click(); Click(true);
        Check(Selection.Objects.Single() == near && Selection.Details.Single().Id == first.Id);
        Click(true); Check(Selection.Objects.Length == 0 && Selection.Detail?.Id == first.Id);
        Selection.Object = null; Check(Selection.Targets.Length == 0);
        World.HiddenEditorGroups.Add("detail-pick-hidden");
        Click(); Click(); Check(Selection.Detail?.Id == far.Id);
        Check(!EditorSelectionTarget.ForDetail(world, first.Id).IsEditorVisible);
        ObjectPicker.PickAt(Vector2.Zero, size);
        Check(Selection.Targets.Length == 0);
        Selection.SelectDetail(far.Id);
        SceneCamera.Focus(Selection.Targets.Single().GetWorldBounds());
        Check(float.IsFinite(camera.Transform.Position.Z));
    }
    finally
    {
        World.HiddenEditorGroups.Remove("detail-pick-hidden");
        transform.Apply(camera.Transform); camera.AspectRatio = aspect; camera.Orthographic = orthographic;
    }
});

RunScene("Detail gizmos translate, rotate, scale, snap, cancel and retain transform history and map data", () =>
{
    var world = Game.Instance.World;
    var detail = world.Details.Add(new DetailPlacement { AssetPath = "Tests/Grass", Position = new Vector3(.2f, .3f, -.1f) });
    Selection.SelectDetail(detail.Id);
    var target = Selection.Targets.Single();
    var size = new Vector2(1280, 768); var eye = new Vector3(5, 4, 6); var forward = Vector3.Normalize(-eye);
    var vp = Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY) *
        Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, size.X / size.Y, .1f, 100);
    var before = TransformState.Capture(target.Transform);
    var axes = new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };
    var grid = SceneGrid.Step;
    try
    {
        SceneGrid.Step = 1; ObjectManipulator.Local = false;
        for (var i = 0; i < 3; i++)
        {
            UndoRedo.Clear(); ObjectManipulator.Mode = ManipulationMode.Move;
            Check(GizmoMath.Project(before.Position + axes[i], vp, size, out var start));
            Check(GizmoMath.Project(before.Position + axes[i] * 1.6f, vp, size, out var end));
            ObjectManipulator.BeginTargetDrag(target, i, start, 2, forward, vp, size);
            ObjectManipulator.ApplyDrag(end, vp, size, true);
            Check(Vector3.Distance(world.Details.Find(detail.Id)!.Position, before.Position + axes[i]) < .002f);
            ObjectManipulator.Commit();
            UndoRedo.Undo(); Check(TransformState.Capture(target.Transform) == before && !UndoRedo.CanUndo);
            UndoRedo.Redo(); UndoRedo.Undo();

            ObjectManipulator.Mode = ManipulationMode.Rotate;
            var u = Vector3.Normalize(Vector3.Cross(axes[i], MathF.Abs(axes[i].Y) < .9f ? Vector3.UnitY : Vector3.UnitX));
            var v = Vector3.Cross(axes[i], u);
            GizmoMath.Project(before.Position + u, vp, size, out start);
            GizmoMath.Project(before.Position + v, vp, size, out end);
            ObjectManipulator.BeginTargetDrag(target, i, start, 1, forward, vp, size);
            ObjectManipulator.ApplyDrag(end, vp, size, false);
            Check(MathF.Abs(Quaternion.Dot(world.Details.Find(detail.Id)!.Rotation,
                Quaternion.CreateFromAxisAngle(axes[i], MathF.PI / 2))) > .9999f);
            ObjectManipulator.Cancel(); Check(TransformState.Capture(target.Transform) == before);
        }
        target.Apply(before with { Scale = new Vector3(-2, 3, 4) });
        var mirrored = TransformState.Capture(target.Transform);
        ObjectManipulator.Mode = ManipulationMode.Scale; UndoRedo.Clear();
        ObjectManipulator.BeginTargetDrag(target, 3, Vector2.Zero, 2, forward, vp, size);
        ObjectManipulator.ApplyDrag(new Vector2(100, 0), vp, size, false);
        Check(Vector3.Distance(world.Details.Find(detail.Id)!.Scale, mirrored.Scale * MathF.E) < .002f);
        ObjectManipulator.Cancel(); Check(TransformState.Capture(target.Transform) == mirrored);
        ObjectManipulator.BeginTargetDrag(target, 3, Vector2.Zero, 2, forward, vp, size);
        ObjectManipulator.ApplyDrag(new Vector2(100, 0), vp, size, false);
        ObjectManipulator.Commit();
        UndoRedo.Undo(); Check(TransformState.Capture(target.Transform) == mirrored);
        UndoRedo.Redo();
        var scaled = TransformState.Capture(target.Transform);
        var path = Path.Combine(testRoot, "detail-gizmo.level");
        EditorLevelManager.SaveCurrentLevel(path);
        EditorLevelManager.OpenLevel(path);
        var loaded = world.Details.Find(detail.Id)!;
        Check(loaded.Position == scaled.Position && Vector3.Distance(loaded.Scale, scaled.Scale) < .001f);
        Check(loaded.AssetPath == detail.AssetPath);
    }
    finally
    {
        ObjectManipulator.Cancel(); ObjectManipulator.Mode = ManipulationMode.Move; SceneGrid.Step = grid;
    }
});

RunScene("Mixed Object and Detail selection shares a pivot and one transform undo step", () =>
{
    var world = Game.Instance.World;
    var detail = world.Details.Add(new DetailPlacement { AssetPath = "Tests/Grass", Position = new Vector3(-2, 0, 0) });
    var obj = world.Spawn<GameObject>(); obj.Transform.Position = new Vector3(2, 0, 0);
    Selection.Object = obj; Selection.ToggleDetail(detail.Id);
    Check(Selection.Targets.Length == 2 && ObjectManipulator.Pivot == Vector3.Zero);
    Check(!Editor.CanDuplicateSelection);
    UndoRedo.Clear(); ObjectManipulator.Local = false; ObjectManipulator.Mode = ManipulationMode.Move;
    var size = new Vector2(1280, 768); var eye = new Vector3(5, 4, 6);
    var vp = Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY) *
        Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, size.X / size.Y, .1f, 100);
    GizmoMath.Project(Vector3.UnitX, vp, size, out var start);
    GizmoMath.Project(Vector3.UnitX * 2, vp, size, out var end);
    ObjectManipulator.BeginTargetDrag(Selection.Targets.Last(), 0, start, 2, Vector3.Normalize(-eye), vp, size);
    ObjectManipulator.ApplyDrag(end, vp, size, false);
    ObjectManipulator.Commit();
    Check(Vector3.Distance(world.Details.Find(detail.Id)!.Position, new Vector3(-1, 0, 0)) < .002f &&
          Vector3.Distance(obj.Transform.Position, new Vector3(3, 0, 0)) < .002f);
    UndoRedo.Undo();
    Check(world.Details.Find(detail.Id)!.Position.X == -2 && obj.Transform.Position.X == 2 && !UndoRedo.CanUndo);
    UndoRedo.Redo(); UndoRedo.Undo();
});

RunScene("Detail Inspector edits preserve identity and groups and failed asset creation preserves selection and history", () =>
{
    var world = Game.Instance.World;
    var detail = world.Details.Add(new DetailPlacement { AssetPath = "Tests/Grass", EditorGroups = new[] { "preserve-group" } });
    Selection.SelectDetail(detail.Id); var target = Selection.Targets.Single();
    EditorLevelManager.Initialize(); UndoRedo.Clear();
    var state = TransformState.Capture(target.Transform);
    SceneDetails.SetTransform(target, state with { Position = new Vector3(3, 4, 5) }, "Detail/Position", false);
    EditorLevelManager.RefreshDirty();
    Check(EditorLevelManager.IsDirty && world.Details.Find(detail.Id)!.EditorGroups.Single() == "preserve-group");
    UndoRedo.Undo(); EditorLevelManager.RefreshDirty();
    Check(!EditorLevelManager.IsDirty && world.Details.Find(detail.Id)!.Position == Vector3.Zero);
    Check(UndoRedo.CanRedo);
    Throws(() => SceneDetails.Create("Tests/Missing"));
    Check(Selection.Detail?.Id == detail.Id && world.Details.Count == 1 && UndoRedo.CanRedo);
    Throws(() => SceneDetails.SetAsset(target, "Tests/Invalid"));
    Check(world.Details.Find(detail.Id)!.AssetPath == detail.AssetPath && UndoRedo.CanRedo);
    UndoRedo.Redo(); Check(world.Details.Find(detail.Id)!.Position == new Vector3(3, 4, 5));
});
RunScene("Detail duplication uses fresh IDs and restores the same copies and selection in one undo step", () =>
{
    var world = Game.Instance.World;
    var first = world.Details.Add(new DetailPlacement
    {
        AssetPath = "Tests/Grass", Position = new Vector3(2, 3, 4), Scale = new Vector3(-2, 3, 4),
        Rotation = Quaternion.CreateFromYawPitchRoll(.3f, .2f, .1f), EditorGroups = new[] { "room" }
    });
    var middle = world.Details.Add(new DetailPlacement { AssetPath = "Tests/Grass" });
    var last = world.Details.Add(new DetailPlacement { AssetPath = "Tests/Grass", Position = new Vector3(8, 0, 0) });
    Selection.SelectDetail(first.Id); Selection.ToggleDetail(last.Id); UndoRedo.Clear();
    Check(Editor.CanDuplicateSelection && SceneSelection.Duplicate() == 2);
    var ids = Selection.Details.Select(detail => detail.Id).ToArray();
    Check(world.Details.Count == 5 && ids.All(id => id != first.Id && id != middle.Id && id != last.Id) &&
          ids.Distinct().Count() == 2);
    var copy = Selection.Details[0];
    Check(copy.AssetPath == first.AssetPath && copy.Position == first.Position && copy.Scale == first.Scale &&
          MathF.Abs(Quaternion.Dot(copy.Rotation, first.Rotation)) > .99999f &&
          copy.EditorGroups.SequenceEqual(first.EditorGroups));
    UndoRedo.Undo();
    Check(world.Details.Select(detail => detail.Id).SequenceEqual(new[] { first.Id, middle.Id, last.Id }) &&
          Selection.Details.Select(detail => detail.Id).SequenceEqual(new[] { first.Id, last.Id }) && !UndoRedo.CanUndo);
    UndoRedo.Redo();
    Check(Selection.Details.Select(detail => detail.Id).SequenceEqual(ids) && world.Details.Count == 5);
    UndoRedo.Undo(); UndoRedo.Redo();
    Check(Selection.Details.Select(detail => detail.Id).SequenceEqual(ids));
});

RunScene("Mixed duplication and deletion preserve object GUIDs, Detail IDs, order and older history", () =>
{
    var world = Game.Instance.World;
    var obj = SceneObjects.Create(PlaceableType.Entity, "Check");
    obj.SetActive(false);
    var reference = EditorObjectReference.Get(obj);
    var untouched = SceneObjects.Create(PlaceableType.BrushBox);
    var a = world.Details.Add(new DetailPlacement { AssetPath = "Tests/Grass", Position = new Vector3(-2, 0, 0) });
    var b = world.Details.Add(new DetailPlacement { AssetPath = "Tests/Grass" });
    var c = world.Details.Add(new DetailPlacement { AssetPath = "Tests/Grass", Position = new Vector3(2, 0, 0) });
    Selection.Object = obj; Selection.ToggleDetail(a.Id); Selection.ToggleDetail(c.Id);
    UndoRedo.Clear();
    Check(Editor.CanDuplicateSelection && SceneSelection.Duplicate() == 3);
    var copiedObject = Selection.Objects.Single(); var copyGuid = copiedObject.Guid;
    var copiedDetails = Selection.Details.Select(detail => detail.Id).ToArray();
    Check(copyGuid != obj.Guid && copiedDetails.Length == 2 && world.Details.Count == 5);
    UndoRedo.Undo();
    Check(copiedObject.IsDestroyed && world.Details.Count == 3 && Selection.Targets.Length == 3 && !UndoRedo.CanUndo);
    UndoRedo.Redo();
    Check(Selection.Objects.Single().Guid == copyGuid && Selection.Details.Select(detail => detail.Id).SequenceEqual(copiedDetails));
    UndoRedo.Undo(); UndoRedo.Clear();
    reference = EditorObjectReference.Get(obj);
    var target = Selection.Targets.First(item => item.IsDetail && item.Id == a.Id);
    SceneDetails.SetTransform(target, TransformState.Capture(target.Transform) with { Position = new Vector3(5, 0, 0) }, "Detail/Position", false);
    SceneGroups.Load([new EditorGroupData { Id = "room", Name = "Room" }]);
    SceneGroups.AddSelected("room");
    SceneSelection.Delete();
    Check(obj.IsDestroyed && !untouched.IsDestroyed && world.Details.Single().Id == b.Id && Selection.Targets.Length == 0);
    UndoRedo.Undo();
    Check(reference.Current.Guid == obj.Guid && !reference.Current.IsActive &&
          world.Details.Select(detail => detail.Id).SequenceEqual(new[] { a.Id, b.Id, c.Id }) &&
          Selection.Targets.Length == 3 && world.Details.Find(a.Id)!.Position.X == 5);
    UndoRedo.Undo();
    Check(!reference.Current.EditorGroups.Contains("room") && !world.Details.Find(a.Id)!.EditorGroups.Contains("room"));
    UndoRedo.Undo();
    Check(world.Details.Find(a.Id)!.Position == a.Position && !UndoRedo.CanUndo);
    UndoRedo.Redo(); UndoRedo.Redo(); UndoRedo.Redo();
    Check(reference.Current.IsDestroyed && world.Details.Single().Id == b.Id && !untouched.IsDestroyed);
});

RunScene("Detail and Object groups share assignment, removal, visibility, deletion and map history", () =>
{
    var world = Game.Instance.World;
    var obj = SceneObjects.Create(PlaceableType.BrushBox);
    obj.EditorGroups.Add("other");
    var detail = world.Details.Add(new DetailPlacement
    {
        AssetPath = "Tests/Grass", Position = new Vector3(3, 4, 5),
        Rotation = Quaternion.CreateFromYawPitchRoll(.4f, .3f, .2f), EditorGroups = new[] { "other" }
    });
    SceneGroups.Load([
        new EditorGroupData { Id = "room", Name = "Room" },
        new EditorGroupData { Id = "other", Name = "Other" }
    ]);
    Selection.Object = obj; Selection.ToggleDetail(detail.Id);
    EditorLevelManager.Initialize(); UndoRedo.Clear();
    SceneGroups.AddSelected("room");
    Check(obj.EditorGroups.Contains("room") && world.Details.Find(detail.Id)!.EditorGroups.Contains("room"));
    UndoRedo.Undo(); EditorLevelManager.RefreshDirty();
    Check(!EditorLevelManager.IsDirty && obj.EditorGroups.SequenceEqual(new[] { "other" }) &&
          world.Details.Find(detail.Id)!.EditorGroups.SequenceEqual(new[] { "other" }) && !UndoRedo.CanUndo);
    UndoRedo.Redo();
    SceneGroups.SetVisible("room", false);
    Check(!obj.IsEditorVisible && !EditorSelectionTarget.ForDetail(world, detail.Id).IsEditorVisible && obj.IsActive);
    var editor = typeof(Application).GetProperty(nameof(Application.IsEditor))!;
    try
    {
        editor.SetValue(null, false);
        Check(obj.IsEditorVisible && EditorSelectionTarget.ForDetail(world, detail.Id).IsEditorVisible);
    }
    finally { editor.SetValue(null, true); }
    UndoRedo.Undo(); Check(obj.IsEditorVisible && EditorSelectionTarget.ForDetail(world, detail.Id).IsEditorVisible);
    UndoRedo.Redo();
    SceneGroups.RemoveSelected("room");
    Check(obj.IsEditorVisible && EditorSelectionTarget.ForDetail(world, detail.Id).IsEditorVisible &&
          obj.EditorGroups.Contains("other") && world.Details.Find(detail.Id)!.EditorGroups.Contains("other"));
    UndoRedo.Undo();
    SceneGroups.Delete("room");
    Check(SceneGroups.Capture().All(group => group.Id != "room") && obj.IsEditorVisible &&
          !world.Details.Find(detail.Id)!.EditorGroups.Contains("room"));
    UndoRedo.Undo();
    Check(!obj.IsEditorVisible && !EditorSelectionTarget.ForDetail(world, detail.Id).IsEditorVisible &&
          world.Details.Find(detail.Id)!.EditorGroups.Contains("other"));
    var path = Path.Combine(testRoot, "detail-groups.level");
    EditorLevelManager.SaveCurrentLevel(path); EditorLevelManager.OpenLevel(path);
    Check(Game.Instance.World.Details.Find(detail.Id)!.EditorGroups.Contains("room") &&
          SceneGroups.Capture().Single(group => group.Id == "room").Visible == false &&
          !EditorSelectionTarget.ForDetail(world, detail.Id).IsEditorVisible);
});

RunScene("Failed mixed duplication leaves no Details, objects, colliders or history fragments", () =>
{
    var world = Game.Instance.World;
    var obj = (RejectingEntity)SceneObjects.Create(PlaceableType.Entity, "Rejecting");
    var detail = world.Details.Add(new DetailPlacement { AssetPath = "Tests/Grass" });
    Selection.SelectDetail(detail.Id); Selection.Toggle(obj); UndoRedo.Clear();
    RecordInspector(obj, "Value", () => obj.Value = 3);
    UndoRedo.Undo();
    var originals = world.GetAllObjects(true).Where(item => !item.IsDestroyed).ToArray();
    var colliders = Physics.OverlapSphereAll(Vector3.Zero, 100, Layers.Everything).Length;
    RejectingEntity.RejectWrites = true;
    try { Throws(() => SceneSelection.Duplicate()); }
    finally { RejectingEntity.RejectWrites = false; }
    Check(world.Details.Single().Id == detail.Id && world.GetAllObjects(true).Where(item => !item.IsDestroyed).SequenceEqual(originals));
    Check(Selection.Objects.Single() == obj && Selection.Details.Single().Id == detail.Id && !UndoRedo.CanUndo && UndoRedo.CanRedo);
    Check(Physics.OverlapSphereAll(Vector3.Zero, 100, Layers.Everything).Length == colliders);
    UndoRedo.Redo(); Check(obj.Value == 3);
});

RunScene("Mixed deletion survives failed object restoration and can retry without duplicating Details", () =>
{
    var world = Game.Instance.World;
    var good = SceneObjects.Create(PlaceableType.BrushBox);
    var rejecting = SceneObjects.Create(PlaceableType.Entity, "Rejecting");
    var detail = world.Details.Add(new DetailPlacement { AssetPath = "Tests/Grass" });
    Selection.Set([good, rejecting]); Selection.ToggleDetail(detail.Id); UndoRedo.Clear();
    var refs = Selection.Objects.Select(EditorObjectReference.Get).ToArray();
    SceneSelection.Delete();
    RejectingEntity.RejectWrites = true;
    try { Throws(UndoRedo.Undo); }
    finally { RejectingEntity.RejectWrites = false; }
    Check(world.GetAllObjects(true).All(item => item.IsDestroyed) && world.Details.Count == 0 && UndoRedo.CanUndo);
    UndoRedo.Undo();
    Check(Selection.Objects.SequenceEqual(refs.Select(reference => reference.Current)) &&
          Selection.Details.Single().Id == detail.Id && world.Details.Count == 1);
    UndoRedo.Redo(); Check(world.Details.Count == 0 && refs.All(reference => reference.Current.IsDestroyed));
});
RunScene("Mixed deletion stays undoable when an object Destroy callback throws", () =>
{
    var world = Game.Instance.World;
    File.WriteAllText(Path.Combine(testRoot, "Entities", "MixedThrowDelete.json"),
        "{\"Class\":\"ThrowingDeleteEntity, EditorChecks\",\"Parameters\":{}}");
    var obj = SceneObjects.Create(PlaceableType.Entity, "MixedThrowDelete");
    var detail = world.Details.Add(new DetailPlacement { AssetPath = "Tests/Grass" });
    Selection.Object = obj; Selection.ToggleDetail(detail.Id); UndoRedo.Clear();
    var reference = EditorObjectReference.Get(obj);
    var previous = ThrowingDeleteEntity.RejectDestroy;
    try
    {
        ThrowingDeleteEntity.RejectDestroy = true;
        Throws(SceneSelection.Delete);
        Check(obj.IsDestroyed && world.Details.Count == 0 && UndoRedo.CanUndo);
        ThrowingDeleteEntity.RejectDestroy = false;
        UndoRedo.Undo();
        Check(!reference.Current.IsDestroyed && reference.Current.Guid == obj.Guid &&
              world.Details.Single().Id == detail.Id && Selection.Targets.Length == 2);
        UndoRedo.Redo();
        Check(reference.Current.IsDestroyed && world.Details.Count == 0);
    }
    finally
    {
        ThrowingDeleteEntity.RejectDestroy = false;
        world.Clear();
        ThrowingDeleteEntity.RejectDestroy = previous;
    }
});
RunScene("Monitor stores camera names in maps and supports Setup, scale, duplication and Inspector history", () =>
{
    var monitor = (MonitorEntity)SceneObjects.Create(PlaceableType.Entity, "Monitor");
    Check(!monitor.Screen.Lit && monitor.Screen.BackfaceCulling && monitor.Screen.UseParentScale && !monitor.Screen.IsDebug);
    Check(InputInvoker.GetInputNames(typeof(MonitorEntity)).Contains("Setup"));
    monitor.Transform.Scale = new Vector3(3, 2, 1);
    monitor.Setup("CameraA");
    Check(monitor.CameraName == "CameraA");
    InputInvoker.Invoke(monitor, "Setup", "CameraB");
    Check(monitor.CameraName == "CameraB");
    UndoRedo.Clear();
    RecordInspector(monitor, "CameraName", () => monitor.CameraName = "CameraC");
    UndoRedo.Undo(); Check(monitor.CameraName == "CameraB");
    UndoRedo.Redo(); Check(monitor.CameraName == "CameraC");
    var duplicate = (MonitorEntity)SceneObjects.Duplicate(monitor);
    Check(duplicate.CameraName == "CameraC" && duplicate.Screen != monitor.Screen &&
        duplicate.Transform.Scale == new Vector3(3, 2, 1));
    var path = Path.Combine(testRoot, "monitors.level");
    EditorLevelManager.SaveCurrentLevel(path);
    EditorLevelManager.OpenLevel(path);
    var loaded = Game.Instance.World.GetAllObjects(true).OfType<MonitorEntity>().ToArray();
    Check(loaded.Length == 2 && loaded.All(m => m.CameraName == "CameraC" &&
        m.Transform.Scale == new Vector3(3, 2, 1) && !m.Screen.Lit && m.Screen.BackfaceCulling));
    Check(!EditorLevelManager.IsDirty);
});
RunScene("Placeable cameras preserve lens/resolution settings through map loading, undo and duplication", () =>
{
    var active = ProjectShockGL.Rendering.Camera.Active;
    var camera = (CameraEntity)SceneObjects.Create(PlaceableType.Entity, "Camera");
    var capture = (CameraCaptureEntity)SceneObjects.Create(PlaceableType.Entity, "CameraCapture");
    camera.Name = "View";
    camera.Transform.Position = new Vector3(3, 4, 5);
    camera.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, .6f);
    camera.FieldOfView = 85;
    camera.NearClip = .5f;
    camera.FarClip = 500;
    camera.Orthographic = true;
    camera.OrthoSize = 12;
    camera.ClearColor = Color.Red;
    capture.Width = 320;
    capture.Height = 180;
    capture.Filter = ProjectShockGL.Rendering.RenderTextureFilter.Linear;
    capture.FieldOfView = 75;
    capture.SetActive(false);
    Check(camera.CameraComponent.GetType() == typeof(CameraComponent) &&
        capture.CameraComponent.GetType() == typeof(CameraCaptureComponent));
    Check(ProjectShockGL.Rendering.Camera.Active == active && !camera.MakeActive());
    Check(EditableProperties.Get(typeof(CameraCaptureEntity)).Select(p => p.Name)
        .Intersect(new[] { "Width", "Height", "Filter", "FieldOfView", "ClearColor" }).Count() == 5);
    Check(InputInvoker.GetInputNames(typeof(CameraEntity)).Contains("MakeActive"));

    UndoRedo.Clear();
    RecordInspector(capture, "Width", () => capture.Width = 640);
    UndoRedo.Undo(); Check(capture.Width == 320);
    UndoRedo.Redo(); Check(capture.Width == 640);
    var duplicate = (CameraCaptureEntity)SceneObjects.Duplicate(capture);
    Check(duplicate.Width == 640 && duplicate.Height == 180 && duplicate.Filter == capture.Filter &&
        !duplicate.IsActive && duplicate.Capture != capture.Capture);
    var oldCamera = camera.Camera;
    var oldCaptureCamera = capture.Camera;
    var path = Path.Combine(testRoot, "cameras.level");
    EditorLevelManager.SaveCurrentLevel(path);
    EditorLevelManager.OpenLevel(path);
    Check(oldCamera.IsDisposed && oldCaptureCamera.IsDisposed);
    var loadedCamera = Game.Instance.World.Find("View") as CameraEntity;
    Check(loadedCamera != null && loadedCamera.Camera.Transform.Position != camera.Transform.Position);
    loadedCamera!.CameraComponent.Synchronize();
    Check(loadedCamera.Transform.Position == new Vector3(3, 4, 5) &&
        Vector3.Distance(loadedCamera.Camera.Transform.Forward, camera.Transform.Forward) < .001f);
    Check(Math.Abs(loadedCamera.FieldOfView - 85) < .001f && loadedCamera.NearClip == .5f &&
        loadedCamera.FarClip == 500 && loadedCamera.Orthographic && loadedCamera.OrthoSize == 12 &&
        loadedCamera.ClearColor.Equals(Color.Red));
    var loadedCaptures = Game.Instance.World.GetAllObjects(true).OfType<CameraCaptureEntity>().ToArray();
    Check(loadedCaptures.Length == 2 && loadedCaptures.All(c => c.Width == 640 && c.Height == 180 &&
        c.Filter == ProjectShockGL.Rendering.RenderTextureFilter.Linear && !c.IsActive));
    Check(ProjectShockGL.Rendering.Camera.Active == active && !EditorLevelManager.IsDirty);

    var editor = typeof(Application).GetProperty(nameof(Application.IsEditor))!;
    try
    {
        editor.SetValue(null, false);
        Check(loadedCamera.MakeActive() && ProjectShockGL.Rendering.Camera.Active == loadedCamera.Camera);
        loadedCamera.SetActive(false);
        Check(ProjectShockGL.Rendering.Camera.Active == ProjectShockGL.Rendering.Camera.Default);
        loadedCamera.SetActive(true);
        InputInvoker.Invoke(loadedCamera, "MakeActive", "");
        Check(ProjectShockGL.Rendering.Camera.Active == loadedCamera.Camera);
        InputInvoker.Invoke(loadedCamera, "ReleaseActive", "");
        Check(ProjectShockGL.Rendering.Camera.Active == ProjectShockGL.Rendering.Camera.Default);
    }
    finally
    {
        editor.SetValue(null, true);
        ProjectShockGL.Rendering.Camera.ToggleTo(active);
    }
});
RunScene("Selected Output links match World.Find, merge repeated targets and skip empty, missing and destroyed endpoints", () =>
{
    var world = Game.Instance.World;
    var source = (Entity)Entity.Create("Check")!;
    var other = (Entity)Entity.Create("Check")!;
    source.SetActive(false);
    var first = world.Spawn<GameObject>(); first.Name = "door"; first.SetActive(false);
    var duplicateName = world.Spawn<GameObject>(); duplicateName.Name = "door";
    var timer = world.Spawn<GameObject>(); timer.Name = "timer";
    var dead = world.Spawn<GameObject>(); dead.Name = "dead"; dead.Destroy();
    source.Outputs.AddRange([
        new OutputData { Event = "Use", TargetName = "door", Input = "SetActive" },
        new OutputData { Event = "Other", TargetName = "door", Input = "Different" },
        new OutputData { TargetName = "timer" },
        new OutputData { TargetName = "" },
        new OutputData { TargetName = "   " },
        new OutputData { TargetName = "missing" },
        new OutputData { TargetName = "dead" }
    ]);
    other.Outputs.Add(new OutputData { TargetName = "door" });
    UndoRedo.Clear();
    var before = JsonConvert.SerializeObject(source.Outputs);
    var links = OutputLinks.Collect(world, [source, other, source, timer]).ToArray();
    Check(links.Length == 3 && links.Count(link => link.Source == source && link.Target == first) == 1);
    Check(links.Any(link => link.Source == source && link.Target == timer) &&
          links.Any(link => link.Source == other && link.Target == first));
    Check(links.All(link => link.Target != duplicateName && link.Target != dead));
    Check(JsonConvert.SerializeObject(source.Outputs) == before && !source.IsActive && !first.IsActive && !UndoRedo.CanUndo);
    source.EditorGroups.Add("hide-link-source");
    World.HiddenEditorGroups.Add("hide-link-source");
    try
    {
        Check(OutputLinks.Collect(world, [source, other]).Single().Source == other);
        other.Destroy();
        Check(!OutputLinks.Collect(world, [source, other]).Any());
        World.HiddenEditorGroups.Remove("hide-link-source");
        var editor = typeof(Application).GetProperty(nameof(Application.IsEditor))!;
        editor.SetValue(null, false);
        try { Check(!OutputLinks.Collect(world, [source]).Any()); }
        finally { editor.SetValue(null, true); }
    }
    finally { World.HiddenEditorGroups.Remove("hide-link-source"); }
});
Run("Saving includes pending objects, skips runtime objects and copies output values", () =>
{
    Game.Instance.World.Clear();
    var entity = (CheckEntity)Entity.Create("Check")!;
    entity.Name = "switch_1";
    entity.Number = 42;
    entity.Outputs.Add(new OutputData { Event = "Use", TargetName = "door_1", Input = "Open", Parameter = "1" });
    Game.Instance.World.Spawn<GameObject>();
    var level = EditorLevelManager.CaptureCurrentLevel();
    Check(level.Placeables.Length == 1 && level.Placeables[0].Name == "switch_1");
    entity.Outputs[0].Parameter = "2";
    Check(level.Placeables[0].Outputs[0].Parameter == "1");
    Check((int)level.Placeables[0].Properties["Number"] == 42);
});

Run("BackfaceCulling survives map, Inspector snapshots, duplication and prefab placement", () =>
{
    Game.Instance.World.Clear();
    var geometry = Geometry.Create("Box")!;
    var mesh = geometry.GetComponent<MeshComponent>()!;
    Check(mesh.BackfaceCulling);
    var before = InspectorState.Capture(geometry);
    mesh.BackfaceCulling = false;
    var after = InspectorState.Capture(geometry);
    UndoRedo.RecordEdit(geometry, "BackfaceCulling", before, after, state => InspectorState.Apply(geometry, state), false);
    UndoRedo.Undo();
    Check(mesh.BackfaceCulling);
    UndoRedo.Redo();
    Check(!mesh.BackfaceCulling);
    var duplicate = EditorLevelManager.DuplicateObject(geometry);
    Check(!duplicate.GetComponent<MeshComponent>()!.BackfaceCulling);
    var level = EditorLevelManager.CaptureCurrentLevel();
    var path = Path.Combine(testRoot, "culling.level");
    EditorLevelManager.SaveLevel(level, path);
    EditorLevelManager.OpenLevel(path);
    Check(Game.Instance.World.GetAllObjects(true).All(obj => !obj.GetComponent<MeshComponent>()!.BackfaceCulling));
    var prefabPath = Content.GetPrefabPath("CullingCheck");
    File.WriteAllText(prefabPath, JsonConvert.SerializeObject(level.Placeables[0], JsonHelper.GetSettings()));
    try
    {
        var instance = Prefab.Instantiate("CullingCheck", Game.Instance.World);
        Check(!instance.GetComponent<MeshComponent>()!.BackfaceCulling);
    }
    finally { File.Delete(prefabPath); }
});
Run("Map roundtrip restores transforms, editable properties, outputs and geometry names", () =>
{
    var level = new Level { Placeables = [
        new Placeable { Path = "Check", Type = PlaceableType.Entity, Name = "panel_1",
            Position = new Vector3(2, 3, 4), Rotation = Quaternion.CreateFromYawPitchRoll(0.4f, 0.2f, 0.1f),
            Scale = new Vector3(2), Properties = new() { ["Number"] = 27 },
            Outputs = [new OutputData { Event = "Use", TargetName = "door", Input = "Open" }] },
        new Placeable { Path = "Box", Type = PlaceableType.Geometry, Name = "floor" }
    ] };
    var path = Path.Combine(testRoot, "roundtrip.level");
    EditorLevelManager.SaveLevel(level, path);
    EditorLevelManager.OpenLevel(path);
    var objects = Game.Instance.World.GetAllObjects(true);
    Check(objects.Length == 2 && objects[1].Name == "floor");
    var entity = (CheckEntity)objects[0];
    Check(entity.Number == 27 && entity.Name == "panel_1" && entity.Outputs[0].TargetName == "door");
    Check(entity.Transform.Position == new Vector3(2, 3, 4));
    Check(Vector3.Distance(entity.Transform.Scale, new Vector3(2)) < 0.001f);
    Check(MathF.Abs(Quaternion.Dot(entity.Transform.Rotation, level.Placeables[0].Rotation)) > 0.9999f);
    Check(!EditorLevelManager.IsDirty && !UndoRedo.CanUndo);
});

Run("A failed map load keeps the old scene and releases staged colliders", () =>
{
    var previous = Game.Instance.World.GetAllObjects(true);
    var count = Physics.OverlapSphereAll(Vector3.Zero, 100, Layers.Everything).Length;
    Throws(() => LevelManager.Load(new Level { Placeables = [
        new Placeable { Path = "Check", Type = PlaceableType.Entity },
        new Placeable { Path = "Unknown", Type = PlaceableType.Entity }
    ] }));
    Check(Game.Instance.World.GetAllObjects(true).SequenceEqual(previous));
    Check(previous.All(obj => !obj.IsDestroyed));
    Check(Physics.OverlapSphereAll(Vector3.Zero, 100, Layers.Everything).Length == count);
});

Run("Failure inside Create releases partially constructed objects", () =>
{
    var previous = Game.Instance.World.GetAllObjects(true);
    var count = Physics.OverlapSphereAll(Vector3.Zero, 100, Layers.Everything).Length;
    Throws(() => LevelManager.Load(new Level { Placeables = [new Placeable { Path = "Broken", Type = PlaceableType.Entity }] }));
    Check(Game.Instance.World.GetAllObjects(true).SequenceEqual(previous));
    Check(Physics.OverlapSphereAll(Vector3.Zero, 100, Layers.Everything).Length == count);
});

Run("Invalid editable data or transform does not clear the current scene", () =>
{
    var previous = Game.Instance.World.GetAllObjects(true);
    Throws(() => LevelManager.Load(new Level { Placeables = [new Placeable { Path = "Check", Type = PlaceableType.Entity,
        Properties = new() { ["Number"] = "invalid" } }] }));
    Throws(() => LevelManager.Load(new Level { Placeables = [new Placeable { Path = "Check", Type = PlaceableType.Entity,
        Rotation = default }] }));
    Check(Game.Instance.World.GetAllObjects(true).SequenceEqual(previous));
});

Run("Serialization failure leaves an existing map untouched", () =>
{
    var path = Path.Combine(testRoot, "protected.level");
    File.WriteAllText(path, "previous contents");
    Throws(() => EditorLevelManager.SaveLevel(new Level { Placeables = [new Placeable { Properties = new() {
        ["Bad"] = new ThrowingValue() } }] }, path));
    Check(File.ReadAllText(path) == "previous contents");
    Check(Directory.GetFiles(testRoot, "*.tmp").Length == 0);
});

Run("Dirty state reflects edits, undo, successful save, and empty maps", () =>
{
    var obj = Game.Instance.World.GetAllObjects(true)[0];
    var before = TransformState.Capture(obj.Transform);
    obj.Transform.Position += Vector3.One;
    EditorLevelManager.RefreshDirty();
    Check(EditorLevelManager.IsDirty);
    before.Apply(obj.Transform);
    EditorLevelManager.RefreshDirty();
    Check(!EditorLevelManager.IsDirty);
    EditorLevelManager.SaveCurrentLevel(Path.Combine(testRoot, "saved.level"));
    Check(!EditorLevelManager.IsDirty);
    LevelManager.Load(new Level());
    Check(Game.Instance.World.GetAllObjects(true).Length == 0);
});

Run("Malformed JSON does not change the document path or scene", () =>
{
    var previousPath = EditorLevelManager.CurrentPath;
    var path = Path.Combine(testRoot, "broken.level");
    File.WriteAllText(path, "{ definitely invalid json");
    Throws(() => EditorLevelManager.OpenLevel(path));
    Check(EditorLevelManager.CurrentPath == previousPath);
});

Run("Environment is captured independently and survives a saved map roundtrip", () =>
{
    Environment.Apply(new EnvironmentData
    {
        SkyColorEnabled = true, SkyColor = new(0.2f, 0.3f, 0.4f),
        AmbientColor = new(0.15f, 0.25f, 0.35f), IsFogEnabled = true,
        FogColor = new(0.45f, 0.55f, 0.65f), FogNear = 4, FogFar = 45
    });
    var expected = Environment.Capture();
    var snapshot = EditorLevelManager.CaptureCurrentLevel();
    Environment.Reset();
    Check(snapshot.Environment!.IsFogEnabled && snapshot.Environment.FogNear == 4);
    var path = Path.Combine(testRoot, "environment.level");
    EditorLevelManager.SaveLevel(snapshot, path);
    Check(File.ReadAllText(path).Contains("\"Environment\""));
    EditorLevelManager.OpenLevel(path);
    Check(SameEnvironment(expected, Environment.Capture()));
    Check(!EditorLevelManager.IsDirty);
});

Run("Environment changes mark the map dirty; reverting or saving clears it", () =>
{
    var before = Environment.Capture();
    Environment.AmbientColor = new(0.8f, 0.2f, 0.1f);
    Environment.IsFogEnabled = !before.IsFogEnabled;
    Environment.FogFar += 10;
    EditorLevelManager.RefreshDirty();
    Check(EditorLevelManager.IsDirty);
    Environment.Apply(before);
    EditorLevelManager.RefreshDirty();
    Check(!EditorLevelManager.IsDirty);
    Environment.FogNear += 1;
    EditorLevelManager.SaveCurrentLevel(Path.Combine(testRoot, "environment-edited.level"));
    Check(!EditorLevelManager.IsDirty);
    var saved = EditorLevelManager.ReadLevel(EditorLevelManager.CurrentPath!);
    Check(saved.Environment!.FogNear == Environment.FogNear);
});

Run("KillY roundtrips per level, participates in history and rejects invalid values", () =>
{
    var world = Game.Instance.World;
    EditorLevelManager.NewLevel();
    Check(world.KillY == -1000f);
    var capture = typeof(EnvironmentWindow).GetMethod("Capture", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
    var apply = typeof(EnvironmentWindow).GetMethod("Apply", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
    var before = (string)capture.Invoke(null, null)!;
    world.KillY = -45f;
    var after = (string)capture.Invoke(null, null)!;
    UndoRedo.RecordEdit(world, "KillY", before, after, state => apply.Invoke(null, [state]), false);
    UndoRedo.Undo();
    Check(world.KillY == -1000f);
    UndoRedo.Redo();
    Check(world.KillY == -45f);
    EditorLevelManager.RefreshDirty();
    Check(EditorLevelManager.IsDirty);
    var path = Path.Combine(testRoot, "kill-y.level");
    EditorLevelManager.SaveCurrentLevel(path);
    Check(EditorLevelManager.ReadLevel(path).KillY == -45f && !EditorLevelManager.IsDirty);
    world.KillY = -5f;
    EditorLevelManager.OpenLevel(path);
    Check(world.KillY == -45f);
    var keeper = world.Spawn<GameObject>();
    Throws(() => LevelManager.Load(new Level { KillY = float.NaN }));
    Check(world.KillY == -45f && !keeper.IsDestroyed);
    Throws(() => EditorLevelManager.SaveLevel(new Level { KillY = float.PositiveInfinity }, path));
    Check(EditorLevelManager.ReadLevel(path).KillY == -45f);
    LevelManager.Load(JsonConvert.DeserializeObject<Level>("{\"Placeables\":[]}")!);
    Check(world.KillY == -1000f);
    world.KillY = -20f;
    EditorLevelManager.NewLevel();
    Check(world.KillY == -1000f && !EditorLevelManager.IsDirty);
});

Run("Save Level State is enabled by default and roundtrips through editor history and maps", () =>
{
    var world = Game.Instance.World;
    EditorLevelManager.NewLevel();
    Check(world.SaveLevelState);
    var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
    var capture = typeof(EnvironmentWindow).GetMethod("Capture", flags)!;
    var apply = typeof(EnvironmentWindow).GetMethod("Apply", flags)!;
    var before = (string)capture.Invoke(null, null)!;
    world.SaveLevelState = false;
    var after = (string)capture.Invoke(null, null)!;
    UndoRedo.RecordEdit(world, "SaveLevelState", before, after, state => apply.Invoke(null, [state]), false);
    UndoRedo.Undo();
    Check(world.SaveLevelState);
    UndoRedo.Redo();
    Check(!world.SaveLevelState);
    var path = Path.Combine(testRoot, "save-level-state.level");
    EditorLevelManager.SaveCurrentLevel(path);
    Check(!EditorLevelManager.ReadLevel(path).SaveLevelState);
    EditorLevelManager.NewLevel();
    Check(world.SaveLevelState);
    EditorLevelManager.OpenLevel(path);
    Check(!world.SaveLevelState);
    LevelManager.Load(JsonConvert.DeserializeObject<Level>("{\"Placeables\":[]}")!);
    Check(world.SaveLevelState);
});

Run("Legacy maps and null environment use defaults instead of previous map values", () =>
{
    var legacy = JsonConvert.DeserializeObject<Level>("{\"Placeables\":[]}", JsonHelper.GetSettings())!;
    Environment.AmbientColor = new(0.1f, 0.2f, 0.3f);
    Environment.IsFogEnabled = true;
    LevelManager.Load(legacy);
    Check(SameEnvironment(new EnvironmentData(), Environment.Capture()));
    Environment.FogFar = 250;
    LevelManager.Load(new Level { Environment = null });
    Check(SameEnvironment(new EnvironmentData(), Environment.Capture()));
});

Run("Invalid environment rejects the map without changing scene or environment", () =>
{
    var keeper = Game.Instance.World.Spawn<GameObject>();
    var before = Environment.Capture();
    foreach (var invalid in new[] {
        new EnvironmentData { FogNear = 10, FogFar = 10 },
        new EnvironmentData { FogNear = -1 },
        new EnvironmentData { FogFar = float.NaN },
        new EnvironmentData { SkyColor = new(float.NaN, 0, 0) },
        new EnvironmentData { AmbientColor = new(float.PositiveInfinity, 0, 0) }
    })
    {
        Throws(() => LevelManager.Load(new Level { Environment = invalid }));
        Check(!keeper.IsDestroyed && Game.Instance.World.GetAllObjects(true).Contains(keeper));
        Check(SameEnvironment(before, Environment.Capture()));
    }
});

Run("Failed object creation does not apply the incoming map environment", () =>
{
    var before = Environment.Capture();
    Throws(() => LevelManager.Load(new Level
    {
        Environment = new EnvironmentData { FogNear = 5, FogFar = 75, IsFogEnabled = true },
        Placeables = [new Placeable { Type = PlaceableType.Entity, Path = "Unknown" }]
    }));
    Check(SameEnvironment(before, Environment.Capture()));
});

Run("New map resets environment and starts clean", () =>
{
    Environment.IsFogEnabled = true;
    Environment.FogFar = 500;
    EditorLevelManager.NewLevel();
    Check(SameEnvironment(new EnvironmentData(), Environment.Capture()));
    Check(!EditorLevelManager.IsDirty && EditorLevelManager.CurrentPath == null);
});

Run("Duplicate selection copies a pending entity and detaches properties and outputs", () =>
{
    EditorLevelManager.NewLevel();
    var source = (CheckEntity)Entity.Create("Check")!;
    source.Name = "switch_1";
    source.Number = 42;
    source.Values = [1, 2, 3];
    source.Transform.Position = new Vector3(2, 3, 4);
    source.Transform.Rotation = Quaternion.CreateFromYawPitchRoll(0.2f, 0.3f, 0.4f);
    source.Transform.Scale = new Vector3(2, 4, 3);
    source.Outputs.Add(new OutputData { Event = "Use", TargetName = source.Name, Input = "SetActive", Parameter = "false" });
    source.Outputs.Add(new OutputData { Event = "Use", TargetName = "door_1", Input = "Open" });
    Selection.Object = source;
    Editor.DuplicateSelection();
    var copy = (CheckEntity)Selection.Object!;
    Check(copy != source && copy.Name == "switch_2" && copy.Path == source.Path);
    Check(copy.Number == source.Number && copy.Values.SequenceEqual(source.Values));
    Check(copy.Transform.Position == source.Transform.Position && copy.Transform.Scale == source.Transform.Scale);
    Check(MathF.Abs(Quaternion.Dot(copy.Transform.Rotation, source.Transform.Rotation)) > 0.9999f);
    Check(copy.Outputs[0].TargetName == copy.Name && copy.Outputs[1].TargetName == "door_1");
    copy.Values.Add(4);
    copy.Outputs[0].Parameter = "true";
    copy.Transform.Position += Vector3.One;
    Check(source.Values.Count == 3 && source.Outputs[0].Parameter == "false");
    Check(source.Transform.Position == new Vector3(2, 3, 4));
    Check(Game.Instance.World.GetAllObjects(true).Length == 2 && EditorLevelManager.IsDirty);
});

Run("Repeated duplication reserves unique pending names and retains undo history", () =>
{
    UndoRedo.Register(new PropertyChangeAction<int>(_ => { }, 0, 1));
    Editor.DuplicateSelection();
    Check(Selection.Object!.Name == "switch_3" && UndoRedo.CanUndo && !UndoRedo.CanRedo);
    Editor.DuplicateSelection();
    Check(Selection.Object!.Name == "switch_4");
    var objects = Game.Instance.World.GetAllObjects(true);
    Check(objects.Length == 4 && objects.Select(obj => obj.Name).Distinct().Count() == 4);
    var path = Path.Combine(testRoot, "duplicates.level");
    EditorLevelManager.SaveCurrentLevel(path);
    EditorLevelManager.OpenLevel(path);
    objects = Game.Instance.World.GetAllObjects(true);
    Check(objects.Length == 4);
    foreach (var copy in objects.OfType<CheckEntity>()) Check(copy.Outputs[0].TargetName == copy.Name);
});

Run("Unnamed geometry duplicates with a unique asset-based name and its own collider", () =>
{
    EditorLevelManager.NewLevel();
    var source = Geometry.Create("Box")!;
    source.Transform.Position = new Vector3(1, 2, 3);
    source.Transform.Scale = new Vector3(4, 0.2f, 4);
    Game.Instance.World.Spawn<GameObject>().Name = "Box_1";
    var copy = (Geometry)EditorLevelManager.DuplicateObject(source);
    Check(copy.Name == "Box_2" && copy.Path == source.Path);
    Check(copy.Transform.Position == source.Transform.Position && copy.Transform.Scale == source.Transform.Scale);
    Check(copy.Collider != null && copy.Collider != source.Collider && copy.Collider.Owner == copy);
});

Run("Failed duplication removes partial objects and unregisters their colliders", () =>
{
    EditorLevelManager.NewLevel();
    var source = (RejectingEntity)Entity.Create("Rejecting")!;
    source.Name = "reject_1";
    source.Value = 5;
    var before = Game.Instance.World.GetAllObjects(true);
    var colliderCount = Physics.OverlapSphereAll(Vector3.Zero, 100, Layers.Everything).Length;
    RejectingEntity.RejectWrites = true;
    try { Throws(() => EditorLevelManager.DuplicateObject(source)); }
    finally { RejectingEntity.RejectWrites = false; }
    Check(Game.Instance.World.GetAllObjects(true).SequenceEqual(before) && !source.IsDestroyed);
    Check(Physics.OverlapSphereAll(Vector3.Zero, 100, Layers.Everything).Length == colliderCount);
});

Run("Duplication rejects runtime-only, destroyed and foreign objects without changing the scene", () =>
{
    var runtime = Game.Instance.World.Spawn<GameObject>();
    var before = Game.Instance.World.GetAllObjects(true);
    Throws(() => EditorLevelManager.DuplicateObject(runtime));
    Throws(() => EditorLevelManager.DuplicateObject(new CheckEntity()));
    Check(Game.Instance.World.GetAllObjects(true).SequenceEqual(before));
    runtime.Destroy();
    Throws(() => EditorLevelManager.DuplicateObject(runtime));
    Selection.Object = null;
    Editor.DuplicateSelection();
});

Run("Level transition events expose the old world before commit and the new world before Start", () =>
{
    LevelManager.Unload();
    var first = new Level();
    LevelManager.Load(first);
    var previous = Game.Instance.World.Spawn<GameObject>();
    var next = new Level { Placeables = [new Placeable { Path = "Check", Type = PlaceableType.Entity,
        Name = "arrival", Position = new Vector3(1, 2, 3) }],
        Environment = new EnvironmentData { AmbientColor = Color.Red } };
    var events = new List<string>();
    void Loading(Level level)
    {
        Check(level == next && LevelManager.ActiveLevel == first && LevelManager.IsLoading && !previous.IsDestroyed);
        events.Add("loading");
    }
    void Unloading(Level level)
    {
        Check(level == first && !previous.IsDestroyed && LevelManager.ActiveLevel == first);
        events.Add("unloading");
    }
    void Unloaded(Level level)
    {
        Check(level == first && previous.IsDestroyed && LevelManager.ActiveLevel == next);
        events.Add("unloaded");
    }
    void Loaded(Level level)
    {
        Check(level == next && LevelManager.ActiveLevel == next && !LevelManager.IsLoading);
        var arrival = Game.Instance.World.Find<CheckEntity>();
        Check(arrival != null && arrival.Name == "arrival" && arrival.Transform.Position == new Vector3(1, 2, 3));
        Check(Game.Instance.World.GetAllObjects().Length == 0 && Environment.AmbientColor.Equals(Color.Red));
        Game.Instance.World.Spawn<GameObject>().Name = "runtime-player";
        events.Add("loaded");
    }
    LevelManager.Loading += Loading;
    LevelManager.Unloading += Unloading;
    LevelManager.Unloaded += Unloaded;
    LevelManager.Loaded += Loaded;
    try { LevelManager.Load(next); }
    finally
    {
        LevelManager.Loading -= Loading; LevelManager.Unloading -= Unloading;
        LevelManager.Unloaded -= Unloaded; LevelManager.Loaded -= Loaded;
    }
    Check(events.SequenceEqual(new[] { "loading", "unloading", "unloaded", "loaded" }));
    Game.Instance.World.Update(0);
    Check(Game.Instance.World.GetAllObjects().Length == 2);
});

Run("Failed level preparation preserves the active level and never announces unloading or completion", () =>
{
    var active = LevelManager.ActiveLevel;
    var before = Game.Instance.World.GetAllObjects(true);
    var environment = Environment.Capture();
    var events = new List<string>();
    void Loading(Level _) => events.Add("loading");
    void Unloading(Level _) => events.Add("unloading");
    void Loaded(Level _) => events.Add("loaded");
    LevelManager.Loading += Loading; LevelManager.Unloading += Unloading; LevelManager.Loaded += Loaded;
    try { Throws(() => LevelManager.Load(new Level { Placeables = [new Placeable { Path = "Broken", Type = PlaceableType.Entity }] })); }
    finally { LevelManager.Loading -= Loading; LevelManager.Unloading -= Unloading; LevelManager.Loaded -= Loaded; }
    Check(events.SequenceEqual(new[] { "loading" }) && LevelManager.ActiveLevel == active && !LevelManager.IsLoading);
    Check(Game.Instance.World.GetAllObjects(true).SequenceEqual(before) && SameEnvironment(environment, Environment.Capture()));
});

Run("Level transitions reject nested Load and Unload even from Loaded callbacks", () =>
{
    var called = 0;
    void CheckNested(Level _)
    {
        Throws(() => LevelManager.Load(new Level()));
        Throws(() => LevelManager.Unload());
        called++;
    }
    LevelManager.Loading += CheckNested; LevelManager.Loaded += CheckNested;
    try { LevelManager.Load(new Level()); }
    finally { LevelManager.Loading -= CheckNested; LevelManager.Loaded -= CheckNested; }
    Check(called == 2 && !LevelManager.IsLoading);
    LevelManager.Load(new Level());
});

Run("Subscriber failures release transition guards and post-commit failures preserve the new scene", () =>
{
    var previous = LevelManager.ActiveLevel;
    void Fail(Level _) => throw new InvalidOperationException("Subscriber failure");
    LevelManager.Loading += Fail;
    try { Throws(() => LevelManager.Load(new Level())); }
    finally { LevelManager.Loading -= Fail; }
    Check(LevelManager.ActiveLevel == previous && !LevelManager.IsLoading);
    var next = new Level();
    LevelManager.Loaded += Fail;
    try { Throws(() => LevelManager.Load(next)); }
    finally { LevelManager.Loaded -= Fail; }
    Check(LevelManager.ActiveLevel == next && !LevelManager.IsLoading);
    LevelManager.Load(new Level());
});

Run("Unload destroys runtime objects, clears the active level and resets environment exactly once", () =>
{
    var previous = LevelManager.ActiveLevel;
    var runtime = Game.Instance.World.Spawn<GameObject>();
    var events = new List<string>();
    void Unloading(Level level)
    {
        Check(level == previous && !runtime.IsDestroyed);
        events.Add("unloading");
    }
    void Unloaded(Level level)
    {
        Check(level == previous && runtime.IsDestroyed && LevelManager.ActiveLevel == null);
        Check(Game.Instance.World.GetAllObjects(true).Length == 0);
        events.Add("unloaded");
    }
    LevelManager.Unloading += Unloading; LevelManager.Unloaded += Unloaded;
    try { LevelManager.Unload(); LevelManager.Unload(); }
    finally { LevelManager.Unloading -= Unloading; LevelManager.Unloaded -= Unloaded; }
    Check(events.SequenceEqual(new[] { "unloading", "unloaded" }));
    Check(SameEnvironment(Environment.Capture(), new EnvironmentData()));
});

Run("Missing named levels fail explicitly without changing active state", () =>
{
    Throws(() => LevelManager.Load("Missing-Level"));
    Check(LevelManager.ActiveLevel == null && !LevelManager.IsLoading);
});

Run("Inactive entities survive save/load and defer Start while static Geometry stays active", () =>
{
    EditorLevelManager.NewLevel();
    var source = (CheckEntity)Entity.Create("Check")!;
    source.Name = "disabled_target";
    source.SetActive(false);
    var geometry = Geometry.Create("Box")!;
    geometry.SetActive(false);
    geometry.Transform.Position = new Vector3(10, 0, 0);
    var snapshot = EditorLevelManager.CaptureCurrentLevel();
    Check(snapshot.Placeables.Length == 2 && !snapshot.Placeables[0].IsActive && snapshot.Placeables[1].IsActive);
    var path = Path.Combine(testRoot, "inactive.level");
    EditorLevelManager.SaveLevel(snapshot, path);
    EditorLevelManager.OpenLevel(path);
    var loaded = Game.Instance.World.Find<CheckEntity>()!;
    Check(!loaded.IsActive && loaded.Starts == 0);
    Game.Instance.World.Update(0);
    Check(loaded.Starts == 0 && !Physics.OverlapSphere(Vector3.Zero, 1, Layers.Everything, out _));
    var target = Game.Instance.World.Find("disabled_target");
    Check(target == loaded);
    InputInvoker.Invoke(target!, "SetActive", "true");
    Check(loaded.IsActive && loaded.Starts == 0);
    Game.Instance.World.Update(0);
    Check(loaded.Starts == 1);
    loaded.SetActive(false);
    loaded.SetActive(true);
    Game.Instance.World.Update(0);
    Check(loaded.Starts == 1);
});

Run("Inactive placement duplicates as inactive and activity participates in dirty tracking", () =>
{
    EditorLevelManager.NewLevel();
    var source = (CheckEntity)Entity.Create("Check")!;
    EditorLevelManager.Initialize();
    source.SetActive(false);
    EditorLevelManager.RefreshDirty();
    Check(EditorLevelManager.IsDirty);
    source.SetActive(true);
    EditorLevelManager.RefreshDirty();
    Check(!EditorLevelManager.IsDirty);
    source.SetActive(false);
    var copy = EditorLevelManager.DuplicateObject(source);
    Check(!copy.IsActive);
});

Run("Runtime static map placements ignore legacy inactive flags and lock only after initial placement", () =>
{
    var world = new World();
    try
    {
        var position = new Vector3(2, 3, 4);
        var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, .5f);
        var scale = new Vector3(2);
        var geometry = LevelManager.CreateObject(world, new Placeable
        {
            Type = PlaceableType.Geometry, Path = "Box", IsActive = false,
            Position = position, Rotation = rotation, Scale = scale
        });
        Check(geometry.IsStatic && geometry.IsActive && geometry.Transform.Position == position);
        geometry.Transform.Position = Vector3.Zero;
        geometry.Transform.Rotation = Quaternion.Identity;
        geometry.Transform.Scale = Vector3.One;
        geometry.SetActive(false);
        geometry.Destroy();
        Check(!geometry.IsDestroyed && geometry.IsActive && geometry.Transform.Position == position &&
              MathF.Abs(Quaternion.Dot(geometry.Transform.Rotation, rotation)) > .9999f &&
              geometry.Transform.Scale == scale);
        var brush = (BrushBox)LevelManager.CreateObject(world, new Placeable
        {
            Type = PlaceableType.BrushBox, IsActive = false, Position = position,
            Brush = new BrushBoxData { Size = new Vector3(2), Movable = false }
        });
        brush.Movable = true;
        brush.SimulatePhysics = true;
        Check(brush.IsStatic && brush.IsActive && !brush.SimulatePhysics);
        world.Clear();
        Check(geometry.IsDestroyed && brush.IsDestroyed);
    }
    finally { world.Clear(); }
});
Run("Legacy maps without IsActive default to enabled placements", () =>
{
    var legacy = JsonConvert.DeserializeObject<Level>(
        "{\"Placeables\":[{\"Path\":\"Check\",\"Type\":1}]}", JsonHelper.GetSettings())!;
    Check(legacy.Placeables[0].IsActive);
    LevelManager.Load(legacy);
    Check(Game.Instance.World.Find<CheckEntity>()!.IsActive);
});

Run("Viewport preview toggles leave the map snapshot, Environment and dirty state unchanged", () =>
{
    EditorLevelManager.Initialize();
    var before = JsonConvert.SerializeObject(EditorLevelManager.CaptureCurrentLevel(), JsonHelper.GetSettings());
    var environment = Environment.Capture();
    var preview = Application.EditorPreview;
    var previousUnlit = preview.Unlit;
    var previousEnvironment = preview.EnvironmentEnabled;
    try
    {
        foreach (var unlit in new[] { false, true })
            foreach (var showEnvironment in new[] { false, true })
            {
                preview.Unlit = unlit;
                preview.EnvironmentEnabled = showEnvironment;
                EditorLevelManager.RefreshDirty();
                Check(!EditorLevelManager.IsDirty && SameEnvironment(environment, Environment.Capture()));
                Check(JsonConvert.SerializeObject(EditorLevelManager.CaptureCurrentLevel(), JsonHelper.GetSettings()) == before);
            }
    }
    finally { preview.Unlit = previousUnlit; preview.EnvironmentEnabled = previousEnvironment; }
});

Run("BrushBox mesh has outward faces and constant world UV density after nonuniform scaling", () =>
{
    var size = new Vector3(2, 3, 4);
    var scale = new Vector3(3, 2, 0.5f);
    var (vertices, indices) = ProjectShockGL.Rendering.BrushBoxMesh.Build(size, scale, 2);
    Check(vertices.Length == 24 * 8 && indices.Length == 36);
    Vector3 Position(int vertex) => new(vertices[vertex * 8], vertices[vertex * 8 + 1], vertices[vertex * 8 + 2]);
    Vector2 Uv(int vertex) => new(vertices[vertex * 8 + 6], vertices[vertex * 8 + 7]);
    for (var face = 0; face < 6; face++)
    {
        var first = face * 4;
        var a = Position(first); var b = Position(first + 1); var c = Position(first + 2);
        var normal = new Vector3(vertices[first * 8 + 3], vertices[first * 8 + 4], vertices[first * 8 + 5]);
        Check(Vector3.Dot(Vector3.Normalize(Vector3.Cross(b - a, c - b)), normal) > 0.999f);
        Check(MathF.Abs(Vector2.Distance(Uv(first), Uv(first + 1)) / ((b - a) * scale).Length() - 2) < 0.0001f);
        Check(MathF.Abs(Vector2.Distance(Uv(first + 1), Uv(first + 2)) / ((c - b) * scale).Length() - 2) < 0.0001f);
    }
});

Run("Brush face UV overrides preserve geometry, inherit defaults and reject invalid data", () =>
{
    var size = new Vector3(2, 3, 4);
    var scale = new Vector3(2, 1, 2);
    var baseline = ProjectShockGL.Rendering.BrushBoxMesh.Build(size, scale, 2);
    var face = new BrushFaceData { TextureScale = new Vector2(0.5f, 2), TextureOffset = new Vector2(0.25f, -0.5f) };
    var settings = new Dictionary<BrushFace, BrushFaceData> { [BrushFace.PositiveX] = face };
    var actual = ProjectShockGL.Rendering.BrushBoxMesh.Build(size, scale, 2, settings);
    Check(actual.Indices.SequenceEqual(baseline.Indices));
    for (var i = 0; i < actual.Vertices.Length; i++)
        if (i >= 32 || i % 8 < 6) Check(actual.Vertices[i] == baseline.Vertices[i]);
    Check(new Vector2(actual.Vertices[6], actual.Vertices[7]) == new Vector2(0.25f, 5.5f));
    Check(new Vector2(actual.Vertices[14], actual.Vertices[15]) == new Vector2(4.25f, 5.5f));
    var brush = new BrushBox();
    brush.SetFaces(settings);
    settings.Clear();
    Check(brush.Faces[BrushFace.PositiveX] == face);
    Throws(() => brush.SetFace(BrushFace.PositiveY, new BrushFaceData { TextureScale = Vector2.Zero }));
    Throws(() => brush.SetFace(BrushFace.PositiveY, new BrushFaceData { TextureOffset = new Vector2(float.NaN) }));
    Throws(() => brush.SetFaces(new Dictionary<BrushFace, BrushFaceData> { [(BrushFace)99] = face }));
    Check(brush.Faces.Count == 1 && brush.Faces[BrushFace.PositiveX] == face);
    brush.SetFace(BrushFace.PositiveX, null);
    Check(brush.Faces.Count == 0);
});

RunScene("Brush faces survive map, prefab, duplication and Inspector undo with independent copies", () =>
{
    var brush = (BrushBox)SceneObjects.Create(PlaceableType.BrushBox);
    var face = new BrushFaceData { Texture = "WhitePixel", TextureFormat = TextureFormat.Png,
        TextureScale = new Vector2(0.5f, 2), TextureOffset = new Vector2(0.25f, -0.5f) };
    RecordInspector(brush, "Face settings", () => brush.SetFace(BrushFace.PositiveZ, face));
    UndoRedo.Undo();
    Check(brush.Faces.Count == 0);
    UndoRedo.Redo();
    Check(brush.Faces[BrushFace.PositiveZ] == face);
    var path = Path.Combine(testRoot, "brush-faces.level");
    EditorLevelManager.SaveCurrentLevel(path);
    EditorLevelManager.OpenLevel(path);
    var loaded = Game.Instance.World.Find<BrushBox>()!;
    Check(loaded.Faces.Count == 1 && loaded.Faces[BrushFace.PositiveZ] == face);
    var copy = (BrushBox)EditorLevelManager.DuplicateObject(loaded);
    Check(copy.Faces[BrushFace.PositiveZ] == face);
    copy.SetFace(BrushFace.PositiveZ, null);
    Check(loaded.Faces.Count == 1);
    var template = EditorLevelManager.CaptureLevel([loaded]).Placeables.Single();
    var json = Newtonsoft.Json.JsonConvert.SerializeObject(template, JsonHelper.GetSettings());
    var restored = Newtonsoft.Json.JsonConvert.DeserializeObject<Placeable>(json, JsonHelper.GetSettings())!;
    var instance = (BrushBox)Prefab.Instantiate(restored, Game.Instance.World);
    Check(instance.Faces[BrushFace.PositiveZ] == face && instance.Guid != loaded.Guid);
    instance.SetFace(BrushFace.PositiveZ, face with { TextureOffset = Vector2.One });
    Check(loaded.Faces[BrushFace.PositiveZ] == face && restored.Brush!.Faces[BrushFace.PositiveZ] == face);
    var legacy = (BrushBox)LevelManager.CreateObject(Game.Instance.World, new Placeable
        { Type = PlaceableType.BrushBox, Brush = new BrushBoxData { TextureScale = 3 } });
    Check(legacy.Faces.Count == 0 && legacy.TextureScale == 3);
});

RunScene("Brush texture face picking respects rotation, mirrored scale, distance and inside rays", () =>
{
    var brush = (BrushBox)SceneObjects.Create(PlaceableType.BrushBox);
    brush.Size = new Vector3(2, 4, 6);
    brush.Transform.Position = new Vector3(3, 1, -4);
    brush.Transform.Rotation = Quaternion.CreateFromYawPitchRoll(0.8f, -0.3f, 0.2f);
    brush.Transform.Scale = new Vector3(-2, 0.5f, 3);
    var model = brush.Transform.GetModelMatrix();
    foreach (var face in Enum.GetValues<BrushFace>())
    {
        var axis = (int)face / 2;
        var sign = (int)face % 2 == 0 ? 1 : -1;
        var normal = (axis == 0 ? Vector3.UnitX : axis == 1 ? Vector3.UnitY : Vector3.UnitZ) * sign;
        var surface = Vector3.Transform(normal * brush.Size * 0.5f, model);
        var outward = Vector3.Normalize(Vector3.TransformNormal(normal, model));
        var origin = surface + outward * 5;
        Check(BrushTextureWindow.RayFace(brush, origin, -outward, 20, out var distance, out var hit) && hit == face);
        Check(MathF.Abs(distance - 5) < 0.0001f);
        Check(!BrushTextureWindow.RayFace(brush, origin, -outward, 4, out _, out _));
        Check(BrushTextureWindow.RayFace(brush, brush.Transform.Position, outward, 20, out _, out hit) && hit == face);
    }
    Check(!BrushTextureWindow.RayFace(brush, brush.Transform.Position + new Vector3(100), Vector3.UnitX, 10, out _, out _));
});

RunScene("Brush texture Fit maps exactly one repeat and face edits form independent undo steps", () =>
{
    var brush = (BrushBox)SceneObjects.Create(PlaceableType.BrushBox);
    brush.Size = new Vector3(2, 4, 6);
    brush.Transform.Scale = new Vector3(-2, 0.5f, 3);
    var original = new BrushFaceData { Texture = "WhitePixel", TextureOffset = new Vector2(0.3f), TextureScale = new Vector2(2) };
    brush.SetFace(BrushFace.PositiveX, original);
    UndoRedo.Clear();
    foreach (var face in Enum.GetValues<BrushFace>())
    {
        var fit = BrushTextureWindow.Fit(brush, face);
        Check(fit.TextureOffset == Vector2.Zero);
        var mesh = ProjectShockGL.Rendering.BrushBoxMesh.Build(brush.Size, brush.Transform.Scale, brush.TextureScale,
            new Dictionary<BrushFace, BrushFaceData> { [face] = fit });
        var at = (int)face * 32;
        Check(MathF.Abs(mesh.Vertices[at + 14] - 1) < 0.0001f && MathF.Abs(mesh.Vertices[at + 7] - 1) < 0.0001f);
    }
    BrushTextureWindow.Apply(brush, BrushFace.PositiveX, BrushTextureWindow.Fit(brush, BrushFace.PositiveX), "Fit");
    var fitted = brush.Faces[BrushFace.PositiveX];
    Check(fitted.Texture == original.Texture);
    BrushTextureWindow.Apply(brush, BrushFace.PositiveX, fitted with { TextureOffset = new Vector2(0.1f) }, "Offset", true);
    BrushTextureWindow.Apply(brush, BrushFace.PositiveX, fitted with { TextureOffset = new Vector2(0.2f) }, "Offset", true);
    UndoRedo.CommitPending();
    UndoRedo.Undo();
    Check(brush.Faces[BrushFace.PositiveX] == fitted);
    UndoRedo.Undo();
    Check(brush.Faces[BrushFace.PositiveX] == original);
    UndoRedo.Redo();
    Check(brush.Faces[BrushFace.PositiveX] == fitted);
    BrushTextureWindow.Apply(brush, BrushFace.PositiveX, null, "Reset");
    Check(!brush.Faces.ContainsKey(BrushFace.PositiveX));
    UndoRedo.Undo();
    Check(brush.Faces[BrushFace.PositiveX] == fitted);
});

RunScene("Surface modes persist per mesh and billboard through maps, prefabs and Inspector history", () =>
{
    File.WriteAllText(Path.Combine(testRoot, "Entities", "SurfaceProbe.json"),
        JsonConvert.SerializeObject(new EntityData { Class = typeof(SurfaceProbe).AssemblyQualifiedName! }));
    var entity = (SurfaceProbe)SceneObjects.Create(PlaceableType.Entity, "SurfaceProbe");
    Check(entity.First.SurfaceMode == ProjectShockGL.Rendering.SurfaceMode.Opaque && entity.First.AlphaCutoff == 0.5f);
    UndoRedo.Clear();
    RecordInspector(entity, "Surface settings", () =>
    {
        entity.First.SurfaceMode = ProjectShockGL.Rendering.SurfaceMode.Transparent;
        entity.Second.SurfaceMode = ProjectShockGL.Rendering.SurfaceMode.Cutout;
        entity.Billboard.AlphaCutoff = 0.8f;
    });
    UndoRedo.Undo();
    Check(entity.First.SurfaceMode == ProjectShockGL.Rendering.SurfaceMode.Opaque && entity.Billboard.AlphaCutoff == 0.5f);
    UndoRedo.Redo();
    var snapshot = EditorLevelManager.CaptureLevel([entity]).Placeables.Single();
    Check(snapshot.RenderSurfaces.Length == 3);
    var template = JsonConvert.DeserializeObject<Placeable>(JsonConvert.SerializeObject(snapshot, JsonHelper.GetSettings()), JsonHelper.GetSettings())!;
    var instance = (SurfaceProbe)Prefab.Instantiate(template, Game.Instance.World);
    Check(instance.First.SurfaceMode == ProjectShockGL.Rendering.SurfaceMode.Transparent &&
        instance.Second.SurfaceMode == ProjectShockGL.Rendering.SurfaceMode.Cutout && instance.Billboard.AlphaCutoff == 0.8f);
    var path = Path.Combine(testRoot, "surfaces.level");
    EditorLevelManager.SaveCurrentLevel(path);
    EditorLevelManager.OpenLevel(path);
    var loaded = Game.Instance.World.Find<SurfaceProbe>()!;
    Check(loaded.First.SurfaceMode == ProjectShockGL.Rendering.SurfaceMode.Transparent && loaded.Second.SurfaceMode == ProjectShockGL.Rendering.SurfaceMode.Cutout && loaded.Billboard.AlphaCutoff == 0.8f);
    Throws(() => loaded.First.AlphaCutoff = float.NaN);
    Throws(() => loaded.Billboard.SurfaceMode = (ProjectShockGL.Rendering.SurfaceMode)999);
    var legacy = (SurfaceProbe)LevelManager.CreateObject(Game.Instance.World,
        new Placeable { Type = PlaceableType.Entity, Path = "SurfaceProbe" });
    Check(legacy.First.SurfaceMode == ProjectShockGL.Rendering.SurfaceMode.Opaque && legacy.First.AlphaCutoff == 0.5f);
});

RunScene("Brush surface defaults and face overrides survive map, prefab and undo independently", () =>
{
    var brush = (BrushBox)SceneObjects.Create(PlaceableType.BrushBox);
    UndoRedo.Clear();
    RecordInspector(brush, "Brush surface", () =>
    {
        brush.SurfaceMode = ProjectShockGL.Rendering.SurfaceMode.Opaque;
        brush.AlphaCutoff = 0.7f;
    });
    var face = new BrushFaceData { SurfaceMode = ProjectShockGL.Rendering.SurfaceMode.Transparent, AlphaCutoff = 0.2f };
    BrushTextureWindow.Apply(brush, BrushFace.PositiveZ, face, "Surface");
    UndoRedo.Undo();
    Check(brush.Faces.Count == 0 && brush.SurfaceMode == ProjectShockGL.Rendering.SurfaceMode.Opaque);
    UndoRedo.Undo();
    Check(brush.SurfaceMode == ProjectShockGL.Rendering.SurfaceMode.Cutout && brush.AlphaCutoff == 0.5f);
    UndoRedo.Redo();
    UndoRedo.Redo();
    var path = Path.Combine(testRoot, "brush-surfaces.level");
    EditorLevelManager.SaveCurrentLevel(path);
    EditorLevelManager.OpenLevel(path);
    var loaded = Game.Instance.World.Find<BrushBox>()!;
    Check(loaded.SurfaceMode == ProjectShockGL.Rendering.SurfaceMode.Opaque && loaded.AlphaCutoff == 0.7f &&
        loaded.Faces[BrushFace.PositiveZ] == face);
    var placement = EditorLevelManager.CaptureLevel([loaded]).Placeables.Single();
    var instance = (BrushBox)Prefab.Instantiate(placement, Game.Instance.World);
    Check(instance.SurfaceMode == loaded.SurfaceMode && instance.Faces[BrushFace.PositiveZ] == face);
    Throws(() => instance.SetFace(BrushFace.PositiveX, new BrushFaceData { AlphaCutoff = -1 }));
});

Run("Indexed level entrances select PlayerStart before Start, reset between transitions and preserve save transforms", () =>
{
    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
    var editorProperty = typeof(Application).GetProperty(nameof(Application.IsEditor))!;
    var wasEditor = Application.IsEditor;
    editorProperty.SetValue(null, false);
    var world = Game.Instance.World;
    var oxygen = new ProjectOxygenGL.Core.Game();
    typeof(Game).GetProperty(nameof(Game.World))!.SetValue(oxygen, world);
    var onLoaded = typeof(ProjectOxygenGL.Core.Game).GetMethod("OnLevelLoaded", flags)!.CreateDelegate<Action<Level>>(oxygen);
    var onSaveLoaded = typeof(ProjectOxygenGL.Core.Game).GetMethod("OnSaveLoaded", flags)!.CreateDelegate<Action<LoadResult>>(oxygen);
    var saveStateField = typeof(SaveData).GetField("_gameState", flags)!;
    var previousSaveState = saveStateField.GetValue(SaveManager.GetData());
    var name = "EntryCheck-" + Guid.NewGuid().ToString("N");
    var levelA = name + "-A";
    var levelB = name + "-B";
    Directory.CreateDirectory(Path.Combine(testRoot, "Levels"));
    File.WriteAllText(Path.Combine(testRoot, "Entities", name + ".json"),
        JsonConvert.SerializeObject(new EntityData { Class = typeof(ProjectOxygenGL.Placeables.PlayerStart).AssemblyQualifiedName! }));
    var entryRotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.8f);
    Placeable Start(int index, int priority, Vector3 position) => new()
    {
        Guid = Guid.NewGuid(), Type = PlaceableType.Entity, Path = name, Name = $"Entry{index}-{priority}",
        Position = position, Rotation = entryRotation,
        Properties = new Dictionary<string, object> { ["Index"] = index, ["Priority"] = priority }
    };
    EditorLevelManager.SaveLevel(new Level { Placeables = [Start(1, 1, new Vector3(1, 2, 3))] },
        Path.Combine(testRoot, "Levels", levelA + ".level"));
    EditorLevelManager.SaveLevel(new Level { Placeables =
        [Start(1, 100, new Vector3(10, 2, 3)), Start(2, 1, new Vector3(20, 2, 3)), Start(2, 5, new Vector3(25, 2, 3))] },
        Path.Combine(testRoot, "Levels", levelB + ".level"));
    LevelManager.Loaded += onLoaded;
    Vector3? atBeginPlay = null;
    oxygen.BeginPlay += () => atBeginPlay = oxygen.GetPlayerCharacter()?.Transform.Position;
    try
    {
        File.WriteAllText(settingsPath, gameSettings.Replace("[Game]\n", "[Game]\nPlayerCharacterClass=SessionCheckCharacter, EditorChecks\n"));
        Settings.Initialize();
        LevelManager.Load(levelA, 1);
        Check(LevelManager.EntryIndex == 1 && atBeginPlay == new Vector3(1, 2, 3));
        File.WriteAllText(Path.Combine(testRoot, "Entities", name + "-Loader.json"),
            JsonConvert.SerializeObject(new EntityData { Class = typeof(ProjectShockGL.Placeables.LevelLoader).AssemblyQualifiedName! }));
        var loader = (ProjectShockGL.Placeables.LevelLoader)Entity.Create(name + "-Loader")!;
        Check(loader.EntryIndex == -1);
        RecordInspector(loader, "EntryIndex", () => loader.EntryIndex = 2);
        UndoRedo.Undo();
        Check(loader.EntryIndex == -1);
        UndoRedo.Redo();
        var loaderPlacement = EditorLevelManager.CaptureLevel([loader]).Placeables.Single();
        var loaderJson = JsonConvert.SerializeObject(loaderPlacement, JsonHelper.GetSettings());
        var loaderTemplate = JsonConvert.DeserializeObject<Placeable>(loaderJson, JsonHelper.GetSettings())!;
        var loaderCopy = (ProjectShockGL.Placeables.LevelLoader)Prefab.Instantiate(loaderTemplate, world);
        Check(loaderCopy.EntryIndex == 2);
        loaderCopy.Load(levelB);
        var character = (SessionCheckCharacter)oxygen.GetPlayerCharacter()!;
        Check(LevelManager.EntryIndex == 2 && character.Transform.Position == new Vector3(25, 2, 3) &&
            character.Transform.Rotation == entryRotation && character.PositionAtStart == null);
        world.Update(0);
        Check(character.PositionAtStart == new Vector3(25, 2, 3) && character.RotationAtStart == entryRotation);
        var active = LevelManager.ActiveLevel;
        Throws(() => LevelManager.Load(name + "-Missing", 4));
        Check(LevelManager.ActiveLevel == active && LevelManager.EntryIndex == 2 && !character.IsDestroyed);
        Throws(() => LevelManager.Load(levelA, -2));
        Check(LevelManager.ActiveLevel == active && LevelManager.EntryIndex == 2);
        Throws(() => LevelManager.Load(new Level { Placeables = [new Placeable { Type = PlaceableType.Entity, Path = name + "-Missing" }] }, 4));
        Check(LevelManager.ActiveLevel == active && LevelManager.EntryIndex == 2);
        LevelManager.Load(levelA, 1);
        Check(atBeginPlay == new Vector3(1, 2, 3));
        LevelManager.Load(levelB);
        Check(LevelManager.EntryIndex == -1 && atBeginPlay == new Vector3(10, 2, 3));
        LevelManager.Load(levelB, 999);
        Check(atBeginPlay == new Vector3(10, 2, 3));
        SaveManager.GetData().SetGameState(new ProjectOxygenGL.Core.GameState
        {
            Level = levelB, PlayerPosition = new Vector3(8, 4, 6),
            PlayerRotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -0.5f)
        });
        onSaveLoaded(LoadResult.Success);
        character = (SessionCheckCharacter)oxygen.GetPlayerCharacter()!;
        Check(atBeginPlay == new Vector3(8, 4, 6) && character.PositionAtStart == null &&
            character.Transform.Rotation == Quaternion.CreateFromAxisAngle(Vector3.UnitY, -0.5f));
        world.Update(0);
        Check(character.PositionAtStart == new Vector3(8, 4, 6));
        LevelManager.Load(new Level(), 3);
        Check(LevelManager.EntryIndex == 3 && ProjectOxygenGL.Placeables.PlayerStart.GetRandom() == null);
        LevelManager.Unload();
        Check(LevelManager.EntryIndex == -1);
    }
    finally
    {
        LevelManager.Loaded -= onLoaded;
        saveStateField.SetValue(SaveManager.GetData(), previousSaveState);
        LevelManager.Unload();
        File.WriteAllText(settingsPath, gameSettings);
        Settings.Initialize();
        editorProperty.SetValue(null, wasEditor);
    }
});

RunScene("Scene orthographic modes support focus, pan, zoom, picking, Move, Resize and perspective restoration", () =>
{
    var camera = ProjectShockGL.Rendering.Camera.Active;
    var original = TransformState.Capture(camera.Transform);
    var wasOrtho = camera.Orthographic;
    var oldSize = camera.OrthoSize;
    var oldAspect = camera.AspectRatio;
    var screen = new Vector2(1000, 600);
    try
    {
        SceneCamera.Initialize();
        camera.AspectRatio = screen.X / screen.Y;
        camera.Transform.Position = new Vector3(7, 8, 9);
        camera.Transform.Rotation = Quaternion.CreateFromYawPitchRoll(0.3f, -0.2f, 0);
        var perspective = TransformState.Capture(camera.Transform);
        var brush = Game.Instance.World.Spawn<BrushBox>();
        brush.Transform.Position = new Vector3(2, 3, -4);
        brush.Size = new Vector3(4);
        Selection.Object = brush;
        foreach (var mode in new[] { SceneViewMode.Top, SceneViewMode.Front, SceneViewMode.Side })
        {
            SceneCamera.SetView(mode);
            Check(camera.Orthographic);
            var forward = mode == SceneViewMode.Top ? -Vector3.UnitY : mode == SceneViewMode.Front ? -Vector3.UnitZ : -Vector3.UnitX;
            Check(Vector3.Distance(camera.Transform.Forward, forward) < 0.0001f);
            var plane = mode == SceneViewMode.Top ? ProjectShockGL.Rendering.Plane.Xz :
                mode == SceneViewMode.Front ? ProjectShockGL.Rendering.Plane.Xy : ProjectShockGL.Rendering.Plane.Yz;
            Check(SceneCamera.GridPlane == plane);
            var vp = camera.GetViewMatrix() * camera.GetProjectionMatrix();
            Check(GizmoMath.Project(brush.Transform.Position, vp, screen, out var center) && Vector2.Distance(center, screen / 2) < 0.01f);
            ObjectPicker.PickAt(center, screen);
            Check(Selection.Object == brush);
            var beforePan = camera.Transform.Position;
            SceneCamera.Pan(new Vector2(50, -20), screen);
            Check(Vector3.Distance(camera.Transform.Position - beforePan,
                (-camera.Transform.Right * 50 - camera.Transform.Up * 20) * camera.OrthoSize / screen.Y) < 0.0001f);
            Check(MathF.Abs(Vector3.Dot(camera.Transform.Position - beforePan, forward)) < 0.0001f);
            var zoomBefore = camera.OrthoSize;
            SceneCamera.Zoom(1);
            Check(camera.OrthoSize < zoomBefore);
            SceneCamera.Focus(brush);
            vp = camera.GetViewMatrix() * camera.GetProjectionMatrix();
            var axisIndex = mode == SceneViewMode.Side ? 2 : 0;
            var axis = axisIndex == 0 ? Vector3.UnitX : Vector3.UnitZ;
            Check(GizmoMath.Project(brush.Transform.Position + axis, vp, screen, out var start));
            Check(GizmoMath.Project(brush.Transform.Position + axis * 2, vp, screen, out var finish));
            ObjectManipulator.Mode = ManipulationMode.Move;
            ObjectManipulator.Local = false;
            var position = brush.Transform.Position;
            ObjectManipulator.BeginDrag(brush, axisIndex, start, 2, forward, vp, screen);
            Check(ObjectManipulator.IsDragging);
            ObjectManipulator.ApplyDrag(finish, vp, screen, false);
            ObjectManipulator.Commit();
            Check(Vector3.Distance(brush.Transform.Position, position + axis) < 0.001f);
            UndoRedo.Undo();
            Check(Vector3.Distance(brush.Transform.Position, position) < 0.001f);
            var face = axisIndex * 2 + 1;
            Check(GizmoMath.Project(position + axis * 2, vp, screen, out start));
            Check(GizmoMath.Project(position + axis * 3, vp, screen, out finish));
            Check(BrushResizer.BeginDrag(brush, face, start, forward, vp, screen));
            BrushResizer.ApplyDrag(finish, vp, screen, false);
            BrushResizer.Commit();
            Check(MathF.Abs(brush.Size[axisIndex] - 5) < 0.001f &&
                Vector3.Distance(brush.Transform.Position, position + axis * 0.5f) < 0.001f);
            UndoRedo.Undo();
            Check(brush.Size == new Vector3(4));
            var rotationAxis = mode == SceneViewMode.Top ? 1 : mode == SceneViewMode.Front ? 2 : 0;
            Check(GizmoMath.Project(position + camera.Transform.Right, vp, screen, out start));
            Check(GizmoMath.Project(position + camera.Transform.Up, vp, screen, out finish));
            ObjectManipulator.Mode = ManipulationMode.Rotate;
            ObjectManipulator.BeginDrag(brush, rotationAxis, start, 2, forward, vp, screen);
            Check(ObjectManipulator.IsDragging);
            ObjectManipulator.ApplyDrag(finish, vp, screen, false);
            ObjectManipulator.Commit();
            Check(MathF.Abs(Quaternion.Dot(brush.Transform.Rotation, Quaternion.Identity)) < 0.99f);
            UndoRedo.Undo();
            Check(brush.Transform.Rotation == Quaternion.Identity);
            ObjectManipulator.Mode = ManipulationMode.Scale;
            Check(GizmoMath.Project(position + axis, vp, screen, out start));
            Check(GizmoMath.Project(position + axis * 2, vp, screen, out finish));
            ObjectManipulator.BeginDrag(brush, axisIndex, start, 2, forward, vp, screen);
            Check(ObjectManipulator.IsDragging);
            ObjectManipulator.ApplyDrag(finish, vp, screen, false);
            ObjectManipulator.Commit();
            Check(brush.Transform.Scale[axisIndex] > 1);
            UndoRedo.Undo();
            Check(brush.Transform.Scale == Vector3.One);
        }
        SceneCamera.SetView(SceneViewMode.Perspective);
        Check(!camera.Orthographic && TransformState.Capture(camera.Transform) == perspective);
    }
    finally
    {
        ObjectManipulator.Cancel();
        BrushResizer.Cancel();
        SceneCamera.SetView(SceneViewMode.Perspective);
        original.Apply(camera.Transform);
        camera.Orthographic = wasOrtho;
        camera.OrthoSize = oldSize;
        camera.AspectRatio = oldAspect;
    }
});

Run("Lever attaches an offset handle, animates locally and preserves Unity event timing and OnlyOnce", () =>
{
    var editor = typeof(Application).GetProperty(nameof(Application.IsEditor))!;
    var previous = Application.IsEditor;
    editor.SetValue(null, false);
    var world = Game.Instance.World;
    world.Clear();
    try
    {
        var handle = world.Spawn<GameObject>();
        handle.Name = "lever-handle";
        handle.Transform.Scale = new Vector3(2, 3, 4);
        var receiver = world.Spawn<LeverEventReceiver>();
        receiver.Name = "lever-events";
        var lever = world.Spawn<ProjectOxygenGL.Placeables.Lever>();
        lever.Handle = handle.Name;
        lever.IsInteractable = true;
        lever.Offset = new Vector3(1, 2, 3);
        lever.Axis = new Vector3(2, 0, 0);
        lever.ActivatedAngle = 80;
        lever.DeactivatedAngle = -20;
        lever.Speed = 5;
        lever.AngleTolerance = .1f;
        lever.Transform.Position = new Vector3(4, 5, 6);
        lever.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, .8f);
        lever.Transform.Scale = new Vector3(5);
        foreach (var name in new[] { "OnClick", "OnPreActivated", "OnActivated", "OnDeactivated" })
            lever.Outputs.Add(new OutputData { Event = name, TargetName = receiver.Name, Input = "Record", Parameter = name });
        bool RotationIs(float angle) => MathF.Abs(Quaternion.Dot(handle.Transform.Rotation,
            Quaternion.Normalize(lever.Transform.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitX, angle * MathF.PI / 180)))) > .99999f;
        world.Update(0);
        Check(handle.AttachmentTarget == lever && RotationIs(-20) && receiver.Events.Count == 0);
        Check(Vector3.Distance(handle.Transform.Position, lever.Transform.Position + Vector3.Transform(lever.Offset, lever.Transform.Rotation)) < .0001f);
        Check(handle.Transform.Scale == new Vector3(2, 3, 4));
        lever.Interact(null!);
        Check(lever.IsActivated && lever.IsRotating && receiver.Events.SequenceEqual(new[] { "OnClick", "OnPreActivated" }));
        world.Update(0);
        Check(RotationIs(-20) && lever.IsRotating);
        world.Update(.05f);
        Check(!RotationIs(-20) && !RotationIs(80) && receiver.Events.Count == 2);
        for (var i = 0; i < 300 && lever.IsRotating; i++) world.Update(.02f);
        Check(!lever.IsRotating && RotationIs(80) && receiver.Events.Last() == "OnActivated");
        var count = receiver.Events.Count;
        lever.SetActivated(true);
        world.Update(.1f);
        Check(receiver.Events.Count == count);
        lever.Interact(null!);
        Check(!lever.IsActivated && lever.IsRotating && receiver.Events.Last() == "OnDeactivated");
        for (var i = 0; i < 300 && lever.IsRotating; i++) world.Update(.02f);
        Check(RotationIs(-20) && receiver.Events.Last() == "OnDeactivated");
        lever.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -1);
        Check(RotationIs(-20));
        lever.OnlyOnce = true;
        lever.Interact(null!);
        Check(!lever.IsInteractable && lever.IsActivated);
        count = receiver.Events.Count;
        lever.Interact(null!);
        Check(receiver.Events.Count == count);
        world.Destroy(handle);
        world.Update(1); // A removed visual handle must not break the lever update.
        var initialHandle = world.Spawn<GameObject>();
        initialHandle.Name = "initial-handle";
        var initial = world.Spawn<ProjectOxygenGL.Placeables.Lever>();
        initial.Handle = initialHandle.Name;
        initial.ActivatedOnStart = true;
        initial.OnlyOnce = true;
        initial.IsInteractable = true;
        world.Update(0);
        initial.Interact(null!);
        Check(!initial.IsActivated && initial.IsInteractable);
        initial.Interact(null!);
        Check(initial.IsActivated && !initial.IsInteractable);
        var missing = world.Spawn<ProjectOxygenGL.Placeables.Lever>();
        missing.Handle = "missing";
        world.Update(0);
        missing.SetActivated(true);
        world.Update(1);
    }
    finally { world.Clear(); editor.SetValue(null, previous); }
});
Run("LogicToggle applies configured state in Start and emits bool/change events only on transitions", () =>
{
    var world = Game.Instance.World;
    var editor = typeof(Application).GetProperty(nameof(Application.IsEditor))!;
    var previous = Application.IsEditor;
    editor.SetValue(null, false);
    try
    {
        LevelManager.Load(new Level());
        foreach (var initial in new[] { false, true })
        {
            var receiver = world.Spawn<LogicToggleReceiver>();
            receiver.Name = "toggle-receiver";
            var toggle = world.Spawn<ProjectShockGL.Placeables.LogicToggle>();
            toggle.InitialState = initial;
            toggle.Outputs.Add(new OutputData { Event = "OnStateChanged", TargetName = receiver.Name, Input = "Changed" });
            toggle.Outputs.Add(new OutputData { Event = "OnTurnedOn", TargetName = receiver.Name, Input = "On" });
            toggle.Outputs.Add(new OutputData { Event = "OnTurnedOff", TargetName = receiver.Name, Input = "Off" });
            world.Update(0);
            toggle.SetState(initial);
            Check(receiver.Changes == 0 && receiver.OnCount == 0 && receiver.OffCount == 0);
            toggle.SetState(!initial);
            Check(receiver.Changes == 1 && receiver.State == !initial &&
                receiver.OnCount == (initial ? 0 : 1) && receiver.OffCount == (initial ? 1 : 0));
            toggle.SetState(!initial);
            Check(receiver.Changes == 1);
            toggle.Toggle();
            Check(receiver.Changes == 2 && receiver.State == initial && receiver.OnCount == 1 && receiver.OffCount == 1);
            world.Destroy(toggle); world.Destroy(receiver);
        }
    }
    finally { LevelManager.Unload(); editor.SetValue(null, previous); }
});

Run("Entity class chooser discovers loaded assemblies without constructing classes and filters invalid types", () =>
{
    var types = EntityClassCatalog.GetClasses();
    Check(types.Contains(typeof(ProjectShockGL.Placeables.Prop)) && types.Contains(typeof(ProjectOxygenGL.Placeables.Lever)) && types.Contains(typeof(CheckEntity)));
    Check(!types.Contains(typeof(Geometry)) && !types.Contains(typeof(EntityPickerAbstractCheck)) &&
        !types.Contains(typeof(EntityPickerGenericCheck<>)) && !types.Contains(typeof(EntityPickerConstructorCheck)) &&
        !types.Contains(typeof(EntityPickerHiddenCheck)));
    Check(EntityPickerInstanceCheck.Constructions == 0 && types.Contains(typeof(EntityPickerInstanceCheck)));
    Check(EntityClassCatalog.Matches(typeof(CheckEntity), "checkentity") &&
        EntityClassCatalog.Matches(typeof(CheckEntity), "editorchecks") &&
        EntityClassCatalog.Matches(typeof(ProjectOxygenGL.Placeables.Lever), "ProjectOxygenGL.Placeables"));
    foreach (var type in types) Check(Type.GetType(EntityClassCatalog.GetClassName(type)) == type);
});
Run("Entity asset documents assign a GUID once, preserve typed parameters and refresh Content without changing map paths", () =>
{
    var directory = Path.Combine(testRoot, "Entities");
    var name = "AssetEditor-" + Guid.NewGuid().ToString("N");
    var path = Path.Combine(directory, name + ".json");
    var document = new EntityAssetDocument(directory);
    Check(document.AssetId == null && !document.IsDirty);
    document.Class = typeof(CheckEntity).AssemblyQualifiedName!;
    document.Parameters.Add(new EntityAssetParameter { Key = "Text", Value = "42" });
    document.Parameters.Add(new EntityAssetParameter { Key = "Count", Kind = EntityParameterKind.Number, Value = "12" });
    document.Parameters.Add(new EntityAssetParameter { Key = "Amount", Kind = EntityParameterKind.Number, Value = "0.25" });
    document.Parameters.Add(new EntityAssetParameter { Key = "Enabled", Kind = EntityParameterKind.Boolean, Value = "true" });
    document.Parameters.Add(new EntityAssetParameter { Key = "List", Kind = EntityParameterKind.Json, Value = "[1, \"hello\", false]" });
    Check(document.IsDirty && !File.Exists(path));
    document.Save(path);
    var id = document.AssetId;
    Check(id != null && id != Guid.Empty && !document.IsDirty);
    var json = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(path));
    Check(json["AssetId"]!.ToObject<Guid>() == id && json["Parameters"]!["Text"]!.Type == Newtonsoft.Json.Linq.JTokenType.String);
    Check(json["Parameters"]!["Count"]!.Type == Newtonsoft.Json.Linq.JTokenType.Integer &&
        json["Parameters"]!["Amount"]!.Type == Newtonsoft.Json.Linq.JTokenType.Float &&
        json["Parameters"]!["Enabled"]!.Type == Newtonsoft.Json.Linq.JTokenType.Boolean &&
        json["Parameters"]!["List"]!.Type == Newtonsoft.Json.Linq.JTokenType.Array);
    var cached = Content.LoadEntity(name)!;
    Check(cached.AssetId == id);
    document.Class = typeof(LinksProbe).AssemblyQualifiedName!;
    document.Save();
    Check(document.AssetId == id && Content.LoadEntity(name)!.Class == document.Class && !ReferenceEquals(cached, Content.LoadEntity(name)));
    document.New();
    Check(document.AssetId == null && document.FilePath == null && document.Parameters.Count == 0 && !document.IsDirty);
    document.Open(path);
    Check(document.AssetId == id && document.Parameters.Count == 5 && !document.IsDirty);
    document.Parameters[0].Value = "changed";
    document.Save();
    Check(document.AssetId == id && Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(path))["AssetId"]!.ToObject<Guid>() == id);
    var outsider = Path.Combine(testRoot, "outside-entity.json");
    Throws(() => document.Save(outsider));
    Check(!File.Exists(outsider));
    Throws(() => document.Save(Path.Combine(directory, name + "-copy.json")));
    var before = File.ReadAllText(path);
    document.Parameters.Add(new EntityAssetParameter { Key = "Text", Value = "duplicate" });
    Throws(() => document.Save());
    Check(File.ReadAllText(path) == before && document.AssetId == id);
    document.Parameters.RemoveAt(document.Parameters.Count - 1);
    document.Parameters[1].Value = "not a number";
    Throws(() => document.Save());
    Check(File.ReadAllText(path) == before);
    document.Open(path);
    var changed = Newtonsoft.Json.Linq.JObject.Parse(before);
    var otherId = Guid.NewGuid();
    changed["AssetId"] = otherId;
    File.WriteAllText(path, changed.ToString());
    var changedText = File.ReadAllText(path);
    Throws(() => document.Save());
    Check(File.ReadAllText(path) == changedText && document.AssetId == id);
    changed["AssetId"] = "invalid-guid";
    File.WriteAllText(path, changed.ToString());
    Throws(() => document.Open(path));
    Check(document.AssetId == id);
    File.WriteAllText(path, before);
    Content.InvalidateEntity(name);
    var fresh = new EntityAssetDocument(directory) { Class = "Missing.Class, Missing.Assembly" };
    var failedPath = Path.Combine(directory, name + "-failed.json");
    Throws(() => fresh.Save(failedPath));
    Check(fresh.AssetId == null && !File.Exists(failedPath));
});

Run("Entity asset editor opens legacy files without GUIDs and preserves extra JSON fields", () =>
{
    var directory = Path.Combine(testRoot, "Entities");
    var path = Path.Combine(directory, "LegacyAssetEditor-" + Guid.NewGuid().ToString("N") + ".json");
    var existing = new Newtonsoft.Json.Linq.JObject
    {
        ["Class"] = typeof(CheckEntity).AssemblyQualifiedName,
        ["Extra"] = new Newtonsoft.Json.Linq.JObject { ["Description"] = "keep me" }
    };
    File.WriteAllText(path, existing.ToString());
    var document = new EntityAssetDocument(directory);
    document.Open(path);
    Check(document.AssetId == null && document.Parameters.Count == 0 && !document.IsDirty);
    document.Save();
    var id = document.AssetId;
    document.Save();
    Check(id != null && document.AssetId == id);
    var json = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(path));
    Check(json["Extra"]!["Description"]!.ToObject<string>() == "keep me" && json["AssetId"]!.ToObject<Guid>() == id);
    var fresh = new EntityAssetDocument(directory) { Class = typeof(LinksProbe).AssemblyQualifiedName! };
    fresh.Save(path);
    Check(fresh.AssetId == id);
});

Run("Entity Asset Save As copies current parameters and extra fields with a fresh GUID without changing the source", () =>
{
    var directory = Path.Combine(testRoot, "Entities", "SaveAs-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    var source = Path.Combine(directory, "Source.json");
    var copy = Path.Combine(directory, "Copy.json");
    var sourceId = Guid.NewGuid();
    var original = new Newtonsoft.Json.Linq.JObject
    {
        ["AssetId"] = sourceId,
        ["Class"] = typeof(CheckEntity).AssemblyQualifiedName,
        ["Parameters"] = new Newtonsoft.Json.Linq.JObject { ["Number"] = 1 },
        ["Extra"] = new Newtonsoft.Json.Linq.JObject { ["Note"] = "keep" }
    }.ToString();
    File.WriteAllText(source, original);
    var doc = new EntityAssetDocument(directory);
    doc.Open(source);
    doc.Parameters.Single().Value = "42";
    doc.SaveAs(copy);
    var copyId = doc.AssetId;
    Check(copyId.HasValue && copyId != sourceId && copyId != Guid.Empty);
    Check(doc.FilePath == copy && !doc.IsDirty && File.ReadAllText(source) == original);
    var output = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(copy));
    Check(output["Parameters"]!["Number"]!.ToObject<int>() == 42 && output["Extra"]!["Note"]!.ToObject<string>() == "keep");
    doc.Save();
    Check(doc.AssetId == copyId);
    Throws(() => doc.SaveAs(source));
    Throws(() => doc.SaveAs(copy));
    Check(doc.AssetId == copyId && doc.FilePath == copy && File.ReadAllText(source) == original);
    doc.Class = "Missing.Type, Missing";
    var failed = Path.Combine(directory, "Failed.json");
    Throws(() => doc.SaveAs(failed));
    Check(!File.Exists(failed) && doc.AssetId == copyId && doc.FilePath == copy && doc.IsDirty);
    var fresh = new EntityAssetDocument(directory) { Class = typeof(CheckEntity).AssemblyQualifiedName! };
    fresh.SaveAs(Path.Combine(directory, "Fresh.json"));
    Check(fresh.AssetId.HasValue && fresh.AssetId != copyId && !fresh.IsDirty);
});
RunScene("Entity asset GUIDs survive moves in maps, prefabs, duplication and Undo while legacy paths remain supported", () =>
{
    var name = "GuidReference-" + Guid.NewGuid().ToString("N");
    var asset = Path.Combine(testRoot, "Entities", name + ".json");
    var movedName = "Moved/" + name;
    var moved = Path.Combine(testRoot, "Entities", movedName + ".json");
    var map = Path.Combine(testRoot, name + ".level");
    var prefab = Content.GetPrefabPath(name);
    var id = Guid.NewGuid();
    File.WriteAllText(asset, JsonConvert.SerializeObject(new EntityData
    {
        AssetId = id, Class = typeof(CheckEntity).AssemblyQualifiedName!
    }));
    try
    {
        var source = (CheckEntity)SceneObjects.Create(PlaceableType.Entity, name);
        source.Number = 42;
        source.Outputs.Add(new OutputData { Event = "Test", TargetName = "Outside", Input = "SetActive", Parameter = "false" });
        var objectId = source.Guid;
        EditorLevelManager.SaveCurrentLevel(map);
        PrefabTools.Save(source, name);
        Check(!EditorLevelManager.IsDirty);
        var saved = EditorLevelManager.ReadLevel(map).Placeables.Single();
        Check(saved.AssetId == id && saved.Guid == objectId && saved.AssetId != saved.Guid && saved.Path == name);
        Check(Content.LoadPrefabData(name)!.Placeables.Single().AssetId == id);
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        File.Move(asset, moved);
        // Reusing the old path must never override a GUID reference.
        File.WriteAllText(asset, JsonConvert.SerializeObject(new EntityData
        {
            AssetId = Guid.NewGuid(), Class = typeof(Entity).AssemblyQualifiedName!
        }));
        EditorLevelManager.OpenLevel(map);
        var restored = Game.Instance.World.GetAllObjects(true).OfType<CheckEntity>().Single();
        Check(restored.Guid == objectId && restored.AssetId == id && restored.Path == movedName && restored.Number == 42);
        Check(restored.Outputs.Single().TargetName == "Outside");
        var copy = (CheckEntity)SceneObjects.Duplicate(restored);
        Check(copy.AssetId == id && copy.Guid != objectId && copy.Number == 42);
        UndoRedo.Undo();
        UndoRedo.Redo();
        Check(Selection.Object is CheckEntity { Number: 42 } recreated && recreated.AssetId == id);
        var instances = Prefab.InstantiateAll(name);
        Check(instances.Single() is CheckEntity { Number: 42 } && ((Entity)instances.Single()).AssetId == id);
        var old = new Placeable { Type = PlaceableType.Entity, Path = movedName, Name = "LegacyReference" };
        Check(LevelManager.CreateObject(Game.Instance.World, old) is CheckEntity);
        Content.UnloadAll();
        Check(Content.LoadEntity(name, id)!.Class == typeof(CheckEntity).AssemblyQualifiedName);
        var guidOnly = new Placeable { Type = PlaceableType.Entity, AssetId = id, Name = "GuidOnly" };
        Check(LevelManager.CreateObject(Game.Instance.World, guidOnly) is CheckEntity);
        EditorLevelManager.SaveCurrentLevel(map);
        Check(EditorLevelManager.ReadLevel(map).Placeables.All(item => item.Type != PlaceableType.Entity ||
            item.AssetId == id && item.Path == movedName));
        Check(!EditorLevelManager.IsDirty);
        File.Delete(moved);
        Throws(() => Content.LoadEntity(name, id)); // No fallback to the unrelated old-path asset.
    }
    finally
    {
        EditorLevelManager.NewLevel();
        if (File.Exists(asset)) File.Delete(asset);
        if (File.Exists(moved)) File.Delete(moved);
        if (File.Exists(prefab)) File.Delete(prefab);
        if (File.Exists(map)) File.Delete(map);
        Content.InvalidateEntity(name);
        Content.InvalidateEntity(movedName);
    }
});

RunScene("Saving legacy entity references assigns a persistent asset GUID without rewriting parameters or object GUIDs", () =>
{
    var name = "LegacyGuid-" + Guid.NewGuid().ToString("N");
    var asset = Path.Combine(testRoot, "Entities", name + ".json");
    var map = Path.Combine(testRoot, name + ".level");
    var prefab = Content.GetPrefabPath(name);
    var text = JsonConvert.SerializeObject(new
    {
        Class = typeof(CheckEntity).AssemblyQualifiedName,
        Parameters = new { Note = "2020-01-01T00:00:00Z", Value = 17 },
        Extra = new { Keep = true }
    });
    File.WriteAllText(asset, text);
    try
    {
        var source = (Entity)SceneObjects.Create(PlaceableType.Entity, name);
        var objectId = source.Guid;
        EditorLevelManager.RefreshDirty();
        Check(File.ReadAllText(asset) == text && source.AssetId == null);
        EditorLevelManager.SaveCurrentLevel(map);
        var json = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(asset));
        var id = json["AssetId"]!.ToObject<Guid>();
        Check(id != Guid.Empty && json["Extra"]!["Keep"]!.ToObject<bool>());
        Check(json["Parameters"]!["Value"]!.ToObject<int>() == 17);
        using (var reader = new Newtonsoft.Json.JsonTextReader(new StringReader(File.ReadAllText(asset)))
            { DateParseHandling = Newtonsoft.Json.DateParseHandling.None })
        {
            var raw = Newtonsoft.Json.Linq.JObject.Load(reader);
            Check(raw["Parameters"]!["Note"]!.Type == Newtonsoft.Json.Linq.JTokenType.String &&
                raw["Parameters"]!["Note"]!.ToObject<string>() == "2020-01-01T00:00:00Z");
        }
        Check(source.AssetId == id);
        Check(EditorLevelManager.ReadLevel(map).Placeables.Single().AssetId == id);
        Check(EditorLevelManager.ReadLevel(map).Placeables.Single().Guid == objectId);
        PrefabTools.Save(source, name);
        Check(Content.LoadPrefabData(name)!.Placeables.Single().AssetId == id);
        EditorLevelManager.SaveCurrentLevel(map);
        Check(Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(asset))["AssetId"]!.ToObject<Guid>() == id);
        var duplicate = Path.Combine(testRoot, "Entities", name + "-duplicate.json");
        File.Copy(asset, duplicate);
        try
        {
            EntityAssetReferences.Refresh();
            Throws(() => Content.LoadEntity(name, id));
            Throws(() => Prefab.InstantiateAll(name));
        }
        finally { File.Delete(duplicate); EntityAssetReferences.Refresh(); }
    }
    finally
    {
        EditorLevelManager.NewLevel();
        if (File.Exists(asset)) File.Delete(asset);
        if (File.Exists(map)) File.Delete(map);
        if (File.Exists(prefab)) File.Delete(prefab);
        Content.InvalidateEntity(name);
    }
});

Run("Fix Asset References updates legacy maps and both prefab formats, backs up exact bytes, and is idempotent", () =>
{
    var root = Path.Combine(testRoot, "RepairRuns", Guid.NewGuid().ToString("N"), "Content");
    foreach (var folder in new[] { "Entities/Logic", "Levels", "Prefabs" }) Directory.CreateDirectory(Path.Combine(root, folder));
    var existingId = Guid.NewGuid();
    var asset = Path.Combine(root, "Entities/Logic/Legacy.json");
    var known = Path.Combine(root, "Entities/Known.json");
    File.WriteAllText(asset, JsonConvert.SerializeObject(new
    {
        Class = typeof(CheckEntity).AssemblyQualifiedName, Parameters = new { Date = "2020-01-01T00:00:00Z" }, Extra = "keep"
    }));
    File.WriteAllText(known, JsonConvert.SerializeObject(new EntityData { AssetId = existingId, Class = typeof(CheckEntity).AssemblyQualifiedName! }));
    var objectId = Guid.NewGuid();
    var placement = new Newtonsoft.Json.Linq.JObject
    {
        ["Type"] = (int)PlaceableType.Entity, ["Name"] = "Lever", ["Path"] = "Logic/Legacy",
        ["Guid"] = objectId, ["Extra"] = "placement",
        ["Outputs"] = new Newtonsoft.Json.Linq.JArray(new Newtonsoft.Json.Linq.JObject { ["TargetName"] = "Door", ["Input"] = "SetActive", ["Parameter"] = "true" })
    };
    var map = Path.Combine(root, "Levels/Test.level");
    var multi = Path.Combine(root, "Prefabs/Multi.json");
    var single = Path.Combine(root, "Prefabs/Single.json");
    File.WriteAllText(map, new Newtonsoft.Json.Linq.JObject { ["Placeables"] = new Newtonsoft.Json.Linq.JArray(placement.DeepClone()), ["Extra"] = 19 }.ToString());
    File.WriteAllText(multi, new Newtonsoft.Json.Linq.JObject
    {
        ["Placeables"] = new Newtonsoft.Json.Linq.JArray(placement.DeepClone(),
            new Newtonsoft.Json.Linq.JObject { ["Type"] = (int)PlaceableType.Entity, ["AssetId"] = existingId, ["Path"] = "Outdated", ["Name"] = "Known" })
    }.ToString());
    File.WriteAllText(single, placement.ToString());
    var originals = Directory.GetFiles(root, "*", SearchOption.AllDirectories).ToDictionary(path => path, File.ReadAllBytes);
    var report = AssetReferenceRepair.Run(root);
    Check(report.Succeeded && report.Errors.Count == 0 && report.BackupDirectory != null);
    Check(report.Unchanged.Contains("Entities/Known.json") && report.Changes.Count == 5);
    var id = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(asset))["AssetId"]!.ToObject<Guid>();
    Check(id != Guid.Empty && id != existingId);
    foreach (var path in new[] { asset, map, multi, single })
        Check(File.ReadAllBytes(Path.Combine(report.BackupDirectory!, Path.GetRelativePath(root, path))).SequenceEqual(originals[Path.GetFullPath(path)]));
    Check(File.ReadAllBytes(known).SequenceEqual(originals[Path.GetFullPath(known)]));
    var savedMap = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(map));
    var savedPlacement = savedMap["Placeables"]![0]!;
    Check(savedPlacement["AssetId"]!.ToObject<Guid>() == id && savedPlacement["Guid"]!.ToObject<Guid>() == objectId);
    Check(savedPlacement["Extra"]!.ToObject<string>() == "placement" && savedMap["Extra"]!.ToObject<int>() == 19);
    Check(Newtonsoft.Json.Linq.JToken.DeepEquals(savedPlacement["Outputs"], placement["Outputs"]));
    Check(Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(multi))["Placeables"]![1]!["Path"]!.ToObject<string>() == "Known");
    Check(Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(single))["AssetId"]!.ToObject<Guid>() == id);
    using (var reader = new Newtonsoft.Json.JsonTextReader(new StringReader(File.ReadAllText(asset))) { DateParseHandling = DateParseHandling.None })
        Check(Newtonsoft.Json.Linq.JObject.Load(reader)["Parameters"]!["Date"]!.Type == Newtonsoft.Json.Linq.JTokenType.String);
    var after = originals.Keys.ToDictionary(path => path, File.ReadAllBytes);
    var again = AssetReferenceRepair.Run(root);
    Check(again.Succeeded && again.Changes.Count == 0 && again.BackupDirectory == null && again.Unchanged.Count == 5);
    Check(after.All(pair => File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value)));
});

Run("Fix Asset References writes nothing on bad JSON, missing targets, invalid or duplicate GUIDs, or a blocked backup directory", () =>
{
    foreach (var problem in new[] { "json", "missing", "invalid-id", "duplicate-id", "backup" })
    {
        var parent = Path.Combine(testRoot, "RepairFailures", Guid.NewGuid().ToString("N"));
        var root = Path.Combine(parent, "Content");
        Directory.CreateDirectory(Path.Combine(root, "Entities"));
        Directory.CreateDirectory(Path.Combine(root, "Levels"));
        var asset = Path.Combine(root, "Entities/Legacy.json");
        File.WriteAllText(asset, JsonConvert.SerializeObject(new EntityData { Class = typeof(CheckEntity).AssemblyQualifiedName! }));
        var id = Guid.NewGuid();
        var known = new Newtonsoft.Json.Linq.JObject { ["Class"] = typeof(CheckEntity).AssemblyQualifiedName, ["AssetId"] = id };
        File.WriteAllText(Path.Combine(root, "Entities/Known.json"), known.ToString());
        if (problem == "json") File.WriteAllText(Path.Combine(root, "Entities/Broken.json"), "{");
        if (problem == "invalid-id")
        {
            known["AssetId"] = "not-a-guid";
            File.WriteAllText(Path.Combine(root, "Entities/Known.json"), known.ToString());
        }
        if (problem == "duplicate-id") File.WriteAllText(Path.Combine(root, "Entities/Copy.json"), known.ToString());
        if (problem == "backup") File.WriteAllText(Path.Combine(parent, "AssetReferenceBackups"), "blocks directory creation");
        File.WriteAllText(Path.Combine(root, "Levels/Test.level"), new Newtonsoft.Json.Linq.JObject
        {
            ["Placeables"] = new Newtonsoft.Json.Linq.JArray(
                new Newtonsoft.Json.Linq.JObject { ["Type"] = (int)PlaceableType.Entity, ["Path"] = "Legacy" },
                new Newtonsoft.Json.Linq.JObject { ["Type"] = (int)PlaceableType.Entity, ["Path"] = problem == "missing" ? "Missing" : "Legacy" })
        }.ToString());
        var before = Directory.GetFiles(root, "*", SearchOption.AllDirectories).ToDictionary(path => path, File.ReadAllBytes);
        var report = AssetReferenceRepair.Run(root);
        Check(!report.Succeeded && report.Errors.Count != 0 && report.Changes.Count == 0);
        Check(before.All(pair => File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value)));
        Check(Directory.GetFiles(root, "*", SearchOption.AllDirectories).Length == before.Count);
        if (problem != "backup") Check(!Directory.Exists(Path.Combine(parent, "AssetReferenceBackups")));
    }
});

Run("Lightmap UVs preserve texture coordinates, isolate brush faces and triangle charts, and reject degenerate meshes", () =>
{
    var data = ProjectShockGL.Rendering.BrushBoxMesh.Build(new Vector3(2, 3, 4), new Vector3(2, 1, -1), 3);
    var mesh = ProjectShockGL.Rendering.LightmapUvMesh.GenerateBrush(new Vector3(2, 3, 4), new Vector3(2, 1, -1), 3);
    Check(mesh.ChartCount == 6 && mesh.Vertices.Span.SequenceEqual(data.Vertices) && mesh.Indices.Span.SequenceEqual(data.Indices));
    var uv = mesh.LightmapUv.ToArray();
    Check(uv.All(point => point.X > 0 && point.Y > 0 && point.X < 1 && point.Y < 1));
    var rectangles = Enumerable.Range(0, 6).Select(index =>
    {
        var corners = uv.Skip(index * 4).Take(4).ToArray();
        return (Min: corners.Aggregate(Vector2.Min), Max: corners.Aggregate(Vector2.Max));
    }).ToArray();
    for (var a = 0; a < rectangles.Length; a++)
        for (var b = a + 1; b < rectangles.Length; b++)
            Check(rectangles[a].Max.X < rectangles[b].Min.X || rectangles[b].Max.X < rectangles[a].Min.X ||
                rectangles[a].Max.Y < rectangles[b].Min.Y || rectangles[b].Max.Y < rectangles[a].Min.Y);
    var general = ProjectShockGL.Rendering.LightmapUvMesh.Generate(data.Vertices, data.Indices);
    Check(general.ChartCount == 12 && general.Vertices.Length == 36 * 8);
    for (var i = 0; i < data.Indices.Length; i++)
        Check(general.Vertices.Span.Slice(i * 8, 8).SequenceEqual(data.Vertices.AsSpan((int)data.Indices[i] * 8, 8)));
    Check(ProjectShockGL.Rendering.LightmapUvMesh.Generate(data.Vertices, data.Indices).LightmapUv.Span.SequenceEqual(general.LightmapUv.Span));
    Throws(() => ProjectShockGL.Rendering.LightmapUvMesh.Generate([], []));
    Throws(() => ProjectShockGL.Rendering.LightmapUvMesh.Generate(data.Vertices, [999, 0, 1]));
    Throws(() => ProjectShockGL.Rendering.LightmapUvMesh.Generate(data.Vertices, [0, 0, 0]));
    Throws(() => ProjectShockGL.Rendering.LightmapUvMesh.Generate(data.Vertices, data.Indices, 8, 4));
});

Run("World lightmap preparation includes hidden static brushes and ignores movable objects without modifying the world", () =>
{
    var world = new World();
    try
    {
        var brush = world.Spawn<BrushBox>();
        brush.Size = new Vector3(2, 3, 4);
        brush.Transform.Position = new Vector3(4, 2, -1);
        brush.Transform.Scale = new Vector3(2, 1, 3);
        brush.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, .6f);
        brush.EditorGroups.Add("LightmapHidden");
        brush.SetFace(BrushFace.PositiveX, new BrushFaceData { SurfaceMode = ProjectShockGL.Rendering.SurfaceMode.Transparent });
        var other = world.Spawn<BrushBox>();
        var movable = world.Spawn<BrushBox>(); movable.Movable = true;
        var entity = world.Spawn<CheckEntity>();
        World.HiddenEditorGroups.Add("LightmapHidden");
        var snapshot = world.PrepareLightmapGeometry(new ProjectShockGL.Rendering.LightmapPreparationOptions { AtlasSize = 128, SurfaceSize = 128 });
        Check(snapshot.Surfaces.Count == 2 && snapshot.PageCount == 2);
        Check(snapshot.Surfaces.Select(surface => surface.Page).Distinct().Count() == 2);
        var prepared = snapshot.Surfaces.Single(surface => surface.Id.ObjectId == brush.Guid);
        Check(prepared.Id.SurfaceIndex == 0 && !prepared.Id.IsDetail && prepared.Mesh.ChartCount == 6);
        Check(!prepared.Materials[0].ReceivesLight && prepared.Materials[1].ReceivesLight);
        var corner = prepared.WorldTriangles()[0].A;
        var local = new Vector3(prepared.Mesh.Vertices.Span[0], prepared.Mesh.Vertices.Span[1], prepared.Mesh.Vertices.Span[2]);
        Check(Vector3.Distance(corner.Position, brush.Transform.TransformPoint(local)) < .0001f);
        Check(MathF.Abs(corner.Normal.Length() - 1) < .0001f);
        brush.Transform.Position += Vector3.One;
        Check(prepared.WorldTriangles()[0].A.Position == corner.Position);
        Check(!snapshot.Surfaces.Any(surface => surface.Id.ObjectId == movable.Guid || surface.Id.ObjectId == entity.Guid));
        Check(world.GetAllObjects(true).Length == 4 && snapshot.DetailGroups().Length == 0);
    }
    finally { World.HiddenEditorGroups.Remove("LightmapHidden"); world.Clear(); }
});

Run("Convex Brush contributes bake UVs, per-face materials and shadows while movable Brush is excluded", () =>
{
    var environment=Environment.Capture();var world=new World();
    try
    {
        Environment.AmbientColor=Color.Black;Environment.SkyLightingEnabled=false;
        var wall=world.Spawn<Brush>();wall.SetData(BrushData.CreateBox(new Vector3(3,.2f,3)));
        wall.Transform.Position=new(0,2,0);
        var data=wall.CaptureData();
        wall.SetData(data with {Faces=data.Faces.Select((f,i)=>i==0?f with {Settings=new BrushFaceData
        {SurfaceMode=ProjectShockGL.Rendering.SurfaceMode.Cutout,AlphaCutoff=.3f,TextureScale=new(2,3),TextureOffset=new(.1f,.2f)}}:f).ToArray()});
        var noDrawData=wall.CaptureData();
        wall.SetData(noDrawData with {Faces=noDrawData.Faces.Select(face=>face with {Settings=face.Settings with {NoDraw=true}}).ToArray()});
        world.HiddenEditorObjects.Add(wall.Guid);
        var moving=world.Spawn<Brush>();moving.Movable=true;moving.Transform.Position=new(10,0,0);
        var light=world.Spawn<Light>();light.Mode=LightMode.Baked;light.Transform.Position=new(0,4,0);light.Radius=10;light.Intensity=2;
        var options=new ProjectShockGL.Rendering.LightmapPreparationOptions {AtlasSize=64,SurfaceSize=32,Padding=1};
        var geometry=world.PrepareLightmapGeometry(options);
        Check(geometry.Surfaces.Count==1 && geometry.Surfaces[0].Id.ObjectId==wall.Guid);
        var surface=geometry.Surfaces[0];
        Check(surface.Materials.Count==6 && surface.Materials[0].SurfaceMode==ProjectShockGL.Rendering.SurfaceMode.Cutout && surface.Materials[0].AlphaCutoff==.3f);
        Check(surface.TriangleMaterials.Count==12 && surface.Mesh.LightmapUv.Length==surface.Mesh.Vertices.Length/8);
        Check(surface.Mesh.LightmapUv.ToArray().All(uv=>uv.X>=0 && uv.Y>=0 && uv.X<=1 && uv.Y<=1));
        var input=ProjectShockGL.Rendering.DirectLightBaker.Capture(world,geometry);
        Check(ProjectShockGL.Rendering.DirectLightBaker.Sample(input,Vector3.Zero,Vector3.UnitY).Length()<.0001f);
        wall.Movable=true;
        var unblocked=ProjectShockGL.Rendering.DirectLightBaker.Capture(world,world.PrepareLightmapGeometry(options));
        Check(ProjectShockGL.Rendering.DirectLightBaker.Sample(unblocked,Vector3.Zero,Vector3.UnitY).X>.1f);
        wall.Movable=false;
        var bake=ProjectShockGL.Rendering.DirectLightBaker.Bake(ProjectShockGL.Rendering.DirectLightBaker.Capture(world,world.PrepareLightmapGeometry(options)));
        Check(bake.Pages.Count>0 && bake.Pages.Any(page=>page.Pixels.ToArray().Any(pixel=>pixel.Length()>.1f)));
    }
    finally {world.Clear();Environment.Apply(environment);}
});
Run("Baked GI bounces surface colour from convex Brush", () =>
{
    var environment=Environment.Capture();var world=new World();
    try
    {
        Environment.AmbientColor=Color.Black;Environment.SkyLightingEnabled=true;Environment.SkyColor=Color.White;Environment.SkyLightingIntensity=1;
        var floor=world.Spawn<Brush>();floor.SetData(BrushData.CreateBox(new Vector3(8,.1f,8)) with {Color=Color.Red});
        floor.Transform.Position=new(0,-.05f,0);
        var ceiling=world.Spawn<BrushBox>();ceiling.Size=new(2,.1f,2);ceiling.Transform.Position=new(0,2.05f,0);
        var input=ProjectShockGL.Rendering.DirectLightBaker.Capture(world,world.PrepareLightmapGeometry(new ProjectShockGL.Rendering.LightmapPreparationOptions {AtlasSize=64,SurfaceSize=16,Padding=1}));
        var result=ProjectShockGL.Rendering.DirectLightBaker.SampleWithIndirect(input,new(0,2,0),-Vector3.UnitY,new ProjectShockGL.Rendering.DirectLightBakeOptions {BounceCount=1,IndirectSamples=512});
        Check(result.X>.05f && result.Y==0 && result.Z==0);
    }
    finally {world.Clear();Environment.Apply(environment);}
});
Run("Baked direct lighting matches Lit attenuation, Spot cones and Directional light, ignores Realtime lights and snapshots state", () =>
{
    var ambient = Environment.AmbientColor;
    var world = new World();
    try
    {
        Environment.AmbientColor = new Color(.1f, .2f, .3f);
        var point = world.Spawn<Light>(); point.Mode = LightMode.Baked;
        point.Transform.Position = new Vector3(0, 5, 0); point.Radius = 10; point.Intensity = 2; point.Color = Color.Red;
        var realtime = world.Spawn<Light>(); realtime.Transform.Position = point.Transform.Position; realtime.Intensity = 1000;
        var inactive = world.Spawn<Light>(); inactive.Mode = LightMode.Baked; inactive.SetActive(false);
        var captured = ProjectShockGL.Rendering.DirectLightBaker.Capture(world);
        Check(captured.Lights.Count == 1);
        var value = ProjectShockGL.Rendering.DirectLightBaker.Sample(captured, Vector3.Zero, Vector3.UnitY);
        Check(Vector3.Distance(value, new Vector3(1.1f, .2f, .3f)) < .0001f);
        point.Intensity = 50;
        Check(ProjectShockGL.Rendering.DirectLightBaker.Sample(captured, Vector3.Zero, Vector3.UnitY) == value);
        point.Mode = LightMode.Realtime;
        var directional = world.Spawn<Light>(); directional.Mode = LightMode.Baked; directional.Type = LightType.Directional;
        directional.Color = Color.Green; directional.Intensity = .4f;
        directional.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2);
        var directionInput = ProjectShockGL.Rendering.DirectLightBaker.Capture(world);
        Check(Vector3.Distance(ProjectShockGL.Rendering.DirectLightBaker.Sample(directionInput, Vector3.Zero, Vector3.UnitY),
            new Vector3(.1f, .6f, .3f)) < .0001f);
        directional.Mode = LightMode.Realtime;
        var spot = world.Spawn<Light>(); spot.Mode = LightMode.Baked; spot.Type = LightType.Spot;
        spot.Transform.Position = new Vector3(0, 0, 5); spot.Radius = 10; spot.Intensity = 2; spot.Color = Color.Red;
        spot.InnerAngle = 20; spot.OuterAngle = 40;
        var spotInput = ProjectShockGL.Rendering.DirectLightBaker.Capture(world);
        Check(Vector3.Distance(ProjectShockGL.Rendering.DirectLightBaker.Sample(spotInput, Vector3.Zero, Vector3.UnitZ),
            new Vector3(1.1f, .2f, .3f)) < .0001f);
        Check(Vector3.Distance(ProjectShockGL.Rendering.DirectLightBaker.Sample(spotInput, new Vector3(5, 0, 0), Vector3.Normalize(new Vector3(-5, 0, 5))),
            new Vector3(.1f, .2f, .3f)) < .0001f);
        spot.Mode = LightMode.Realtime;
        for (var i = 0; i < 20; i++)
        {
            var light = world.Spawn<Light>(); light.Mode = LightMode.Baked; light.Transform.Position = new Vector3(0, 5, 0);
        }
        Check(ProjectShockGL.Rendering.DirectLightBaker.Capture(world).Lights.Count == 20);
        world.Clear();
        Check(ProjectShockGL.Rendering.DirectLightBaker.Sample(captured, Vector3.Zero, Vector3.UnitY) == value);
    }
    finally { world.Clear(); Environment.AmbientColor = ambient; }
});

Run("Baked shadows use static triangles, preserve Ambient, stop at Point lights and retain the captured geometry", () =>
{
    var ambient = Environment.AmbientColor;
    var world = new World();
    try
    {
        Environment.AmbientColor = new Color(.05f, .05f, .05f);
        var wall = world.Spawn<BrushBox>(); wall.Size = new Vector3(4, .2f, 4); wall.Transform.Position = new Vector3(0, 2, 0);
        var point = world.Spawn<Light>(); point.Mode = LightMode.Baked; point.Transform.Position = new Vector3(0, 5, 0);
        point.Intensity = 2; point.Radius = 10;
        var geometry = world.PrepareLightmapGeometry(new ProjectShockGL.Rendering.LightmapPreparationOptions { AtlasSize = 64, SurfaceSize = 32, Padding = 1 });
        var captured = ProjectShockGL.Rendering.DirectLightBaker.Capture(world, geometry);
        Check(Vector3.Distance(ProjectShockGL.Rendering.DirectLightBaker.Sample(captured, Vector3.Zero, Vector3.UnitY), new Vector3(.05f)) < .0001f);
        Check(ProjectShockGL.Rendering.DirectLightBaker.Sample(captured, new Vector3(6, 0, 0), Vector3.UnitY).X > .05f);
        wall.Transform.Position = new Vector3(0, 7, 0);
        var after = ProjectShockGL.Rendering.DirectLightBaker.Capture(world,
            world.PrepareLightmapGeometry(new ProjectShockGL.Rendering.LightmapPreparationOptions { AtlasSize = 64, SurfaceSize = 32, Padding = 1 }));
        Check(MathF.Abs(ProjectShockGL.Rendering.DirectLightBaker.Sample(after, Vector3.Zero, Vector3.UnitY).X - 1.05f) < .0001f);
        Check(MathF.Abs(ProjectShockGL.Rendering.DirectLightBaker.Sample(captured, Vector3.Zero, Vector3.UnitY).X - .05f) < .0001f);
        wall.SurfaceMode = ProjectShockGL.Rendering.SurfaceMode.Transparent;
        wall.Transform.Position = new Vector3(0, 2, 0);
        var transparent = ProjectShockGL.Rendering.DirectLightBaker.Capture(world,
            world.PrepareLightmapGeometry(new ProjectShockGL.Rendering.LightmapPreparationOptions { AtlasSize = 64, SurfaceSize = 32, Padding = 1 }));
        Check(MathF.Abs(ProjectShockGL.Rendering.DirectLightBaker.Sample(transparent, Vector3.Zero, Vector3.UnitY).X - 1.05f) < .0001f);
    }
    finally { world.Clear(); Environment.AmbientColor = ambient; }
});

Run("Direct baker rasterizes HDR atlas texels with real shadows, supports cancellation and produces repeatable results", () =>
{
    var ambient = Environment.AmbientColor;
    var world = new World();
    try
    {
        Environment.AmbientColor = new Color(.05f, .05f, .05f);
        var floor = world.Spawn<BrushBox>(); floor.Size = new Vector3(8, .2f, 8); floor.Transform.Position = new Vector3(0, -.1f, 0);
        var blocker = world.Spawn<BrushBox>(); blocker.Size = new Vector3(2, .2f, 2); blocker.Transform.Position = new Vector3(0, 2, 0);
        var point = world.Spawn<Light>(); point.Mode = LightMode.Baked; point.Transform.Position = new Vector3(0, 4, 0);
        point.Intensity = 4; point.Radius = 10;
        var geometry = world.PrepareLightmapGeometry(new ProjectShockGL.Rendering.LightmapPreparationOptions { AtlasSize = 128, SurfaceSize = 64, Padding = 1 });
        var input = ProjectShockGL.Rendering.DirectLightBaker.Capture(world, geometry);
        var result = ProjectShockGL.Rendering.DirectLightBaker.Bake(input);
        Check(result.Pages.Count == 1 && result.ShadowRays > 0 && result.TriangleTests > 0);
        Check(result.Pages[0].Coverage.Span.Contains((byte)1));
        Check(result.Pages[0].Pixels.ToArray().Any(value => value.X > 1)); // Linear HDR, no albedo or clamping.
        var shadowed = 0; var lit = 0;
        foreach (var triangle in geometry.WorldTriangles().Where(triangle => triangle.Surface.ObjectId == floor.Guid && triangle.A.Normal.Y > .99f))
        {
            var a = triangle.A.LightmapUV * 128;
            var b = triangle.B.LightmapUV * 128;
            var c = triangle.C.LightmapUV * 128;
            static float Cross(Vector2 u, Vector2 v) => u.X * v.Y - u.Y * v.X;
            var area = Cross(b - a, c - a);
            for (var y = 0; y < 128; y++) for (var x = 0; x < 128; x++)
            {
                var p = new Vector2(x + .5f, y + .5f);
                var wb = Cross(p - a, c - a) / area;
                var wc = Cross(b - a, p - a) / area;
                var wa = 1 - wb - wc;
                if (wa <= .0001f || wb <= .0001f || wc <= .0001f) continue;
                var position = triangle.A.Position * wa + triangle.B.Position * wb + triangle.C.Position * wc;
                var value = result.Pages[triangle.Page].Pixels.Span[y * 128 + x].X;
                if (MathF.Abs(position.X) < 1.5f && MathF.Abs(position.Z) < 1.5f) { Check(MathF.Abs(value - .05f) < .0001f); shadowed++; }
                if (MathF.Abs(position.X) > 3 || MathF.Abs(position.Z) > 3) { Check(value > .05f); lit++; }
            }
        }
        Check(shadowed > 0 && lit > 0);
        var again = ProjectShockGL.Rendering.DirectLightBaker.Bake(input);
        Check(result.Pages[0].Pixels.Span.SequenceEqual(again.Pages[0].Pixels.Span));
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        Throws(() => ProjectShockGL.Rendering.DirectLightBaker.Bake(input, cancellationToken: cancel.Token));
        using var midCancel = new CancellationTokenSource();
        Throws(() => ProjectShockGL.Rendering.DirectLightBaker.Bake(input, cancellationToken: midCancel.Token,
            progress: new LightmapCheckProgress(_ => midCancel.Cancel())));
        Check(result.Pages[0].Pixels.Span.SequenceEqual(again.Pages[0].Pixels.Span));
    }
    finally { world.Clear(); Environment.AmbientColor = ambient; }
});

Run("Lightmap BVH agrees with individual-triangle visibility and prunes distant geometry", () =>
{
    var world = new World();
    try
    {
        for (var i = 0; i < 16; i++)
        {
            var brush = world.Spawn<BrushBox>();
            brush.Transform.Position = new Vector3((i % 4) * 4, 2, (i / 4) * 4);
        }
        var geometry = world.PrepareLightmapGeometry(new ProjectShockGL.Rendering.LightmapPreparationOptions { AtlasSize = 128, SurfaceSize = 32, Padding = 1 });
        var triangles = geometry.WorldTriangles();
        var alpha = new ProjectShockGL.Rendering.LightmapAlpha?[triangles.Length];
        var tree = new ProjectShockGL.Rendering.LightmapOcclusion(triangles, alpha);
        var random = new System.Random(31);
        for (var i = 0; i < 80; i++)
        {
            var origin = new Vector3((float)random.NextDouble() * 18 - 3, 0, (float)random.NextDouble() * 18 - 3);
            var direction = i % 2 == 0 ? Vector3.UnitY : Vector3.Normalize(new Vector3(6, 10, 6) - origin);
            var distance = i % 3 == 0 ? float.PositiveInfinity : 20;
            var expected = triangles.Any(triangle => new ProjectShockGL.Rendering.LightmapOcclusion([triangle], [null])
                .Blocked(origin, direction, distance, -1, .00001f));
            Check(tree.Blocked(origin, direction, distance, -1, .00001f) == expected);
        }
        Check(tree.TriangleTests < triangles.Length * 80 / 2);
    }
    finally { world.Clear(); }
});

Run("Lightmap packages preserve HDR pixels, UV templates, identities and map references without replacing earlier bakes", () =>
{
    var world = new World();
    var ambient = Environment.AmbientColor;
    string? first = null; string? second = null;
    var map = Path.Combine(testRoot, "BakedReference.level");
    try
    {
        Environment.AmbientColor = new Color(2, .3f, .1f);
        var brush = world.Spawn<BrushBox>();
        var geometry = world.PrepareLightmapGeometry(new ProjectShockGL.Rendering.LightmapPreparationOptions { AtlasSize = 64, SurfaceSize = 32, Padding = 1 });
        var result = ProjectShockGL.Rendering.DirectLightBaker.Bake(ProjectShockGL.Rendering.DirectLightBaker.Capture(world, geometry));
        first = Content.SaveLightmap("Checks/Room", result);
        second = Content.SaveLightmap("Checks/Room", result);
        Check(first != second);
        var stored = ProjectShockGL.Rendering.LightmapStorage.Read(first);
        Check(stored.Size == 64 && stored.Pages.Length == 1 && stored.Surfaces.Single().Id.ObjectId == brush.Guid);
        Check(stored.Templates.Single().LightmapUv.Span.SequenceEqual(geometry.Surfaces.Single().Mesh.LightmapUv.Span));
        var pixels = result.Pages[0].Pixels.Span;
        var coverage = result.Pages[0].Coverage.Span;
        for (var i = 0; i < pixels.Length; i++)
            if (coverage[i] == 1) Check(stored.Pages[0][i] == pixels[i] && stored.Pages[0][i].X == 2);
        var level = new Level { Lightmap = first, Placeables = EditorLevelManager.CaptureLevel([brush]).Placeables };
        EditorLevelManager.SaveLevel(level,map);
        Check(EditorLevelManager.ReadLevel(map).Lightmap == first);
        Check(JsonConvert.DeserializeObject<Level>("{}")!.Lightmap == null);
        Throws(() => Content.SaveLightmap("../Outside", result));
        var path = ProjectShockGL.Rendering.LightmapStorage.GetPath(first);
        var before = File.ReadAllBytes(path);
        var broken = ProjectShockGL.Rendering.LightmapStorage.GetPath(first + "-broken");
        File.WriteAllBytes(broken, before.Take(20).ToArray());
        try { Throws(() => ProjectShockGL.Rendering.LightmapStorage.Read(first + "-broken")); }
        finally { File.Delete(broken); }
        Check(File.ReadAllBytes(path).SequenceEqual(before));
        var oldWorld = Game.Instance.World.GetAllObjects(true);
        Throws(() => LevelManager.Load(new Level { Lightmap = "Checks/Missing" }));
        Check(Game.Instance.World.GetAllObjects(true).SequenceEqual(oldWorld));
    }
    finally
    {
        world.Clear(); Environment.AmbientColor = ambient;
        foreach (var asset in new[] { first, second }.OfType<string>())
        {
            var path = ProjectShockGL.Rendering.LightmapStorage.GetPath(asset);
            if (File.Exists(path)) File.Delete(path);
        }
        if (File.Exists(map)) File.Delete(map);
    }
});

Run("Sky lighting bakes with zero bounces, respects occlusion and captures immutable settings", () =>
{
    var before = Environment.Capture();
    var world = new World();
    try
    {
        Environment.AmbientColor = Color.Black;
        Environment.SkyColorEnabled = false; // Lighting does not depend on the background toggle.
        Environment.SkyLightingEnabled = true;
        Environment.SkyColor = new Color(.2f, .4f, .6f);
        Environment.SkyLightingIntensity = 2f;
        ProjectShockGL.Rendering.DirectLightBakeInput Capture() => ProjectShockGL.Rendering.DirectLightBaker.Capture(world,
            world.PrepareLightmapGeometry(new ProjectShockGL.Rendering.LightmapPreparationOptions
            { AtlasSize = 64, SurfaceSize = 16, Padding = 1 }));
        var empty = Capture();
        var expected = new Vector3(.4f, .8f, 1.2f);
        Check(empty.Lights.Count == 0 && empty.SkyLighting == expected);
        Check(Vector3.Distance(ProjectShockGL.Rendering.DirectLightBaker.Sample(empty, Vector3.Zero, Vector3.UnitY), expected) < .0001f);
        Check(ProjectShockGL.Rendering.DirectLightBaker.Sample(empty, Vector3.Zero, -Vector3.UnitY) == Vector3.Zero);
        var side = ProjectShockGL.Rendering.DirectLightBaker.Sample(empty, Vector3.Zero, Vector3.UnitX);
        Check(side.X > .1f && side.X < .3f);
        var zero = ProjectShockGL.Rendering.DirectLightBaker.SampleWithIndirect(empty, Vector3.Zero, Vector3.UnitY,
            new ProjectShockGL.Rendering.DirectLightBakeOptions { BounceCount = 0, IndirectSamples = 64 });
        Check(Vector3.Distance(zero, expected) < .0001f);
        var noDouble = ProjectShockGL.Rendering.DirectLightBaker.SampleWithIndirect(empty, Vector3.Zero, Vector3.UnitY,
            new ProjectShockGL.Rendering.DirectLightBakeOptions { BounceCount = 2, IndirectSamples = 64 });
        Check(noDouble == zero);
        Environment.SkyLightingEnabled = false;
        Check(Capture().SkyLighting == Vector3.Zero);
        Check(empty.SkyLighting == expected);
        Environment.SkyLightingEnabled = true;
        Environment.SkyLightingIntensity = 0f;
        Check(Capture().SkyLighting == Vector3.Zero);
        Environment.SkyLightingIntensity = 2f;
        var roof = world.Spawn<BrushBox>();
        roof.Size = new Vector3(100, .1f, 100);
        roof.Transform.Position = new Vector3(0, 2, 0);
        roof.Lit = false;
        Check(ProjectShockGL.Rendering.DirectLightBaker.Sample(Capture(), Vector3.Zero, Vector3.UnitY) == Vector3.Zero);
        roof.SurfaceMode = ProjectShockGL.Rendering.SurfaceMode.Transparent;
        Check(Vector3.Distance(ProjectShockGL.Rendering.DirectLightBaker.Sample(Capture(), Vector3.Zero, Vector3.UnitY), expected) < .0001f);
        roof.Destroy();
        var floor = world.Spawn<BrushBox>();
        floor.Size = new Vector3(4, .1f, 4);
        floor.Transform.Position = new Vector3(0, -.05f, 0);
        var input = Capture();
        var options = new ProjectShockGL.Rendering.DirectLightBakeOptions { BounceCount = 0, IndirectSamples = 0 };
        var baked = ProjectShockGL.Rendering.DirectLightBaker.Bake(input, options);
        var again = ProjectShockGL.Rendering.DirectLightBaker.Bake(input, options);
        Check(baked.ShadowRays > 0 && baked.IndirectRays == 0);
        Check(baked.Pages[0].Pixels.Span.SequenceEqual(again.Pages[0].Pixels.Span));
        Check(baked.Pages.Any(page => page.Pixels.ToArray().Any(pixel => pixel.Z > 1f)));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Throws(() => ProjectShockGL.Rendering.DirectLightBaker.Bake(input, options, cancellation.Token));
    }
    finally { world.Clear(); Environment.Apply(before); }
});

Run("Sky GI transfers reflected surface colors without Baked lights", () =>
{
    var before = Environment.Capture();
    var world = new World();
    try
    {
        Environment.AmbientColor = Color.Black;
        Environment.SkyLightingEnabled = true;
        Environment.SkyColor = Color.White;
        Environment.SkyLightingIntensity = 1f;
        var floor = world.Spawn<BrushBox>();
        floor.Size = new Vector3(8, .1f, 8);
        floor.Transform.Position = new Vector3(0, -.05f, 0);
        floor.Color = Color.Red;
        var ceiling = world.Spawn<BrushBox>();
        ceiling.Size = new Vector3(2, .1f, 2);
        ceiling.Transform.Position = new Vector3(0, 2.05f, 0);
        var point = new Vector3(0, 2, 0);
        ProjectShockGL.Rendering.DirectLightBakeInput Capture() => ProjectShockGL.Rendering.DirectLightBaker.Capture(world,
            world.PrepareLightmapGeometry(new ProjectShockGL.Rendering.LightmapPreparationOptions
            { AtlasSize = 64, SurfaceSize = 16, Padding = 1 }));
        var input = Capture();
        var options = new ProjectShockGL.Rendering.DirectLightBakeOptions { BounceCount = 1, IndirectSamples = 512 };
        Check(ProjectShockGL.Rendering.DirectLightBaker.Sample(input, point, -Vector3.UnitY) == Vector3.Zero);
        var red = ProjectShockGL.Rendering.DirectLightBaker.SampleWithIndirect(input, point, -Vector3.UnitY, options);
        Check(red.X > .05f && red.Y == 0f && red.Z == 0f);
        Check(ProjectShockGL.Rendering.DirectLightBaker.SampleWithIndirect(input, point, -Vector3.UnitY, options) == red);
        floor.Color = Color.Blue;
        var blue = ProjectShockGL.Rendering.DirectLightBaker.SampleWithIndirect(Capture(), point, -Vector3.UnitY, options);
        Check(blue.Z > .05f && blue.X == 0f && blue.Y == 0f);
        floor.Color = Color.Black;
        Check(ProjectShockGL.Rendering.DirectLightBaker.SampleWithIndirect(Capture(), point, -Vector3.UnitY, options) == Vector3.Zero);
        floor.Color = Color.Red;
        var roof = world.Spawn<BrushBox>();
        roof.Lit = false;
        roof.Size = new Vector3(100, .1f, 100);
        roof.Transform.Position = new Vector3(0, 3, 0);
        // Close the sides too: a finite roof alone still admits sky near the horizon.
        foreach (var side in new[] { -1f, 1f })
        {
            var wallX = world.Spawn<BrushBox>();
            wallX.Size = new Vector3(.1f, 3f, 8.2f);
            wallX.Transform.Position = new Vector3(side * 4f, 1.5f, 0);
            wallX.Lit = false;
            var wallZ = world.Spawn<BrushBox>();
            wallZ.Size = new Vector3(8.2f, 3f, .1f);
            wallZ.Transform.Position = new Vector3(0, 1.5f, side * 4f);
            wallZ.Lit = false;
        }
        Check(ProjectShockGL.Rendering.DirectLightBaker.SampleWithIndirect(Capture(), point, -Vector3.UnitY, options) == Vector3.Zero);
    }
    finally { world.Clear(); Environment.Apply(before); }
});

RunScene("Sky lighting settings roundtrip, validate and invalidate bake signatures", () =>
{
    var before = Environment.Capture();
    var path = Path.Combine(testRoot, "SkyLighting.level");
    try
    {
        Environment.SkyLightingEnabled = true;
        Environment.SkyLightingIntensity = 1.75f;
        Environment.SkyColor = new Color(.2f, .3f, .4f);
        EditorLevelManager.SaveCurrentLevel(path);
        Environment.Reset();
        EditorLevelManager.OpenLevel(path);
        Check(Environment.SkyLightingEnabled && Environment.SkyLightingIntensity == 1.75f);
        Check(Environment.SkyColor.Equals(new Color(.2f, .3f, .4f)));
        var captureEnvironment = typeof(EnvironmentWindow).GetMethod("Capture",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var applyEnvironment = typeof(EnvironmentWindow).GetMethod("Apply",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var undoState = (string)captureEnvironment.Invoke(null, null)!;
        Environment.SkyLightingEnabled = false;
        Environment.SkyLightingIntensity = .5f;
        var redoState = (string)captureEnvironment.Invoke(null, null)!;
        UndoRedo.Clear();
        UndoRedo.RecordEdit(new object(), "SkyLighting", undoState, redoState,
            state => applyEnvironment.Invoke(null, new object[] { state }), false);
        UndoRedo.Undo();
        Check(Environment.SkyLightingEnabled && Environment.SkyLightingIntensity == 1.75f);
        UndoRedo.Redo();
        Check(!Environment.SkyLightingEnabled && Environment.SkyLightingIntensity == .5f);
        applyEnvironment.Invoke(null, new object[] { undoState });
        UndoRedo.Clear();
        var method = typeof(LightmapBakeWindow).GetMethod("Signature",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        string Signature() => (string)method.Invoke(null, null)!;
        var initial = Signature();
        Environment.SkyLightingIntensity = 2f;
        Check(Signature() != initial);
        Environment.SkyLightingIntensity = 1.75f;
        Check(Signature() == initial);
        Environment.SkyColor = Color.White;
        Check(Signature() != initial);
        Environment.SkyColor = new Color(.2f, .3f, .4f);
        Environment.SkyLightingEnabled = false;
        Check(Signature() != initial);
        var legacy = JsonConvert.DeserializeObject<EnvironmentData>("{}", JsonHelper.GetSettings())!;
        Check(!legacy.SkyLightingEnabled && legacy.SkyLightingIntensity == 1f);
        Environment.Apply(legacy);
        Check(!Environment.SkyLightingEnabled);
        foreach (var invalid in new[] { -1f, float.NaN, float.PositiveInfinity })
        {
            Throws(() => new EnvironmentData { SkyLightingIntensity = invalid }.Validate());
            Throws(() => Environment.SkyLightingIntensity = invalid);
        }
        Throws(() => new EnvironmentData { SkyLightingEnabled = true, SkyColor = new Color(-1, 0, 0) }.Validate());
        Throws(() => new EnvironmentData { SkyLightingEnabled = true, SkyLightingIntensity = float.MaxValue,
            SkyColor = new Color(2, 0, 0) }.Validate());
    }
    finally { Environment.Apply(before); if (File.Exists(path)) File.Delete(path); }
});

Run("One-bounce GI transfers surface tint into a directly unlit ceiling, stops at occluders and never reflects Ambient", () =>
{
    var world = new World();
    var ambient = Environment.AmbientColor;
    try
    {
        Environment.AmbientColor = Color.Black;
        var floor = world.Spawn<BrushBox>();
        floor.Size = new Vector3(8,.1f,8); floor.Transform.Position = new Vector3(0,-.05f,0); floor.Color = Color.Red;
        var ceiling = world.Spawn<BrushBox>();
        ceiling.Size = new Vector3(8,.1f,8); ceiling.Transform.Position = new Vector3(0,2.05f,0);
        var lamp = world.Spawn<Light>(); lamp.Mode = LightMode.Baked; lamp.Type = LightType.Spot;
        lamp.Transform.Position = new Vector3(0,1.5f,0);
        lamp.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX,-MathF.PI/2);
        lamp.InnerAngle = 90; lamp.OuterAngle = 120; lamp.Radius = 10; lamp.Intensity = 2;
        ProjectShockGL.Rendering.DirectLightBakeInput Capture() => ProjectShockGL.Rendering.DirectLightBaker.Capture(world,
            world.PrepareLightmapGeometry(new ProjectShockGL.Rendering.LightmapPreparationOptions {AtlasSize=64,SurfaceSize=32,Padding=1}));
        var input = Capture();
        var options = new ProjectShockGL.Rendering.DirectLightBakeOptions {IndirectSamples=128};
        var p = new Vector3(0,2,0);
        Check(ProjectShockGL.Rendering.DirectLightBaker.Sample(input,p,-Vector3.UnitY).Length()<.0001f);
        var red = ProjectShockGL.Rendering.DirectLightBaker.SampleWithIndirect(input,p,-Vector3.UnitY,options);
        Check(red.X>.1f && red.Y<.0001f && red.Z<.0001f);
        Check(new ProjectShockGL.Rendering.LightmapBakeSettings().BounceCount == 1);
        Check(JsonConvert.DeserializeObject<ProjectShockGL.Rendering.LightmapBakeSettings>("{}")!.BounceCount == 1);
        Check(new ProjectShockGL.Rendering.LightmapBakeSettings { BounceCount = 0 }.CreateBakeOptions().IndirectSamples == 0);
        var zero = ProjectShockGL.Rendering.DirectLightBaker.SampleWithIndirect(input,p,-Vector3.UnitY,
            new ProjectShockGL.Rendering.DirectLightBakeOptions { IndirectSamples=128, BounceCount=0 });
        Check(zero == ProjectShockGL.Rendering.DirectLightBaker.Sample(input,p,-Vector3.UnitY));
        var explicitOne = ProjectShockGL.Rendering.DirectLightBaker.SampleWithIndirect(input,p,-Vector3.UnitY,
            new ProjectShockGL.Rendering.DirectLightBakeOptions { IndirectSamples=128, BounceCount=1 });
        Check(explicitOne == red);
        var floorPoint = new Vector3(0,0,0);
        var one = ProjectShockGL.Rendering.DirectLightBaker.SampleWithIndirect(input,floorPoint,Vector3.UnitY,
            new ProjectShockGL.Rendering.DirectLightBakeOptions { IndirectSamples=128, BounceCount=1 });
        var two = ProjectShockGL.Rendering.DirectLightBaker.SampleWithIndirect(input,floorPoint,Vector3.UnitY,
            new ProjectShockGL.Rendering.DirectLightBakeOptions { IndirectSamples=128, BounceCount=2 });
        var three = ProjectShockGL.Rendering.DirectLightBaker.SampleWithIndirect(input,floorPoint,Vector3.UnitY,
            new ProjectShockGL.Rendering.DirectLightBakeOptions { IndirectSamples=128, BounceCount=3 });
        Check(two.X > one.X + .01f && three.X >= two.X);
        Check(ProjectShockGL.Rendering.DirectLightBaker.SampleWithIndirect(input,floorPoint,Vector3.UnitY,
            new ProjectShockGL.Rendering.DirectLightBakeOptions { IndirectSamples=128, BounceCount=2 }) == two);
        Throws(() => new ProjectShockGL.Rendering.LightmapBakeSettings { BounceCount=-1 }.Validate());
        Throws(() => new ProjectShockGL.Rendering.LightmapBakeSettings { BounceCount=33 }.Validate());
        var bounceSettings = JsonConvert.DeserializeObject<ProjectShockGL.Rendering.LightmapBakeSettings>(
            JsonConvert.SerializeObject(new ProjectShockGL.Rendering.LightmapBakeSettings { BounceCount=2 }))!;
        Check(bounceSettings.CreateBakeOptions().BounceCount==2);
        floor.Color = Color.Blue;
        var blue = ProjectShockGL.Rendering.DirectLightBaker.SampleWithIndirect(Capture(),p,-Vector3.UnitY,options);
        Check(blue.Z>.1f && blue.X<.0001f && blue.Y<.0001f);
        Check(ProjectShockGL.Rendering.DirectLightBaker.SampleWithIndirect(input,p,-Vector3.UnitY,options)==red);
        floor.Color=Color.Black;
        Check(ProjectShockGL.Rendering.DirectLightBaker.SampleWithIndirect(Capture(),p,-Vector3.UnitY,options).Length()<.0001f);
        floor.Color=Color.Red; floor.Lit=false;
        Check(ProjectShockGL.Rendering.DirectLightBaker.SampleWithIndirect(Capture(),p,-Vector3.UnitY,options).Length()<.0001f);
        floor.Lit=true;
        var blocker=world.Spawn<BrushBox>();
        blocker.Size=new Vector3(8,.1f,8);blocker.Transform.Position=new Vector3(0,1,0);blocker.Lit=false;
        Check(ProjectShockGL.Rendering.DirectLightBaker.SampleWithIndirect(Capture(),p,-Vector3.UnitY,options).Length()<.0001f);
        world.Destroy(blocker);
        lamp.Mode=LightMode.Realtime;
        Environment.AmbientColor=new Color(.4f,.4f,.4f);
        var noBaked=Capture();
        Check(Vector3.Distance(ProjectShockGL.Rendering.DirectLightBaker.SampleWithIndirect(noBaked,p,-Vector3.UnitY,options),
            new Vector3(.4f))<.0001f);
    }
    finally {world.Clear();Environment.AmbientColor=ambient;}
});

Run("GI bakes are deterministic, persist in existing HDR packages and can be disabled independently of direct light", () =>
{
    var world=new World();
    var ambient=Environment.AmbientColor;
    string? asset=null;
    try
    {
        Environment.AmbientColor=Color.Black;
        var floor=world.Spawn<BrushBox>();floor.Size=new Vector3(8,.1f,8);
        floor.Transform.Position=new Vector3(0,-.05f,0);floor.Color=Color.Red;
        var ceiling=world.Spawn<BrushBox>();ceiling.Size=new Vector3(8,.1f,8);
        ceiling.Transform.Position=new Vector3(0,2.05f,0);
        var lamp=world.Spawn<Light>();lamp.Mode=LightMode.Baked;lamp.Type=LightType.Spot;
        lamp.Transform.Position=new Vector3(0,1.5f,0);lamp.Transform.Rotation=Quaternion.CreateFromAxisAngle(Vector3.UnitX,-MathF.PI/2);
        lamp.InnerAngle=90;lamp.OuterAngle=120;lamp.Radius=10;lamp.Intensity=2;
        var input=ProjectShockGL.Rendering.DirectLightBaker.Capture(world,world.PrepareLightmapGeometry(
            new ProjectShockGL.Rendering.LightmapPreparationOptions {AtlasSize=64,SurfaceSize=32,Padding=1}));
        var options=new ProjectShockGL.Rendering.DirectLightBakeOptions {IndirectSamples=32};
        var direct=ProjectShockGL.Rendering.DirectLightBaker.Bake(input);
        var result=ProjectShockGL.Rendering.DirectLightBaker.Bake(input,options);
        var again=ProjectShockGL.Rendering.DirectLightBaker.Bake(input,options);
        Check(result.IndirectRays>0 && direct.IndirectRays==0);
        var unfiltered=ProjectShockGL.Rendering.DirectLightBaker.Bake(input,
            new ProjectShockGL.Rendering.DirectLightBakeOptions {IndirectSamples=32,IndirectFilterRadius=0});
        Check(unfiltered.IndirectRays==result.IndirectRays);
        Check(result.Pages[0].Coverage.Span.SequenceEqual(unfiltered.Pages[0].Coverage.Span));
        for(var i=0;i<result.Pages[0].Pixels.Length;i++)
        {
            // A red bounce may change only red. Filtering must not smear white direct lighting into GI.
            Check(result.Pages[0].Pixels.Span[i].Y==direct.Pages[0].Pixels.Span[i].Y);
            Check(result.Pages[0].Pixels.Span[i].Z==direct.Pages[0].Pixels.Span[i].Z);
        }
        Check(result.Pages[0].Pixels.Span.SequenceEqual(again.Pages[0].Pixels.Span));
        Check(!result.Pages[0].Pixels.Span.SequenceEqual(direct.Pages[0].Pixels.Span));
        var disabled=ProjectShockGL.Rendering.DirectLightBaker.Bake(input,new ProjectShockGL.Rendering.DirectLightBakeOptions
            {IndirectSamples=32,IndirectStrength=0});
        Check(disabled.IndirectRays==0 && disabled.Pages[0].Pixels.Span.SequenceEqual(direct.Pages[0].Pixels.Span));
        asset=Content.SaveLightmap("Checks/Indirect",result);
        var stored=ProjectShockGL.Rendering.LightmapStorage.Read(asset);
        for(var i=0;i<result.Pages[0].Pixels.Length;i++)
            if(result.Pages[0].Coverage.Span[i]!=0)Check(stored.Pages[0][i]==result.Pages[0].Pixels.Span[i]);
        Throws(()=>ProjectShockGL.Rendering.DirectLightBaker.Bake(input,new ProjectShockGL.Rendering.DirectLightBakeOptions {IndirectSamples=-1}));
        Throws(()=>ProjectShockGL.Rendering.DirectLightBaker.Bake(input,new ProjectShockGL.Rendering.DirectLightBakeOptions {IndirectSamples=5000}));
        Throws(()=>ProjectShockGL.Rendering.DirectLightBaker.Bake(input,new ProjectShockGL.Rendering.DirectLightBakeOptions {IndirectStrength=float.NaN}));
        Throws(()=>ProjectShockGL.Rendering.DirectLightBaker.Bake(input,new ProjectShockGL.Rendering.DirectLightBakeOptions {IndirectFilterRadius=3}));
        using var cancellation=new CancellationTokenSource();
        Throws(()=>ProjectShockGL.Rendering.DirectLightBaker.Bake(input,options,cancellation.Token,
            new LightmapCheckProgress(_=>cancellation.Cancel())));
        Check(result.Pages[0].Pixels.Span.SequenceEqual(again.Pages[0].Pixels.Span));
    }
    finally
    {
        world.Clear();Environment.AmbientColor=ambient;
        if(asset!=null)File.Delete(ProjectShockGL.Rendering.LightmapStorage.GetPath(asset));
    }
});

RunScene("Lighting bake settings roundtrip in maps and old maps get safe defaults", () =>
{
    var world=Game.Instance.World;
    world.Spawn<BrushBox>();
    var settings=new ProjectShockGL.Rendering.LightmapBakeSettings
    {
        AtlasSize=256,SurfaceSize=64,Padding=3,SamplesPerTexel=4,RayBias=.002f,
        IndirectEnabled=false,IndirectSamples=32,IndirectStrength=.5f,IndirectFilterRadius=2
    };
    world.LightmapSettings=settings;
    var path=Path.Combine(testRoot,"BakeSettings.level");
    try
    {
        EditorLevelManager.SaveCurrentLevel(path);
        Check(EditorLevelManager.ReadLevel(path).LightmapSettings==settings);
        world.LightmapSettings=new();
        EditorLevelManager.OpenLevel(path);
        Check(world.LightmapSettings==settings && world.LightmapSettings.CreateBakeOptions().IndirectSamples==0);
        var before=world.GetAllObjects(true);
        Throws(()=>LevelManager.Load(new Level {LightmapSettings=new ProjectShockGL.Rendering.LightmapBakeSettings {AtlasSize=16,SurfaceSize=128}}));
        Check(world.GetAllObjects(true).SequenceEqual(before));
        LevelManager.Load(JsonConvert.DeserializeObject<Level>("{}")!);
        Check(world.LightmapSettings==new ProjectShockGL.Rendering.LightmapBakeSettings());
    }
    finally {if(File.Exists(path))File.Delete(path);}
});

Run("Lighting bake sessions cancel, reject changed snapshots and report worker errors without publishing", () =>
{
    var world=new World();
    var ambient=Environment.AmbientColor;
    var options=new ProjectShockGL.Rendering.LightmapBakeSettings {AtlasSize=64,SurfaceSize=32,Padding=1,IndirectEnabled=false};
    void Finish(LightmapBakeSession session)
    {
        var deadline=System.Diagnostics.Stopwatch.StartNew();
        while(session.IsBusy && deadline.Elapsed<TimeSpan.FromSeconds(10)) {session.Poll();Thread.Yield();}
        Check(!session.IsBusy);
    }
    try
    {
        world.Spawn<BrushBox>();
        using var session=new LightmapBakeSession();
        session.Start(world,options,"Checks/Cancelled");
        Check(session.IsBusy);
        session.Cancel();Finish(session);
        Check(session.State==LightmapBakeState.Cancelled && world.LightmapAsset==null && session.PublishedAsset==null);
        var signature="original";
        session.Start(world,options,"Checks/Discarded",signature:()=>signature);
        signature="edited";Finish(session);
        Check(session.State==LightmapBakeState.Discarded && world.LightmapAsset==null);
        session.Start(world,options,"Checks/ChangedLevel",isCurrent:()=>false);
        Finish(session);
        Check(session.State==LightmapBakeState.Discarded && world.LightmapAsset==null);
        var light=world.Spawn<Light>();light.Mode=LightMode.Baked;light.Transform.Position=new Vector3(0,3,0);
        light.Intensity=float.MaxValue;light.Color=new Color(float.MaxValue,1,1);light.Radius=10;
        session.Start(world,options,"Checks/Fault");
        Finish(session);
        Check(session.State==LightmapBakeState.Failed && session.Error!.Contains("overflow",StringComparison.OrdinalIgnoreCase));
        Check(world.LightmapAsset==null);
        light.Destroy();
        session.Start(world,options with {SurfaceSize=100},"Checks/Invalid");
        Check(!session.IsBusy && session.State==LightmapBakeState.Failed);
        using var disposed=new LightmapBakeSession();
        disposed.Start(world,options,"Checks/Disposed");
        disposed.Dispose();
        Check(!disposed.IsBusy && !disposed.Poll() && world.LightmapAsset==null);
    }
    finally {world.Clear();Environment.AmbientColor=ambient;}
});

RunScene("Dynamic ambient settings roundtrip in maps, preserve legacy defaults and never enter baked lighting", () =>
{
    var before=Environment.Capture();
    var path=Path.Combine(testRoot,"DynamicAmbient.level");
    try
    {
        Environment.AmbientColor=new Color(.1f,0,0);
        Environment.DynamicAmbientColorEnabled=true;
        Environment.DynamicAmbientColor=new Color(0,.6f,.2f);
        Game.Instance.World.Spawn<BrushBox>();
        var input=ProjectShockGL.Rendering.DirectLightBaker.Capture(Game.Instance.World,Game.Instance.World.PrepareLightmapGeometry(
            new ProjectShockGL.Rendering.LightmapPreparationOptions{AtlasSize=64,SurfaceSize=32,Padding=1}));
        Check(input.Ambient==new Vector3(.1f,0,0));
        EditorLevelManager.SaveCurrentLevel(path);
        Environment.Reset();
        EditorLevelManager.OpenLevel(path);
        Check(Environment.DynamicAmbientColorEnabled && Environment.DynamicAmbientColor.Equals(new Color(0,.6f,.2f)));
        Check(Environment.AmbientColor.Equals(new Color(.1f,0,0)));
        var legacy=JsonConvert.DeserializeObject<EnvironmentData>("{\"AmbientColor\":[0.2,0.3,0.4,1]}",JsonHelper.GetSettings())!;
        Check(!legacy.DynamicAmbientColorEnabled);
        Environment.Apply(legacy);
        Check(!Environment.DynamicAmbientColorEnabled && Environment.AmbientColor.Equals(new Color(.2f,.3f,.4f)));
        Throws(()=>new EnvironmentData{DynamicAmbientColor=new Color(float.NaN,0,0)}.Validate());
    }
    finally {Environment.Apply(before);if(File.Exists(path))File.Delete(path);}
});

RunScene("Convex Brush roundtrips in levels and prefabs with original identities and independent data", () =>
{
    var world = Game.Instance.World;
    var data = BrushData.CreateBox(new Vector3(2, 3, 4)) with { Lit = false, Color = new Color(.2f, .4f, .6f) };
    var brush = world.Spawn<Brush>();
    brush.SetData(data);
    brush.Name = "Convex";
    brush.Collider!.Friction = 1.25f;
    brush.Collider.SurfaceType = "Metal";
    brush.Transform.Position = new Vector3(3, 2, 1);
    brush.Transform.Scale = new Vector3(2, 1, 1);
    var level = EditorLevelManager.CaptureLevel(new[] { brush });
    var placement = level.Placeables.Single();
    Check(placement.Type == PlaceableType.Brush && placement.Brush == null && placement.ConvexBrush != null);
    var snapshot = JsonConvert.SerializeObject(brush.CaptureData(), JsonHelper.GetSettings());
    var copy = (Brush)LevelManager.CreateObject(world, placement);
    Check(JsonConvert.SerializeObject(copy.CaptureData(), JsonHelper.GetSettings()) == snapshot);
    Check(copy.Transform.Position == brush.Transform.Position && copy.Transform.Scale == brush.Transform.Scale);
    var duplicates = Prefab.InstantiateAll(new PrefabData { Placeables = [placement] }, world).Cast<Brush>().ToArray();
    Check(duplicates.Length == 1 && duplicates[0].Guid != brush.Guid);
    Check(duplicates[0].CaptureData().Faces[0].Id == data.Faces[0].Id);
    var edited = duplicates[0].CaptureData();
    edited = edited with { Color = Color.Red };
    duplicates[0].SetData(edited);
    Check(brush.CaptureData().Color.Equals(data.Color));
    var path = Path.Combine(testRoot, "ConvexBrush.level");
    try
    {
        EditorLevelManager.SaveLevel(level, path);
        EditorLevelManager.OpenLevel(path);
        var loaded = Game.Instance.World.FindAll<Brush>().Single();
        Check(loaded.Guid == brush.Guid);
        Check(JsonConvert.SerializeObject(loaded.CaptureData(), JsonHelper.GetSettings()) == snapshot);
        Check(loaded.Collider is ConvexCollider);
        Check(loaded.Collider!.Friction == 1.25f && loaded.Collider.SurfaceType == "Metal");
        var previous = Game.Instance.World.GetAllObjects(true);
        Throws(() => LevelManager.Load(new Level { Placeables = [new Placeable { Type = PlaceableType.Brush }] }));
        Check(Game.Instance.World.GetAllObjects(true).SequenceEqual(previous));
        var invalid = new Placeable { Name = "Invalid", Type = PlaceableType.Brush, ConvexBrush = new BrushData() };
        Throws(() => Prefab.InstantiateAll(new PrefabData { Placeables = [placement, invalid] }, Game.Instance.World));
        Check(Game.Instance.World.GetAllObjects(true).SequenceEqual(previous));
    }
    finally { if (File.Exists(path)) File.Delete(path); }
});
Run("BrushBox dimensions keep collider and transformed bounds aligned", () =>
{
    EditorLevelManager.NewLevel();
    var brush = Game.Instance.World.Spawn<BrushBox>();
    brush.Size = new Vector3(2, 4, 6);
    brush.Transform.Position = new Vector3(10, 0, 0);
    brush.Transform.Scale = new Vector3(2, 1, 0.5f);
    var collider = (BoxCollider)brush.Collider!;
    Check(collider.HalfExtents == new Vector3(1, 2, 3));
    var (min, max) = brush.GetWorldBounds();
    Check(min == new Vector3(8, -2, -1.5f) && max == new Vector3(12, 2, 1.5f));
    brush.Size = Vector3.One;
    Check(collider.HalfExtents == new Vector3(0.5f));
    Check(Physics.Raycast(new Vector3(10, 0, -5), Vector3.UnitZ, 10, Layers.Everything, out var hit) && hit.Object == brush);
});

Run("BrushBox roundtrip and duplication preserve independent size, material, transform and activity", () =>
{
    EditorLevelManager.NewLevel();
    var brush = Game.Instance.World.Spawn<BrushBox>();
    brush.Name = "wall_1";
    brush.SimulatePhysics = true;
    brush.GetComponent<Rigidbody>()!.Mass = 6f;
    brush.Size = new Vector3(4, 3, 0.25f);
    brush.TextureScale = 2.5f;
    brush.Color = Color.Cyan;
    brush.Lit = false;
    brush.Transform.Position = new Vector3(2, 3, 4);
    brush.Transform.Scale = new Vector3(2, 1, 3);
    brush.SetActive(false);
    var path = Path.Combine(testRoot, "brush.level");
    EditorLevelManager.SaveCurrentLevel(path);
    EditorLevelManager.OpenLevel(path);
    var loaded = Game.Instance.World.Find<BrushBox>()!;
    Check(loaded.Name == "wall_1" && loaded.Size == brush.Size && !loaded.IsActive);
    Check(loaded.Movable && loaded.SimulatePhysics && loaded.GetComponent<Rigidbody>() is { IsEnabled: true, Mass: 6f });
    Check(loaded.TextureScale == 2.5f && loaded.Color.Equals(Color.Cyan) && !loaded.Lit);
    Check(loaded.Transform.Position == brush.Transform.Position && loaded.Transform.Scale == brush.Transform.Scale);
    Selection.Object = loaded;
    Check(Editor.CanDuplicateSelection);
    var copy = (BrushBox)EditorLevelManager.DuplicateObject(loaded);
    Check(copy.Name == "wall_2" && copy.Size == loaded.Size && copy.Collider != loaded.Collider && !copy.IsActive);
    Check(copy.Movable && copy.SimulatePhysics && copy.GetComponent<Rigidbody>() is { IsEnabled: true, Mass: 6f });
    copy.Size = Vector3.One;
    Check(loaded.Size == new Vector3(4, 3, 0.25f));
    EditorLevelManager.RefreshDirty();
    Check(EditorLevelManager.IsDirty);
});

Run("Dynamic BrushBoxes fall and stack on a solid floor; destroying it removes its support", () =>
{
    EditorLevelManager.NewLevel();
    var world = Game.Instance.World;
    try
    {
        var floor = world.Spawn<BrushBox>();
        floor.Size = new Vector3(10f, 1f, 10f);
        // A removable support must be nonstatic; a disabled body keeps it solid in Bepu.
        floor.Movable = true;
        floor.AddComponent<Rigidbody>().IsEnabled = false;
        floor.Transform.Position = new Vector3(0f, -0.5f, 0f);

        var trigger = world.Spawn<BrushBox>();
        trigger.Size = floor.Size;
        trigger.Transform.Position = new Vector3(0f, 2f, 0f);
        trigger.Collider!.IsTrigger = true;

        var lower = world.Spawn<BrushBox>();
        lower.SimulatePhysics = true;
        lower.Transform.Position = new Vector3(0f, 4f, 0f);
        var upper = world.Spawn<BrushBox>();
        upper.SimulatePhysics = true;
        upper.Transform.Position = new Vector3(0f, 6f, 0f);

        Physics.Update(0f);
        Check(lower.Transform.Position.Y == 4f);
        for (var i = 0; i < 360; i++)
        {
            Physics.Update(1f / 120f);
        }

        Check(MathF.Abs(lower.Transform.Position.Y - 0.5f) < 0.04f);
        Check(MathF.Abs(upper.Transform.Position.Y - 1.5f) < 0.04f);
        Check(Physics.Raycast(new Vector3(0f, 4f, 0f), -Vector3.UnitY, 10f, Layers.Everything,
            out var hit, new PhysicsQueryFilter { IgnoreTriggers = true }) && hit.Object == upper);

        var body = upper.GetComponent<Rigidbody>()!;
        upper.SimulatePhysics = false;
        Check(body.IsDestroyed && upper.GetComponent<Rigidbody>() == null && upper.Movable);
        var suspended = upper.Transform.Position;
        floor.Destroy();
        for (var i = 0; i < 60; i++)
        {
            Physics.Update(1f / 60f);
        }

        Check(lower.Transform.Position.Y < -1f && upper.Transform.Position == suspended);
        upper.SimulatePhysics = true;
        for (var i = 0; i < 60; i++)
        {
            Physics.Update(1f / 60f);
        }

        Check(upper.Transform.Position.Y < 0f);
    }
    finally
    {
        world.Clear();
    }
});

Run("Mass controls impulse response and collisions, and linear velocity is synchronized", () =>
{
    EditorLevelManager.NewLevel();
    var world = Game.Instance.World;
    try
    {
        Rigidbody CreateBox(float x, float mass)
        {
            var brush = world.Spawn<BrushBox>();
            brush.SimulatePhysics = true;
            brush.Transform.Position = new Vector3(x, 20f, 0f);
            var body = brush.GetComponent<Rigidbody>()!;
            body.Mass = mass;
            body.AddImpulse(new Vector3(8f, 0f, 0f));
            return body;
        }

        var light = CreateBox(0f, 2f);
        var heavy = CreateBox(3f, 8f);
        for (var i = 0; i < 10; i++)
        {
            Physics.Update(1f / 60f);
        }

        Check(MathF.Abs(light.LinearVelocity.X - 4f) < 0.001f && MathF.Abs(heavy.LinearVelocity.X - 1f) < 0.001f);
        Check(light.LinearVelocity.Y < 0f && light.LinearVelocity.Y == heavy.LinearVelocity.Y);
        Check(light.Owner.Transform.Rotation == Quaternion.Identity);

        light.LinearVelocity += Vector3.UnitZ * 0.5f;
        heavy.LinearVelocity += Vector3.UnitZ * 0.5f;
        Physics.Update(1f / 60f);
        Check(light.Owner.Transform.Position.Z > 0f && heavy.Owner.Transform.Position.Z > 0f);

        for (var i = 0; i < 70; i++)
        {
            Physics.Update(1f / 60f);
        }

        Check(light.LinearVelocity.X < 3f && heavy.LinearVelocity.X > 1.1f);
        Check(MathF.Abs(2f * light.LinearVelocity.X + 8f * heavy.LinearVelocity.X - 16f) < 0.1f);

        heavy.Owner.Transform.Position += new Vector3(0f, 0f, 3f);
        heavy.Mass = 4f;
        heavy.LinearVelocity = new Vector3(0f, 0f, 3f);
        heavy.AddImpulse(new Vector3(0f, 0f, 4f));
        Physics.Update(1f / 60f);
        Check(MathF.Abs(heavy.LinearVelocity.Z - 4f) < 0.001f);
        Check(heavy.Owner.Transform.Position.Z > 3f);
    }
    finally
    {
        world.Clear();
    }
});

Run("Angular velocity starts and changes spin and can be cleared on teleport", () =>
{
    EditorLevelManager.NewLevel();
    var world = Game.Instance.World;
    try
    {
        const float step = 1f / 60f;
        var brush = world.Spawn<BrushBox>();
        brush.SimulatePhysics = true;
        var body = brush.GetComponent<Rigidbody>()!;
        body.AngularVelocity = Vector3.UnitY * 3f;
        Physics.Update(step);
        Check(MathF.Abs(brush.Transform.Rotation.Y) > 0.01f);
        Check(Vector3.Distance(body.AngularVelocity, Vector3.UnitY * 3f) < 0.001f);

        body.AngularVelocity = -Vector3.UnitX * 2f;
        Physics.Update(step);
        Check(MathF.Abs(brush.Transform.Rotation.X) > 0.01f);
        Check(Vector3.Distance(body.AngularVelocity, -Vector3.UnitX * 2f) < 0.001f);

        var destination = new Vector3(10f, 5f, 2f);
        brush.Transform.Position = destination;
        brush.Transform.Rotation = Quaternion.Identity;
        body.LinearVelocity = Vector3.Zero;
        body.AngularVelocity = Vector3.Zero;
        Physics.Update(step);

        Check(body.AngularVelocity == Vector3.Zero && brush.Transform.Rotation == Quaternion.Identity);
        Check(brush.Transform.Position.X == destination.X && brush.Transform.Position.Z == destination.Z);
        Check(MathF.Abs(body.LinearVelocity.Y + 9.81f * step) < 0.001f);
    }
    finally
    {
        world.Clear();
    }
});

Run("Point impulses spin a rotated box using its scaled inertia and offset center", () =>
{
    EditorLevelManager.NewLevel();
    var world = Game.Instance.World;
    try
    {
        var obj = world.Spawn<GameObject>();
        obj.Transform.Position = new Vector3(4f, 10f, -3f);
        obj.Transform.Scale = new Vector3(2f, 1f, 1f);
        var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f);
        obj.Transform.Rotation = rotation;
        var collider = obj.AddComponent<BoxCollider>();
        collider.HalfExtents = new Vector3(1f, 0.5f, 0.25f);
        collider.Center = new Vector3(0.25f, 0f, 0f);
        var body = obj.AddComponent<Rigidbody>();
        body.Mass = 2f;

        var center = collider.GetWorldCenter();
        var impulse = Vector3.UnitX * 4f;
        body.AddImpulse(impulse, center);
        Check(body.LinearVelocity == Vector3.UnitX * 2f && body.AngularVelocity == Vector3.Zero);

        body.AddImpulse(impulse, center + new Vector3(0.25f, 0.5f, 0f));
        Check(body.LinearVelocity == Vector3.UnitX * 4f);
        Check(Vector3.Distance(body.AngularVelocity, -Vector3.UnitZ * 9.6f) < 0.001f);

        Physics.Update(1f / 60f);
        Check(obj.Transform.Position.X > 4f && MathF.Abs(Quaternion.Dot(obj.Transform.Rotation, rotation)) < 0.999f);
    }
    finally
    {
        world.Clear();
    }
});

Run("Sphere and capsule rigidbodies share a simulation with dynamic boxes", () =>
{
    EditorLevelManager.NewLevel();
    var world = Game.Instance.World;
    try
    {
        var floor = world.Spawn<BrushBox>();
        floor.Size = new Vector3(20f, 1f, 12f);
        floor.Transform.Position = new Vector3(0f, -0.5f, 0f);

        foreach (var x in new[] { -4f, 4f })
        {
            var box = world.Spawn<BrushBox>();
            box.SimulatePhysics = true;
            box.Size = new Vector3(3f, 1f, 3f);
            box.Transform.Position = new Vector3(x, 0.5f, 0f);
        }

        var sphereOwner = world.Spawn<GameObject>();
        sphereOwner.Transform.Position = new Vector3(-4f, 5f, 0f);
        sphereOwner.Transform.Scale = new Vector3(1f, 2f, 1f);
        var sphere = sphereOwner.AddComponent<SphereCollider>();
        sphere.Radius = 0.3f;
        sphere.Center = new Vector3(0f, 0.2f, 0f);
        sphereOwner.AddComponent<Rigidbody>();

        var capsuleOwner = world.Spawn<GameObject>();
        capsuleOwner.Transform.Position = new Vector3(4f, 5f, 0f);
        capsuleOwner.Transform.Scale = new Vector3(2f, 1f, 0.75f);
        var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f);
        capsuleOwner.Transform.Rotation = rotation;
        var capsule = capsuleOwner.AddComponent<CapsuleCollider>();
        capsule.LocalAxis = -Vector3.UnitX;
        capsule.Radius = 0.3f;
        capsule.Center = new Vector3(0f, 0.2f, 0f);
        capsuleOwner.AddComponent<Rigidbody>();

        Physics.Update(1f / 60f);
        Check(MathF.Abs(Quaternion.Dot(capsuleOwner.Transform.Rotation, rotation)) > 0.9999f);
        Check(sphereOwner.Transform.Position.Y < 5f && capsuleOwner.Transform.Position.Y < 5f);

        for (var i = 0; i < 180; i++)
        {
            Physics.Update(1f / 60f);
        }

        Check(MathF.Abs(sphere.GetWorldBounds().min.Y - 1f) < 0.04f);
        Check(MathF.Abs(capsule.GetWorldBounds().min.Y - 1f) < 0.04f);
        var (a, b) = capsule.GetWorldSegment();
        Check(MathF.Abs(b.Y - a.Y) < 0.04f);
    }
    finally
    {
        world.Clear();
    }
});

Run("An entity with simulation disabled supports a box until an Output enables its Rigidbody", () =>
{
    EditorLevelManager.NewLevel();
    File.WriteAllText(Path.Combine(testRoot, "Entities", "PhysicsPlatform.json"),
        "{\"Class\":\"PhysicsPlatform, EditorChecks\",\"Parameters\":{}}");
    var world = Game.Instance.World;
    try
    {
        var platform = (Entity)LevelManager.CreateObject(world, new Placeable
        {
            Type = PlaceableType.Entity, Path = "PhysicsPlatform", Name = "platform",
            SimulatePhysics = false, Position = new Vector3(0f, 3f, 0f)
        });
        var body = platform.Rigidbody!;
        Check(!body.IsEnabled);
        RecordInspector(platform, "Simulate physics", () => platform.SetSimulatePhysics(true));
        UndoRedo.Undo();
        Check(!body.IsEnabled);
        UndoRedo.Redo();
        Check(body.IsEnabled);
        UndoRedo.Undo();

        var path = Path.Combine(testRoot, "physics-platform.level");
        EditorLevelManager.SaveCurrentLevel(path);
        Check(EditorLevelManager.ReadLevel(path).Placeables.Single().SimulatePhysics == false);
        EditorLevelManager.OpenLevel(path);
        platform = (Entity)world.Find("platform")!;
        Check(platform.Rigidbody is { IsEnabled: false });

        var floor = world.Spawn<BrushBox>();
        floor.Size = new Vector3(10f, 1f, 10f);
        floor.Transform.Position = new Vector3(0f, -0.5f, 0f);
        var box = world.Spawn<BrushBox>();
        box.SimulatePhysics = true;
        box.Transform.Position = new Vector3(0f, 5f, 0f);
        for (var i = 0; i < 120; i++)
        {
            Physics.Update(1f / 60f);
        }

        Check(platform.Transform.Position.Y == 3f && MathF.Abs(box.Transform.Position.Y - 4f) < 0.04f);
        var source = world.Spawn<Entity>();
        source.Outputs.Add(new OutputData
        {
            Event = "Release", TargetName = platform.Name, Input = "SetSimulatePhysics", Parameter = "true"
        });
        source.InvokeEvent("Release");
        Check(platform.Rigidbody is { IsEnabled: true });
        for (var i = 0; i < 180; i++)
        {
            Physics.Update(1f / 60f);
        }

        Check(MathF.Abs(platform.Transform.Position.Y - 0.5f) < 0.04f);
        Check(MathF.Abs(box.Transform.Position.Y - 1.5f) < 0.04f);
    }
    finally
    {
        world.Clear();
    }
});

Run("Invalid BrushBox descriptions reject loading without replacing the current world", () =>
{
    var before = Game.Instance.World.GetAllObjects(true);
    foreach (var data in new[]
    {
        new BrushBoxData { Size = new Vector3(0, 1, 1) },
        new BrushBoxData { TextureScale = float.NaN },
        new BrushBoxData { Texture = "missing-texture" }
    })
        Throws(() => LevelManager.Load(new Level { Placeables = [new Placeable { Type = PlaceableType.BrushBox, Brush = data }] }));
    Check(Game.Instance.World.GetAllObjects(true).SequenceEqual(before));
    Throws(() => ProjectShockGL.Rendering.BrushBoxMesh.Build(Vector3.One, Vector3.Zero, 1));
    var legacy = JsonConvert.DeserializeObject<Placeable>("{\"Type\":0,\"Path\":\"Box\"}")!;
    Check(legacy.Type == PlaceableType.Geometry && legacy.Brush == null);
});

Run("Spotlight map roundtrip and duplication preserve full cone angles and orientation", () =>
{
    EditorLevelManager.NewLevel();
    var light = (Light)Entity.Create("Light")!;
    light.Name = "spot_1";
    light.Type = LightType.Spot;
    light.InnerAngle = 20;
    light.OuterAngle = 55;
    light.Radius = 8;
    light.Transform.Rotation = Quaternion.CreateFromYawPitchRoll(0.6f, -0.3f, 0);
    var rotation = light.Transform.Rotation;
    var path = Path.Combine(testRoot, "spot.level");
    EditorLevelManager.SaveCurrentLevel(path);
    EditorLevelManager.OpenLevel(path);
    var loaded = Game.Instance.World.Find<Light>()!;
    Check(loaded.Type == LightType.Spot && loaded.InnerAngle == 20 && loaded.OuterAngle == 55 && loaded.Radius == 8);
    Check(MathF.Abs(Quaternion.Dot(loaded.Transform.Rotation, rotation)) > 0.9999f);
    Check(Light.All.Contains(loaded) && Light.Main != loaded);
    var copy = (Light)EditorLevelManager.DuplicateObject(loaded);
    Check(copy.Type == LightType.Spot && copy.InnerAngle == 20 && copy.OuterAngle == 55);
    copy.InnerAngle = 35;
    Check(loaded.InnerAngle == 20);
});

RunScene("AudioEmitter properties survive maps, prefabs, duplication and inspector Undo/Redo without playback",()=>
{
    File.WriteAllText(Path.Combine(testRoot,"Entities","AudioEmitter.json"),
        JsonConvert.SerializeObject(new EntityData {Class=typeof(ProjectShockGL.Placeables.AudioEmitter).AssemblyQualifiedName!}));
    var emitter=(ProjectShockGL.Placeables.AudioEmitter)SceneObjects.Create(PlaceableType.Entity,"AudioEmitter");
    emitter.GroupName="Environment";
    RecordInspector(emitter,"GroupName",()=>emitter.GroupName="Music");
    UndoRedo.Undo();Check(emitter.GroupName=="Environment");UndoRedo.Redo();Check(emitter.GroupName=="Music");
    emitter.ClipName="Ambience/Room";emitter.SpatialMode=ProjectShockGL.Audio.AudioSpatialMode.ThreeD;
    emitter.ReverbEnabled=false;emitter.Loop=true;emitter.PlayOnStart=false;emitter.MinDistance=30;emitter.MaxDistance=50;
    RecordInspector(emitter,"Volume",()=>emitter.Volume=.35f);
    UndoRedo.Undo();Check(emitter.Volume==1);UndoRedo.Redo();Check(emitter.Volume==.35f);
    var editable=EditableProperties.Get(emitter.GetType());
    foreach(var name in new[]{"ClipName","GroupName","ReverbEnabled","SpatialMode","Volume","Loop","PlayOnStart","MinDistance","MaxDistance"})
        Check(editable.Any(property=>property.Name==name));
    var clipProperty=editable.Single(property=>property.Name=="ClipName");
    var attribute=clipProperty.GetCustomAttributes(typeof(EditableAttribute),true).Cast<EditableAttribute>().Single();
    Check(attribute.ContentDirectory=="Audio" && attribute.ContentPattern=="*.wav");
    var path=Path.Combine(testRoot,"audio-emitter.level");
    EditorLevelManager.SaveCurrentLevel(path);EditorLevelManager.OpenLevel(path);
    var loaded=Game.Instance.World.Find<ProjectShockGL.Placeables.AudioEmitter>()!;
    void Verify(ProjectShockGL.Placeables.AudioEmitter item)
    {
        Check(item.GroupName=="Music" && !item.ReverbEnabled);
        Check(item.ClipName=="Ambience/Room" && item.SpatialMode==ProjectShockGL.Audio.AudioSpatialMode.ThreeD);
        Check(item.Volume==.35f && item.Loop && !item.PlayOnStart && item.MinDistance==30 && item.MaxDistance==50);
        Check(item.Source.Clip==null && !item.Source.IsPlaying);
    }
    Verify(loaded);Verify((ProjectShockGL.Placeables.AudioEmitter)EditorLevelManager.DuplicateObject(loaded));
    var prefab="AudioEmitter-"+Guid.NewGuid().ToString("N");PrefabTools.Save(loaded,prefab);
    Verify((ProjectShockGL.Placeables.AudioEmitter)Prefab.Instantiate(prefab));
    loaded.MaxDistance=.5f;loaded.MinDistance=.1f;loaded.SpatialMode=ProjectShockGL.Audio.AudioSpatialMode.TwoD;
    EditorLevelManager.SaveCurrentLevel(path);EditorLevelManager.OpenLevel(path);
    var small=Game.Instance.World.Find<ProjectShockGL.Placeables.AudioEmitter>()!;
    Check(small.MinDistance==.1f && small.MaxDistance==.5f && small.SpatialMode==ProjectShockGL.Audio.AudioSpatialMode.TwoD);
});
RunScene("AudioReverbZone presets, Custom, bounds and priority survive Inspector Undo, maps and prefabs",()=>
{
    File.WriteAllText(Path.Combine(testRoot,"Entities","ReverbZone.json"),
        JsonConvert.SerializeObject(new EntityData {Class=typeof(ProjectShockGL.Placeables.AudioReverbZone).AssemblyQualifiedName!}));
    var zone=(ProjectShockGL.Placeables.AudioReverbZone)SceneObjects.Create(PlaceableType.Entity,"ReverbZone");
    RecordInspector(zone,"Preset",()=>zone.Preset=ProjectShockGL.Placeables.ReverbPreset.Hall);
    UndoRedo.Undo();Check(zone.Preset==ProjectShockGL.Placeables.ReverbPreset.Room);
    UndoRedo.Redo();Check(zone.Preset==ProjectShockGL.Placeables.ReverbPreset.Hall && zone.DecayTime==3);
    RecordInspector(zone,"DecayTime",()=>zone.DecayTime=2.5f);
    Check(zone.Preset==ProjectShockGL.Placeables.ReverbPreset.Custom);
    UndoRedo.Undo();Check(zone.Preset==ProjectShockGL.Placeables.ReverbPreset.Hall && zone.DecayTime==3);
    UndoRedo.Redo();Check(zone.Preset==ProjectShockGL.Placeables.ReverbPreset.Custom && zone.DecayTime==2.5f);
    zone.Shape=ProjectShockGL.Placeables.ReverbZoneShape.Sphere;zone.Radius=4;
    zone.BoxSize=new Vector3(3,4,5);zone.Priority=7;zone.TransitionTime=2;
    zone.Transform.Scale=new Vector3(2,1,1);zone.Transform.Rotation=Quaternion.CreateFromAxisAngle(Vector3.UnitY,.5f);
    var path=Path.Combine(testRoot,"reverb-zone.level");
    EditorLevelManager.SaveCurrentLevel(path);EditorLevelManager.OpenLevel(path);
    void Verify(ProjectShockGL.Placeables.AudioReverbZone item)
    {
        Check(item.Shape==ProjectShockGL.Placeables.ReverbZoneShape.Sphere && item.Radius==4);
        Check(item.BoxSize==new Vector3(3,4,5) && item.Priority==7 && item.TransitionTime==2);
        Check(item.Preset==ProjectShockGL.Placeables.ReverbPreset.Custom && item.DecayTime==2.5f);
    }
    var loaded=Game.Instance.World.Find<ProjectShockGL.Placeables.AudioReverbZone>()!;
    Verify(loaded);Verify((ProjectShockGL.Placeables.AudioReverbZone)EditorLevelManager.DuplicateObject(loaded));
    var prefab="ReverbZone-"+Guid.NewGuid().ToString("N");PrefabTools.Save(loaded,prefab);
    Verify((ProjectShockGL.Placeables.AudioReverbZone)Prefab.Instantiate(prefab));
    loaded.Preset=ProjectShockGL.Placeables.ReverbPreset.Cave;
    EditorLevelManager.SaveCurrentLevel(path);EditorLevelManager.OpenLevel(path);
    loaded=Game.Instance.World.Find<ProjectShockGL.Placeables.AudioReverbZone>()!;
    Check(loaded.Preset==ProjectShockGL.Placeables.ReverbPreset.Cave && loaded.DecayTime==4);
});

RunScene("Light modes default to Realtime and survive maps, prefabs, duplication and inspector Undo/Redo", () =>
{
    var light = (Light)SceneObjects.Create(PlaceableType.Entity, "Light");
    Check(light.Mode == LightMode.Realtime);
    Check(EditableProperties.Get(typeof(Light)).Any(property => property.Name == nameof(Light.Mode)));
    light.Type = LightType.Spot;
    RecordInspector(light, "Mode", () => light.Mode = LightMode.Baked);
    Check(light.Mode == LightMode.Baked);
    UndoRedo.Undo();
    Check(light.Mode == LightMode.Realtime);
    UndoRedo.Redo();
    Check(light.Mode == LightMode.Baked);
    Throws(() => light.Mode = (LightMode)99);
    Check(light.Mode == LightMode.Baked);

    var path = Path.Combine(testRoot, "LightMode.level");
    var prefabName = "LightMode-" + Guid.NewGuid().ToString("N");
    try
    {
        EditorLevelManager.SaveCurrentLevel(path);
        EditorLevelManager.OpenLevel(path);
        var loaded = Game.Instance.World.Find<Light>()!;
        Check(loaded.Mode == LightMode.Baked && loaded.Type == LightType.Spot);
        var copy = (Light)EditorLevelManager.DuplicateObject(loaded);
        Check(copy.Mode == LightMode.Baked);
        PrefabTools.Save(loaded, prefabName);
        var instance = (Light)Prefab.Instantiate(prefabName);
        Check(instance.Mode == LightMode.Baked && instance.Type == LightType.Spot);

        var legacy = EditorLevelManager.CaptureLevel([loaded]);
        legacy.Placeables[0].Properties.Remove(nameof(Light.Mode));
        LevelManager.Load(legacy);
        Check(Game.Instance.World.Find<Light>()!.Mode == LightMode.Realtime);
    }
    finally
    {
        if (File.Exists(path)) File.Delete(path);
        if (File.Exists(Content.GetPrefabPath(prefabName))) File.Delete(Content.GetPrefabPath(prefabName));
    }
});

RunScene("Baked directional lights do not reserve the Realtime directional slot", () =>
{
    var baked = Game.Instance.World.Spawn<Light>();
    baked.Mode = LightMode.Baked;
    baked.Type = LightType.Directional;
    Check(Light.Main == null);
    var realtime = Game.Instance.World.Spawn<Light>();
    realtime.Type = LightType.Directional;
    Check(Light.Main == realtime);
    realtime.Mode = LightMode.Baked;
    Check(Light.Main == null);
    baked.Mode = LightMode.Realtime;
    Check(Light.Main == baked);
});

Run("Spotlight angle constraints, type transitions and destruction keep registries consistent", () =>
{
    EditorLevelManager.NewLevel();
    var light = Game.Instance.World.Spawn<Light>();
    light.Type = LightType.Spot;
    light.OuterAngle = 20;
    Check(light.InnerAngle == 20);
    light.InnerAngle = 60;
    Check(light.OuterAngle == 60);
    Throws(() => light.OuterAngle = 0);
    Throws(() => light.InnerAngle = float.NaN);
    Throws(() => light.OuterAngle = 180);
    Check(Light.All.Count(l => l == light) == 1);
    light.Type = LightType.Directional;
    Check(Light.Main == light && !Light.All.Contains(light));
    light.Type = LightType.Spot;
    Check(Light.Main == null && Light.All.Count(l => l == light) == 1);
    light.Destroy();
    light.Type = LightType.Point;
    Check(!Light.All.Contains(light) && Light.Main != light);
});

Run("Spotlight gizmo matches the rotated outer cone and radial cutoff", () =>
{
    var light = new Light { Radius = 7, OuterAngle = 60 };
    light.Transform.Position = new Vector3(2, 3, 4);
    light.Transform.Rotation = Quaternion.CreateFromYawPitchRoll(0.9f, 0.4f, 0);
    var lines = Utils.GetConeLines(light.Transform, light.Radius, light.OuterAngle).ToArray();
    Check(lines.Length == 52);
    foreach (var line in lines)
    {
        var toRim = line.To - light.Transform.Position;
        Check(MathF.Abs(toRim.Length() - light.Radius) < 0.0001f);
        Check(MathF.Abs(Vector3.Dot(Vector3.Normalize(toRim), light.Transform.Forward) - MathF.Cos(MathF.PI / 6)) < 0.0001f);
    }
    light.Radius = 0;
    Check(!Utils.GetConeLines(light.Transform, light.Radius, light.OuterAngle).Any());
});

Run("Corrupt BrushBox texture preserves the current world", () =>
{
    Directory.CreateDirectory(Path.Combine(testRoot, "Textures"));
    File.WriteAllText(Path.Combine(testRoot, "Textures", "Corrupt.png"), "not an image");
    var existing = Game.Instance.World.Spawn<CheckEntity>();
    Throws(() => LevelManager.Load(new Level { Placeables = [new Placeable {
        Type = PlaceableType.BrushBox, Brush = new BrushBoxData { Texture = "Corrupt", TextureFormat = TextureFormat.Png }
    }] }));
    Check(!existing.IsDestroyed && Game.Instance.World.GetAllObjects(true).Contains(existing));
    Game.Instance.World.Clear();
});

Run("Editor Game update skips gameplay lifecycle and physics events", () =>
{
    var editorProperty = typeof(Application).GetProperty(nameof(Application.IsEditor))!;
    var previous = Application.IsEditor;
    editorProperty.SetValue(null, true);
    try
    {
        var first = Game.Instance.World.Spawn<RuntimeProbe>();
        Game.Instance.World.Spawn<RuntimeProbe>();
        ((CheckGame)Game.Instance).UpdateForTest();
        Check(first.Starts == 0 && first.Updates == 0 && first.Enters == 0);
        Check(Game.Instance.World.GetAllObjects().Contains(first));
        Game.Instance.World.Clear();
    }
    finally { editorProperty.SetValue(null, previous); }
});

Run("Player camera keeps spawn direction and character owns its flashlight", () =>
{
    var camera = (ProjectShockGL.Rendering.Camera)Activator.CreateInstance(typeof(ProjectShockGL.Rendering.Camera),
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null,
        new object[] { new Silk.NET.Maths.Vector2D<int>(800, 600) }, null)!;
    ProjectShockGL.Rendering.Camera.ToggleTo(camera);
    var world = Game.Instance.World;
    var character = world.Spawn<EditorChecks.PlayerCharacterFixture>();
    Check(character.GetComponent<CharacterController>() is { Height: 2f, Radius: 0.3f });
    Check(character.GetComponent<CameraComponent>()!.LocalPosition == Vector3.UnitY * 0.6f);
    Check(ProjectShockGL.Rendering.Camera.Active == camera);
    character.Transform.Rotation = Quaternion.CreateFromYawPitchRoll(1.2f, 0.2f, 0);
    var expected = character.Transform.Forward;
    world.Update(0);
    camera = character.GetComponent<CameraComponent>()!.Camera;
    Check(ProjectShockGL.Rendering.Camera.Active == camera);
    Check(Vector3.Distance(camera.Transform.Forward, expected) < 0.0001f);
    character.Turn(1);
    world.Update(0);
    var turnedForward = Vector3.Transform(-Vector3.UnitZ,
        Quaternion.CreateFromYawPitchRoll(1.2f + MathF.PI / 180f, 0.2f, 0));
    Check(Vector3.Distance(camera.Transform.Forward, turnedForward) < 0.0001f);
    var light = world.Find<Light>()!;
    Check(light.IsActive && !light.Saveable);
    character.SetActive(false);
    Check(!light.IsActive);
    character.SetActive(true);
    Check(light.IsActive);
    world.Destroy(character);
    Check(light.IsDestroyed);
    world.Clear();
});

Run("Inspector property edits share chronological history with transforms and coalesce a drag", () =>
{
    EditorLevelManager.NewLevel();
    var obj = Entity.Create("Check")!;
    Selection.Object = obj;
    obj.Transform.Position = new Vector3(2,3,4);
    UndoRedo.Register(new PropertyChangeAction<Vector3>(v => obj.Transform.Position = v, Vector3.Zero, obj.Transform.Position));
    RecordInspector(obj, "Number", () => ((CheckEntity)obj).Number = 10, editing: true);
    RecordInspector(obj, "Number", () => ((CheckEntity)obj).Number = 20, editing: true);
    Check(UndoRedo.CanUndo);
    UndoRedo.Undo(); // Also finalizes an input that still has focus.
    Check(((CheckEntity)obj).Number == 0 && obj.Transform.Position == new Vector3(2,3,4));
    UndoRedo.Undo();
    Check(obj.Transform.Position == Vector3.Zero && !UndoRedo.CanUndo);
    UndoRedo.Redo();
    UndoRedo.Redo();
    Check(((CheckEntity)obj).Number == 20 && obj.Transform.Position == new Vector3(2,3,4));
});

Run("Separate Inspector fields and selection changes end pending transactions", () =>
{
    EditorLevelManager.NewLevel();
    var obj = (CheckEntity)Entity.Create("Check")!;
    Selection.Object = obj;
    RecordInspector(obj, "Number", () => obj.Number = 2, editing: true);
    RecordInspector(obj, "Name", () => obj.Name = "new name", editing: true);
    Selection.Object = Entity.Create("Check");
    UndoRedo.Undo();
    Check(obj.Name == "" && obj.Number == 2);
    UndoRedo.Undo();
    Check(obj.Number == 0);
    RecordInspector(obj, "Number", () => obj.Number = 3);
    Check(!UndoRedo.CanRedo);
    UndoRedo.Clear();
    RecordInspector(obj, "Name", () => obj.Name = "pending", editing: true);
    UndoRedo.Clear();
    Check(!UndoRedo.CanUndo && !UndoRedo.CanRedo);
});

Run("Returning an Inspector edit to its original value produces no action and preserves redo", () =>
{
    EditorLevelManager.NewLevel();
    var obj = (CheckEntity)Entity.Create("Check")!;
    RecordInspector(obj, "Number", () => obj.Number = 1);
    UndoRedo.Undo();
    RecordInspector(obj, "Name", () => obj.Name = "temporary", editing: true);
    RecordInspector(obj, "Name", () => obj.Name = "", editing: false);
    Check(!UndoRedo.CanUndo && UndoRedo.CanRedo);
    UndoRedo.Redo();
    Check(obj.Number == 1);
});

Run("Inspector snapshots restore all BrushBox data, paired texture fields and collider size", () =>
{
    EditorLevelManager.NewLevel();
    var brush = Game.Instance.World.Spawn<BrushBox>();
    var before = InspectorState.Capture(brush);
    RecordInspector(brush, "Brush settings", () => {
        brush.Name = "wall"; brush.Size = new Vector3(4,5,6); brush.TextureScale = 3;
        brush.TextureName = "paint"; brush.TextureFormat = TextureFormat.Png;
        brush.Color = Color.Red; brush.Lit = false; brush.SetActive(false);
        brush.SimulatePhysics = true;
        brush.GetComponent<Rigidbody>()!.Mass = 3.5f;
    });
    var after = InspectorState.Capture(brush);
    UndoRedo.Undo();
    Check(InspectorState.Capture(brush) == before && brush.Collider is BoxCollider box && box.HalfExtents == Vector3.One * 0.5f);
    UndoRedo.Redo();
    Check(InspectorState.Capture(brush) == after && ((BoxCollider)brush.Collider!).HalfExtents == new Vector3(2,2.5f,3));
});

Run("Spotlight undo restores linked inner and outer angles and light registration", () =>
{
    EditorLevelManager.NewLevel();
    var light = Game.Instance.World.Spawn<Light>();
    light.Type = LightType.Spot;
    light.InnerAngle = 30;
    light.OuterAngle = 45;
    RecordInspector(light, "InnerAngle", () => light.InnerAngle = 70);
    Check(light.InnerAngle == 70 && light.OuterAngle == 70);
    UndoRedo.Undo();
    Check(light.InnerAngle == 30 && light.OuterAngle == 45);
    UndoRedo.Redo();
    Check(light.InnerAngle == 70 && light.OuterAngle == 70);
    RecordInspector(light, "Type", () => light.Type = LightType.Directional);
    Check(Light.Main == light && !Light.All.Contains(light));
    UndoRedo.Undo();
    Check(light.Type == LightType.Spot && Light.Main != light && Light.All.Contains(light));
});

Run("Inspector discovers inherited OutputEvent names without duplicates", () =>
{
    var getNames = typeof(OutputsWindow).GetMethod("GetOutputEventNames",
        System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
    var timerNames = (string[])getNames.Invoke(null, [typeof(OutputCheckTimer)])!;
    Check(timerNames.SequenceEqual(new[] { "OnFinished", "OnReset", "OnValueChanged" }));
    var plainNames = (string[])getNames.Invoke(null, [typeof(CheckEntity)])!;
    Check(plainNames.Length == 0);
});

Run("Inspector lists named output targets, including pending objects, without duplicate names", () =>
{
    var world = new World();
    try
    {
        world.Spawn<GameObject>().Name = "panel";
        world.Update(0, simulate: false);
        world.Spawn<GameObject>().Name = "door";
        world.Spawn<GameObject>().Name = "panel";
        world.Spawn<GameObject>();
        var removed = world.Spawn<GameObject>();
        removed.Name = "removed";
        removed.Destroy();

        var getNames = typeof(EditorChoices).GetMethod("GetObjectNames",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var names = (string[])getNames.Invoke(null, [world])!;
        Check(names.SequenceEqual(new[] { "door", "panel" }));
    }
    finally
    {
        world.Clear();
    }
});

Run("Outputs and mutable Editable values are deep snapshots across repeated undo and redo", () =>
{
    EditorLevelManager.NewLevel();
    var obj = (CheckEntity)Entity.Create("Check")!;
    RecordInspector(obj, "Outputs", () => obj.Outputs.Add(new OutputData {
        Event = "Enter", TargetName = "door", Input = "Open", Parameter = "1"
    }));
    RecordInspector(obj, "Output/0/Input", () => obj.Outputs[0].Input = "Close");
    UndoRedo.Undo();
    Check(obj.Outputs.Single().Input == "Open");
    UndoRedo.Undo();
    Check(obj.Outputs.Count == 0);
    UndoRedo.Redo();
    UndoRedo.Redo();
    Check(obj.Outputs.Single().Input == "Close");
    RecordInspector(obj, "Outputs", () => obj.Outputs.Clear());
    UndoRedo.Undo();
    Check(obj.Outputs.Single().TargetName == "door" && obj.Outputs[0].Parameter == "1");
    RecordInspector(obj, "Values", () => obj.Values.Add(7));
    UndoRedo.Undo();
    Check(obj.Values.Count == 0);
    UndoRedo.Redo();
    obj.Values[0] = 99;
    UndoRedo.Undo();
    UndoRedo.Redo();
    Check(obj.Values.SequenceEqual(new[] { 7 }));
});

Run("Undoing Inspector data restores the saved dirty state and does not resurrect destroyed owners", () =>
{
    EditorLevelManager.NewLevel();
    var obj = (CheckEntity)Entity.Create("Check")!;
    var path = Path.Combine(testRoot, "inspector-undo.level");
    EditorLevelManager.SaveCurrentLevel(path);
    RecordInspector(obj, "IsActive", () => obj.SetActive(false));
    EditorLevelManager.RefreshDirty();
    Check(EditorLevelManager.IsDirty);
    UndoRedo.Undo();
    EditorLevelManager.RefreshDirty();
    Check(obj.IsActive && !EditorLevelManager.IsDirty);
    UndoRedo.Redo();
    EditorLevelManager.RefreshDirty();
    Check(!obj.IsActive && EditorLevelManager.IsDirty);
    obj.Destroy();
    UndoRedo.Undo();
    Check(obj.IsDestroyed);
});

Run("A failed history action remains available instead of being lost", () =>
{
    UndoRedo.Clear();
    UndoRedo.Register(new PropertyChangeAction<int>(_ => throw new InvalidOperationException("test"), 1, 2));
    Throws(UndoRedo.Undo);
    Check(UndoRedo.CanUndo && !UndoRedo.CanRedo);
    UndoRedo.Clear();
});

RunScene("Brush conversion preserves identity, face settings, folders and history across replacement", () =>
{
    var world = Game.Instance.World;
    var box = (BrushBox)SceneObjects.Create(PlaceableType.BrushBox);
    var reference = EditorObjectReference.Get(box);
    box.Name = "DoorFrame";
    box.Size = new(2, 3, 4);
    box.TextureScale = 2;
    box.Color = new(.2f, .4f, .6f, .8f);
    box.Lit = false;
    box.SurfaceMode = ProjectShockGL.Rendering.SurfaceMode.Transparent;
    box.SetFace(BrushFace.NegativeZ, new BrushFaceData
    {
        Texture = "WhitePixel", TextureScale = new Vector2(3, 4), TextureOffset = new(.25f, -.5f),
        SurfaceMode = ProjectShockGL.Rendering.SurfaceMode.Cutout, AlphaCutoff = .3f
    });
    box.Transform.Position = new(1, 2, 3);
    box.Transform.Rotation = Quaternion.CreateFromYawPitchRoll(.2f, .4f, .6f);
    box.Transform.Scale = new(-2, 3, .5f);
    box.Layer = 2; box.CollidesWith = 7;
    box.Collider!.Friction = 1.3f; box.Collider.SurfaceType = "Metal";
    box.EditorGroups.Add("Architecture");
    var folder = SceneFolders.Create("Structure");
    SceneFolders.MoveSelected(folder);
    SceneFolders.SetVisible(folder, false);
    var before = InspectorState.Capture(box);
    var guid = box.Guid;
    var index = Array.IndexOf(world.GetAllObjects(true), box);
    RecordInspector(box, "Name", () => box.Name = "Renamed");
    var renamed = InspectorState.Capture(box);
    var brush = SceneObjects.ConvertToBrush(box);
    Check(box.IsDestroyed && brush.Guid == guid && Selection.Object == brush && reference.Current == brush);
    Check(Array.IndexOf(world.GetAllObjects(true), brush) == index && !brush.IsEditorVisible);
    Check(SceneFolders.Capture().Single().ObjectIds.Contains(guid) && brush.EditorGroups.Contains("Architecture"));
    var data = brush.CaptureData();
    Check(data.Vertices.Length == 8 && data.Faces.Length == 6 && data.TextureScale == new Vector2(2));
    Check(data.Faces[5].Settings == box.CaptureFaces()[BrushFace.NegativeZ]);
    Check(data.Color.Equals(box.Color) && data.Lit == box.Lit && data.SurfaceMode == box.SurfaceMode);
    Check(brush.GetLocalBounds() == (new Vector3(-1, -1.5f, -2), new Vector3(1, 1.5f, 2)));
    Check(brush.Collider is ConvexCollider && brush.Collider.Friction == 1.3f && brush.Collider.SurfaceType == "Metal");
    var converted = InspectorState.Capture(brush);
    UndoRedo.Undo();
    Check(reference.Current is BrushBox && reference.Current.Guid == guid && InspectorState.Capture(reference.Current) == renamed);
    UndoRedo.Undo();
    Check(InspectorState.Capture(reference.Current) == before);
    UndoRedo.Redo(); UndoRedo.Redo();
    Check(reference.Current is Brush && InspectorState.Capture(reference.Current) == converted);
    SceneObjects.Delete(reference.Current); UndoRedo.Undo(); UndoRedo.Undo();
    Check(reference.Current is BrushBox && InspectorState.Capture(reference.Current) == renamed);
    UndoRedo.Redo(); UndoRedo.Redo();
    Check(reference.Current.IsDestroyed);
});

RunScene("Convert to Brush preserves movable mode, Rigidbody settings and reversible restoration", () =>
{
    foreach(var simulate in new[]{false,true})
    {
        EditorLevelManager.NewLevel();
        var box=(BrushBox)SceneObjects.Create(PlaceableType.BrushBox);
        box.Movable=true;box.SimulatePhysics=simulate;
        if(box.GetComponent<Rigidbody>() is {} body)
        {
            body.Mass=4;body.AngularDamping=1.5f;
            body.Constraints=RigidbodyConstraints.FreezeRotationX|RigidbodyConstraints.FreezeRotationZ;
        }
        box.Collider!.Friction=1.4f;box.Collider.SurfaceType="Metal";
        var before=InspectorState.Capture(box);
        UndoRedo.Clear();
        var reference=EditorObjectReference.Get(box);
        var brush=SceneObjects.ConvertToBrush(box);
        Check(brush.Movable && !brush.IsStatic && brush.SimulatePhysics==simulate);
        if(simulate)
        {
            var convertedBody=brush.GetComponent<Rigidbody>()!;
            Check(convertedBody.Mass==4 && convertedBody.AngularDamping==1.5f && convertedBody.Constraints==(RigidbodyConstraints.FreezeRotationX|RigidbodyConstraints.FreezeRotationZ));
        }
        Check(brush.Collider!.Friction==1.4f && brush.Collider.SurfaceType=="Metal");
        var after=InspectorState.Capture(brush);
        for(var i=0;i<3;i++)
        {
            UndoRedo.Undo();
            Check(reference.Current is BrushBox && InspectorState.Capture(reference.Current)==before);
            UndoRedo.Redo();Check(reference.Current is Brush && InspectorState.Capture(reference.Current)==after);
        }
    }
});

RunScene("Brush mobility and physics survive Inspector undo, levels, prefabs, duplication and Slice", () =>
{
    var brush=(Brush)SceneObjects.Create(PlaceableType.Brush);
    Check(brush.IsStatic && !brush.Movable && !brush.SimulatePhysics);
    var before=InspectorState.Capture(brush);
    RecordInspector(brush,"Physics",()=>
    {
        brush.SimulatePhysics=true;
        var body=brush.GetComponent<Rigidbody>()!;
        body.Mass=3;body.AngularDamping=2;body.Constraints=RigidbodyConstraints.FreezeRotation;
    });
    var after=InspectorState.Capture(brush);
    UndoRedo.Undo();Check(InspectorState.Capture(brush)==before && brush.GetComponent<Rigidbody>()==null);
    UndoRedo.Redo();Check(InspectorState.Capture(brush)==after && brush.Movable);
    var bodyInstance=brush.GetComponent<Rigidbody>();
    brush.SetData(brush.CaptureData());brush.SimulatePhysics=true;
    Check(brush.GetComponent<Rigidbody>()==bodyInstance);
    RecordInspector(brush,"Movable",()=>brush.Movable=false);
    Check(brush.IsStatic && !brush.SimulatePhysics && brush.GetComponent<Rigidbody>()==null);
    UndoRedo.Undo();Check(InspectorState.Capture(brush)==after);
    var level=JsonConvert.DeserializeObject<Level>(JsonConvert.SerializeObject(EditorLevelManager.CaptureLevel([brush]),JsonHelper.GetSettings()),JsonHelper.GetSettings())!;
    var loaded=(Brush)EditorLevelManager.CreatePlacement(level.Placeables.Single());
    Check(loaded.Movable && loaded.SimulatePhysics && loaded.GetComponent<Rigidbody>()!.Mass==3);
    var copy=(Brush)Prefab.InstantiateAll(new PrefabData {Placeables=level.Placeables},Game.Instance.World).Single();
    Check(copy.SimulatePhysics && copy.GetComponent<Rigidbody>()!.AngularDamping==2 && copy.GetComponent<Rigidbody>()!.Constraints==RigidbodyConstraints.FreezeRotation);
    var duplicate=(Brush)SceneObjects.Duplicate(brush);
    Check(duplicate.SimulatePhysics && duplicate.GetComponent<Rigidbody>()!.Mass==3);
    var parts=SceneObjects.Slice(brush,Vector3.Zero,Vector3.UnitX);
    Check(parts.All(p=>p.Movable && p.SimulatePhysics && p.GetComponent<Rigidbody>()!.Mass==3));
    UndoRedo.Undo();Check(InspectorState.Capture(brush)==after);
    var legacy=Newtonsoft.Json.Linq.JObject.FromObject(level.Placeables.Single(),JsonSerializer.Create(JsonHelper.GetSettings()));
    ((Newtonsoft.Json.Linq.JObject)legacy["ConvexBrush"]!).Remove("Movable");
    ((Newtonsoft.Json.Linq.JObject)legacy["ConvexBrush"]!).Remove("SimulatePhysics");
    var old=(Brush)EditorLevelManager.CreatePlacement(legacy.ToObject<Placeable>(JsonSerializer.Create(JsonHelper.GetSettings()))!);
    Check(old.IsStatic && !old.Movable && !old.SimulatePhysics && old.GetComponent<Rigidbody>()==null);
});
RunScene("Brush Inspector state, duplicate and folder visibility survive undo and redo", () =>
{
    var brush = (Brush)SceneObjects.Create(PlaceableType.Brush);
    var reference = EditorObjectReference.Get(brush);
    var folder = SceneFolders.Create("Brushes");
    SceneFolders.MoveSelected(folder);
    var before = InspectorState.Capture(brush);
    RecordInspector(brush, "Material", () => brush.SetData(brush.CaptureData() with
    {
        Color = new(.3f, .5f, .7f, 1), Lit = false, BackfaceCulling = false,
        TextureScale = new(2, 4), SurfaceMode = ProjectShockGL.Rendering.SurfaceMode.Cutout, AlphaCutoff = .2f
    }));
    var after = InspectorState.Capture(brush);
    UndoRedo.Undo(); Check(InspectorState.Capture(brush) == before);
    UndoRedo.Redo(); Check(InspectorState.Capture(brush) == after);
    Check(Editor.CanDuplicateSelection);
    var copy = (Brush)SceneObjects.Duplicate(brush);
    Check(copy.Guid != brush.Guid && copy.CaptureData().Faces[0].Id == brush.CaptureData().Faces[0].Id);
    Check(SceneFolders.Capture().Single().ObjectIds.Contains(copy.Guid));
    UndoRedo.Undo(); UndoRedo.Redo();
    SceneFolders.Select(folder); Check(Selection.Objects.Length == 2);
    SceneFolders.SetVisible(folder, false); Check(Selection.Objects.All(obj => !obj.IsEditorVisible));
    UndoRedo.Undo(); Check(Selection.Objects.All(obj => obj.IsEditorVisible));
    Selection.Object = brush;
    SceneObjects.Delete(brush); UndoRedo.Undo();
    Check(InspectorState.Capture(reference.Current) == after);
});

RunScene("SceneView picks Brush bounds, cycles overlapping brushes and respects folder visibility", () =>
{
    var camera = ProjectShockGL.Rendering.Camera.Active;
    var transform = TransformState.Capture(camera.Transform);
    var aspect = camera.AspectRatio;
    var orthographic = camera.Orthographic;
    try
    {
        camera.Transform.Position = Vector3.Zero;
        camera.Transform.Rotation = Quaternion.Identity;
        camera.AspectRatio = 800f / 600f;
        camera.Orthographic = false;
        var near = SceneObjects.Create(PlaceableType.Brush, position: new Vector3(0, 0, -3));
        var far = SceneObjects.Create(PlaceableType.Brush, position: new Vector3(0, 0, -6));
        var folder = SceneFolders.Create("Far brush");
        SceneFolders.MoveSelected(folder);
        Selection.Object = null;
        ObjectPicker.PickAt(new(400, 300), new(800, 600)); Check(Selection.Object == near);
        ObjectPicker.PickAt(new(402, 300), new(800, 600)); Check(Selection.Object == far);
        ObjectPicker.PickAt(new(400, 300), new(800, 600)); Check(Selection.Object == near);
        SceneFolders.SetVisible(folder, false);
        ObjectPicker.PickAt(new(400, 300), new(800, 600)); Check(Selection.Object == near);
        ObjectPicker.PickAt(new(400, 300), new(800, 600), true); Check(Selection.Objects.Length == 0);
    }
    finally
    {
        transform.Apply(camera.Transform);
        camera.AspectRatio = aspect;
        camera.Orthographic = orthographic;
    }
});

RunScene("Brush face editing validates convexity, preserves IDs and settings and survives restored-object history", () =>
{
    var brush = (Brush)SceneObjects.Create(PlaceableType.Brush);
    var reference = EditorObjectReference.Get(brush);
    brush.Transform.Scale = new(-2, 3, .5f);
    brush.Transform.Rotation = Quaternion.CreateFromYawPitchRoll(.4f, .2f, .1f);
    var before = brush.CaptureData();
    var face = before.Faces[0];
    BrushShapeEditor.SetMode(BrushShapeMode.Faces);
    BrushShapeEditor.Select(brush, face.Id);
    var screen = new Vector2(1280, 768);
    var eye = new Vector3(5, 4, 6);
    var forward = Vector3.Normalize(-eye);
    var vp = Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY) * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, screen.X / screen.Y, .1f, 100);
    var pivot = face.VertexIds.Aggregate(Vector3.Zero, (sum, id) => sum + brush.Transform.TransformPoint(before.Vertices.Single(vertex => vertex.Id == id).Position)) / face.VertexIds.Length;
    GizmoMath.Project(pivot, vp, screen, out var mouse);
    var worldDelta = Vector3.TransformNormal(new Vector3(.25f, 0, 0), brush.Transform.GetModelMatrix());
    Check(BrushShapeEditor.BeginDrag(brush, Vector3.Normalize(worldDelta), mouse, forward, vp, screen));
    Check(BrushShapeEditor.ApplyDelta(worldDelta));
    var after = brush.CaptureData();
    Check(after.Vertices.Where(vertex => face.VertexIds.Contains(vertex.Id)).All(vertex => Math.Abs(vertex.Position.X - .75f) < .0001f));
    Check(JsonConvert.SerializeObject(after.Faces) == JsonConvert.SerializeObject(before.Faces));
    Check(brush.Collider is ConvexCollider && brush.GetLocalBounds().max.X > .74f);
    Check(!BrushShapeEditor.ApplyDelta(worldDelta * -4) && BrushShapeEditor.Error != null);
    Check(brush.CaptureData().Vertices.SequenceEqual(after.Vertices));
    BrushShapeEditor.Commit();
    UndoRedo.Undo(); Check(brush.CaptureData().Vertices.SequenceEqual(before.Vertices));
    UndoRedo.Redo(); Check(brush.CaptureData().Vertices.SequenceEqual(after.Vertices));
    SceneObjects.Delete(brush); UndoRedo.Undo(); UndoRedo.Undo();
    Check(((Brush)reference.Current).CaptureData().Vertices.SequenceEqual(before.Vertices));
    UndoRedo.Redo(); Check(((Brush)reference.Current).CaptureData().Vertices.SequenceEqual(after.Vertices));
    BrushShapeEditor.SetMode(BrushShapeMode.Object);
});

RunScene("Brush face Local axes average world-space area normals and use the last selected opposite face", () =>
{
    var brush=(Brush)SceneObjects.Create(PlaceableType.Brush);
    brush.SetData(BrushData.CreateBox(new Vector3(2,4,6)));
    brush.Transform.Scale=new(2,3,-.5f);
    brush.Transform.Rotation=Quaternion.CreateFromYawPitchRoll(.3f,.4f,.5f);
    var data=brush.CaptureData();
    var oldLocal=ObjectManipulator.Local;
    try
    {
        BrushShapeEditor.SetMode(BrushShapeMode.Faces);
        ObjectManipulator.Local=true;
        BrushShapeEditor.Select(brush,data.Faces[0].Id);
        var axes=BrushShapeEditor.GetAxes(brush);
        var x=Vector3.Transform(Vector3.UnitX,brush.Transform.Rotation);
        var y=Vector3.Transform(Vector3.UnitY,brush.Transform.Rotation);
        var z=Vector3.Transform(-Vector3.UnitZ,brush.Transform.Rotation);
        Check(Vector3.Distance(axes[2],x)<.00001f);
        BrushShapeEditor.Select(brush,data.Faces[2].Id,true);
        axes=BrushShapeEditor.GetAxes(brush);
        Check(Vector3.Distance(axes[2],Vector3.Normalize(x*36+y*12))<.00001f);
        Check(Math.Abs(Vector3.Dot(axes[0],axes[2]))<.00001f && Math.Abs(Vector3.Dot(axes[1],axes[2]))<.00001f);
        Check(Vector3.Dot(Vector3.Cross(axes[0],axes[1]),axes[2])>.9999f);
        BrushShapeEditor.Select(brush,data.Faces[4].Id);
        Check(Vector3.Distance(BrushShapeEditor.GetAxes(brush)[2],z)<.00001f);
        BrushShapeEditor.Select(brush,data.Faces[0].Id);
        BrushShapeEditor.Select(brush,data.Faces[1].Id,true);
        Check(Vector3.Distance(BrushShapeEditor.GetAxes(brush)[2],-x)<.00001f);
        BrushShapeEditor.Select(brush,data.Faces[1].Id,true);
        Check(Vector3.Distance(BrushShapeEditor.GetAxes(brush)[2],x)<.00001f);
        ObjectManipulator.Local=false;
        Check(BrushShapeEditor.GetAxes(brush).SequenceEqual(new[]{Vector3.UnitX,Vector3.UnitY,Vector3.UnitZ}));
    }
    finally { ObjectManipulator.Local=oldLocal;BrushShapeEditor.SetMode(BrushShapeMode.Object); }
});

RunScene("Moving a Brush face rebuilds nonplanar neighbours and preserves materials, undo and cancellation", () =>
{
    var brush=(Brush)SceneObjects.Create(PlaceableType.Brush);
    var box=BrushData.CreateBox();
    var hull=BrushHull.Rebuild(box,box.Vertices.Select((v,i)=>i==6?v with {Position=v.Position+new Vector3(.3f,.2f,.1f)}:v).ToArray());
    hull=hull with { Faces=hull.Faces.Select((f,i)=>f with {Settings=new BrushFaceData
    {TextureScale=new Vector2(i+1),TextureOffset=new Vector2(i*.1f),AlphaCutoff=.25f}}).ToArray() };
    var delta=new Vector3(.15f,.08f,-.1f);
    BrushPolygonData? selected=null;
    foreach(var face in hull.Faces)
    {
        var candidate=hull with {Vertices=hull.Vertices.Select(v=>face.VertexIds.Contains(v.Id)?v with {Position=v.Position+delta}:v).ToArray()};
        try { candidate.Validate(); }
        catch(InvalidDataException) { selected=face;break; }
    }
    Check(selected!=null);
    brush.SetData(hull);
    var before=JsonConvert.SerializeObject(brush.CaptureData());
    BrushShapeEditor.SetMode(BrushShapeMode.Faces);
    BrushShapeEditor.Select(brush,selected!.Id);
    var screen=new Vector2(1280,768);var eye=new Vector3(5,4,6);var forward=Vector3.Normalize(-eye);
    var vp=Matrix4x4.CreateLookAt(eye,Vector3.Zero,Vector3.UnitY)*Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/3,screen.X/screen.Y,.1f,100);
    var pivot=selected.VertexIds.Aggregate(Vector3.Zero,(sum,id)=>sum+hull.Vertices.Single(v=>v.Id==id).Position)/selected.VertexIds.Length;
    GizmoMath.Project(pivot,vp,screen,out var mouse);
    Check(BrushShapeEditor.BeginDrag(brush,Vector3.Normalize(delta),mouse,forward,vp,screen));
    Check(BrushShapeEditor.ApplyDelta(delta));
    var after=JsonConvert.SerializeObject(brush.CaptureData());
    Check(before!=after);
    Check(brush.CaptureData().Faces.All(f=>hull.Faces.Any(old=>old.Settings==f.Settings)));
    brush.CaptureData().Validate();
    BrushShapeEditor.Cancel();Check(JsonConvert.SerializeObject(brush.CaptureData())==before);
    Check(BrushShapeEditor.BeginDrag(brush,Vector3.Normalize(delta),mouse,forward,vp,screen));
    Check(BrushShapeEditor.ApplyDelta(delta));BrushShapeEditor.Commit();
    UndoRedo.Undo();Check(JsonConvert.SerializeObject(brush.CaptureData())==before);
    UndoRedo.Redo();Check(JsonConvert.SerializeObject(brush.CaptureData())==after);
    var reference=EditorObjectReference.Get(brush);
    SceneObjects.Delete(brush);UndoRedo.Undo();UndoRedo.Undo();
    Check(JsonConvert.SerializeObject(((Brush)reference.Current).CaptureData())==before);
    BrushShapeEditor.SetMode(BrushShapeMode.Object);
});
RunScene("Brush vertex editing rebuilds corners, supports multiple points, cancels and records only real changes", () =>
{
    var brush = (Brush)SceneObjects.Create(PlaceableType.Brush);
    var before = brush.CaptureData();
    var screen = new Vector2(1280, 768);
    var eye = new Vector3(5, 4, 6);
    var forward = Vector3.Normalize(-eye);
    var vp = Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY) * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, screen.X / screen.Y, .1f, 100);
    BrushShapeEditor.SetMode(BrushShapeMode.Vertices);
    BrushShapeEditor.Select(brush, before.Vertices[2].Id);
    GizmoMath.Project(before.Vertices[2].Position, vp, screen, out var mouse);
    UndoRedo.Clear();
    Check(BrushShapeEditor.BeginDrag(brush, Vector3.UnitY, mouse, forward, vp, screen));
    Check(BrushShapeEditor.ApplyDelta(Vector3.UnitY * .25f));
    Check(brush.CaptureData().Faces.Length > before.Faces.Length);
    var rebuilt = JsonConvert.SerializeObject(brush.CaptureData());
    Check(BrushShapeEditor.ApplyDelta(Vector3.Zero));
    Check(JsonConvert.SerializeObject(brush.CaptureData()) == JsonConvert.SerializeObject(before));
    Check(BrushShapeEditor.ApplyDelta(Vector3.UnitY * .25f));
    BrushShapeEditor.Commit(); Check(UndoRedo.CanUndo);
    UndoRedo.Undo(); Check(brush.CaptureData().Vertices.SequenceEqual(before.Vertices));
    UndoRedo.Redo(); Check(JsonConvert.SerializeObject(brush.CaptureData()) == rebuilt);
    UndoRedo.Undo(); UndoRedo.Clear();
    BrushShapeEditor.Select(brush, before.Vertices[3].Id, true);
    GizmoMath.Project(new Vector3(0, .5f, -.5f), vp, screen, out mouse);
    Check(BrushShapeEditor.BeginDrag(brush, Vector3.UnitY, mouse, forward, vp, screen));
    Check(BrushShapeEditor.ApplyDelta(Vector3.UnitY * .25f));
    Check(brush.CaptureData().Vertices[2].Position.Y == .75f && brush.CaptureData().Vertices[3].Position.Y == .75f);
    BrushShapeEditor.Cancel();
    Check(brush.CaptureData().Vertices.SequenceEqual(before.Vertices) && !UndoRedo.CanUndo);
    Check(BrushShapeEditor.BeginDrag(brush, Vector3.UnitY, mouse, forward, vp, screen));
    GizmoMath.Project(new Vector3(0, .78f, -.5f), vp, screen, out var end);
    var step = SceneGrid.Step;
    try { SceneGrid.Step = .1f; BrushShapeEditor.ApplyDrag(end, vp, screen, true); }
    finally { SceneGrid.Step = step; }
    BrushShapeEditor.Commit();
    Check(Math.Abs(brush.CaptureData().Vertices[2].Position.Y - .8f) < .001f);
    UndoRedo.Undo(); Check(brush.CaptureData().Vertices.SequenceEqual(before.Vertices));
    BrushShapeEditor.SetMode(BrushShapeMode.Object);
});

RunScene("Rebuilt Brush topology and face settings survive level data and prefab copies", () =>
{
    var source = (Brush)SceneObjects.Create(PlaceableType.Brush);
    var data = source.CaptureData();
    data = data with { Faces = data.Faces.Select((face, i) => face with { Settings = new BrushFaceData
    { TextureOffset = new Vector2(i*.1f), TextureScale = new Vector2(i+1), AlphaCutoff = .25f } }).ToArray() };
    var points = data.Vertices.Select((vertex,i) => i == 6 ? vertex with { Position = vertex.Position + new Vector3(.3f,.2f,.1f) } : vertex).ToArray();
    source.SetData(BrushHull.Rebuild(data,points));
    var expected = JsonConvert.SerializeObject(source.CaptureData());
    var level = JsonConvert.DeserializeObject<Level>(JsonConvert.SerializeObject(EditorLevelManager.CaptureLevel([source]), JsonHelper.GetSettings()), JsonHelper.GetSettings())!;
    level.Validate();
    var restored = (Brush)EditorLevelManager.CreatePlacement(level.Placeables.Single());
    Check(JsonConvert.SerializeObject(restored.CaptureData()) == expected);
    var prefab = JsonConvert.DeserializeObject<PrefabData>(JsonConvert.SerializeObject(new PrefabData { Placeables = level.Placeables }, JsonHelper.GetSettings()), JsonHelper.GetSettings())!;
    var copy = (Brush)Prefab.InstantiateAll(prefab, Game.Instance.World).Single();
    Check(JsonConvert.SerializeObject(copy.CaptureData()) == expected && copy.Guid != source.Guid);
    Check(ProjectShockGL.Rendering.BrushMesh.Build(copy.CaptureData(), new Vector3(-2,3,.5f)).Length > 6);
});
RunScene("Brush Texture rays pick polygons and Fit preserves settings with mirrored nonuniform scale", () =>
{
    var brush = (Brush)SceneObjects.Create(PlaceableType.Brush);
    var original = brush.CaptureData();
    brush.SetData(BrushHull.Rebuild(original, original.Vertices.Select((v,i) => i == 6
        ? v with { Position = v.Position + new Vector3(.3f,.2f,.1f) } : v).ToArray()));
    brush.Transform.Position = new(2, 1, -3);
    brush.Transform.Rotation = Quaternion.CreateFromYawPitchRoll(.3f,.2f,.4f);
    brush.Transform.Scale = new(-2,3,.5f);
    var data = brush.CaptureData();
    var face = data.Faces.First(f => f.VertexIds.Length == 3);
    var points = face.VertexIds.Select(id => brush.Transform.TransformPoint(data.Vertices.Single(v => v.Id == id).Position)).ToArray();
    var center = points.Aggregate(Vector3.Zero,(sum,p)=>sum+p)/points.Length;
    var normal = Vector3.Normalize(Vector3.Cross(points[1]-points[0],points[2]-points[0]));
    if(Vector3.Dot(normal, center-brush.Transform.Position)<0) normal=-normal;
    Check(BrushTextureWindow.RayFace(brush,center+normal*3,-normal,5,out var distance,out var picked));
    Check(picked == face.Id && Math.Abs(distance-3)<.001f);
    Check(!BrushTextureWindow.RayFace(brush,center+normal*3,-normal,2,out _,out _));
    var settings = new BrushFaceData { Texture = "WhitePixel", TextureOffset = new(.2f,.3f), TextureScale = new(2,3),
        SurfaceMode = ProjectShockGL.Rendering.SurfaceMode.Cutout, AlphaCutoff = .25f };
    var before = InspectorState.Capture(brush);
    BrushTextureWindow.Apply(brush, face.Id, settings,"Settings");
    var after = InspectorState.Capture(brush);
    var fit = BrushTextureWindow.Fit(brush,face.Id);
    Check(fit.Texture == settings.Texture && fit.SurfaceMode == settings.SurfaceMode && fit.AlphaCutoff == .25f);
    BrushTextureWindow.Apply(brush,face.Id,fit,"Fit");
    var mesh = ProjectShockGL.Rendering.BrushMesh.Build(brush.CaptureData(),brush.Transform.Scale).Single(f=>f.FaceId==face.Id);
    var uv = Enumerable.Range(0,mesh.Vertices.Length/8).Select(i=>new Vector2(mesh.Vertices[i*8+6],mesh.Vertices[i*8+7])).ToArray();
    Check(Math.Abs(uv.Max(p=>p.X)-1)<.0001f && Math.Abs(uv.Max(p=>p.Y)-1)<.0001f && uv.Min(p=>p.X)==0 && uv.Min(p=>p.Y)==0);
    UndoRedo.Undo(); Check(InspectorState.Capture(brush)==after);
    UndoRedo.Undo(); Check(InspectorState.Capture(brush)==before);
    UndoRedo.Redo(); UndoRedo.Redo();
    var reference = EditorObjectReference.Get(brush);
    SceneObjects.Delete(brush); UndoRedo.Undo(); UndoRedo.Undo();
    Check(InspectorState.Capture(reference.Current)==after);
    UndoRedo.Redo();
    var restored = (Brush)reference.Current;
    BrushTextureWindow.Apply(restored,face.Id,null,"Reset");
    Check(restored.CaptureData().Faces.Single(f=>f.Id==face.Id).Settings == new BrushFaceData());
});
RunScene("Brush Slice is one reversible action retaining identity, folders, collider settings and old history", () =>
{
    var world=Game.Instance.World;
    var brush=(Brush)SceneObjects.Create(PlaceableType.Brush);
    var reference=EditorObjectReference.Get(brush);
    brush.Name="Hull"; brush.Transform.Position=new(1,2,3);brush.Transform.Scale=new(-2,3,.5f);
    brush.Transform.Rotation=Quaternion.CreateFromYawPitchRoll(.2f,.3f,.4f);
    brush.Collider!.Friction=1.2f;brush.Collider.SurfaceType="Metal";brush.Layer=2;brush.CollidesWith=7;
    brush.EditorGroups.Add("Architecture");
    var folder=SceneFolders.Create("Sliced brushes");SceneFolders.MoveSelected(folder);
    RecordInspector(brush,"Name",()=>brush.Name="RenamedHull");
    var before=InspectorState.Capture(brush);
    var parts=SceneObjects.Slice(brush,Vector3.Zero,new Vector3(1,1,0));
    Check(parts.Length==2 && parts[0]==brush && brush.Name=="RenamedHull");
    Check(parts[1].Name!=brush.Name && parts[1].Guid!=brush.Guid);
    var otherReference=EditorObjectReference.Get(parts[1]);
    Check(parts.All(p=>p.Collider is ConvexCollider && p.Collider.Friction==1.2f && p.Collider.SurfaceType=="Metal" && p.Layer==2 && p.CollidesWith==7));
    Check(parts.All(p=>p.Transform.Position==brush.Transform.Position && p.Transform.Rotation==brush.Transform.Rotation && p.Transform.Scale==brush.Transform.Scale));
    Check(SceneFolders.Capture().Single().ObjectIds.Length==2);
    var after=parts.Select(InspectorState.Capture).ToArray();
    UndoRedo.Undo();Check(world.GetAllObjects(true).Length==1 && InspectorState.Capture(brush)==before && Selection.Object==brush);
    UndoRedo.Undo();Check(brush.Name=="Hull");UndoRedo.Redo();UndoRedo.Redo();
    Check(InspectorState.Capture(reference.Current)==after[0] && InspectorState.Capture(otherReference.Current)==after[1]);
    SceneObjects.Delete(reference.Current);UndoRedo.Undo();UndoRedo.Undo();
    Check(reference.Current is Brush && InspectorState.Capture(reference.Current)==before && otherReference.Current.IsDestroyed);
    UndoRedo.Redo();Check(Selection.Objects.Length==2 && !otherReference.Current.IsDestroyed);
    var level=EditorLevelManager.CaptureCurrentLevel();level.Validate();
    Check(level.Placeables.Length==2 && level.Folders.Single().ObjectIds.Length==2);
});
RunScene("Slice Clip keeps the chosen half on the original Brush and preserves identity, physics, folders and Undo", () =>
{
    foreach(var keepPositive in new[]{false,true})
    {
        var brush=(Brush)SceneObjects.Create(PlaceableType.Brush);
        brush.Name="Clipped"+keepPositive;brush.Movable=true;brush.SimulatePhysics=true;
        brush.GetComponent<Rigidbody>()!.Mass=2.5f;
        brush.Transform.Position=new(2,1,-1);brush.Transform.Scale=new(-2,3,.5f);
        var folder=SceneFolders.Create("Clip folder");SceneFolders.MoveSelected(folder);
        var id=brush.Guid;
        var before=InspectorState.Capture(brush);UndoRedo.Clear();
        var reference=EditorObjectReference.Get(brush);
        var result=SceneObjects.Slice(brush,Vector3.Zero,Vector3.UnitX,BrushSliceMode.Clip,keepPositive);
        Check(result.Length==1 && result[0]==brush && brush.Guid==id && brush.Name=="Clipped"+keepPositive);
        Check(brush.Movable && brush.SimulatePhysics && brush.GetComponent<Rigidbody>()!.Mass==2.5f);
        Check(brush.CaptureData().Vertices.All(v=>keepPositive?v.Position.X>=0:v.Position.X<=0));
        Check(SceneFolders.Capture().Single(f=>f.Id==folder).ObjectIds.Contains(brush.Guid));
        var after=InspectorState.Capture(brush);
        UndoRedo.Undo();Check(InspectorState.Capture(brush)==before);
        UndoRedo.Redo();Check(InspectorState.Capture(brush)==after);
        SceneObjects.Delete(brush);UndoRedo.Undo();UndoRedo.Undo();
        Check(reference.Current is Brush && InspectorState.Capture(reference.Current)==before);
        UndoRedo.Redo();Check(InspectorState.Capture(reference.Current)==after);
    }
});
RunScene("Slice Insert Vertices persists through map and prefab data, shape editing, cancellation and Undo", () =>
{
    var brush=(Brush)SceneObjects.Create(PlaceableType.Brush);
    var original=brush.CaptureData();var before=InspectorState.Capture(brush);var id=brush.Guid;
    UndoRedo.Clear();
    var result=SceneObjects.Slice(brush,Vector3.Zero,Vector3.UnitX,BrushSliceMode.InsertVertices);
    var inserted=brush.CaptureData();var after=InspectorState.Capture(brush);
    Check(result.Length==1 && result[0]==brush && brush.Guid==id && inserted.Vertices.Length==12);
    Check(Game.Instance.World.GetAllObjects(true).Length==1);
    UndoRedo.Undo();Check(InspectorState.Capture(brush)==before);
    UndoRedo.Redo();Check(InspectorState.Capture(brush)==after);
    var screen=new Vector2(1280,768);var eye=new Vector3(5,4,6);var forward=Vector3.Normalize(-eye);
    var vp=Matrix4x4.CreateLookAt(eye,Vector3.Zero,Vector3.UnitY)*Matrix4x4.CreatePerspectiveFieldOfView(1.1f,screen.X/screen.Y,.1f,100);
    BrushShapeEditor.SetMode(BrushShapeMode.Vertices);
    var corner=original.Vertices[6];BrushShapeEditor.Select(brush,corner.Id);
    GizmoMath.Project(corner.Position,vp,screen,out var mouse);
    Check(BrushShapeEditor.BeginDrag(brush,Vector3.UnitX,mouse,forward,vp,screen));
    Check(BrushShapeEditor.ApplyDelta(Vector3.UnitX*.3f));
    Check(inserted.Vertices.Where(v=>v.PreserveOnEdit).All(v=>brush.CaptureData().Vertices.Any(p=>p.Id==v.Id)));
    BrushShapeEditor.Cancel();Check(InspectorState.Capture(brush)==after);
    Check(BrushShapeEditor.BeginDrag(brush,Vector3.UnitX,mouse,forward,vp,screen));
    Check(BrushShapeEditor.ApplyDelta(Vector3.UnitX*.3f));BrushShapeEditor.Commit();
    var edited=InspectorState.Capture(brush);
    UndoRedo.Undo();Check(InspectorState.Capture(brush)==after);UndoRedo.Redo();Check(InspectorState.Capture(brush)==edited);
    BrushShapeEditor.SetMode(BrushShapeMode.Object);
    var level=JsonConvert.DeserializeObject<Level>(JsonConvert.SerializeObject(EditorLevelManager.CaptureLevel([brush]),JsonHelper.GetSettings()),JsonHelper.GetSettings())!;
    level.Validate();
    var copy=(Brush)Prefab.InstantiateAll(new PrefabData{Placeables=level.Placeables},Game.Instance.World).Single();
    Check(JsonConvert.SerializeObject(copy.CaptureData())==JsonConvert.SerializeObject(brush.CaptureData()));
});
RunScene("Orthographic Slice line defines a plane along Top Front and Side depth with signed scale", () =>
{
    var brush=(Brush)SceneObjects.Create(PlaceableType.Brush);
    brush.Transform.Position=new(2,1,-1);
    brush.Transform.Scale=new(-2,3,.5f);
    brush.Transform.Rotation=Quaternion.CreateFromYawPitchRoll(.3f,.4f,.1f);
    var centre=brush.Transform.Position;
    var screen=new Vector2(1280,768);
    foreach(var axis in new[]{Vector3.UnitY,Vector3.UnitZ,Vector3.UnitX})
    {
        var forward=-axis;
        var up=axis==Vector3.UnitY ? -Vector3.UnitZ : Vector3.UnitY;
        var right=Vector3.Normalize(Vector3.Cross(forward,up));
        var vp=Matrix4x4.CreateLookAt(centre+axis*10,centre,up)*Matrix4x4.CreateOrthographic(10,6,.1f,100);
        var a=centre-right*2-up;
        var b=centre+right*2+up;
        GizmoMath.Project(a,vp,screen,out var start);GizmoMath.Project(b,vp,screen,out var end);
        var plane=BrushSliceWindow.PlaneFromLine(brush,start,end,screen,vp,forward,false);
        Check(Matrix4x4.Invert(brush.Transform.GetModelMatrix(),out var inverse));
        var localA=Vector3.Transform(a,inverse);var localB=Vector3.Transform(b,inverse);
        var localDepth=Vector3.TransformNormal(forward,inverse);
        Check(Math.Abs(Vector3.Dot(localA-plane.Point,plane.Normal))<.0001f);
        Check(Math.Abs(Vector3.Dot(localB-plane.Point,plane.Normal))<.0001f);
        Check(Math.Abs(Vector3.Dot(localDepth,plane.Normal))<.0001f);
        var halves=BrushSlice.Split(brush.CaptureData(),plane.Point,plane.Normal);
        halves.Negative.Validate();halves.Positive.Validate();
    }
});
RunScene("Invalid Slice leaves the scene, selection and undo history intact", () =>
{
    var brush=(Brush)SceneObjects.Create(PlaceableType.Brush);
    var before=InspectorState.Capture(brush);UndoRedo.Clear();
    Throws(()=>SceneObjects.Slice(brush,Vector3.UnitX,Vector3.UnitX));
    Check(!UndoRedo.CanUndo && Selection.Object==brush && InspectorState.Capture(brush)==before);
    Check(Game.Instance.World.GetAllObjects(true).Length==1);
});
RunScene("Brush gizmo move, rotation and scale support undo and cancellation", () =>
{
    var brush = (Brush)SceneObjects.Create(PlaceableType.Brush);
    UndoRedo.Clear();
    var screen = new Vector2(1280, 768);
    var eye = new Vector3(5, 4, 6);
    var vp = Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY) * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, screen.X / screen.Y, .1f, 100);
    var forward = Vector3.Normalize(-eye);
    ObjectManipulator.Local = false;
    ObjectManipulator.Mode = ManipulationMode.Move;
    GizmoMath.Project(Vector3.UnitX, vp, screen, out var start);
    GizmoMath.Project(Vector3.UnitX * 2, vp, screen, out var end);
    ObjectManipulator.BeginDrag(brush, 0, start, 2, forward, vp, screen);
    ObjectManipulator.ApplyDrag(end, vp, screen, false); ObjectManipulator.Commit();
    Check(Vector3.Distance(brush.Transform.Position, Vector3.UnitX) < .001f);
    UndoRedo.Undo(); Check(brush.Transform.Position == Vector3.Zero);
    ObjectManipulator.Mode = ManipulationMode.Rotate;
    GizmoMath.Project(Vector3.UnitY, vp, screen, out end);
    ObjectManipulator.BeginDrag(brush, 2, start, 1, forward, vp, screen);
    ObjectManipulator.ApplyDrag(end, vp, screen, false); ObjectManipulator.Commit();
    Check(brush.Transform.Rotation != Quaternion.Identity);
    UndoRedo.Undo(); Check(brush.Transform.Rotation == Quaternion.Identity);
    ObjectManipulator.Mode = ManipulationMode.Scale;
    ObjectManipulator.BeginDrag(brush, 3, Vector2.Zero, 2, forward, vp, screen);
    ObjectManipulator.ApplyDrag(new Vector2(100, 0), vp, screen, false);
    Check(brush.Transform.Scale.X > 2);
    ObjectManipulator.Cancel(); Check(brush.Transform.Scale == Vector3.One);
    ObjectManipulator.Mode = ManipulationMode.Move;
});

RunScene("Creation of entity, geometry and BrushBox is undoable, repeatable and preserves selection", () =>
{
    var world = Game.Instance.World;
    var previous = Entity.Create("Check")!;
    previous.Name = "previous";
    Selection.Object = previous;
    foreach (var (type,path) in new[] { (PlaceableType.Entity,"Check"), (PlaceableType.Geometry,"Box"), (PlaceableType.BrushBox,""), (PlaceableType.Brush,"") })
    {
        var created = SceneObjects.Create(type,path);
        var reference = EditorObjectReference.Get(created);
        var originalState = InspectorState.Capture(created);
        var originalName = created.Name;
        world.Update(0,simulate:false);
        UndoRedo.Undo();
        Check(created.IsDestroyed && Selection.Object == previous && world.GetAllObjects(true).Length == 1);
        UndoRedo.Redo();
        var restored = reference.Current;
        Check(!ReferenceEquals(created,restored) && !restored.IsDestroyed && Selection.Object == restored);
        Check(restored.Name == originalName && InspectorState.Capture(restored) == originalState);
        UndoRedo.Undo();
    }
});

RunScene("Delete undo keeps order, dirty state and deferred Start for active and pending placements", () =>
{
    foreach (var activate in new[] { false,true })
    {
        EditorLevelManager.NewLevel();
        var world = Game.Instance.World;
        var first = SceneObjects.Create(PlaceableType.Entity,"Check");
        var middle = SceneObjects.Create(PlaceableType.Entity,"Check");
        var last = SceneObjects.Create(PlaceableType.Entity,"Check");
        var reference = EditorObjectReference.Get(middle);
        middle.Transform.Position = new Vector3(2,3,4);
        middle.Transform.Rotation = Quaternion.CreateFromYawPitchRoll(0.2f,0.3f,0.4f);
        if (activate) world.Update(0,simulate:false);
        var path = Path.Combine(testRoot, "delete-order-" + activate + ".level");
        EditorLevelManager.SaveCurrentLevel(path);
        var before = JsonConvert.SerializeObject(EditorLevelManager.CaptureCurrentLevel(),JsonHelper.GetSettings());
        SceneObjects.Delete(middle);
        Check(middle.IsDestroyed && EditorLevelManager.IsDirty);
        UndoRedo.Undo();
        var restored = (CheckEntity)reference.Current;
        Check(world.GetAllObjects(true).SequenceEqual(new[] { first,restored,last }));
        Check(Selection.Object == restored && restored.Starts == 0);
        Check(JsonConvert.SerializeObject(EditorLevelManager.CaptureCurrentLevel(),JsonHelper.GetSettings()) == before);
        EditorLevelManager.RefreshDirty();
        Check(!EditorLevelManager.IsDirty && Physics.OverlapSphereAll(Vector3.Zero,100,Layers.Everything).Length == 3);
        world.Update(0,simulate:false);
        Check(restored.Starts == 0 && world.GetAllObjects().Contains(restored));
        UndoRedo.Redo();
        EditorLevelManager.RefreshDirty();
        Check(restored.IsDestroyed && EditorLevelManager.IsDirty);
        UndoRedo.Undo();
        Check(world.GetAllObjects(true)[1] == reference.Current && reference.Current != restored);
    }
});

RunScene("Older Inspector and gizmo actions follow the restored instance through full undo/redo chains", () =>
{
    var world = Game.Instance.World;
    var obj = (CheckEntity)SceneObjects.Create(PlaceableType.Entity,"Check");
    var reference = EditorObjectReference.Get(obj);
    var originalName = obj.Name;
    RecordInspector(obj,"Number",()=>obj.Number=5);
    var size = new Vector2(1280,768);
    var eye = new Vector3(5,4,6);
    var forward = Vector3.Normalize(-eye);
    var vp = Matrix4x4.CreateLookAt(eye,Vector3.Zero,Vector3.UnitY) * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/3,size.X/size.Y,0.1f,100);
    ObjectManipulator.Mode = ManipulationMode.Move;
    ObjectManipulator.Local = false;
    Check(GizmoMath.Project(Vector3.UnitX,vp,size,out var start));
    Check(GizmoMath.Project(Vector3.UnitX*1.6f,vp,size,out var end));
    ObjectManipulator.BeginDrag(obj,0,start,2,forward,vp,size);
    ObjectManipulator.ApplyDrag(end,vp,size,false);
    ObjectManipulator.Commit();
    var moved = obj.Transform.Position;
    Check(moved.Length()>0.1f);
    RecordInspector(obj,"Name",()=>obj.Name="renamed");
    SceneObjects.Delete(obj);
    for (var cycle=0; cycle<3; cycle++)
    {
        UndoRedo.Undo();
        Check(reference.Current is CheckEntity { Number:5, Name:"renamed" });
        UndoRedo.Undo();
        Check(reference.Current.Name==originalName && reference.Current.Transform.Position==moved);
        UndoRedo.Undo();
        Check(reference.Current.Transform.Position==Vector3.Zero);
        UndoRedo.Undo();
        Check(((CheckEntity)reference.Current).Number==0);
        UndoRedo.Undo();
        Check(world.GetAllObjects(true).Length==0 && !UndoRedo.CanUndo);
        UndoRedo.Redo();
        Check(reference.Current.Name==originalName);
        UndoRedo.Redo();
        Check(((CheckEntity)reference.Current).Number==5);
        UndoRedo.Redo();
        Check(reference.Current.Transform.Position==moved);
        UndoRedo.Redo();
        Check(reference.Current.Name=="renamed");
        UndoRedo.Redo();
        Check(world.GetAllObjects(true).Length==0 && !UndoRedo.CanRedo);
    }
});

RunScene("Map GUIDs survive reopening, and legacy maps get distinct IDs", () =>
{
    var path = Path.Combine(testRoot, $"ObjectIds-{Guid.NewGuid():N}.level");
    try
    {
        File.WriteAllText(path, """
            {"Placeables":[{"Type":1,"Path":"Check","Name":"entity"},
                           {"Type":0,"Path":"Box","Name":"geometry"},
                           {"Type":2,"Name":"brush"}]}
            """);
        EditorLevelManager.OpenLevel(path);

        var world = Game.Instance.World;
        var ids = world.GetAllObjects(true).Select(obj => obj.Guid).ToArray();
        Check(ids.Length == 3 && ids.Distinct().Count() == 3 && !ids.Contains(Guid.Empty));

        EditorLevelManager.SaveCurrentLevel(path);
        Check(EditorLevelManager.ReadLevel(path).Placeables.Select(placement => placement.Guid!.Value).SequenceEqual(ids));
        EditorLevelManager.OpenLevel(path);
        Check(world.GetAllObjects(true).Select(obj => obj.Guid).SequenceEqual(ids));
        Check(world.Find<CheckEntity>()!.GuidSeenInCreate == ids[0]);

        var previous = LevelManager.ActiveLevel;
        Throws(() => LevelManager.Load(new Level { Placeables = [
            new Placeable { Type = PlaceableType.BrushBox, Guid = ids[0] },
            new Placeable { Type = PlaceableType.BrushBox, Guid = ids[0] }
        ] }));
        Check(LevelManager.ActiveLevel == previous && world.GetAllObjects(true).Select(obj => obj.Guid).SequenceEqual(ids));
    }
    finally { File.Delete(path); }
});

RunScene("Duplication redo restores the same independent data, name and self-targeted outputs", () =>
{
    var source = (CheckEntity)SceneObjects.Create(PlaceableType.Entity,"Check");
    RecordInspector(source,"setup",()=> {
        source.Name="logic_1"; source.Number=7; source.Values.Add(1); source.SetActive(false);
        source.Outputs.Add(new OutputData { Event="Enter",TargetName=source.Name,Input="SetActive",Parameter="true" });
    });
    var clone = (CheckEntity)SceneObjects.Duplicate(source);
    var reference = EditorObjectReference.Get(clone);
    Check(clone.Guid != Guid.Empty && clone.Guid != source.Guid && clone.Guid == clone.GuidSeenInCreate);
    Check(clone.Name=="logic_2" && clone.Outputs[0].TargetName==clone.Name);
    var state = InspectorState.Capture(clone);
    UndoRedo.Undo();
    Check(clone.IsDestroyed && Selection.Object==source && !source.IsDestroyed);
    UndoRedo.Redo();
    var restored = (CheckEntity)reference.Current;
    Check(restored.Guid == clone.Guid);
    Check(InspectorState.Capture(restored)==state && !restored.IsActive);
    Check(!ReferenceEquals(source.Values,restored.Values) && !ReferenceEquals(source.Outputs[0],restored.Outputs[0]));
    RecordInspector(restored,"Number",()=>restored.Number=20);
    SceneObjects.Delete(restored);
    UndoRedo.Undo();
    Check(reference.Current.Guid == clone.Guid);
    UndoRedo.Undo();
    Check(((CheckEntity)reference.Current).Number==7 && source.Number==7);
});

RunScene("Pending edits precede creation and a new creation discards the redo branch", () =>
{
    var obj = (CheckEntity)SceneObjects.Create(PlaceableType.Entity,"Check");
    RecordInspector(obj,"Number",()=>obj.Number=3,editing:true);
    var brush = SceneObjects.Create(PlaceableType.BrushBox);
    UndoRedo.Undo();
    Check(brush.IsDestroyed && Selection.Object==obj && obj.Number==3);
    UndoRedo.Undo();
    Check(obj.Number==0);
    var replacement = SceneObjects.Create(PlaceableType.BrushBox);
    Check(!UndoRedo.CanRedo && !replacement.IsDestroyed && Game.Instance.World.GetAllObjects(true).Length==2);
});

RunScene("Failed creation/duplication preserves the scene, selection, collider count and redo", () =>
{
    var obj = (CheckEntity)SceneObjects.Create(PlaceableType.Entity,"Check");
    RecordInspector(obj,"Number",()=>obj.Number=3);
    UndoRedo.Undo();
    var world = Game.Instance.World;
    var before = world.GetAllObjects(true);
    var colliders = Physics.OverlapSphereAll(Vector3.Zero,100,Layers.Everything).Length;
    Throws(()=>SceneObjects.Create(PlaceableType.Entity,"Broken"));
    Check(world.GetAllObjects(true).SequenceEqual(before) && Selection.Object==obj && UndoRedo.CanRedo);
    Check(Physics.OverlapSphereAll(Vector3.Zero,100,Layers.Everything).Length==colliders);
    var rejected = (RejectingEntity)Entity.Create("Rejecting")!;
    rejected.Name="rejected";
    rejected.Value=5;
    var withRejected = world.GetAllObjects(true);
    var withRejectedColliders = Physics.OverlapSphereAll(Vector3.Zero,100,Layers.Everything).Length;
    RejectingEntity.RejectWrites=true;
    try { Throws(()=>SceneObjects.Duplicate(rejected)); }
    finally { RejectingEntity.RejectWrites=false; }
    Check(world.GetAllObjects(true).SequenceEqual(withRejected) && Selection.Object==obj && UndoRedo.CanRedo);
    Check(Physics.OverlapSphereAll(Vector3.Zero,100,Layers.Everything).Length==withRejectedColliders);
});

RunScene("Failed deletion restore can be retried without orphaned colliders or lost older edits", () =>
{
    var obj = (RejectingEntity)SceneObjects.Create(PlaceableType.Entity,"Rejecting");
    var reference = EditorObjectReference.Get(obj);
    RecordInspector(obj,"Value",()=>obj.Value=9);
    SceneObjects.Delete(obj);
    RejectingEntity.RejectWrites=true;
    try { Throws(UndoRedo.Undo); }
    finally { RejectingEntity.RejectWrites=false; }
    Check(UndoRedo.CanUndo && !UndoRedo.CanRedo && Game.Instance.World.GetAllObjects(true).Length==0);
    Check(Physics.OverlapSphereAll(Vector3.Zero,100,Layers.Everything).Length==0);
    UndoRedo.Undo();
    Check(((RejectingEntity)reference.Current).Value==9);
    UndoRedo.Undo();
    Check(((RejectingEntity)reference.Current).Value==0);
});

RunScene("Light deletion and restoration keep registries correct over repeated cycles", () =>
{
    var light = (Light)SceneObjects.Create(PlaceableType.Entity,"Light");
    var reference = EditorObjectReference.Get(light);
    RecordInspector(light,"Spot",()=> {light.Type=LightType.Spot;light.InnerAngle=20;light.OuterAngle=40;light.SetActive(false);});
    SceneObjects.Delete(light);
    for (var i=0;i<4;i++)
    {
        Check(Light.All.Count==0);
        UndoRedo.Undo();
        var restored = (Light)reference.Current;
        Check(!restored.IsActive && restored.InnerAngle==20 && restored.OuterAngle==40 && Light.All.Single()==restored);
        UndoRedo.Redo();
    }
    UndoRedo.Undo();
    UndoRedo.Undo();
    Check(((Light)reference.Current).Type==LightType.Point && reference.Current.IsActive);
});

RunScene("A failing Destroy callback still records deletion and permits full restoration", () =>
{
    File.WriteAllText(Path.Combine(testRoot,"Entities","ThrowDestroy.json"),
        "{\"Class\":\"ThrowingDeleteEntity, EditorChecks\",\"Parameters\":{}}");
    var obj = SceneObjects.Create(PlaceableType.Entity,"ThrowDestroy");
    var reference = EditorObjectReference.Get(obj);
    try { Throws(()=>SceneObjects.Delete(obj)); }
    finally { ThrowingDeleteEntity.RejectDestroy=false; }
    Check(obj.IsDestroyed && Game.Instance.World.GetAllObjects(true).Length==0 && UndoRedo.CanUndo);
    Check(Physics.OverlapSphereAll(Vector3.Zero,100,Layers.Everything).Length==0);
    UndoRedo.Undo();
    Check(!reference.Current.IsDestroyed && Selection.Object==reference.Current);
    Check(Physics.OverlapSphereAll(Vector3.Zero,100,Layers.Everything).Length==1);
});

RunScene("Changing levels clears object history and cannot restore objects from the old scene", () =>
{
    var obj = SceneObjects.Create(PlaceableType.Entity,"Check");
    SceneObjects.Delete(obj);
    EditorLevelManager.NewLevel();
    Check(!UndoRedo.CanUndo && !UndoRedo.CanRedo);
    UndoRedo.Undo();
    Check(Game.Instance.World.GetAllObjects(true).Length==0);
});

RunScene("Groups preserve activity, membership, visibility and scene undo", () =>
{
    var obj = SceneObjects.Create(PlaceableType.BrushBox);
    var group = new EditorGroupData { Id = "room", Name = "Room", Visible = false };
    SceneGroups.Load([group]);
    UndoRedo.Clear();
    SceneGroups.Change(() => obj.EditorGroups.Add("room"));
    Check(!obj.IsEditorVisible && obj.IsActive);
    UndoRedo.Undo(); Check(obj.IsEditorVisible && obj.IsActive);
    UndoRedo.Redo(); Check(!obj.IsEditorVisible && obj.IsActive);
    var editorProperty = typeof(Application).GetProperty(nameof(Application.IsEditor))!;
    try
    {
        editorProperty.SetValue(null, false);
        Check(obj.IsEditorVisible && obj.IsActive);
    }
    finally { editorProperty.SetValue(null, true); }
    var copy = SceneObjects.Duplicate(obj);
    Check(copy.EditorGroups.SequenceEqual(obj.EditorGroups) && !copy.IsEditorVisible);
    SceneObjects.Delete(obj);
    UndoRedo.Undo();
    var restored = Selection.Object!;
    Check(restored.EditorGroups.Contains("room") && !restored.IsEditorVisible && restored.IsActive);
    var level = EditorLevelManager.CaptureCurrentLevel();
    Check(level.Groups.Single().Id == "room" && !level.Groups.Single().Visible);
    Check(level.Placeables.All(p => p.EditorGroups.Contains("room")));
    var path = Path.Combine(AppContext.BaseDirectory, $"groups-{Guid.NewGuid():N}.level");
    try
    {
        EditorLevelManager.SaveCurrentLevel(path);
        EditorLevelManager.NewLevel();
        Check(SceneGroups.Capture().Length == 0 && World.HiddenEditorGroups.Count == 0);
        EditorLevelManager.OpenLevel(path);
        Check(SceneGroups.Capture().Single().Name == "Room");
        Check(ProjectShockGL.Core.Game.Instance.World.GetAllObjects(true).All(o => !o.IsEditorVisible && o.IsActive));
        Check(!EditorLevelManager.IsDirty);
    }
    finally { File.Delete(path); }
});

RunScene("Brush Movable survives Inspector undo, duplication and level data", () =>
{
    var brush = (BrushBox)SceneObjects.Create(PlaceableType.BrushBox);
    Check(!brush.Movable && brush.IsStatic);
    var before = InspectorState.Capture(brush);
    brush.Movable = true;
    var after = InspectorState.Capture(brush);
    InspectorState.Apply(brush, before); Check(!brush.Movable && brush.IsStatic);
    InspectorState.Apply(brush, after); Check(brush.Movable && !brush.IsStatic);
    var duplicate = (BrushBox)SceneObjects.Duplicate(brush);
    Check(duplicate.Movable && !duplicate.IsStatic);
    var placement = EditorLevelManager.CaptureLevel([brush]).Placeables.Single();
    Check(placement.Brush!.Movable);
    var restored = (BrushBox)EditorLevelManager.CreatePlacement(placement);
    Check(restored.Movable && !restored.IsStatic);
    Check(restored.Guid != brush.Guid && restored.Guid != duplicate.Guid);
});

RunScene("Palette creation uses short unique names while retaining nested asset paths", () =>
{
    var folder = Path.Combine(testRoot, "Entities", "Logic");
    Directory.CreateDirectory(folder);
    File.WriteAllText(Path.Combine(folder, "Check.json"),
        JsonConvert.SerializeObject(new EntityData { AssetId = Guid.NewGuid(), Class = typeof(CheckEntity).AssemblyQualifiedName! }));
    var first = (Entity)SceneObjects.Create(PlaceableType.Entity, "Logic/Check");
    var second = (Entity)SceneObjects.Create(PlaceableType.Entity, "Check");
    Check(first.Name == "Check_1" && first.Path == "Logic/Check");
    Check(second.Name == "Check_2");
    UndoRedo.Undo(); UndoRedo.Redo();
    Check(Selection.Object!.Name == "Check_2");
});

RunScene("Single-object prefabs save independent values and Outputs, and support editor history", () =>
{
    var source = (CheckEntity)SceneObjects.Create(PlaceableType.Entity, "Check");
    source.Number = 17;
    source.Transform.Position = new Vector3(2, 3, 4);
    source.SetActive(false);
    source.EditorGroups.Add("level-only");
    source.Outputs.Add(new OutputData { Event = "OnUsed", TargetName = "gate", Input = "SetActive", Parameter = "true" });
    var name = "Logic/Lever-" + Guid.NewGuid().ToString("N");
    source.Values = [1, 2, 3];
    var path = Content.GetPrefabPath(name);
    try
    {
        PrefabTools.Save(source, name);
        Check(Content.GetAllPrefabNames().Contains(name));
        var template = Content.LoadPrefab(name)!;
        Check(template.Guid == null);
        Check(template.EditorGroups.Length == 0 && template.Outputs.Single().TargetName == "gate");
        var a = (CheckEntity)SceneObjects.CreatePrefab(name);
        var b = (CheckEntity)SceneObjects.CreatePrefab(name);
        Check(a.Guid != b.Guid && a.Guid != source.Guid && b.Guid != source.Guid);
        Check(a.Number == 17 && b.Number == 17 && !a.IsActive && a.Transform.Position == source.Transform.Position);
        Check(a.Name != b.Name && a.EditorGroups.Count == 0 && a.Path == source.Path);
        a.Outputs[0].Parameter = "false"; a.Number = 99;
        a.Values.Add(4);
        Check(b.Values.SequenceEqual(new[] { 1, 2, 3 }) && source.Values.Count == 3);
        Check(b.Outputs[0].Parameter == "true" && template.Outputs[0].Parameter == "true");
        var reference = EditorObjectReference.Get(b);
        UndoRedo.Undo(); Check(b.IsDestroyed);
        UndoRedo.Redo(); Check(((CheckEntity)reference.Current).Number == 17);
        Check(reference.Current.Guid == b.Guid);
        var editorProperty = typeof(Application).GetProperty(nameof(Application.IsEditor))!;
        try
        {
            editorProperty.SetValue(null, false);
            var runtime = (CheckEntity)Prefab.Instantiate(name, Game.Instance.World, Vector3.One, Quaternion.Identity);
            Check(runtime.Transform.Position == Vector3.One && runtime.Number == 17 && runtime.Outputs[0].Parameter == "true");
        }
        finally { editorProperty.SetValue(null, true); }
        var previous = File.ReadAllText(path);
        Throws(() => PrefabTools.Save(source, name));
        Check(File.ReadAllText(path) == previous);
        Throws(() => Content.GetPrefabPath("../outside"));
        Throws(() => Content.GetPrefabPath(Path.GetFullPath("outside")));
    }
    finally { File.Delete(path); }
});

RunScene("Brush prefab retains procedural settings and failed prefab spawn cleans up", () =>
{
    var brush = (BrushBox)SceneObjects.Create(PlaceableType.BrushBox);
    brush.Size = new Vector3(4, 2, 3); brush.Movable = true;
    brush.TextureScale = 2;
    var template = EditorLevelManager.CaptureLevel([brush]).Placeables.Single();
    var copy = (BrushBox)Prefab.Instantiate(template, Game.Instance.World);
    Check(copy.Size == brush.Size && copy.Movable && copy.TextureScale == 2);
    Check(copy.Guid != brush.Guid);
    var first = (CheckEntity)SceneObjects.Create(PlaceableType.Entity, "Check");
    first.Values = [5];
    var shared = EditorLevelManager.CaptureLevel([first]).Placeables.Single();
    var left = (CheckEntity)Prefab.Instantiate(shared, Game.Instance.World);
    var right = (CheckEntity)Prefab.Instantiate(shared, Game.Instance.World);
    Check(left.Guid != right.Guid && left.Guid != first.Guid && right.Guid != first.Guid);
    left.Values.Add(6);
    Check(right.Values.Count == 1 && first.Values.Count == 1);
    var world = Game.Instance.World;
    var rejecting = (RejectingEntity)SceneObjects.Create(PlaceableType.Entity, "Rejecting");
    var bad = EditorLevelManager.CaptureLevel([rejecting]).Placeables.Single();
    var count = world.GetAllObjects(true).Count(o => !o.IsDestroyed);
    RejectingEntity.RejectWrites = true;
    try { Throws(() => Prefab.Instantiate(bad, world)); }
    finally { RejectingEntity.RejectWrites = false; }
    Check(world.GetAllObjects(true).Count(o => !o.IsDestroyed) == count);
});

RunScene("Multiple selection transforms around a common pivot with atomic undo and cancellation", () =>
{
    var a = SceneObjects.Create(PlaceableType.BrushBox);
    var b = SceneObjects.Create(PlaceableType.BrushBox);
    a.Transform.Position = new Vector3(-2, 0, 0);
    b.Transform.Position = new Vector3(2, 0, 0);
    Selection.Object = a; Selection.Toggle(b);
    Check(Selection.Objects.Length == 2 && Selection.Contains(a) && Selection.Object == b);
    Selection.Toggle(a); Check(Selection.Objects.Length == 1);
    Selection.Toggle(a); Check(Selection.Objects.Length == 2);
    UndoRedo.Clear();
    var size = new Vector2(1280, 768);
    var eye = new Vector3(5, 4, 6);
    var vp = Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY) * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, size.X / size.Y, .1f, 100);
    var forward = Vector3.Normalize(-eye);
    ObjectManipulator.Local = false;
    ObjectManipulator.Mode = ManipulationMode.Move;
    GizmoMath.Project(Vector3.UnitX, vp, size, out var start);
    GizmoMath.Project(Vector3.UnitX * 2, vp, size, out var end);
    ObjectManipulator.BeginDrag(a, 0, start, 2, forward, vp, size);
    ObjectManipulator.ApplyDrag(end, vp, size, false);
    ObjectManipulator.Commit();
    Check(Vector3.Distance(a.Transform.Position, new Vector3(-1, 0, 0)) < .001f);
    Check(Vector3.Distance(b.Transform.Position, new Vector3(3, 0, 0)) < .001f);
    UndoRedo.Undo(); Check(a.Transform.Position.X == -2 && b.Transform.Position.X == 2 && !UndoRedo.CanUndo);
    UndoRedo.Redo(); UndoRedo.Undo();
    ObjectManipulator.Mode = ManipulationMode.Rotate;
    GizmoMath.Project(Vector3.UnitX, vp, size, out start);
    GizmoMath.Project(Vector3.UnitY, vp, size, out end);
    ObjectManipulator.BeginDrag(a, 2, start, 1, forward, vp, size);
    ObjectManipulator.ApplyDrag(end, vp, size, false);
    Check(Vector3.Distance(a.Transform.Position, new Vector3(0, -2, 0)) < .001f);
    Check(Vector3.Distance(b.Transform.Position, new Vector3(0, 2, 0)) < .001f);
    ObjectManipulator.Commit(); UndoRedo.Undo();
    Check(a.Transform.Rotation == Quaternion.Identity && a.Transform.Position.X == -2);
    ObjectManipulator.Mode = ManipulationMode.Scale;
    ObjectManipulator.BeginDrag(a, 3, Vector2.Zero, 2, forward, vp, size);
    ObjectManipulator.ApplyDrag(new Vector2(100, 0), vp, size, false);
    Check(Math.Abs(a.Transform.Position.X + 2 * MathF.E) < .001f && Math.Abs(b.Transform.Scale.X - MathF.E) < .001f);
    ObjectManipulator.Cancel();
    Check(a.Transform.Position.X == -2 && b.Transform.Position.X == 2 && a.Transform.Scale == Vector3.One);
    ObjectManipulator.BeginDrag(a, 3, Vector2.Zero, 2, forward, vp, size);
    ObjectManipulator.ApplyDrag(new Vector2(100, 0), vp, size, false);
    ObjectManipulator.Commit();
    var reference = EditorObjectReference.Get(a);
    SceneObjects.Delete(a); UndoRedo.Undo(); UndoRedo.Undo();
    Check(reference.Current.Transform.Position.X == -2 && b.Transform.Position.X == 2);
    Selection.Object = b; Check(Selection.Objects.Length == 1);
    Selection.Object = null; Check(Selection.Objects.Length == 0);
});

RunScene("Prefab and duplicate sets remap internal Outputs and inherited ObjectName properties without changing external names", () =>
{
    File.WriteAllText(Path.Combine(testRoot, "Entities", "LinksProbe.json"),
        JsonConvert.SerializeObject(new EntityData { Class = typeof(LinksProbe).AssemblyQualifiedName! }));
    var a = (LinksProbe)SceneObjects.Create(PlaceableType.Entity, "LinksProbe");
    var b = (LinksProbe)SceneObjects.Create(PlaceableType.Entity, "LinksProbe");
    a.Name = "link-button"; b.Name = "link-door";
    a.TargetName = b.Name; b.TargetName = a.Name;
    a.ExternalName = "external-target"; a.PlainText = b.Name;
    a.Outputs.Add(new OutputData { Event = "Test", TargetName = b.Name, Input = "SetActive", Parameter = "false" });
    a.Outputs.Add(new OutputData { Event = "External", TargetName = "external-target", Input = "AttachTo", Parameter = b.Name });
    var original = EditorLevelManager.CaptureLevel([a, b]);
    var template = new PrefabData { Placeables = original.Placeables };
    var before = JsonConvert.SerializeObject(template, JsonHelper.GetSettings());
    var world = Game.Instance.World;
    var first = Prefab.InstantiateAll(template, world).Cast<LinksProbe>().ToArray();
    var second = Prefab.InstantiateAll(template, world).Cast<LinksProbe>().ToArray();
    foreach (var pair in new[] { first, second })
    {
        Check(pair[0].TargetName == pair[1].Name && pair[1].TargetName == pair[0].Name);
        Check(pair[0].ExternalName == a.ExternalName && pair[0].PlainText == b.Name);
        Check(pair[0].Outputs[0].TargetName == pair[1].Name && pair[0].Outputs[1].TargetName == "external-target" &&
            pair[0].Outputs[1].Parameter == b.Name);
    }
    first[0].InvokeEvent("Test");
    Check(!first[1].IsActive && second[1].IsActive && b.IsActive);
    Check(JsonConvert.SerializeObject(template, JsonHelper.GetSettings()) == before);
    Selection.Set([a, b]); UndoRedo.Clear();
    var copies = SceneObjects.Duplicate(Selection.Objects).Cast<LinksProbe>().ToArray();
    Check(copies[0].TargetName == copies[1].Name && copies[1].TargetName == copies[0].Name);
    var references = copies.Select(EditorObjectReference.Get).ToArray();
    UndoRedo.Undo();
    Check(copies.All(obj => obj.IsDestroyed) && !UndoRedo.CanUndo);
    UndoRedo.Redo();
    var restored = references.Select(reference => (LinksProbe)reference.Current).ToArray();
    Check(restored[0].TargetName == restored[1].Name && restored[0].Outputs[0].TargetName == restored[1].Name);
    var lone = (LinksProbe)SceneObjects.Duplicate(a);
    Check(lone.TargetName == b.Name && lone.Outputs[0].TargetName == b.Name);
    var detail = world.Details.Add(new DetailPlacement { AssetPath = "Tests/Grass" });
    Selection.Set([a, b]); Selection.ToggleDetail(detail.Id); UndoRedo.Clear();
    Check(SceneSelection.Duplicate() == 3);
    var mixed = Selection.Objects.Cast<LinksProbe>().ToArray();
    Check(mixed[0].TargetName == mixed[1].Name && Selection.Details.Length == 1);
    UndoRedo.Undo();
    Check(!UndoRedo.CanUndo);
    var created = LinksProbe.Creates;
    var count = world.GetAllObjects(true).Length;
    b.Name = a.Name;
    Throws(() => SceneObjects.Duplicate(new[] { a, b }));
    Throws(() => SceneSelection.Duplicate());
    var bad = EditorLevelManager.CaptureLevel([a, b]).Placeables;
    Throws(() => Prefab.InstantiateAll(new PrefabData { Placeables = bad }, world));
    var name = "BadNames-" + Guid.NewGuid().ToString("N");
    Throws(() => PrefabTools.Save(new[] { a, b }, name));
    Check(!File.Exists(Content.GetPrefabPath(name)) && LinksProbe.Creates == created &&
        world.GetAllObjects(true).Length == count && !UndoRedo.CanUndo);
});

RunScene("Single-object prefab rename preserves self references", () =>
{
    var obj = (LinksProbe)SceneObjects.Create(PlaceableType.Entity, "LinksProbe");
    obj.TargetName = obj.Name;
    obj.Outputs.Add(new OutputData { Event = "Self", TargetName = obj.Name, Input = "SetActive", Parameter = "false" });
    var name = "LinkSelf-" + Guid.NewGuid().ToString("N");
    PrefabTools.Save(obj, name);
    var instance = (LinksProbe)Prefab.Instantiate(name, Game.Instance.World);
    Check(instance.TargetName == instance.Name && instance.Outputs[0].TargetName == instance.Name);
});

Run("Dynamic prefab sets retain remapped names and links after save capture and restore", () =>
{
    var world = Game.Instance.World;
    var name = "LinksSave-" + Guid.NewGuid().ToString("N");
    var map = Path.Combine(testRoot, "Levels", name + ".level");
    EditorLevelManager.SaveLevel(new Level(), map);
    var template = new PrefabData { Placeables =
    [
        new Placeable { Type = PlaceableType.Entity, Path = "LinksProbe", Name = "a",
            Properties = new() { ["TargetName"] = "b" },
            Outputs = [new OutputData { Event = "Test", TargetName = "b", Input = "SetActive", Parameter = "false" }] },
        new Placeable { Type = PlaceableType.Entity, Path = "LinksProbe", Name = "b", Properties = new() { ["TargetName"] = "a" } }
    ] };
    File.WriteAllText(Content.GetPrefabPath(name), JsonConvert.SerializeObject(template, JsonHelper.GetSettings()));
    try
    {
        LevelManager.Load(name);
        var first = Prefab.InstantiateAll(name, world);
        var second = Prefab.InstantiateAll(name, world);
        var ids = first.Concat(second).Select(obj => obj.Guid).ToArray();
        var names = first.Concat(second).Select(obj => obj.Name).ToArray();
        SaveHelper.CaptureLevel();
        var data = JsonConvert.DeserializeObject<SaveData>(JsonConvert.SerializeObject(SaveManager.GetData(), JsonHelper.GetSettings()), JsonHelper.GetSettings())!;
        Check(data.Levels[name][ids[0]].SpawnSource!.ObjectNames!["b"] == names[1]);
        LevelManager.Load(name);
        SaveHelper.RestoreLevel();
        var objects = world.GetAllObjects(true).ToDictionary(obj => obj.Guid);
        var restored = ids.Select(id => (LinksProbe)objects[id]).ToArray();
        Check(restored.Select(obj => obj.Name).SequenceEqual(names));
        Check(restored[0].TargetName == restored[1].Name && restored[2].TargetName == restored[3].Name &&
            restored[1].TargetName == restored[0].Name && restored[0].Outputs[0].TargetName == restored[1].Name);
    }
    finally { SaveManager.GetData().Levels.Remove(name); LevelManager.Unload(); }
});

RunScene("Scene folder visibility hides mixed members only in editor and survives moves, copies, history and levels", () =>
{
    var world = Game.Instance.World;
    var entity = SceneObjects.Create(PlaceableType.Entity, "Check");
    var geometry = SceneObjects.Create(PlaceableType.Geometry, "Box");
    var brush = SceneObjects.Create(PlaceableType.BrushBox);
    var detail = world.Details.Add(new DetailPlacement { AssetPath = "Tests/Grass" });
    var detailTarget = EditorSelectionTarget.ForDetail(world, detail.Id);
    var folder = SceneFolders.Create("Hidden room");
    Selection.Set([entity, geometry, brush]); Selection.ToggleDetail(detail.Id);
    SceneFolders.MoveSelected(folder);
    UndoRedo.Clear();
    SceneFolders.SetVisible(folder, false);
    Check(!entity.IsEditorVisible && !geometry.IsEditorVisible && !brush.IsEditorVisible && !detailTarget.IsEditorVisible);
    Check(entity.IsActive && geometry.IsActive && brush.IsActive);
    var pick = typeof(ObjectPicker).GetMethod("PickAll", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    Check(((EditorSelectionTarget[])pick.Invoke(null, new object[] { new Vector3(0, 0, 5), -Vector3.UnitZ, 100f, world.GetAllObjects(true) })!).Length == 0);
    UndoRedo.Undo(); Check(entity.IsEditorVisible && detailTarget.IsEditorVisible);
    UndoRedo.Redo(); Check(!entity.IsEditorVisible && !detailTarget.IsEditorVisible);
    var added = SceneObjects.Create(PlaceableType.BrushBox);
    Selection.Object = added; SceneFolders.MoveSelected(folder);
    Check(!added.IsEditorVisible);
    SceneFolders.MoveSelected(null); Check(added.IsEditorVisible);
    UndoRedo.Undo(); Check(!added.IsEditorVisible);
    SceneFolders.Select(folder);
    SceneSelection.Duplicate();
    Check(Selection.Targets.All(target => !target.IsEditorVisible));
    UndoRedo.Undo(); UndoRedo.Redo();
    Check(Selection.Targets.All(target => !target.IsEditorVisible));
    var editorProperty = typeof(Application).GetProperty(nameof(Application.IsEditor))!;
    editorProperty.SetValue(null, false);
    try { Check(entity.IsEditorVisible && detailTarget.IsEditorVisible && added.IsEditorVisible); }
    finally { editorProperty.SetValue(null, true); }
    var path = Path.Combine(testRoot, "hidden-folders.level");
    EditorLevelManager.SaveCurrentLevel(path);
    EditorLevelManager.OpenLevel(path);
    Check(!SceneFolders.Capture().Single(item => item.Id == folder).Visible);
    Check(world.GetAllObjects(true).All(obj => obj.IsActive && !obj.IsEditorVisible));
    Check(world.Details.All(item => !EditorSelectionTarget.ForDetail(world, item.Id).IsEditorVisible));
    SceneFolders.Delete(folder);
    Check(world.GetAllObjects(true).All(obj => obj.IsEditorVisible) && world.HiddenEditorDetails.Count == 0);
    UndoRedo.Undo(); Check(world.GetAllObjects(true).All(obj => !obj.IsEditorVisible));
    Check(JsonConvert.DeserializeObject<SceneFolderData>("{\"Name\":\"Legacy\"}")!.Visible);
    EditorLevelManager.NewLevel();
    Check(world.HiddenEditorObjects.Count == 0 && world.HiddenEditorDetails.Count == 0);
});
RunScene("Scene folders organize mixed objects and Details, roundtrip and preserve membership across undo and duplication", () =>
{
    var world = Game.Instance.World;
    var entity = SceneObjects.Create(PlaceableType.Entity, "Check");
    var geometry = SceneObjects.Create(PlaceableType.Geometry, "Box");
    var brush = SceneObjects.Create(PlaceableType.BrushBox);
    var detail = world.Details.Add(new DetailPlacement { AssetPath = "Tests/Grass" });
    var transform = TransformState.Capture(brush.Transform);
    var first = SceneFolders.Create("Room");
    var second = SceneFolders.Create("Logic");
    Selection.Set([entity, geometry, brush]); Selection.ToggleDetail(detail.Id);
    SceneFolders.MoveSelected(first);
    SceneFolders.Select(first);
    Check(Selection.Objects.Length == 3 && Selection.Details.Single().Id == detail.Id &&
        TransformState.Capture(brush.Transform) == transform && entity.IsActive);
    Selection.Object = entity;
    SceneFolders.MoveSelected(second);
    Check(SceneFolders.Capture().Single(folder => folder.Id == second).ObjectIds.SequenceEqual(new[] { entity.Guid }));
    UndoRedo.Undo();
    Check(SceneFolders.Capture().Single(folder => folder.Id == first).ObjectIds.Length == 3);
    UndoRedo.Redo();
    SceneFolders.MoveSelected(null);
    Check(SceneFolders.Capture().All(folder => !folder.ObjectIds.Contains(entity.Guid)));
    UndoRedo.Undo();
    SceneFolders.Rename(first, "Architecture");
    UndoRedo.Undo(); Check(SceneFolders.Capture().Single(folder => folder.Id == first).Name == "Room");
    UndoRedo.Redo();
    SceneFolders.Delete(second);
    Check(world.GetAllObjects(true).Length == 3 && world.Details.Count == 1 &&
        SceneFolders.Capture().All(folder => !folder.ObjectIds.Contains(entity.Guid)));
    UndoRedo.Undo();
    Check(SceneFolders.Capture().Single(folder => folder.Id == second).ObjectIds.Contains(entity.Guid));
    var folders = SceneFolders.Capture();
    folders.Single(folder => folder.Id == first).Expanded = false;
    SceneFolders.Load(folders);
    var path = Path.Combine(testRoot, "scene-folders.level");
    EditorLevelManager.SaveCurrentLevel(path);
    EditorLevelManager.OpenLevel(path);
    var loaded = SceneFolders.Capture();
    Check(loaded.Length == 2 && loaded.Single(folder => folder.Id == first) is { Expanded: false, Name: "Architecture" });
    Check(loaded.Single(folder => folder.Id == first).DetailIds.Single() == detail.Id);
    SceneFolders.Select(first); UndoRedo.Clear();
    Check(SceneSelection.Duplicate() == 3);
    var copyObjects = Selection.Objects.Select(obj => obj.Guid).ToArray();
    var copyDetails = Selection.Details.Select(item => item.Id).ToArray();
    Check(SceneFolders.Capture().Single(folder => folder.Id == first).ObjectIds.Length == 4 &&
        SceneFolders.Capture().Single(folder => folder.Id == first).DetailIds.Length == 2);
    UndoRedo.Undo();
    Check(SceneFolders.Capture().Single(folder => folder.Id == first).ObjectIds.Length == 2);
    UndoRedo.Redo();
    Check(copyObjects.All(id => SceneFolders.Capture().Single(folder => folder.Id == first).ObjectIds.Contains(id)) &&
        SceneFolders.Capture().Single(folder => folder.Id == first).DetailIds.Contains(copyDetails.Single()));
    SceneSelection.Delete();
    Check(SceneFolders.Capture().Single(folder => folder.Id == first).ObjectIds.Length == 2);
    UndoRedo.Undo();
    Check(copyObjects.All(id => SceneFolders.Capture().Single(folder => folder.Id == first).ObjectIds.Contains(id)));
    var current = EditorLevelManager.CaptureCurrentLevel();
    var before = world.GetAllObjects(true).Select(obj => obj.Guid).ToArray();
    Throws(() => LevelManager.Load(new Level { Placeables = current.Placeables, Details = current.Details,
        Folders = [new SceneFolderData { ObjectIds = [entity.Guid, entity.Guid] }] }));
    Check(world.GetAllObjects(true).Select(obj => obj.Guid).SequenceEqual(before));
    Throws(() => LevelManager.Load(new Level { Placeables = current.Placeables, Details = current.Details,
        Folders = [new SceneFolderData { DetailIds = [Guid.NewGuid()] }] }));
    var legacy = JsonConvert.DeserializeObject<Level>("{\"Placeables\":[],\"Details\":[]}")!;
    Check(legacy.Folders.Length == 0);
    EditorLevelManager.NewLevel();
    Check(SceneFolders.Capture().Length == 0);
    var empty = SceneFolders.Create("Empty");
    UndoRedo.Undo(); Check(SceneFolders.Capture().Length == 0);
    UndoRedo.Redo(); Check(SceneFolders.Capture().Single().Id == empty);
});

RunScene("Prefab sets insert relative to a pivot and undo as one independent set", () =>
{
    var a = (CheckEntity)SceneObjects.Create(PlaceableType.Entity, "Check");
    var b = (BrushBox)SceneObjects.Create(PlaceableType.BrushBox);
    a.Transform.Position = new Vector3(8, 0, 0); b.Transform.Position = new Vector3(12, 0, 0);
    a.Values = [1, 2];
    a.Outputs.Add(new OutputData { Event = "OnUsed", TargetName = b.Name, Input = "SetActive", Parameter = "true" });
    var name = "Puzzles/Set-" + Guid.NewGuid().ToString("N");
    var path = Content.GetPrefabPath(name);
    try
    {
        PrefabTools.Save(new GameObject[] { a, b }, name);
        var data = Content.LoadPrefabData(name)!;
        Check(data.Pivot == new Vector3(10, 0, 0) && data.Placeables.Length == 2);
        Check(data.Placeables[0].Position.X == -2 && data.Placeables[1].Position.X == 2);
        Throws(() => Prefab.Instantiate(name));
        Selection.Set([a, b]); UndoRedo.Clear();
        var inserted = SceneObjects.CreatePrefabSet(name, new Vector3(0, 5, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2));
        Check(Selection.Objects.SequenceEqual(inserted));
        Check(Vector3.Distance(inserted[0].Transform.Position, new Vector3(0, 3, 0)) < .001f);
        Check(Vector3.Distance(inserted[1].Transform.Position, new Vector3(0, 7, 0)) < .001f);
        Check(((CheckEntity)inserted[0]).Outputs[0].TargetName == inserted[1].Name);
        var references = inserted.Select(EditorObjectReference.Get).ToArray();
        UndoRedo.Undo(); Check(inserted.All(o => o.IsDestroyed) && Selection.Objects.SequenceEqual(new GameObject[] { a, b }) && !UndoRedo.CanUndo);
        UndoRedo.Redo(); Check(Selection.Objects.SequenceEqual(references.Select(r => r.Current)));
        var second = Prefab.InstantiateAll(data, Game.Instance.World, Vector3.Zero);
        ((CheckEntity)second[0]).Values.Add(3);
        Check(((CheckEntity)references[0].Current).Values.Count == 2 && a.Values.Count == 2);
        Check(second.Select(o => o.Name).Intersect(references.Select(r => r.Current.Name)).Count() == 0);
        var oldName = "Old-" + Guid.NewGuid().ToString("N");
        var oldPath = Content.GetPrefabPath(oldName);
        try
        {
            File.WriteAllText(oldPath, JsonConvert.SerializeObject(EditorLevelManager.CaptureLevel([a]).Placeables[0], JsonHelper.GetSettings()));
            var legacy = Prefab.InstantiateAll(oldName, Game.Instance.World, Vector3.Zero);
            Check(legacy.Length == 1 && legacy[0].Transform.Position == Vector3.Zero);
        }
        finally { File.Delete(oldPath); }
    }
    finally { File.Delete(path); }
});

RunScene("Failure halfway through prefab set creation leaves no partial set", () =>
{
    var good = SceneObjects.Create(PlaceableType.BrushBox);
    var bad = SceneObjects.Create(PlaceableType.Entity, "Rejecting");
    var placements = EditorLevelManager.CaptureLevel([good, bad]).Placeables;
    var world = Game.Instance.World;
    var count = world.GetAllObjects(true).Count(o => !o.IsDestroyed);
    RejectingEntity.RejectWrites = true;
    try { Throws(() => Prefab.InstantiateAll(new PrefabData { Placeables = placements }, world)); }
    finally { RejectingEntity.RejectWrites = false; }
    Check(world.GetAllObjects(true).Count(o => !o.IsDestroyed) == count);
});

RunScene("Multiple deletion restores scene order, selection and earlier group transforms", () =>
{
    var a = (CheckEntity)SceneObjects.Create(PlaceableType.Entity, "Check");
    var middle = SceneObjects.Create(PlaceableType.BrushBox);
    var b = (CheckEntity)SceneObjects.Create(PlaceableType.Entity, "Check");
    a.Values = [1, 2]; b.Number = 7; b.SetActive(false);
    a.Outputs.Add(new OutputData { Event = "Test", TargetName = b.Name, Input = "SetActive", Parameter = "true" });
    a.EditorGroups.Add("group");
    var aName = a.Name; var bName = b.Name;
    Selection.Set([b, a]); UndoRedo.Clear();
    var ar = EditorObjectReference.Get(a); var br = EditorObjectReference.Get(b);
    var size = new Vector2(1280, 768); var eye = new Vector3(5, 4, 6);
    var vp = Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY) * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, size.X / size.Y, .1f, 100);
    ObjectManipulator.Mode = ManipulationMode.Scale; ObjectManipulator.Local = false;
    ObjectManipulator.BeginDrag(a, 3, Vector2.Zero, 2, Vector3.Normalize(-eye), vp, size);
    ObjectManipulator.ApplyDrag(new Vector2(50, 0), vp, size, false); ObjectManipulator.Commit();
    var scale = a.Transform.Scale;
    SceneObjects.Delete(Selection.Objects);
    Check(a.IsDestroyed && b.IsDestroyed && Selection.Objects.Length == 0);
    for (var cycle = 0; cycle < 3; cycle++)
    {
        UndoRedo.Undo();
        Check(Game.Instance.World.GetAllObjects(true).Where(o => !o.IsDestroyed).SequenceEqual(new[] { ar.Current, middle, br.Current }));
        Check(Selection.Objects.SequenceEqual(new[] { br.Current, ar.Current }));
        Check(ar.Current.Name == aName && br.Current.Name == bName && !br.Current.IsActive);
        Check(((CheckEntity)ar.Current).Values.Count == 2 && ar.Current.EditorGroups.Contains("group"));
        Check(((CheckEntity)ar.Current).Outputs[0].TargetName == bName);
        UndoRedo.Undo(); Check(ar.Current.Transform.Scale == Vector3.One && br.Current.Transform.Scale == Vector3.One && !UndoRedo.CanUndo);
        UndoRedo.Redo(); Check(ar.Current.Transform.Scale == scale);
        UndoRedo.Redo(); Check(ar.Current.IsDestroyed && br.Current.IsDestroyed);
    }
});

RunScene("Multiple duplication is one action with independent data and stable redo names", () =>
{
    var a = (CheckEntity)SceneObjects.Create(PlaceableType.Entity, "Check");
    var b = (BrushBox)SceneObjects.Create(PlaceableType.BrushBox);
    a.Values = [1]; b.Size = new Vector3(2, 3, 4); b.EditorGroups.Add("group");
    a.Outputs.Add(new OutputData { Event = "Test", TargetName = a.Name, Input = "SetActive", Parameter = "true" });
    Selection.Set([a, b]); UndoRedo.Clear();
    Check(Editor.CanDuplicateSelection);
    var copies = SceneObjects.Duplicate(Selection.Objects);
    Check(Selection.Objects.SequenceEqual(copies));
    Check(((CheckEntity)copies[0]).Outputs[0].TargetName == copies[0].Name);
    ((CheckEntity)copies[0]).Values.Add(2); Check(a.Values.Count == 1);
    Check(((BrushBox)copies[1]).Size == b.Size && copies[1].EditorGroups.Contains("group"));
    var refs = copies.Select(EditorObjectReference.Get).ToArray(); var names = copies.Select(o => o.Name).ToArray();
    for (var cycle = 0; cycle < 3; cycle++)
    {
        UndoRedo.Undo(); Check(refs.All(r => r.Current.IsDestroyed) && Selection.Objects.SequenceEqual(new GameObject[] { a, b }) && !UndoRedo.CanUndo);
        UndoRedo.Redo(); Check(Selection.Objects.SequenceEqual(refs.Select(r => r.Current)));
        Check(refs.Select(r => r.Current.Name).SequenceEqual(names) && ((CheckEntity)refs[0].Current).Values.Count == 1);
    }
});

RunScene("Failed batch duplication leaves no partial copies or history changes", () =>
{
    var a = SceneObjects.Create(PlaceableType.BrushBox);
    var b = SceneObjects.Create(PlaceableType.Entity, "Rejecting");
    Selection.Set([a, b]); UndoRedo.Clear();
    var before = Game.Instance.World.GetAllObjects(true).Where(o => !o.IsDestroyed).ToArray();
    RejectingEntity.RejectWrites = true;
    try { Throws(() => SceneObjects.Duplicate(Selection.Objects)); }
    finally { RejectingEntity.RejectWrites = false; }
    Check(Game.Instance.World.GetAllObjects(true).Where(o => !o.IsDestroyed).SequenceEqual(before));
    Check(Selection.Objects.SequenceEqual(new[] { a, b }) && !UndoRedo.CanUndo);
});

RunScene("Batch deletion remains undoable after callback errors and failed restoration can be retried", () =>
{
    var good = SceneObjects.Create(PlaceableType.BrushBox);
    var rejecting = SceneObjects.Create(PlaceableType.Entity, "Rejecting");
    Selection.Set([good, rejecting]); UndoRedo.Clear();
    var refs = Selection.Objects.Select(EditorObjectReference.Get).ToArray();
    SceneObjects.Delete(Selection.Objects);
    RejectingEntity.RejectWrites = true;
    try { Throws(UndoRedo.Undo); }
    finally { RejectingEntity.RejectWrites = false; }
    Check(Game.Instance.World.GetAllObjects(true).All(o => o.IsDestroyed) && UndoRedo.CanUndo);
    UndoRedo.Undo();
    Check(Selection.Objects.SequenceEqual(refs.Select(r => r.Current)) && refs.All(r => !r.Current.IsDestroyed));
    var throwing = SceneObjects.Create(PlaceableType.Entity, "ThrowDestroy");
    var plain = SceneObjects.Create(PlaceableType.BrushBox);
    Selection.Set([throwing, plain]); UndoRedo.Clear();
    var throwingRef = EditorObjectReference.Get(throwing);
    ThrowingDeleteEntity.RejectDestroy = true;
    try { Throws(() => SceneObjects.Delete(Selection.Objects)); }
    finally { ThrowingDeleteEntity.RejectDestroy = false; }
    Check(throwing.IsDestroyed && plain.IsDestroyed && UndoRedo.CanUndo);
    UndoRedo.Undo(); Check(!throwingRef.Current.IsDestroyed && Selection.Objects.Length == 2);
});

RunScene("NoDraw face settings persist for Brush and BrushBox through levels, prefabs, conversion and undo", () =>
{
    var box=(BrushBox)SceneObjects.Create(PlaceableType.BrushBox);
    var before=InspectorState.Capture(box);
    BrushTextureWindow.Apply(box,BrushFace.PositiveZ,new BrushFaceData {NoDraw=true},"NoDraw");
    Check(box.Faces[BrushFace.PositiveZ].NoDraw);
    UndoRedo.Undo();Check(InspectorState.Capture(box)==before);
    UndoRedo.Redo();Check(box.Faces[BrushFace.PositiveZ].NoDraw);
    var brush=SceneObjects.ConvertToBrush(box);
    var face=brush.CaptureData().Faces[4];Check(face.Settings.NoDraw);
    var snapshot=InspectorState.Capture(brush);
    BrushTextureWindow.Apply(brush,face.Id,face.Settings with {NoDraw=false},"NoDraw");
    UndoRedo.Undo();Check(InspectorState.Capture(brush)==snapshot);
    foreach(var obj in new GameObject[]{brush,SceneObjects.Create(PlaceableType.BrushBox)})
    {
        if(obj is BrushBox b) BrushTextureWindow.Apply(b,BrushFace.PositiveZ,new BrushFaceData {NoDraw=true},"NoDraw");
        var level=JsonConvert.DeserializeObject<Level>(JsonConvert.SerializeObject(EditorLevelManager.CaptureLevel([obj]),JsonHelper.GetSettings()),JsonHelper.GetSettings())!;
        level.Validate();
        var loaded=EditorLevelManager.CreatePlacement(level.Placeables.Single());
        var copy=Prefab.InstantiateAll(new PrefabData {Placeables=level.Placeables},Game.Instance.World).Single();
        foreach(var restored in new[]{loaded,copy})
            Check(restored is Brush convexCopy ? convexCopy.CaptureData().Faces.Any(f=>f.Settings.NoDraw) : ((BrushBox)restored).Faces[BrushFace.PositiveZ].NoDraw);
    }
    var legacy=JsonConvert.DeserializeObject<BrushFaceData>("{}")!;Check(!legacy.NoDraw);
});
RunScene("Brush Object Resize preserves opposite planes in Local and World with shape-only changes and history", () =>
{
    var brush=(Brush)SceneObjects.Create(PlaceableType.Brush);
    var box=brush.CaptureData();brush.SetData(BrushHull.Rebuild(box,box.Vertices.Select((v,i)=>i==6?v with {Position=v.Position+new Vector3(.3f,.2f,.1f)}:v).ToArray()));
    brush.Transform.Position=new(1,2,-1);brush.Transform.Scale=new(-2,3,.5f);brush.Transform.Rotation=Quaternion.CreateFromYawPitchRoll(.3f,.4f,.2f);
    var target=EditorSelectionTarget.ForObject(brush);
    var pose=TransformState.Capture(brush.Transform);var before=JsonConvert.SerializeObject(brush.CaptureData());
    var screen=new Vector2(1280,768);var eye=new Vector3(8,7,9);var forward=Vector3.Normalize(-eye);
    var vp=Matrix4x4.CreateLookAt(eye,Vector3.Zero,Vector3.UnitY)*Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/3,screen.X/screen.Y,.1f,100);
    foreach(var local in new[]{true,false}) foreach(var face in Enumerable.Range(0,6))
    {
        ObjectManipulator.Local=local;
        var axis=Vector3.Transform(face/2==0?Vector3.UnitX:face/2==1?Vector3.UnitY:Vector3.UnitZ,local?brush.Transform.Rotation:Quaternion.Identity)*(face%2==0?-1:1);
        var data=brush.CaptureData();var world=data.Vertices.Select(v=>brush.Transform.TransformPoint(v.Position)).ToArray();
        var min=world.Min(p=>Vector3.Dot(p,axis));var max=world.Max(p=>Vector3.Dot(p,axis));
        var handle=world.Aggregate(Vector3.Zero,(sum,p)=>sum+p)/world.Length;
        handle+=axis*(max-Vector3.Dot(handle,axis));
        GizmoMath.Project(handle,vp,screen,out var mouse);
        Check(ObjectResizer.BeginDrag(target,face,mouse,forward,vp,screen));
        ObjectResizer.ApplyDistance(.43f);
        var changed=brush.CaptureData();changed.Validate();
        var moved=changed.Vertices.Select(v=>brush.Transform.TransformPoint(v.Position)).ToArray();
        Check(Math.Abs(moved.Min(p=>Vector3.Dot(p,axis))-min)<.0001f && Math.Abs(moved.Max(p=>Vector3.Dot(p,axis))-(max+.43f))<.0001f);
        Check(TransformState.Capture(brush.Transform)==pose);
        ObjectResizer.Cancel();Check(JsonConvert.SerializeObject(brush.CaptureData())==before);
    }
    ObjectManipulator.Local=true;
    var bounds=brush.GetLocalBounds();var point=brush.Transform.TransformPoint(new Vector3(bounds.max.X,(bounds.min.Y+bounds.max.Y)/2,(bounds.min.Z+bounds.max.Z)/2));
    GizmoMath.Project(point,vp,screen,out var start);
    Check(ObjectResizer.BeginDrag(target,1,start,forward,vp,screen));
    var step=SceneGrid.Step;SceneGrid.Step=.25f;ObjectResizer.ApplyDistance(.43f,true);SceneGrid.Step=step;
    var after=JsonConvert.SerializeObject(brush.CaptureData());ObjectResizer.Commit();
    UndoRedo.Undo();Check(JsonConvert.SerializeObject(brush.CaptureData())==before);
    UndoRedo.Redo();Check(JsonConvert.SerializeObject(brush.CaptureData())==after);
    var reference=EditorObjectReference.Get(brush);SceneObjects.Delete(brush);UndoRedo.Undo();UndoRedo.Undo();
    Check(JsonConvert.SerializeObject(((Brush)reference.Current).CaptureData())==before);
    ObjectManipulator.Local=false;
});
RunScene("Geometry, Prop and Detail Resize update signed Scale and position, keep opposite bounds and support undo", () =>
{
    var geometry=SceneObjects.Create(PlaceableType.Geometry,"Box");
    File.WriteAllText(Path.Combine(Content.Path,"Entities","ResizeProp.json"),JsonConvert.SerializeObject(new EntityData {Class=typeof(ProjectShockGL.Placeables.Prop).AssemblyQualifiedName!}));
    var entity=SceneObjects.Create(PlaceableType.Entity,"ResizeProp");
    var mesh=(ProjectShockGL.Rendering.Mesh)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ProjectShockGL.Rendering.Mesh));
    typeof(ProjectShockGL.Rendering.Mesh).GetProperty("BoundsMin")!.SetValue(mesh,new Vector3(1,-1,2));
    typeof(ProjectShockGL.Rendering.Mesh).GetProperty("BoundsMax")!.SetValue(mesh,new Vector3(3,2,5));
    entity.GetComponent<MeshComponent>()!.Mesh=mesh;
    var world=Game.Instance.World;var detail=world.Details.Add(new DetailPlacement {AssetPath="Tests/Grass"});
    var targets=new[]{EditorSelectionTarget.ForObject(geometry),EditorSelectionTarget.ForObject(entity),EditorSelectionTarget.ForDetail(world,detail.Id)};
    var screen=new Vector2(1280,768);var eye=new Vector3(10,8,12);var forward=Vector3.Normalize(-eye);
    var vp=Matrix4x4.CreateLookAt(eye,Vector3.Zero,Vector3.UnitY)*Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/3,screen.X/screen.Y,.1f,100);
    foreach(var target in targets)
    {
        foreach(var local in new[]{true,false}) foreach(var face in Enumerable.Range(0,6))
        {
            var initial=new TransformState(new(1,1,0),Quaternion.CreateFromYawPitchRoll(.2f,.3f,.1f),new(-2,3,.5f));target.Apply(initial);
            Selection.SetTarget(target);ObjectManipulator.Local=local;
            var min=target.Object==entity?new Vector3(1,-1,2):target.GetLocalBounds().min;
            var max=target.Object==entity?new Vector3(3,2,5):target.GetLocalBounds().max;
            var rotation=local?initial.Rotation:Quaternion.Identity;
            var basis=face/2==0?Vector3.UnitX:face/2==1?Vector3.UnitY:Vector3.UnitZ;
            var axis=Vector3.Transform(basis,rotation)*(face%2==0?-1:1);
            Vector3[] Points()=>Enumerable.Range(0,8).Select(i=>target.Transform.TransformPoint(new Vector3((i&1)==0?min.X:max.X,(i&2)==0?min.Y:max.Y,(i&4)==0?min.Z:max.Z))).ToArray();
            var points=Points();var low=points.Min(p=>Vector3.Dot(p,axis));var high=points.Max(p=>Vector3.Dot(p,axis));
            var handle=points.Aggregate(Vector3.Zero,(sum,p)=>sum+p)/8;handle+=axis*(high-Vector3.Dot(handle,axis));
            GizmoMath.Project(handle,vp,screen,out var mouse);
            Check(ObjectResizer.Supports(target) && ObjectResizer.BeginDrag(target,face,mouse,forward,vp,screen));
            ObjectResizer.ApplyDistance(.2f);
            Check(target.Transform.Scale!=initial.Scale && target.Transform.Rotation==initial.Rotation);
            Check(Math.Abs(Points().Min(p=>Vector3.Dot(p,axis))-low)<.0002f && Math.Abs(Points().Max(p=>Vector3.Dot(p,axis))-high-.2f)<.0002f);
            ObjectResizer.Cancel();Check(TransformState.Capture(target.Transform)==initial);
            Check(ObjectResizer.BeginDrag(target,face,mouse,forward,vp,screen));ObjectResizer.ApplyDistance(.2f);ObjectResizer.Commit();
            var changed=TransformState.Capture(target.Transform);UndoRedo.Undo();Check(TransformState.Capture(target.Transform)==initial);UndoRedo.Redo();Check(TransformState.Capture(target.Transform)==changed);
        }
    }
    ObjectManipulator.Local=false;
});
RunScene("Brush resize keeps opposite faces fixed under rotation and signed nonuniform scale", () =>
{
    var brush = (BrushBox)SceneObjects.Create(PlaceableType.BrushBox);
    Selection.Object = brush;
    var screen = new Vector2(1280, 768);
    var center = new Vector3(1, 2, 0);
    var eye = center + new Vector3(8, 7, 10);
    var forward = Vector3.Normalize(center - eye);
    var vp = Matrix4x4.CreateLookAt(eye, center, Vector3.UnitY) * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, screen.X / screen.Y, .1f, 100);
    var axes = new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };
    foreach (var scale in new[] { Vector3.One, new Vector3(2, .5f, 3), new Vector3(-2, 1, .75f) })
    foreach (var rotation in new[] { Quaternion.Identity, Quaternion.CreateFromYawPitchRoll(.6f, .3f, .2f) })
    for (var face = 0; face < 6; face++)
    {
        brush.Size = new Vector3(4, 3, 2); brush.Transform.Position = center;
        brush.Transform.Scale = scale; brush.Transform.Rotation = rotation;
        var initial = TransformState.Capture(brush.Transform); var initialSize = brush.Size;
        var index = face / 2; var sign = face % 2 == 0 ? -1 : 1;
        var local = axes[index] * initialSize[index] * .5f * sign;
        var moving = brush.Transform.TransformPoint(local);
        var fixedPoint = brush.Transform.TransformPoint(-local);
        var outward = Vector3.Transform(axes[index] * sign * MathF.Sign(scale[index]), rotation);
        Check(GizmoMath.Project(moving, vp, screen, out var start));
        Check(GizmoMath.Project(moving + outward * 1.3f, vp, screen, out var end));
        Check(BrushResizer.BeginDrag(brush, face, start, forward, vp, screen));
        BrushResizer.ApplyDrag(end, vp, screen, false);
        Check(Math.Abs(brush.Size[index] - (initialSize[index] + 1.3f / Math.Abs(scale[index]))) < .002f);
        Check(Vector3.Distance(brush.Transform.TransformPoint(-axes[index] * brush.Size[index] * .5f * sign), fixedPoint) < .002f);
        Check(brush.Transform.Scale == scale && brush.Transform.Rotation == rotation);
        ObjectManipulator.Cancel();
        Check(brush.Size == initialSize && TransformState.Capture(brush.Transform) == initial);
    }
});

RunScene("Resize snap, minimum size and combined size-position history survive restored objects", () =>
{
    var brush = (BrushBox)SceneObjects.Create(PlaceableType.BrushBox);
    brush.Size = new Vector3(2); brush.Transform.Scale = new Vector3(2, 1, 1);
    Selection.Object = brush; UndoRedo.Clear();
    var reference = EditorObjectReference.Get(brush);
    var screen = new Vector2(1280, 768); var eye = new Vector3(5, 4, 6); var forward = Vector3.Normalize(-eye);
    var vp = Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY) * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, screen.X / screen.Y, .1f, 100);
    var previousStep = SceneGrid.Step;
    try
    {
        SceneGrid.Step = 1;
        GizmoMath.Project(new Vector3(2, 0, 0), vp, screen, out var start);
        GizmoMath.Project(new Vector3(2.73f, 0, 0), vp, screen, out var end);
        Check(BrushResizer.BeginDrag(brush, 1, start, forward, vp, screen));
        BrushResizer.ApplyDrag(end, vp, screen, true); ObjectManipulator.Commit();
        Check(Math.Abs(brush.Size.X - 2.5f) < .001f && Math.Abs(brush.Transform.Position.X - .5f) < .001f);
        UndoRedo.Undo(); Check(brush.Size.X == 2 && brush.Transform.Position == Vector3.Zero && !UndoRedo.CanUndo);
        UndoRedo.Redo();
        var size = brush.Size; var position = brush.Transform.Position;
        SceneObjects.Delete(brush); UndoRedo.Undo(); UndoRedo.Undo();
        var restored = (BrushBox)reference.Current;
        Check(restored.Size.X == 2 && restored.Transform.Position == Vector3.Zero);
        UndoRedo.Redo(); Check(restored.Size == size && restored.Transform.Position == position);
        GizmoMath.Project(restored.Transform.TransformPoint(Vector3.UnitX * restored.Size.X * .5f), vp, screen, out start);
        GizmoMath.Project(new Vector3(-10, 0, 0), vp, screen, out end);
        Check(BrushResizer.BeginDrag(restored, 1, start, forward, vp, screen));
        BrushResizer.ApplyDrag(end, vp, screen, false);
        Check(restored.Size.X == .01f && Math.Abs(restored.Transform.Position.X - restored.Size.X + 2) < .002f);
        ObjectManipulator.Cancel();
    }
    finally { SceneGrid.Step = previousStep; ObjectManipulator.Cancel(); }
});

Run("Audio Groups document opens and saves atomically, preserves dirty edits on errors and rejects invalid hierarchies",()=>
{
    var directory=Path.Combine(testRoot,"Audio");Directory.CreateDirectory(directory);
    var document=new AudioGroupsDocument(directory);var path=Path.Combine(directory,"Mixer.json");
    Check(!document.IsDirty && document.FilePath==null);
    document.Asset.Groups.Add(new ProjectShockGL.Audio.AudioGroupData{Name="Effects",Parent="Master",Volume=.6f});
    document.Asset.Groups.Add(new ProjectShockGL.Audio.AudioGroupData{Name="Environment",Parent="Effects",Volume=.5f});
    Check(document.IsDirty);document.Save(path);Check(!document.IsDirty);
    var saved=File.ReadAllText(path);document.Asset.Groups[1].Parent="Environment";
    Throws(()=>document.Save(path));Check(File.ReadAllText(path)==saved && document.IsDirty);
    document.Open(path);Check(!document.IsDirty && document.Asset.Groups[1].Parent=="Master");
    var broken=Path.Combine(directory,"Broken.json");File.WriteAllText(broken,"""{"Groups":[{"Name":"A","Parent":"Missing"}]}""");
    Throws(()=>document.Open(broken));Check(document.FilePath==path && document.Asset.Groups.Count==3);
    document.Asset.Groups[1].Volume=.3f;var copy=Path.Combine(directory,"Copy.json");document.Save(copy);
    Check(File.ReadAllText(path)==saved && document.FilePath==copy && !document.IsDirty);
    Throws(()=>document.Save(Path.Combine(testRoot,"Outside.json")));
    document.New();Check(document.FilePath==null && !document.IsDirty && document.Asset.Groups.Single().Name=="Master");
});

Run("UserSettings document preserves typed defaults, validates saves and isolates user values", () =>
{
    var directory = testRoot;
    var document = new UserSettingsDocument(directory);
    var path = Path.Combine(directory, "Defaults.json");
    Check(!document.IsDirty && document.FilePath == null);
    document.Options.Add(new UserSettingsDefaultOption { Name = "Count", Type = UserSettingsOptionType.Int, DefaultValue = 7 });
    document.Options.Add(new UserSettingsDefaultOption { Name = "Volume", Type = UserSettingsOptionType.Float, DefaultValue = .75f });
    document.Options.Add(new UserSettingsDefaultOption { Name = "Enabled", Type = UserSettingsOptionType.Bool, DefaultValue = true });
    document.Options.Add(new UserSettingsDefaultOption { Name = "Caption", Type = UserSettingsOptionType.String, DefaultValue = "2026-11-25T12:00:00Z" });
    Check(document.IsDirty);
    document.Save(path);
    var saved = File.ReadAllText(path);
    Check(!document.IsDirty && !saved.Contains("\"Value\""));
    var runtime = UserSettingsProfile.Read(path);
    Check(runtime.Get("Count").Get<int>() == 7 && runtime.Get("Volume").Get<float>() == .75f && runtime.Get("Enabled").Get<bool>());
    runtime.Get("Volume").Set(.1f);
    Check((float)document.Options[1].DefaultValue == .75f);
    document.Options[1].Name = "Count";
    Throws(() => document.Save(path));
    Check(File.ReadAllText(path) == saved && document.IsDirty);
    document.Open(path);
    Check(!document.IsDirty && document.Options.Count == 4 && (string)document.Options[3].DefaultValue == "2026-11-25T12:00:00Z");
    document.Options[1].DefaultValue = float.NaN;
    Throws(() => document.Save(path));
    Check(File.ReadAllText(path) == saved);
    document.Options[1].DefaultValue = .4f;
    var copy = Path.Combine(directory, "Copy.json");
    document.Save(copy);
    Check(document.FilePath == copy && !document.IsDirty && File.ReadAllText(path) == saved);
    var broken = Path.Combine(directory, "Broken.json");
    File.WriteAllText(broken, "{}");
    Throws(() => document.Open(broken));
    Check(document.FilePath == copy && document.Options.Count == 4);
    Throws(() => document.Save(Path.Combine(testRoot, "..", "UserValues.json")));
    Check(!Directory.GetFiles(directory, "*.tmp").Any());
    document.New();
    Check(document.Options.Count == 0 && document.FilePath == null && !document.IsDirty);
});

RunScene("Angular damping persists through levels, prefabs and inspector undo", () =>
{
    var brush = (BrushBox)SceneObjects.Create(PlaceableType.BrushBox);
    brush.Movable = true;
    brush.SimulatePhysics = true;
    var body = brush.GetComponent<Rigidbody>()!;
    Check(body.AngularDamping == 0f);
    var before = InspectorState.Capture(brush);
    body.AngularDamping = 1.5f;
    var after = InspectorState.Capture(brush);
    InspectorState.Apply(brush, before);
    Check(brush.GetComponent<Rigidbody>()!.AngularDamping == 0f);
    InspectorState.Apply(brush, after);
    Check(brush.GetComponent<Rigidbody>()!.AngularDamping == 1.5f);
    var captured = EditorLevelManager.CaptureLevel(new[] { brush });
    var json = Newtonsoft.Json.JsonConvert.SerializeObject(captured, ProjectShockGL.Tools.JsonHelper.GetSettings());
    var level = Newtonsoft.Json.JsonConvert.DeserializeObject<Level>(json, ProjectShockGL.Tools.JsonHelper.GetSettings())!;
    var placement = level.Placeables.Single();
    Check(placement.RigidbodyAngularDamping == 1.5f);
    Check(LevelManager.CreateObject(Game.Instance.World, placement).GetComponent<Rigidbody>()!.AngularDamping == 1.5f);
    Check(Prefab.InstantiateAll(new PrefabData { Placeables = new[] { placement } }, Game.Instance.World)
        .Single().GetComponent<Rigidbody>()!.AngularDamping == 1.5f);
    var legacy = LevelManager.CreateObject(Game.Instance.World, new Placeable
    {
        Type = PlaceableType.BrushBox, Path = "BrushBox", Name = "LegacyDamping",
        Brush = new BrushBoxData { Movable = true, SimulatePhysics = true }
    });
    Check(legacy.GetComponent<Rigidbody>()!.AngularDamping == 0f);
    brush.GetComponent<Rigidbody>()!.AngularDamping = 0f;
    var zero = EditorLevelManager.CaptureLevel(new[] { brush }).Placeables.Single();
    Check(zero.RigidbodyAngularDamping == 0f);
    Check(Prefab.InstantiateAll(new PrefabData { Placeables = new[] { zero } }, Game.Instance.World)
        .Single().GetComponent<Rigidbody>()!.AngularDamping == 0f);
});

RunScene("Rigidbody constraints survive levels, prefabs, duplication and inspector undo", () =>
{
    var brush = (BrushBox)SceneObjects.Create(PlaceableType.BrushBox);
    brush.Movable = true;
    brush.SimulatePhysics = true;
    var body = brush.GetComponent<Rigidbody>()!;
    Check(body.Constraints == RigidbodyConstraints.None);
    var before = InspectorState.Capture(brush);
    var flags = RigidbodyConstraints.FreezePositionY | RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
    body.Constraints = flags;
    var after = InspectorState.Capture(brush);
    InspectorState.Apply(brush, before);
    Check(brush.GetComponent<Rigidbody>()!.Constraints == RigidbodyConstraints.None);
    InspectorState.Apply(brush, after);
    Check(brush.GetComponent<Rigidbody>()!.Constraints == flags);
    var captured = EditorLevelManager.CaptureLevel(new[] { brush });
    var json = Newtonsoft.Json.JsonConvert.SerializeObject(captured, ProjectShockGL.Tools.JsonHelper.GetSettings());
    var level = Newtonsoft.Json.JsonConvert.DeserializeObject<Level>(json, ProjectShockGL.Tools.JsonHelper.GetSettings())!;
    var placement = level.Placeables.Single();
    Check(placement.RigidbodyConstraints == flags);
    Check(LevelManager.CreateObject(Game.Instance.World, placement).GetComponent<Rigidbody>()!.Constraints == flags);
    var copies = Prefab.InstantiateAll(new PrefabData { Placeables = new[] { placement } }, Game.Instance.World);
    Check(copies.Single().GetComponent<Rigidbody>()!.Constraints == flags);
    var legacy = LevelManager.CreateObject(Game.Instance.World, new Placeable
    {
        Type = PlaceableType.BrushBox, Path = "BrushBox", Name = "LegacyConstraints",
        Brush = new BrushBoxData { Movable = true, SimulatePhysics = true }
    });
    Check(legacy.GetComponent<Rigidbody>()!.Constraints == RigidbodyConstraints.None);
    brush.GetComponent<Rigidbody>()!.Constraints = RigidbodyConstraints.None;
    var cleared = EditorLevelManager.CaptureLevel(new[] { brush }).Placeables.Single();
    Check(cleared.RigidbodyConstraints == RigidbodyConstraints.None);
    Check(Prefab.InstantiateAll(new PrefabData { Placeables = new[] { cleared } }, Game.Instance.World)
        .Single().GetComponent<Rigidbody>()!.Constraints == RigidbodyConstraints.None);
});

RunScene("Collider Friction persists through levels, prefabs and inspector undo", () =>
{
    var brush = (BrushBox)SceneObjects.Create(PlaceableType.BrushBox);
    Check(brush.Collider!.Friction == Collider.DefaultFriction);
    var before = InspectorState.Capture(brush);
    brush.Collider.Friction = 1.25f;
    var after = InspectorState.Capture(brush);
    InspectorState.Apply(brush, before);
    Check(brush.Collider.Friction == Collider.DefaultFriction);
    InspectorState.Apply(brush, after);
    Check(brush.Collider.Friction == 1.25f);
    var level = EditorLevelManager.CaptureLevel(new[] { brush });
    var json = Newtonsoft.Json.JsonConvert.SerializeObject(level, ProjectShockGL.Tools.JsonHelper.GetSettings());
    var restored = Newtonsoft.Json.JsonConvert.DeserializeObject<Level>(json, ProjectShockGL.Tools.JsonHelper.GetSettings())!;
    var placement = restored.Placeables.Single();
    Check(placement.Friction == 1.25f);
    Check(LevelManager.CreateObject(Game.Instance.World, placement).Collider!.Friction == 1.25f);
    var copies = Prefab.InstantiateAll(new PrefabData { Placeables = new[] { placement } }, Game.Instance.World);
    Check(copies.Single().Collider!.Friction == 1.25f);
    var legacyPlacement = Newtonsoft.Json.JsonConvert.DeserializeObject<Placeable>(
        "{\"Type\":2,\"Path\":\"BrushBox\",\"Name\":\"LegacyFriction\"}")!;
    Check(legacyPlacement.Friction == null);
    Check(LevelManager.CreateObject(Game.Instance.World, legacyPlacement).Collider!.Friction == Collider.DefaultFriction);
    brush.Collider.Friction = 0f;
    var zero = EditorLevelManager.CaptureLevel(new[] { brush }).Placeables.Single();
    Check(Prefab.InstantiateAll(new PrefabData { Placeables = new[] { zero } }, Game.Instance.World)
        .Single().Collider!.Friction == 0f);
});

RunScene("Collider SurfaceType persists through maps, prefab insertion and inspector undo", () =>
{
    var brush = (BrushBox)SceneObjects.Create(PlaceableType.BrushBox);
    Check(brush.Collider!.SurfaceType == "Default");
    var before = InspectorState.Capture(brush);
    brush.Collider.SurfaceType = "Metal";
    var after = InspectorState.Capture(brush);
    InspectorState.Apply(brush, before);
    Check(brush.Collider.SurfaceType == "Default");
    InspectorState.Apply(brush, after);
    Check(brush.Collider.SurfaceType == "Metal");
    var level = EditorLevelManager.CaptureLevel(new[] { brush });
    var json = Newtonsoft.Json.JsonConvert.SerializeObject(level, ProjectShockGL.Tools.JsonHelper.GetSettings());
    var restored = Newtonsoft.Json.JsonConvert.DeserializeObject<Level>(json, ProjectShockGL.Tools.JsonHelper.GetSettings())!;
    var placement = restored.Placeables.Single();
    Check(placement.SurfaceType == "Metal");
    var instance = LevelManager.CreateObject(Game.Instance.World, placement);
    Check(instance.Collider!.SurfaceType == "Metal");
    var prefab = new PrefabData { Placeables = new[] { placement } };
    var copies = Prefab.InstantiateAll(prefab, Game.Instance.World);
    Check(copies.Single().Collider!.SurfaceType == "Metal");
    var legacy = LevelManager.CreateObject(Game.Instance.World, new Placeable
    {
        Type = PlaceableType.BrushBox, Path = "BrushBox", Name = "LegacySurface"
    });
    Check(legacy.Collider!.SurfaceType == "Default");
    Check(new SphereCollider().SurfaceType == "Default" && new CapsuleCollider().SurfaceType == "Default");
});

Run("Lightmap cleanup protects all saved and active references and rechecks reviewed files before deletion", () =>
{
    var root = Path.Combine(testRoot, "Cleanup");
    var levels = Path.Combine(root, "Levels");
    var lightmaps = Path.Combine(root, "Lightmaps");
    Directory.CreateDirectory(Path.Combine(levels, "Nested"));
    Directory.CreateDirectory(Path.Combine(lightmaps, "Nested"));
    string Asset(string name)
    {
        var path = Path.GetFullPath(Path.Combine(lightmaps, name + ".lightmap"));
        File.WriteAllText(path, "Lightmap test data");
        return path;
    }
    var saved = Asset("Saved");
    var nested = Asset("Nested/Used");
    var active = Asset("Active");
    var unused = Asset("Old");
    var second = Asset("Nested/Old");
    File.WriteAllText(Path.Combine(lightmaps, "Keep.txt"), "Not a lightmap");
    var firstLevel = Path.Combine(levels, "A.level");
    File.WriteAllText(firstLevel, """{"Lightmap":"Saved"}""");
    File.WriteAllText(Path.Combine(levels, "Nested", "B.level"), """{"Lightmap":"Nested/Used"}""");
    File.WriteAllText(Path.Combine(levels, "C.level"), """{"Lightmap":null}""");
    var report = LightmapCleanup.Scan(root, "Active");
    Check(report.LevelCount == 3 && report.Files.Count == 2 && report.TotalBytes > 0);
    Check(report.Files.Any(file => file.FilePath == unused) && report.Files.Any(file => file.FilePath == second));
    Check(File.Exists(unused) && File.Exists(second)); // Scan is read-only.
    File.WriteAllText(firstLevel, """{"Lightmap":"Old"}""");
    Throws(() => LightmapCleanup.Delete(report, "Active"));
    Check(File.Exists(unused) && File.Exists(second));
    File.WriteAllText(firstLevel, """{"Lightmap":"Saved"}""");
    Throws(() => LightmapCleanup.Delete(report, "Old")); // Newly active unsaved bake.
    Check(File.Exists(unused) && File.Exists(second));
    File.AppendAllText(unused, "Changed");
    Throws(() => LightmapCleanup.Delete(report, "Active"));
    Check(File.Exists(unused) && File.Exists(second));
    report = LightmapCleanup.Scan(root, "Active");
    var newFile = Asset("NewAfterReview");
    Check(LightmapCleanup.Delete(report, "Active") == 2);
    Check(!File.Exists(unused) && !File.Exists(second) && File.Exists(saved) && File.Exists(nested) && File.Exists(active));
    Check(File.Exists(newFile) && File.Exists(Path.Combine(lightmaps, "Keep.txt")));
    foreach (var json in new[] { "broken", "[]", "{} garbage", """{"Lightmap":12}""", """{"Lightmap":"../Outside"}""",
                 """{"Lightmap":"Saved","Lightmap":"Other"}""", """{"Lightmap":"Saved","lightmap":"Other"}""" })
    {
        File.WriteAllText(firstLevel, json);
        Throws(() => LightmapCleanup.Scan(root, "Active"));
        Check(File.Exists(newFile) && File.Exists(saved));
    }
    File.WriteAllText(firstLevel, "{}");
    report = LightmapCleanup.Scan(root, "Active");
    File.WriteAllText(firstLevel, "corrupt after review");
    Throws(() => LightmapCleanup.Delete(report, "Active"));
    Check(File.Exists(newFile) && File.Exists(saved));
    Throws(() => LightmapCleanup.Scan(Path.Combine(root, "Missing")));
});
RunScene("Prop fits primitive colliders to offset local bounds and replaces old collision shapes", () =>
{
    var prop = Game.Instance.World.Spawn<ProjectShockGL.Placeables.Prop>();
    var min = new Vector3(1, -2, 3);
    var max = new Vector3(5, 4, 7);
    var center = (min + max) * .5f;
    var half = (max - min) * .5f;
    var fit = typeof(ProjectShockGL.Placeables.Prop).GetMethod("SetCollision",
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
    void Set(ColliderType type) => fit.Invoke(prop, new object[] { type, min, max });
    Set(ColliderType.Box);
    var box = prop.GetComponent<BoxCollider>()!;
    Check(box.Center == center && box.HalfExtents == half && prop.Collider == box);
    prop.Transform.Position = new Vector3(9, 8, 7);
    prop.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, .7f);
    prop.Transform.Scale = new Vector3(-2, 3, .5f);
    Check(Vector3.Distance(box.GetWorldCenter(), prop.Transform.Position +
        Vector3.Transform(center * prop.Transform.Scale, prop.Transform.Rotation)) < .0001f);
    Check(box.HalfExtents == half);
    Set(ColliderType.Sphere);
    var sphere = prop.GetComponent<SphereCollider>()!;
    Check(box.IsDestroyed && sphere.Center == center && Math.Abs(sphere.Radius - half.Length()) < .0001f);
    Set(ColliderType.Capsule);
    var capsule = prop.GetComponent<CapsuleCollider>()!;
    Check(sphere.IsDestroyed && capsule.Center == center && capsule.LocalAxis == Vector3.UnitY);
    var halfCylinder = capsule.Height * .5f - capsule.Radius;
    foreach (var x in new[] { min.X, max.X })
    foreach (var y in new[] { min.Y, max.Y })
    foreach (var z in new[] { min.Z, max.Z })
    {
        var point = new Vector3(x, y, z) - center;
        var nearest = new Vector3(0, Math.Clamp(point.Y, -halfCylinder, halfCylinder), 0);
        Check(Vector3.Distance(point, nearest) <= capsule.Radius + .0001f);
    }
    Set(ColliderType.None);
    Check(capsule.IsDestroyed && prop.Collider == null && prop.GetComponent<Collider>() == null);
    prop.Load(new() { ["CollisionType"] = "bOx" }); // Missing model must not create a phantom collider.
    Check(prop.Collider == null);
    Throws(() => prop.Load(new() { ["CollisionType"] = "Convex" }));
    Throws(() => prop.Load(new() { ["CollisionType"] = 99L }));
});
Run("Editor session remembers saved levels, handles missing files and separates projects", () =>
{
    var directory = Path.Combine(testRoot, "Sessions");
    var session = EditorSession.GetPath(testRoot, directory);
    Check(session == EditorSession.GetPath(Path.Combine(testRoot, "."), directory));
    Check(session != EditorSession.GetPath(Path.Combine(testRoot, "Other"), directory));
    Check(EditorSession.Read(session) == null);
    var level = Path.Combine(testRoot, "Remembered.level");
    EditorLevelManager.SaveLevel(new Level(), level);
    EditorSession.Write(session, level);
    Check(EditorSession.Read(session) == level);
    EditorSession.Write(session, null);
    Check(EditorSession.Read(session) == null);
    EditorSession.Write(session, level);
    File.Delete(level);
    Check(EditorSession.Read(session) == null);
});
if (args.Contains("--imgui"))
{
    var context = ImGuiNET.ImGui.CreateContext();
    try
    {
        var io = ImGuiNET.ImGui.GetIO();
        unsafe { io.NativePtr->IniFilename = null; io.NativePtr->LogFilename = null; }
        io.DisplaySize = new Vector2(600,1000);
        io.DeltaTime = 1f/60;
        io.Fonts.GetTexDataAsRGBA32(out IntPtr pixels, out int width, out int height, out int bytesPerPixel);
        io.Fonts.SetTexID((IntPtr)1);
        void Frame(Action draw, float x = -100, float y = -100, bool down = false)
        {
            io.AddMousePosEvent(x,y);
            io.AddMouseButtonEvent(0,down);
            ImGuiNET.ImGui.NewFrame();
            ImGuiNET.ImGui.SetNextWindowPos(Vector2.Zero);
            ImGuiNET.ImGui.SetNextWindowSize(new Vector2(400,900));
            draw();
            ImGuiNET.ImGui.Render();
        }
        Run("Bake Lighting cleanup preview draws its reviewed list without deleting files", () =>
        {
            var root = Path.Combine(testRoot, "CleanupPreview");
            Directory.CreateDirectory(Path.Combine(root, "Levels"));
            Directory.CreateDirectory(Path.Combine(root, "Lightmaps"));
            var path = Path.Combine(root, "Lightmaps", "Unused.lightmap");
            File.WriteAllText(path, "Preview only");
            var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            var reportField = typeof(LightmapBakeWindow).GetField("_cleanupReport", flags)!;
            reportField.SetValue(null, LightmapCleanup.Scan(root));
            try
            {
                Frame(() =>
                {
                    ImGuiNET.ImGui.Begin("Cleanup test");
                    ImGuiNET.ImGui.OpenPopup("Unused lightmaps");
                    typeof(LightmapBakeWindow).GetMethod("DrawCleanup", flags)!.Invoke(null, new object[] { Game.Instance.World });
                    ImGuiNET.ImGui.End();
                });
                Check(ImGuiNET.ImGui.GetDrawData().TotalVtxCount > 0 && File.Exists(path));
                Frame(() =>
                {
                    ImGuiNET.ImGui.Begin("Cleanup test");
                    if (ImGuiNET.ImGui.BeginPopupModal("Unused lightmaps"))
                    {
                        ImGuiNET.ImGui.CloseCurrentPopup();
                        ImGuiNET.ImGui.EndPopup();
                    }
                    ImGuiNET.ImGui.End();
                });
            }
            finally { reportField.SetValue(null, null); }
        });
        Run("Scene statistics share runtime metrics, toggle cleanly and stay hidden behind specialised editors", () =>
        {
            var stats = new ProjectShockGL.Rendering.RenderStatistics(50, 37, 4, 1234, 320, 240);
            var text = stats.ToDisplayText(new Vector2(640, 480));
            Check(text.Contains("FPS:") && text.Contains("CPU Update:") && text.Contains("Audio CPU:"));
            Check(text.Contains("Draw calls (excl. stats): 50") && text.Contains("World: 37   Post: 4   UI/Debug: 9"));
            Check(text.Contains("World: 320 x 240   Window: 640 x 480") && text.Contains("Managed memory:"));
            var wasOpen = UIEditor.Open;
            var shown = SceneStatistics.Show;
            try
            {
                UIEditor.Open = false;
                SceneStatistics.Show = false;
                void DrawStats() => SceneStatistics.Draw(stats, new Vector2(640, 480), new Vector2(20, 30), new Vector2(600, 450));
                Frame(DrawStats);
                var hidden = ImGuiNET.ImGui.GetDrawData().TotalVtxCount;
                SceneStatistics.Show = true;
                Frame(DrawStats);
                Check(ImGuiNET.ImGui.GetDrawData().TotalVtxCount > hidden);
                UIEditor.Open = true;
                Frame(DrawStats);
                Check(ImGuiNET.ImGui.GetDrawData().TotalVtxCount == hidden);
                UIEditor.Open = false;
                SceneStatistics.Show = false;
                Frame(DrawStats);
                Check(ImGuiNET.ImGui.GetDrawData().TotalVtxCount == hidden);
            }
            finally { UIEditor.Open = wasOpen; SceneStatistics.Show = shown; }
        });
        Run("Post Processing Editor draws effect controls, saves and guards closing modified profiles", () =>
        {
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            var editor = typeof(PostProcessingEditor);
            PostProcessingEditor.Dispose();
            var document = new PostProcessDocument(Path.Combine(testRoot, "PostProcessProfiles"));
            editor.GetField("_document", flags)!.SetValue(null, document);
            editor.GetField("_live", flags)!.SetValue(null, false);
            PostProcessingEditor.Toggle();
            void Controls()
            {
                ImGuiNET.ImGui.Begin("Post effect controls");
                editor.GetMethod("DrawEffects", flags)!.Invoke(null, [document.Profile.Effects]);
                ImGuiNET.ImGui.End();
            }
            try
            {
                Frame(Controls);
                Frame(Controls, 15, 52, true);
                Frame(Controls, 15, 52, false);
                Check(document.Profile.Effects.ColorAdjustment.Enabled && document.IsDirty);
                Frame(PostProcessingEditor.Draw);
                Check(ImGuiNET.ImGui.GetDrawData().TotalVtxCount > 0);
                PostProcessingEditor.RequestClose();
                Check(PostProcessingEditor.Open && editor.GetField("_pending", flags)!.GetValue(null) is Action);
                Frame(PostProcessingEditor.Draw);
                Frame(() =>
                {
                    ImGuiNET.ImGui.Begin("Post Processing Editor###Post Processing Editor");
                    if (ImGuiNET.ImGui.BeginPopupModal("Unsaved post processing profile"))
                    {
                        ImGuiNET.ImGui.CloseCurrentPopup();
                        ImGuiNET.ImGui.EndPopup();
                    }
                    ImGuiNET.ImGui.End();
                });
                editor.GetField("_pending", flags)!.SetValue(null, null);
                Check(PostProcessingEditor.Open && PostProcessingEditor.IsDirty);
                var path = Path.Combine(document.DirectoryPath, "EditorWindow.json");
                document.Save(path);
                document.Profile.Effects.Grain.Intensity = .2f;
                Check((bool)editor.GetMethod("Save", flags)!.Invoke(null, [false])!);
                Check(PostProcessProfile.Read(path).Effects.Grain.Intensity == .2f && !PostProcessingEditor.IsDirty);
                PostProcessingEditor.RequestClose();
                Check(!PostProcessingEditor.Open);
                PostProcessingEditor.Toggle();
                document.Profile.Effects.Grain.Intensity = .4f;
                Check(!PostProcessingEditor.AllowClose() && PostProcessingEditor.Open);
                editor.GetField("_pending", flags)!.SetValue(null, null);
                document.Discard();
                PostProcessingEditor.RequestClose();
                Check(!PostProcessingEditor.Open && !PostProcessingEditor.IsDirty);
            }
            finally { PostProcessingEditor.Dispose(); }
        });
        Run("UI Editor close requests preserve unsaved work and allow cancellation or discard", () =>
        {
            var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            var editor = typeof(UIEditor);
            var dirty = editor.GetField("_dirty", flags)!;
            var pending = editor.GetField("_pending", flags)!;
            editor.GetMethod("ResetHistory", flags)!.Invoke(null, null);
            UIEditor.Open = true;
            UIEditor.Toggle();
            Check(!UIEditor.Open && pending.GetValue(null) == null);
            UIEditor.Open = true;
            ((ProjectShockGL.UI.UIAsset)editor.GetField("_asset", flags)!.GetValue(null)!).Root.Name += "Changed";
            dirty.SetValue(null, true);
            UIEditor.Toggle();
            Check(UIEditor.Open && UIEditor.IsDirty && pending.GetValue(null) is Action);
            Frame(UIEditor.Draw);
            Frame(UIEditor.Draw);
            Check(UIEditor.Open && UIEditor.IsDirty);
            Frame(() =>
            {
                ImGuiNET.ImGui.Begin("UI Editor###UI Editor");
                if (ImGuiNET.ImGui.BeginPopupModal("Unsaved UI screen"))
                {
                    ImGuiNET.ImGui.CloseCurrentPopup();
                    ImGuiNET.ImGui.EndPopup();
                }
                ImGuiNET.ImGui.End();
            });
            pending.SetValue(null, null); // Cancel keeps the document intact.
            Check(UIEditor.Open && UIEditor.IsDirty);
            UIEditor.RequestClose(); // The title-bar close uses this same request.
            var close = (Action)pending.GetValue(null)!;
            pending.SetValue(null, null);
            close();
            Check(!UIEditor.Open && !UIEditor.IsDirty);
            editor.GetMethod("ResetHistory", flags)!.Invoke(null, null);
        });
        Run("UI Editor supports layout creation, property controls, duplication and undo", () =>
        {
            var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            var editor = typeof(UIEditor);
            var assetField = editor.GetField("_asset", flags)!;
            var selectedField = editor.GetField("_selected", flags)!;
            var previousAsset = assetField.GetValue(null);
            var previousSelection = selectedField.GetValue(null);
            try
            {
                foreach (var name in new[] { "HorizontalLayout", "VerticalLayout" })
                {
                    var layout = (ProjectShockGL.UI.WidgetData)editor.GetMethod("Create", flags)!.Invoke(null, new object[] { name })!;
                    layout.Properties["Spacing"] = 12;
                    layout.Properties["StretchChildren"] = true;
                    var child = new ProjectShockGL.UI.WidgetData { Name = "Child" };
                    layout.Children.Add(child);
                    var asset = new ProjectShockGL.UI.UIAsset();
                    asset.Root.Children.Add(layout);
                    assetField.SetValue(null, asset);
                    selectedField.SetValue(null, layout);
                    editor.GetMethod("ResetHistory", flags)!.Invoke(null, null);
                    Frame(() =>
                    {
                        ImGuiNET.ImGui.Begin("Layout properties");
                        editor.GetMethod("DrawProperties", flags)!.Invoke(null, new object[] { layout });
                        editor.GetMethod("DrawProperties", flags)!.Invoke(null, new object[] { child });
                        ImGuiNET.ImGui.End();
                    });
                    Check(ImGuiNET.ImGui.GetDrawData().TotalVtxCount > 0);
                    Check((bool)editor.GetMethod("LayoutControlled", flags)!.Invoke(null, new object[] { child })!);
                    Check(!(bool)editor.GetMethod("CanResize", flags)!.Invoke(null, new object[] { child })!);
                    UIEditor.DuplicateSelected();
                    Check(((ProjectShockGL.UI.UIAsset)assetField.GetValue(null)!).Root.Children.Count == 2);
                    UIEditor.Undo();
                    Check(((ProjectShockGL.UI.UIAsset)assetField.GetValue(null)!).Root.Children.Count == 1);
                    UIEditor.Redo();
                    var restored = ((ProjectShockGL.UI.UIAsset)assetField.GetValue(null)!).Root.Children;
                    Check(restored.Count == 2 && restored.All(node => node.Type == name && node.Properties.Value<int>("Spacing") == 12));
                }
            }
            finally
            {
                assetField.SetValue(null, previousAsset);
                selectedField.SetValue(null, previousSelection);
                editor.GetMethod("ResetHistory", flags)!.Invoke(null, null);
            }
        });
        Run("Real UserSettings Editor draws all default types and protects unsaved changes", () =>
        {
            UserSettingsEditor.Open = true;
            try
            {
                Frame(UserSettingsEditor.Draw);
                var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
                var document = (UserSettingsDocument)typeof(UserSettingsEditor).GetField("_document", flags)!.GetValue(null)!;
                foreach (var type in Enum.GetValues<UserSettingsOptionType>())
                {
                    object value = type switch
                    {
                        UserSettingsOptionType.Float => (object).5f,
                        UserSettingsOptionType.String => "Text",
                        UserSettingsOptionType.Bool => true,
                        _ => 1
                    };
                    document.Options.Add(new UserSettingsDefaultOption { Name = type.ToString(), Type = type, DefaultValue = value });
                }
                Frame(UserSettingsEditor.Draw);
                Check(ImGuiNET.ImGui.GetDrawData().TotalVtxCount > 0);
                UserSettingsEditor.Toggle();
                Check(UserSettingsEditor.Open && document.IsDirty);
                Check(!UserSettingsEditor.AllowClose() && UserSettingsEditor.Open);
                Frame(UserSettingsEditor.Draw);
                Check(ImGuiNET.ImGui.GetDrawData().TotalVtxCount > 0);
                document.New();
            }
            finally { UserSettingsEditor.Dispose(); }
        });
        Run("Real Audio Groups Editor opens configured JSON, saves and applies groups, and protects unsaved changes",()=>
        {
            var originalSettings=File.ReadAllText(settingsPath);
            var mixer=Path.Combine(testRoot,"Audio","EditorMixer.json");
            File.WriteAllText(mixer,"""{"Groups":[{"Name":"Master"},{"Name":"Effects","Parent":"Master","Volume":0.7}]}""");
            File.WriteAllText(settingsPath,originalSettings+"\n[Audio]\nGroups=EditorMixer\n");
            Settings.Initialize();
            AudioGroupsEditor.Open=true;
            try
            {
                Frame(AudioGroupsEditor.Draw);Check(ImGuiNET.ImGui.GetDrawData().TotalVtxCount>0);
                var flags=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
                var document=(AudioGroupsDocument)typeof(AudioGroupsEditor).GetField("_document",flags)!.GetValue(null)!;
                Check(document.FilePath==mixer && document.Asset.Groups.Count==2);
                document.Asset.Groups[1].Volume=.25f;
                var saved=(bool)typeof(AudioGroupsEditor).GetMethod("Save",flags)!.Invoke(null,new object[]{false})!;
                Check(saved && !document.IsDirty && Content.LoadAudioGroups("EditorMixer").Groups[1].Volume==.25f);
                Check(ProjectShockGL.Audio.Audio.GetGroup("Effects")!.Volume==.25f);
                document.Asset.Groups.Add(new ProjectShockGL.Audio.AudioGroupData{Name="Ambience",Parent="Effects"});
                Frame(AudioGroupsEditor.Draw);
                AudioGroupsEditor.Toggle();
                Check(AudioGroupsEditor.Open && document.IsDirty);
                Check(!AudioGroupsEditor.AllowClose() && AudioGroupsEditor.Open);
                Frame(AudioGroupsEditor.Draw);
                Check(ImGuiNET.ImGui.GetDrawData().TotalVtxCount>0);
            }
            finally
            {
                AudioGroupsEditor.Dispose();File.WriteAllText(settingsPath,originalSettings);Settings.Initialize();
                ProjectShockGL.Audio.Audio.ApplyGroups(new ProjectShockGL.Audio.AudioGroupsAsset());
            }
        });
        RunScene("Brush modes appear in the toolbar and Ctrl alone enables temporary snap", () =>
        {
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            var field = typeof(Editor).GetField("_windowSize",flags)!;
            var oldSize = field.GetValue(null);
            var displaySize=io.DisplaySize;
            var method = typeof(Editor).GetMethod("DrawToolbar",flags)!;
            SceneObjects.Create(PlaceableType.Brush);
            BrushShapeEditor.SetMode(BrushShapeMode.Object);
            UndoRedo.Clear();
            ObjectManipulator.SnapEnabled = false;
            try
            {
                field.SetValue(null,new Vector2(1920,1080));
                io.DisplaySize=new Vector2(1920,1080);
                void Toolbar() => method.Invoke(null,null);
                Frame(Toolbar);
                for(var x=300; x<800 && BrushShapeEditor.Mode != BrushShapeMode.Vertices; x+=3)
                {
                    Frame(Toolbar,x,40,true); Frame(Toolbar,x,40,false);
                }
                Check(BrushShapeEditor.Mode == BrushShapeMode.Vertices && !UndoRedo.CanUndo);
                for(var x=300; x<800 && BrushShapeEditor.Mode != BrushShapeMode.Faces; x+=3)
                {
                    Frame(Toolbar,x,40,true); Frame(Toolbar,x,40,false);
                }
                Check(BrushShapeEditor.Mode == BrushShapeMode.Faces);
                io.AddKeyEvent(ImGuiNET.ImGuiKey.ModCtrl,true);
                Frame(Toolbar); Frame(Toolbar);
                Check(ObjectManipulator.TemporarySnap);
                io.AddKeyEvent(ImGuiNET.ImGuiKey.ModCtrl,false);
                io.AddKeyEvent(ImGuiNET.ImGuiKey.ModShift,true);
                Frame(Toolbar); Frame(Toolbar);
                Check(!ObjectManipulator.TemporarySnap);
            }
            finally
            {
                io.AddKeyEvent(ImGuiNET.ImGuiKey.ModCtrl,false);
                io.AddKeyEvent(ImGuiNET.ImGuiKey.ModShift,false);
                Frame(()=>method.Invoke(null,null)); Frame(()=>method.Invoke(null,null));
                BrushShapeEditor.SetMode(BrushShapeMode.Object);
                field.SetValue(null,oldSize);
                io.DisplaySize=displaySize;
                BrushSliceWindow.Cancel();
            }
        });
        RunScene("Orthographic Slice drags a line, previews without mutation and cancels with Escape", () =>
        {
            var camera=ProjectShockGL.Rendering.Camera.Active;
            var transform=TransformState.Capture(camera.Transform);
            var aspect=camera.AspectRatio;var ortho=camera.Orthographic;var size=camera.OrthoSize;
            var brush=(Brush)SceneObjects.Create(PlaceableType.Brush,position:new Vector3(0,0,-4));
            var before=InspectorState.Capture(brush);UndoRedo.Clear();
            var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static;
            var pointField=typeof(BrushSliceWindow).GetField("_point",flags)!;
            var normalField=typeof(BrushSliceWindow).GetField("_normal",flags)!;
            try
            {
                camera.Transform.Position=Vector3.Zero;camera.Transform.Rotation=Quaternion.Identity;
                camera.Orthographic=true;camera.OrthoSize=4;camera.AspectRatio=io.DisplaySize.X/io.DisplaySize.Y;
                BrushSliceWindow.Show();Check(BrushSliceWindow.IsDrawingLine);
                void DrawSlice()
                {
                    BrushSliceWindow.Draw();
                    BrushSliceWindow.DrawScene(io.DisplaySize,Vector2.Zero,io.DisplaySize,true);
                }
                Frame(DrawSlice);Frame(DrawSlice);
                var centre=io.DisplaySize/2;
                Frame(DrawSlice,centre.X-60,centre.Y-80,true);
                Frame(DrawSlice,centre.X+60,centre.Y+80,true);
                Check(BrushSliceWindow.IsDrawingLine && InspectorState.Capture(brush)==before);
                Frame(DrawSlice,centre.X+60,centre.Y+80,false);
                Check(!BrushSliceWindow.IsDrawingLine && BrushSliceWindow.Open && !UndoRedo.CanUndo);
                var point=(Vector3)pointField.GetValue(null)!;var normal=(Vector3)normalField.GetValue(null)!;
                Check(Math.Abs(normal.X)>.1f && Math.Abs(normal.Y)>.1f && Math.Abs(normal.Z)<.0001f);
                var parts=BrushSlice.Split(brush.CaptureData(),point,normal);
                parts.Negative.Validate();parts.Positive.Validate();
                BrushSliceWindow.BeginLine();
                Frame(DrawSlice,centre.X-80,centre.Y,true);
                Frame(DrawSlice,centre.X+80,centre.Y,true);
                io.AddKeyEvent(ImGuiNET.ImGuiKey.Escape,true);
                Frame(DrawSlice,centre.X+80,centre.Y,true);Frame(DrawSlice,centre.X+80,centre.Y,true);
                Check(!BrushSliceWindow.IsDrawingLine && BrushSliceWindow.Open);
                Check((Vector3)pointField.GetValue(null)! == point && (Vector3)normalField.GetValue(null)! == normal);
                Check(InspectorState.Capture(brush)==before && !UndoRedo.CanUndo);
                io.AddKeyEvent(ImGuiNET.ImGuiKey.Escape,false);
                Frame(DrawSlice);Frame(DrawSlice);
                var split=SceneObjects.Slice(brush,point,normal);
                Check(split.Length==2);UndoRedo.Undo();Check(InspectorState.Capture(brush)==before);
            }
            finally
            {
                io.AddKeyEvent(ImGuiNET.ImGuiKey.Escape,false);
                BrushSliceWindow.Cancel();Frame(()=>{});Frame(()=>{});
                transform.Apply(camera.Transform);camera.AspectRatio=aspect;camera.Orthographic=ortho;camera.OrthoSize=size;
            }
        });        RunScene("Object Resize handles move a Brush in SceneView and Escape restores its complete shape", () =>
        {
            var camera=ProjectShockGL.Rendering.Camera.Active;
            var transform=TransformState.Capture(camera.Transform);
            var aspect=camera.AspectRatio;var ortho=camera.Orthographic;
            var brush=(Brush)SceneObjects.Create(PlaceableType.Brush,position:new Vector3(0,0,-4));
            var before=JsonConvert.SerializeObject(brush.CaptureData());
            var pose=TransformState.Capture(brush.Transform);
            var oldMode=ObjectManipulator.Mode;var oldLocal=ObjectManipulator.Local;
            try
            {
                camera.Transform.Position=Vector3.Zero;camera.Transform.Rotation=Quaternion.Identity;
                camera.AspectRatio=io.DisplaySize.X/io.DisplaySize.Y;camera.Orthographic=false;
                BrushShapeEditor.SetMode(BrushShapeMode.Object);ObjectManipulator.Mode=ManipulationMode.Resize;ObjectManipulator.Local=true;
                UndoRedo.Clear();
                void DrawResize()
                {
                    ImGuiNET.ImGui.Begin("Resize test");
                    ObjectManipulator.Draw(io.DisplaySize,Vector2.Zero,io.DisplaySize,true);
                    ImGuiNET.ImGui.End();
                }
                var vp=camera.GetViewMatrix()*camera.GetProjectionMatrix();
                GizmoMath.Project(brush.Transform.TransformPoint(new Vector3(.5f,0,0)),vp,io.DisplaySize,out var handle);
                Frame(DrawResize);Frame(DrawResize);
                Frame(DrawResize,handle.X,handle.Y,true);Check(ObjectResizer.IsDragging);
                Frame(DrawResize,handle.X+40,handle.Y,true);
                Check(JsonConvert.SerializeObject(brush.CaptureData())!=before && TransformState.Capture(brush.Transform)==pose);
                io.AddKeyEvent(ImGuiNET.ImGuiKey.Escape,true);
                Frame(DrawResize,handle.X+40,handle.Y,true);Frame(DrawResize,handle.X+40,handle.Y,true);
                Check(!ObjectResizer.IsDragging && JsonConvert.SerializeObject(brush.CaptureData())==before && !UndoRedo.CanUndo);
            }
            finally
            {
                io.AddKeyEvent(ImGuiNET.ImGuiKey.Escape,false);
                ObjectManipulator.Cancel();ObjectManipulator.Mode=oldMode;ObjectManipulator.Local=oldLocal;
                Frame(()=>{});Frame(()=>{});
                transform.Apply(camera.Transform);camera.AspectRatio=aspect;camera.Orthographic=ortho;
            }
        });        RunScene("Slice point picking toggles off, undoes points and Escape keeps the prior plane open", () =>
        {
            var brush=(Brush)SceneObjects.Create(PlaceableType.Brush);
            UndoRedo.Clear();
            var before=InspectorState.Capture(brush);
            BrushSliceWindow.Show();
            var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static;
            var pointField=typeof(BrushSliceWindow).GetField("_point",flags)!;
            var normalField=typeof(BrushSliceWindow).GetField("_normal",flags)!;
            var oldPoint=(Vector3)pointField.GetValue(null)!;
            var oldNormal=(Vector3)normalField.GetValue(null)!;
            void DrawSlice()
            {
                BrushSliceWindow.Draw();
                BrushSliceWindow.DrawScene(io.DisplaySize,Vector2.Zero,io.DisplaySize,false);
            }
            try
            {
                Frame(DrawSlice);Frame(DrawSlice);
                var buttonY=0;
                for(var y=110;y<200 && !BrushSliceWindow.IsPicking;y+=2)
                {
                    Frame(DrawSlice,25,y,true);Frame(DrawSlice,25,y,false);
                    if(BrushSliceWindow.IsPicking) buttonY=y;
                }
                Check(BrushSliceWindow.IsPicking && buttonY!=0);
                Frame(DrawSlice,25,buttonY,true);Frame(DrawSlice,25,buttonY,false);
                Check(!BrushSliceWindow.IsPicking && BrushSliceWindow.Open);
                BrushSliceWindow.BeginPicking();
                Check(BrushSliceWindow.AddPoint(new(-.5f,0,-.5f)));
                Check(BrushSliceWindow.AddPoint(new(.5f,0,-.5f)));
                io.AddKeyEvent(ImGuiNET.ImGuiKey.Backspace,true);
                Frame(DrawSlice);Frame(DrawSlice);
                Check(BrushSliceWindow.Hint.Contains("(1/3)"));
                io.AddKeyEvent(ImGuiNET.ImGuiKey.Backspace,false);
                Frame(DrawSlice);Frame(DrawSlice);
                io.AddKeyEvent(ImGuiNET.ImGuiKey.Escape,true);
                Frame(DrawSlice);Frame(DrawSlice);Frame(DrawSlice);
                Check(BrushSliceWindow.Open && !BrushSliceWindow.IsPicking);
                Check((Vector3)pointField.GetValue(null)! ==oldPoint && (Vector3)normalField.GetValue(null)! ==oldNormal);
                io.AddKeyEvent(ImGuiNET.ImGuiKey.Escape,false);
                Frame(DrawSlice);Frame(DrawSlice);
                BrushSliceWindow.BeginPicking();
                Check(BrushSliceWindow.AddPoint(new(-.5f,0,-.5f)));
                Check(BrushSliceWindow.AddPoint(new(.5f,0,-.5f)));
                Check(!BrushSliceWindow.AddPoint(new(0,.5f,-.5f)) && BrushSliceWindow.IsPicking);
                Check(BrushSliceWindow.Hint.Contains("(2/3)") && (Vector3)normalField.GetValue(null)! ==oldNormal);
                Check(BrushSliceWindow.AddPoint(new(0,0,.5f)) && !BrushSliceWindow.IsPicking && BrushSliceWindow.Open);
                Check(InspectorState.Capture(brush)==before && !UndoRedo.CanUndo);
            }
            finally
            {
                io.AddKeyEvent(ImGuiNET.ImGuiKey.Escape,false);
                io.AddKeyEvent(ImGuiNET.ImGuiKey.Backspace,false);
                BrushSliceWindow.Cancel();
                Frame(()=>{});Frame(()=>{});
            }
        });        RunScene("All Slice modes preview colors without mutation and Escape cancels before Apply", () =>
        {
            var brush=(Brush)SceneObjects.Create(PlaceableType.Brush);
            var before=InspectorState.Capture(brush);UndoRedo.Clear();
            var oldOrtho=Camera.Active.Orthographic;Camera.Active.Orthographic=false;
            var oldPosition=Camera.Active.Transform.Position;var oldRotation=Camera.Active.Transform.Rotation;
            Camera.Active.Transform.Position=new(0,0,5);Camera.Active.Transform.Rotation=Quaternion.Identity;
            try
            {
                foreach(var mode in Enum.GetValues<BrushSliceMode>())
                {
                    BrushSliceWindow.Mode=mode;BrushSliceWindow.KeepPositive=false;BrushSliceWindow.Show();
                    var colors=new HashSet<uint>();var greenX=0f;var greenCount=0;
                    void DrawSlice()
                    {
                        BrushSliceWindow.Draw();BrushSliceWindow.DrawScene(io.DisplaySize,Vector2.Zero,io.DisplaySize,false);
                        colors.Clear();greenX=0;greenCount=0;
                        var vertices=ImGuiNET.ImGui.GetBackgroundDrawList().VtxBuffer;
                        for(var i=0;i<vertices.Size;i++)
                        {
                            var vertex=vertices[i];colors.Add(vertex.col);
                            if(vertex.col==0xFF66DD66){greenX+=vertex.pos.X;greenCount++;}
                        }
                    }
                    Frame(DrawSlice);Frame(DrawSlice);
                    Check(InspectorState.Capture(brush)==before && !UndoRedo.CanUndo);
                    if(mode==BrushSliceMode.InsertVertices)Check(colors.Contains(0xFF55DDFF));
                    else Check(colors.Contains(0xFF66DD66) && colors.Contains(mode==BrushSliceMode.Clip?0xFF5555FFu:0xFFFFAA66u));
                    if(mode==BrushSliceMode.Clip)Check(greenCount>0 && greenX/greenCount<io.DisplaySize.X*.5f);
                    if(mode==BrushSliceMode.Clip)
                    {
                        BrushSliceWindow.KeepPositive=true;Frame(DrawSlice);
                        Check(greenCount>0 && greenX/greenCount>io.DisplaySize.X*.5f);
                        Check(InspectorState.Capture(brush)==before && !UndoRedo.CanUndo);

                    }
                    io.AddKeyEvent(ImGuiNET.ImGuiKey.Escape,true);Frame(DrawSlice);
                    io.AddKeyEvent(ImGuiNET.ImGuiKey.Escape,false);Frame(DrawSlice);
                    Check(!BrushSliceWindow.Open && InspectorState.Capture(brush)==before && !UndoRedo.CanUndo);
                    BrushSliceWindow.Show();Frame(DrawSlice);
                    var applied=BrushSliceWindow.Apply();
                    Check(!BrushSliceWindow.Open && applied.Length==(mode==BrushSliceMode.Split?2:1));
                    UndoRedo.Undo();Check(InspectorState.Capture(brush)==before);UndoRedo.Clear();Selection.Object=brush;
                }
            }
            finally {BrushSliceWindow.Cancel();BrushSliceWindow.Mode=BrushSliceMode.Split;BrushSliceWindow.KeepPositive=false;Camera.Active.Orthographic=oldOrtho;Camera.Active.Transform.Position=oldPosition;Camera.Active.Transform.Rotation=oldRotation;}
        });        RunScene("Slice preview cancels with Escape without modifying geometry or history", () =>
        {
            var brush=(Brush)SceneObjects.Create(PlaceableType.Brush);
            var before=InspectorState.Capture(brush);UndoRedo.Clear();
            BrushSliceWindow.Show();Check(BrushSliceWindow.Open);
            void DrawSlice()
            {
                BrushSliceWindow.Draw();
                BrushSliceWindow.DrawScene(io.DisplaySize,Vector2.Zero,io.DisplaySize,false);
            }
            Frame(DrawSlice);Frame(DrawSlice);
            Check(InspectorState.Capture(brush)==before && !UndoRedo.CanUndo);
            io.AddKeyEvent(ImGuiNET.ImGuiKey.Escape,true);
            Frame(DrawSlice);Frame(DrawSlice);
            Check(!BrushSliceWindow.Open && !UndoRedo.CanUndo && InspectorState.Capture(brush)==before);
            Check(Game.Instance.World.GetAllObjects(true).Length==1);
            io.AddKeyEvent(ImGuiNET.ImGuiKey.Escape,false);
            Frame(()=>{});Frame(()=>{});
        });        RunScene("Texture window picks Brush polygon in SceneView and fits it with undo", () =>
        {
            var camera = ProjectShockGL.Rendering.Camera.Active;
            var transform = TransformState.Capture(camera.Transform);
            var aspect = camera.AspectRatio;
            var ortho = camera.Orthographic;
            var brush = (Brush)SceneObjects.Create(PlaceableType.Brush,position:new Vector3(0,0,-8));
            brush.SetData(BrushData.CreateBox(new Vector3(2,4,6)));
            var id = brush.CaptureData().Faces[4].Id;
            UndoRedo.Clear();
            BrushShapeEditor.SetMode(BrushShapeMode.Vertices);
            BrushTextureWindow.Open = true;
            Check(BrushShapeEditor.Mode == BrushShapeMode.Object);
            try
            {
                camera.Transform.Position = Vector3.Zero;
                camera.Transform.Rotation = Quaternion.Identity;
                camera.AspectRatio = io.DisplaySize.X/io.DisplaySize.Y;
                camera.Orthographic = false;
                Selection.Object = null;
                BrushTextureWindow.PickAt(io.DisplaySize/2,io.DisplaySize);
                Check(Selection.Object == brush);
                var before = InspectorState.Capture(brush);
                void DrawTexture() => BrushTextureWindow.Draw(io.DisplaySize,Vector2.Zero,io.DisplaySize);
                Frame(DrawTexture);
                for(var y=200;y<330 && brush.CaptureData().Faces.Single(f=>f.Id==id).Settings.TextureScale == null;y+=3)
                {
                    Frame(DrawTexture,20,y,true); Frame(DrawTexture,20,y,false);
                }
                Check(brush.CaptureData().Faces.Single(f=>f.Id==id).Settings.TextureScale == new Vector2(.5f,.25f));
                Check(brush.CaptureData().Faces.Where(f=>f.Id!=id).All(f=>f.Settings.TextureScale == null));
                UndoRedo.Undo(); Check(InspectorState.Capture(brush)==before);
                UndoRedo.Redo(); Check(brush.CaptureData().Faces.Single(f=>f.Id==id).Settings.TextureScale == new Vector2(.5f,.25f));
                BrushShapeEditor.SetMode(BrushShapeMode.Faces);
                Check(!BrushTextureWindow.Open);
            }
            finally
            {
                BrushTextureWindow.Open = false;
                BrushShapeEditor.SetMode(BrushShapeMode.Object);
                transform.Apply(camera.Transform); camera.AspectRatio=aspect; camera.Orthographic=ortho;
            }
        });        RunScene("Texture NoDraw checkbox edits Brush and BrushBox faces with shared UndoRedo", () =>
        {
            var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static;
            var method=typeof(BrushTextureWindow).GetMethod("DrawSettings",flags)!;
            var faceField=typeof(BrushTextureWindow).GetField("_face",flags)!;
            var polygonField=typeof(BrushTextureWindow).GetField("_polygon",flags)!;
            var oldFace=faceField.GetValue(null);var oldPolygon=polygonField.GetValue(null);
            try
            {
                foreach(var type in new[]{PlaceableType.BrushBox,PlaceableType.Brush})
                {
                    var obj=SceneObjects.Create(type);UndoRedo.Clear();
                    faceField.SetValue(null,BrushFace.PositiveZ);
                    if(obj is Brush brush) polygonField.SetValue(null,brush.CaptureData().Faces[0].Id);
                    var point=Vector2.Zero;
                    void Settings()
                    {
                        ImGuiNET.ImGui.Begin("NoDraw controls");
                        method.Invoke(null,[obj]);
                        point=(ImGuiNET.ImGui.GetItemRectMin()+ImGuiNET.ImGui.GetItemRectMax())*.5f;
                        ImGuiNET.ImGui.End();
                    }
                    Frame(Settings);Frame(Settings);
                    Frame(Settings,point.X,point.Y,true);Frame(Settings,point.X,point.Y,false);
                    bool NoDraw()=>obj is Brush convex?convex.CaptureData().Faces[0].Settings.NoDraw:((BrushBox)obj).Faces.GetValueOrDefault(BrushFace.PositiveZ)?.NoDraw==true;
                    Check(NoDraw() && UndoRedo.CanUndo);UndoRedo.Undo();Check(!NoDraw());UndoRedo.Redo();Check(NoDraw());
                }
            }
            finally {faceField.SetValue(null,oldFace);polygonField.SetValue(null,oldPolygon);}
        });        RunScene("Real Texture window draws face controls, fits through its button and restores with undo", () =>
        {
            var brush = (BrushBox)SceneObjects.Create(PlaceableType.BrushBox);
            brush.Size = new Vector3(2, 4, 6);
            Selection.Object = brush;
            UndoRedo.Clear();
            BrushTextureWindow.Open = true;
            try
            {
                void DrawTexture() => BrushTextureWindow.Draw(new Vector2(600, 1000), Vector2.Zero, new Vector2(600, 1000));
                Frame(DrawTexture);
                Check(ImGuiNET.ImGui.GetDrawData().TotalVtxCount > 0);
                for (var y = 200; y < 330 && !brush.Faces.ContainsKey(BrushFace.PositiveZ); y += 3)
                {
                    Frame(DrawTexture, 20, y, true);
                    Frame(DrawTexture, 20, y, false);
                }
                Check(brush.Faces.TryGetValue(BrushFace.PositiveZ, out var settings) &&
                    settings.TextureScale == new Vector2(0.5f, 0.25f));
                UndoRedo.Undo();
                Check(brush.Faces.Count == 0);
                UndoRedo.Redo();
                Check(brush.Faces[BrushFace.PositiveZ].TextureScale == new Vector2(0.5f, 0.25f));
            }
            finally { BrushTextureWindow.Open = false; }
        });
        RunScene("Outputs window edits the selected Entity and keeps history across selection changes and close", () =>
        {
            var first = (Entity)SceneObjects.Create(PlaceableType.Entity, "Check");
            var second = (Entity)SceneObjects.Create(PlaceableType.Entity, "Check");
            Selection.Object = first;
            UndoRedo.Clear();
            OutputsWindow.Show();
            try
            {
                Frame(OutputsWindow.Draw);
                for (var y = 45; y < 100 && first.Outputs.Count == 0; y += 3)
                {
                    Frame(OutputsWindow.Draw, 30, y, true);
                    Frame(OutputsWindow.Draw, 30, y, false);
                }
                Check(first.Outputs.Count == 1 && second.Outputs.Count == 0);
                UndoRedo.Undo(); Check(first.Outputs.Count == 0);
                UndoRedo.Redo(); Check(first.Outputs.Count == 1);
                Frame(OutputsWindow.Draw);
                Frame(OutputsWindow.Draw, 35, 74, true);
                Frame(OutputsWindow.Draw, 35, 74, false);
                Check(io.WantTextInput);
                foreach (var ch in "ManualEvent")
                {
                    io.AddInputCharacter(ch);
                    Frame(OutputsWindow.Draw);
                }
                Check(first.Outputs[0].Event == "ManualEvent");
                Selection.Object = second;
                Frame(OutputsWindow.Draw);
                UndoRedo.Undo();
                Check(first.Outputs[0].Event == "" && second.Outputs.Count == 0);
                UndoRedo.Redo(); Check(first.Outputs[0].Event == "ManualEvent");
                Selection.Object = first;
                Frame(OutputsWindow.Draw);
                Frame(OutputsWindow.Draw, 35, 74, true);
                Frame(OutputsWindow.Draw, 35, 74, false);
                io.AddInputCharacter('X'); Frame(OutputsWindow.Draw);
                Check(first.Outputs[0].Event != "ManualEvent");
                OutputsWindow.Open = false;
                UndoRedo.Undo(); Check(first.Outputs[0].Event == "ManualEvent");
                OutputsWindow.Open = true;
                Selection.Set([first, second]); Frame(OutputsWindow.Draw);
                Check(first.Outputs.Count == 1 && second.Outputs.Count == 0);
                Selection.Object = null; Frame(OutputsWindow.Draw);
                Selection.Object = first;
                SceneObjects.Delete(first);
                Frame(OutputsWindow.Draw);
                UndoRedo.Undo();
                Frame(OutputsWindow.Draw);
                var restored = (Entity)Selection.Object!;
                Check(restored.Outputs[0].Event == "ManualEvent");
            }
            finally { OutputsWindow.Open = false; }
        });
        RunScene("Real Scene folders select their contents and accept a multi-object drag", () =>
        {
            var a = SceneObjects.Create(PlaceableType.BrushBox);
            var b = SceneObjects.Create(PlaceableType.BrushBox);
            var first = SceneFolders.Create("First");
            var second = SceneFolders.Create("Second");
            Selection.Set([a, b]);
            SceneFolders.MoveSelected(first);
            Selection.Object = null;
            void FoldersPanel()
            {
                ImGuiNET.ImGui.Begin("Folder checks");
                SceneFolders.Draw();
                ImGuiNET.ImGui.End();
            }
            Frame(FoldersPanel);
            Frame(FoldersPanel, 75, 52, true);
            Frame(FoldersPanel, 75, 52, false);
            Check(Selection.Objects.Length == 2);
            Frame(FoldersPanel, 65, 70);
            Frame(FoldersPanel, 65, 70, true);
            Frame(FoldersPanel, 80, 75, true);
            Frame(FoldersPanel, 70, 102, true);
            Frame(FoldersPanel, 70, 102, false);
            Check(SceneFolders.Capture().Single(folder => folder.Id == second).ObjectIds.Length == 2);
            UndoRedo.Undo();
            Check(SceneFolders.Capture().Single(folder => folder.Id == first).ObjectIds.Length == 2);
            Frame(FoldersPanel, 42, 52, true);
            Frame(FoldersPanel, 42, 52, false);
            Check(!SceneFolders.Capture().Single(folder => folder.Id == first).Expanded && Selection.Objects.Length == 2);
            Frame(FoldersPanel, 42, 52, true);
            Frame(FoldersPanel, 42, 52, false);
            Check(SceneFolders.Capture().Single(folder => folder.Id == first).Expanded);
            Frame(FoldersPanel, 12, 52, true);
            Frame(FoldersPanel, 12, 52, false);
            Check(!SceneFolders.Capture().Single(folder => folder.Id == first).Visible && !a.IsEditorVisible && !b.IsEditorVisible);
            UndoRedo.Undo(); Check(a.IsEditorVisible && b.IsEditorVisible);
        });
        Run("Entity class picker searches and fills Class without altering asset parameters", () =>
        {
            var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            var editor = typeof(EntityAssetEditor);
            var documentField = editor.GetField("_document", flags)!;
            var previous = documentField.GetValue(null);
            var document = new EntityAssetDocument(Path.Combine(testRoot, "Entities"));
            document.Parameters.Add(new EntityAssetParameter { Key = "Keep", Value = "Unchanged" });
            documentField.SetValue(null, document);
            var first = true;
            void DrawPicker()
            {
                ImGuiNET.ImGui.Begin("Class picker check");
                if (first)
                {
                    first = false;
                    editor.GetField("_classes", flags)!.SetValue(null, EntityClassCatalog.GetClasses());
                    editor.GetField("_classSearch", flags)!.SetValue(null, "CheckEntity, EditorChecks");
                    ImGuiNET.ImGui.OpenPopup("Choose Entity class");
                }
                if (ImGuiNET.ImGui.IsPopupOpen("Choose Entity class")) ImGuiNET.ImGui.SetNextWindowPos(new Vector2(100, 100));
                editor.GetMethod("DrawClassPicker", flags)!.Invoke(null, null);
                ImGuiNET.ImGui.End();
            }
            try
            {
                Frame(DrawPicker);
                Frame(DrawPicker);
                Frame(DrawPicker, 140, 143, true);
                Frame(DrawPicker, 140, 143, false);
                Check(document.Class == "CheckEntity, EditorChecks" && document.AssetId == null &&
                    document.Parameters.Single().Value == "Unchanged" && document.IsDirty);
            }
            finally { documentField.SetValue(null, previous); }
        });
        Run("Real entity asset editor draws its draft and confirms unsaved New and close actions", () =>
        {
            var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            var field = typeof(EntityAssetEditor).GetField("_document", flags)!;
            var previous = field.GetValue(null);
            var document = new EntityAssetDocument(Path.Combine(testRoot, "Entities"));
            field.SetValue(null, document);
            EntityAssetEditor.Open = true;
            try
            {
                Frame(EntityAssetEditor.Draw);
                document.Class = typeof(CheckEntity).AssemblyQualifiedName!;
                document.Parameters.Add(new EntityAssetParameter { Key = "Enabled", Kind = EntityParameterKind.Boolean, Value = "true" });
                Frame(EntityAssetEditor.Draw);
                Check(ImGuiNET.ImGui.GetDrawData().TotalVtxCount > 0 && document.IsDirty && document.AssetId == null);
                EntityAssetEditor.Toggle();
                Check(EntityAssetEditor.Open && document.IsDirty);
                Check(!EntityAssetEditor.AllowClose());
                Frame(EntityAssetEditor.Draw);
                Check(ImGuiNET.ImGui.IsPopupOpen("Unsaved entity asset", ImGuiNET.ImGuiPopupFlags.AnyPopupId));
                Frame(() =>
                {
                    EntityAssetEditor.Draw();
                    ImGuiNET.ImGui.Begin("Entity Asset Editor");
                    if (ImGuiNET.ImGui.BeginPopupModal("Unsaved entity asset"))
                    {
                        ImGuiNET.ImGui.CloseCurrentPopup();
                        ImGuiNET.ImGui.EndPopup();
                    }
                    ImGuiNET.ImGui.End();
                });
                Check(document.IsDirty);
                var report = new AssetReferenceRepairReport();
                report.Errors.Add("Entities/Test.json: missing asset");
                typeof(EntityAssetEditor).GetField("_repairReport", flags)!.SetValue(null, report);
                typeof(EntityAssetEditor).GetField("_showRepairReport", flags)!.SetValue(null, true);
                Frame(EntityAssetEditor.Draw);
                Check(ImGuiNET.ImGui.IsPopupOpen("Asset References Report", ImGuiNET.ImGuiPopupFlags.AnyPopupId));
                Check(ImGuiNET.ImGui.GetDrawData().TotalVtxCount > 0);
                Frame(() =>
                {
                    EntityAssetEditor.Draw();
                    ImGuiNET.ImGui.Begin("Entity Asset Editor");
                    if (ImGuiNET.ImGui.BeginPopupModal("Asset References Report"))
                    {
                        ImGuiNET.ImGui.CloseCurrentPopup();
                        ImGuiNET.ImGui.EndPopup();
                    }
                    ImGuiNET.ImGui.End();
                });
            }
            finally
            {
                document.New();
                typeof(EntityAssetEditor).GetField("_pending", flags)!.SetValue(null, null);
                typeof(EntityAssetEditor).GetField("_askUnsaved", flags)!.SetValue(null, false);
                EntityAssetEditor.Open = false;
                field.SetValue(null, previous);
            }
        });
        Run("Bake Lighting window draws quality controls without changing settings and cancels on level transitions", () =>
        {
            var world=Game.Instance.World;
            var settings=world.LightmapSettings;
            try
            {
                LightmapBakeWindow.Open=true;
                Frame(LightmapBakeWindow.Draw);
                Check(ImGuiNET.ImGui.GetDrawData().TotalVtxCount>0 && world.LightmapSettings==settings);
                world.Spawn<BrushBox>();
                world.LightmapSettings=new ProjectShockGL.Rendering.LightmapBakeSettings{AtlasSize=64,SurfaceSize=32,Padding=1,IndirectEnabled=false};
                var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static;
                typeof(LightmapBakeWindow).GetMethod("Begin",flags)!.Invoke(null,[world]);
                var session=(LightmapBakeSession)typeof(LightmapBakeWindow).GetField("_session",flags)!.GetValue(null)!;
                Check(session.IsBusy);
                LightmapBakeWindow.Open=false;
                LevelManager.Load(new Level());
                var clock=System.Diagnostics.Stopwatch.StartNew();
                while(session.IsBusy && clock.Elapsed<TimeSpan.FromSeconds(10)){LightmapBakeWindow.Update();Thread.Yield();}
                Check(!session.IsBusy && session.State==LightmapBakeState.Cancelled && world.LightmapAsset==null);
            }
            finally {LightmapBakeWindow.Dispose();world.LightmapSettings=settings;}
        });
        Run("Scene axis indicator follows camera rotation, stays in its corner and does not capture input", () =>
        {
            var previousUI = UIEditor.Open;
            try
            {
                UIEditor.Open = false;
                var rotation = Quaternion.CreateFromYawPitchRoll(.7f, -.4f, .2f);
                foreach (var axis in SceneAxes.GetAxes(rotation))
                {
                    var worldAxis = axis.Name == "X" ? Vector3.UnitX : axis.Name == "Y" ? Vector3.UnitY : Vector3.UnitZ;
                    var expected = new Vector3(
                        Vector3.Dot(worldAxis, Vector3.Transform(Vector3.UnitX, rotation)),
                        Vector3.Dot(worldAxis, Vector3.Transform(Vector3.UnitY, rotation)),
                        Vector3.Dot(worldAxis, Vector3.Transform(Vector3.UnitZ, rotation)));
                    Check(Vector3.Distance(axis.Direction, expected) < .0001f);
                }
                Vector2[] AxisFrame(Quaternion view, bool small = false)
                {
                    io.AddMousePosEvent(640, 160);
                    io.AddMouseButtonEvent(0, false);
                    ImGuiNET.ImGui.NewFrame();
                    SceneAxes.Draw(new Vector2(100), small ? new Vector2(200) : new Vector2(700, 500), view);
                    ImGuiNET.ImGui.Render();
                    var points = new List<Vector2>();
                    var drawData = ImGuiNET.ImGui.GetDrawData();
                    for (var listIndex = 0; listIndex < drawData.CmdListsCount; listIndex++)
                    {
                        var list = drawData.CmdLists[listIndex];
                        for (var i = 0; i < list.VtxBuffer.Size; i++) points.Add(list.VtxBuffer[i].pos);
                    }
                    return points.ToArray();
                }
                var straight = AxisFrame(Quaternion.Identity);
                var angled = AxisFrame(rotation);
                Check(straight.Length > 0 && angled.Length > 0 && !straight.SequenceEqual(angled));
                Check(angled.All(point => point.X >= 580 && point.X <= 700 && point.Y >= 100 && point.Y <= 220));
                AxisFrame(rotation);
                Check(!io.WantCaptureMouse);
                UIEditor.Open = true;
                Check(AxisFrame(rotation).Length == 0);
                UIEditor.Open = false;
                Check(AxisFrame(rotation, small: true).Length == 0);
            }
            finally { UIEditor.Open = previousUI; }
        });
        RunScene("Real Scene Shift-click toggles membership and multiple Inspector does not edit objects", () =>
        {
            var a = SceneObjects.Create(PlaceableType.BrushBox);
            var b = SceneObjects.Create(PlaceableType.BrushBox);
            Selection.Object = null;
            var sizeField = typeof(Editor).GetField("_windowSize", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
            var previousSize = sizeField.GetValue(null);
            sizeField.SetValue(null, new Vector2(1280, 768));
            var drawScene = typeof(Editor).GetMethod("DrawHierarchy", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
            void Scene() => drawScene.Invoke(null, null);
            var firstRowY = Editor.SceneMin.Y + 28;
            var secondRowY = firstRowY + 17;
            try
            {
                Frame(Scene);
                Frame(Scene, 30, firstRowY);
                Frame(Scene, 30, firstRowY, true); Frame(Scene, 30, firstRowY, false);
                Check(Selection.Object == a && Selection.Objects.Length == 1);
                io.AddKeyEvent(ImGuiNET.ImGuiKey.ModShift, true);
                Frame(Scene, 30, secondRowY);
                Frame(Scene, 30, secondRowY, true); Frame(Scene, 30, secondRowY, false);
                Check(Selection.Contains(a) && Selection.Contains(b) && Selection.Objects.Length == 2);
                Frame(Inspector.Draw, 30, 110, true); Frame(Inspector.Draw, 80, 110, true); Frame(Inspector.Draw, 80, 110, false);
                Check(a.Transform.Position == Vector3.Zero && b.Transform.Position == Vector3.Zero);
                Frame(Scene); Frame(Scene, 30, firstRowY);
                Frame(Scene, 30, firstRowY, true); Frame(Scene, 30, firstRowY, false);
                Check(Selection.Object == b && Selection.Objects.Length == 1);
            }
            finally
            {
                io.AddKeyEvent(ImGuiNET.ImGuiKey.ModShift, false);
                Frame(Scene);
                sizeField.SetValue(null, previousSize);
            }
        });
        Run("Real ImGui Inspector checkbox and a multi-frame numeric drag undo before the earlier transform", () =>
        {
            EditorLevelManager.NewLevel();
            var obj = (CheckEntity)Entity.Create("Check")!;
            Selection.Object = obj;
            Frame(Inspector.Draw);
            var clicked = false;
            for (var y = 105; y <= 135 && !clicked; y += 3)
            {
                Frame(Inspector.Draw,15,y,true);
                Frame(Inspector.Draw,15,y,false);
                clicked = !obj.IsActive;
            }
            Check(clicked && UndoRedo.CanUndo);
            UndoRedo.Undo();
            Check(obj.IsActive && !UndoRedo.CanUndo);
            UndoRedo.Redo();
            Check(!obj.IsActive);
            obj.SetActive(true);
            UndoRedo.Clear();
            obj.Transform.Position = Vector3.One;
            UndoRedo.Register(new PropertyChangeAction<Vector3>(v => obj.Transform.Position=v,Vector3.Zero,Vector3.One));
            for (var y = 170; y <= 205 && obj.Number == 0; y += 3)
            {
                Frame(Inspector.Draw,30,y,true);
                Frame(Inspector.Draw,70,y,true);
                Frame(Inspector.Draw,110,y,true);
                Frame(Inspector.Draw,110,y,false);
            }
            Check(obj.Number != 0);
            var number = obj.Number;
            UndoRedo.Undo();
            Check(obj.Number == 0 && obj.Transform.Position == Vector3.One);
            UndoRedo.Undo();
            Check(obj.Transform.Position == Vector3.Zero && !UndoRedo.CanUndo);
            UndoRedo.Redo();
            UndoRedo.Redo();
            Check(obj.Number == number);
        });
        Run("Real ImGui text editing is one history action after leaving the field", () =>
        {
            EditorLevelManager.NewLevel();
            var obj = (CheckEntity)Entity.Create("Check")!;
            Selection.Object = obj;
            Frame(Inspector.Draw);
            for (var y = 145; y <= 175 && !io.WantTextInput; y += 3)
            {
                Frame(Inspector.Draw,30,y,true);
                Frame(Inspector.Draw,30,y,false);
            }
            Check(io.WantTextInput);
            foreach (var ch in "Door-01")
            {
                io.AddInputCharacter(ch);
                Frame(Inspector.Draw);
            }
            Check(obj.Name == "Door-01");
            Frame(Inspector.Draw,350,500,true);
            Frame(Inspector.Draw,350,500,false);
            UndoRedo.Undo();
            Check(obj.Name == "" && !UndoRedo.CanUndo);
            UndoRedo.Redo();
            Check(obj.Name == "Door-01");
        });
        RunScene("Real Groups controls assign and remove mixed members and toggle only editor visibility", () =>
        {
            var world = Game.Instance.World;
            var obj = SceneObjects.Create(PlaceableType.BrushBox);
            var detail = world.Details.Add(new DetailPlacement { AssetPath = "Tests/Grass" });
            SceneGroups.Load([new EditorGroupData { Id = "ui-room", Name = "Room" }]);
            Selection.Object = obj; Selection.ToggleDetail(detail.Id); UndoRedo.Clear();
            void DrawGroups()
            {
                ImGuiNET.ImGui.Begin("Detail Groups test");
                SceneGroups.Draw(world.GetAllObjects(true));
                ImGuiNET.ImGui.End();
            }
            Frame(DrawGroups);
            Frame(DrawGroups, 55, 82, true); Frame(DrawGroups, 55, 82, false);
            Frame(DrawGroups, 40, 105, true); Frame(DrawGroups, 40, 105, false);
            Check(obj.EditorGroups.Contains("ui-room") && world.Details[0].EditorGroups.Contains("ui-room"));
            UndoRedo.Undo(); Check(!obj.EditorGroups.Contains("ui-room") && world.Details[0].EditorGroups.Count == 0);
            UndoRedo.Redo();
            Frame(DrawGroups, 14, 82, true); Frame(DrawGroups, 14, 82, false);
            Check(!obj.IsEditorVisible && !EditorSelectionTarget.ForDetail(world, detail.Id).IsEditorVisible && obj.IsActive);
            UndoRedo.Undo();
            Frame(DrawGroups, 40, 128, true); Frame(DrawGroups, 40, 128, false);
            Check(!obj.EditorGroups.Contains("ui-room") && world.Details[0].EditorGroups.Count == 0);
            UndoRedo.Undo();
            Check(obj.EditorGroups.Contains("ui-room") && world.Details[0].EditorGroups.Contains("ui-room"));
        });        RunScene("Real Detail Inspector drags transform fields and restores them through shared Undo/Redo", () =>
        {
            var world = Game.Instance.World;
            var detail = world.Details.Add(new DetailPlacement { AssetPath = "Tests/Grass" });
            Selection.SelectDetail(detail.Id);
            UndoRedo.Clear();
            Frame(Inspector.Draw);
            for (var y = 38; y <= 66 && world.Details[0].Position == Vector3.Zero; y += 2)
            {
                Frame(Inspector.Draw, 30, y, true);
                Frame(Inspector.Draw, 70, y, true);
                Frame(Inspector.Draw, 110, y, true);
                Frame(Inspector.Draw, 110, y, false);
            }
            var edited = world.Details[0].Position;
            Check(edited != Vector3.Zero && UndoRedo.CanUndo);
            UndoRedo.Undo();
            Check(world.Details[0].Position == Vector3.Zero && !UndoRedo.CanUndo);
            UndoRedo.Redo();
            Check(world.Details[0].Position == edited && Selection.Detail?.Id == detail.Id);
            Check(world.GetAllObjects(true).Length == 0);
        });        RunScene("Real Palette creation and Inspector deletion participate in the same history", () =>
        {
            var world = Game.Instance.World;
            Frame(Palette.Draw);
            for (var y=800;y<=895 && world.GetAllObjects(true).Length==0;y+=3)
            {
                Frame(Palette.Draw,100,y,true);
                Frame(Palette.Draw,100,y,false);
            }
            var brush = Selection.Object as BrushBox;
            Check(brush != null && UndoRedo.CanUndo);
            var reference = EditorObjectReference.Get(brush!);
            UndoRedo.Undo();
            Check(world.GetAllObjects(true).Length==0 && brush!.IsDestroyed);
            UndoRedo.Redo();
            Check(Selection.Object==reference.Current && !reference.Current.IsDestroyed);
            var deletePosition = Vector2.Zero;
            Frame(() =>
            {
                Inspector.Draw();
                ImGuiNET.ImGui.Begin("Inspector");
                deletePosition = new Vector2(205, ImGuiNET.ImGui.GetCursorScreenPos().Y - ImGuiNET.ImGui.GetStyle().ItemSpacing.Y - ImGuiNET.ImGui.GetFrameHeight() * .5f);
                ImGuiNET.ImGui.End();
            });
            Frame(Inspector.Draw, deletePosition.X, deletePosition.Y, true);
            Frame(Inspector.Draw, deletePosition.X, deletePosition.Y, false);
            Check(world.GetAllObjects(true).Length==0);
            UndoRedo.Undo();
            Check(Selection.Object==reference.Current && world.GetAllObjects(true).Length==1);
            UndoRedo.Undo();
            Check(world.GetAllObjects(true).Length==0);
        });
        RunScene("Shift-click selects Brush vertices even where the existing gizmo overlaps them", () =>
        {
            var camera = ProjectShockGL.Rendering.Camera.Active;
            var transform = TransformState.Capture(camera.Transform);
            var aspect = camera.AspectRatio;
            var ortho = camera.Orthographic;
            var brush = (Brush)SceneObjects.Create(PlaceableType.Brush, position: new Vector3(0, 0, -4));
            brush.SetData(BrushData.CreateBox(new Vector3(.4f)));
            var original = brush.CaptureData();
            var selected = (HashSet<Guid>)typeof(BrushShapeEditor).GetField("Selected", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
            try
            {
                camera.Transform.Position = Vector3.Zero;
                camera.Transform.Rotation = Quaternion.Identity;
                camera.AspectRatio = io.DisplaySize.X / io.DisplaySize.Y;
                camera.Orthographic = false;
                ObjectManipulator.Local = false;
                ObjectManipulator.SnapEnabled = false;
                BrushShapeEditor.SetMode(BrushShapeMode.Vertices);
                void DrawShape()
                {
                    ImGuiNET.ImGui.Begin("Vertex selection test");
                    BrushShapeEditor.Draw(io.DisplaySize, Vector2.Zero, io.DisplaySize, true);
                    ImGuiNET.ImGui.End();
                }
                var vp = camera.GetViewMatrix() * camera.GetProjectionMatrix();
                GizmoMath.Project(brush.Transform.TransformPoint(original.Vertices[7].Position), vp, io.DisplaySize, out var left);
                GizmoMath.Project(brush.Transform.TransformPoint(original.Vertices[6].Position), vp, io.DisplaySize, out var right);
                Frame(DrawShape, left.X, left.Y, true); Frame(DrawShape, left.X, left.Y, false);
                Check(selected.SetEquals([original.Vertices[7].Id]));
                io.AddKeyEvent(ImGuiNET.ImGuiKey.ModShift, true);
                Frame(DrawShape);
                Frame(DrawShape, right.X, right.Y, true);
                Check(!BrushShapeEditor.IsDragging && selected.SetEquals([original.Vertices[7].Id, original.Vertices[6].Id]));
                Frame(DrawShape, right.X, right.Y, false);
                Frame(DrawShape, right.X, right.Y, true); Frame(DrawShape, right.X, right.Y, false);
                Check(selected.SetEquals([original.Vertices[7].Id]));
                Frame(DrawShape, right.X, right.Y, true); Frame(DrawShape, right.X, right.Y, false);
                Frame(DrawShape, 15, 950, true); Frame(DrawShape, 15, 950, false);
                Check(selected.Count == 2);
                io.AddKeyEvent(ImGuiNET.ImGuiKey.ModShift, false);
                Frame(DrawShape);
                var pivot = (left + right) / 2;
                Frame(DrawShape, pivot.X, pivot.Y - 40, true);
                Check(BrushShapeEditor.IsDragging);
                Frame(DrawShape, pivot.X, pivot.Y - 60, true);
                Frame(DrawShape, pivot.X, pivot.Y - 60, false);
                var after = brush.CaptureData();
                Check(after.Vertices[7].Position.Y > original.Vertices[7].Position.Y && after.Vertices[7].Position.Y == after.Vertices[6].Position.Y);
                Check(after.Vertices[0].Position == original.Vertices[0].Position);
                UndoRedo.Undo(); Check(brush.CaptureData().Vertices.SequenceEqual(original.Vertices));
                BrushShapeEditor.Select(brush, original.Vertices[7].Id);
                Check(BrushShapeEditor.BeginDrag(brush, Vector3.UnitY, left, camera.Transform.Forward, vp, io.DisplaySize));
                Check(BrushShapeEditor.ApplyDelta(Vector3.UnitY * .2f));
                Check(brush.CaptureData().Faces.Length > original.Faces.Length);
                io.AddKeyEvent(ImGuiNET.ImGuiKey.Escape, true);
                Frame(DrawShape, left.X, left.Y, true);
                Check(!BrushShapeEditor.IsDragging && JsonConvert.SerializeObject(brush.CaptureData()) == JsonConvert.SerializeObject(original));
                io.AddKeyEvent(ImGuiNET.ImGuiKey.Escape, false);
                Frame(DrawShape);
                Frame(DrawShape);
            }
            finally
            {
                io.AddKeyEvent(ImGuiNET.ImGuiKey.ModShift, false);
                io.AddKeyEvent(ImGuiNET.ImGuiKey.Escape, false);
                BrushShapeEditor.Cancel(); BrushShapeEditor.SetMode(BrushShapeMode.Object);
                transform.Apply(camera.Transform); camera.AspectRatio = aspect; camera.Orthographic = ortho;
            }
        });
        RunScene("Real Brush shape handles select faces, drag, undo and cancel with Escape", () =>
        {
            var camera = ProjectShockGL.Rendering.Camera.Active;
            var transform = TransformState.Capture(camera.Transform);
            var aspect = camera.AspectRatio;
            var ortho = camera.Orthographic;
            var brush = (Brush)SceneObjects.Create(PlaceableType.Brush, position: new Vector3(0, 0, -4));
            var original = brush.CaptureData();
            try
            {
                camera.Transform.Position = Vector3.Zero;
                camera.Transform.Rotation = Quaternion.Identity;
                camera.AspectRatio = io.DisplaySize.X / io.DisplaySize.Y;
                camera.Orthographic = false;
                ObjectManipulator.Local = false;
                ObjectManipulator.SnapEnabled = false;
                BrushShapeEditor.SetMode(BrushShapeMode.Faces);
                void DrawShape()
                {
                    ImGuiNET.ImGui.Begin("Shape test");
                    BrushShapeEditor.Draw(io.DisplaySize, Vector2.Zero, io.DisplaySize, true);
                    ImGuiNET.ImGui.End();
                }
                Frame(DrawShape);
                Frame(DrawShape);
                var center = io.DisplaySize / 2;
                Frame(DrawShape, center.X, center.Y, true);
                Frame(DrawShape, center.X, center.Y, false);
                Frame(DrawShape, center.X + 40, center.Y, true);
                Check(BrushShapeEditor.IsDragging);
                Frame(DrawShape, center.X + 65, center.Y, true);
                Check(!brush.CaptureData().Vertices.SequenceEqual(original.Vertices));
                Frame(DrawShape, center.X + 65, center.Y, false);
                Check(!BrushShapeEditor.IsDragging && UndoRedo.CanUndo);
                UndoRedo.Undo(); Check(brush.CaptureData().Vertices.SequenceEqual(original.Vertices));
                Frame(DrawShape, center.X + 40, center.Y, true);
                Frame(DrawShape, center.X + 65, center.Y, true);
                io.AddKeyEvent(ImGuiNET.ImGuiKey.Escape, true);
                Frame(DrawShape, center.X + 65, center.Y, true);
                Check(!BrushShapeEditor.IsDragging && brush.CaptureData().Vertices.SequenceEqual(original.Vertices));
                io.AddKeyEvent(ImGuiNET.ImGuiKey.Escape, false);
                Frame(DrawShape);
                Frame(DrawShape);
            }
            finally
            {
                BrushShapeEditor.Cancel();
                BrushShapeEditor.SetMode(BrushShapeMode.Object);
                io.AddKeyEvent(ImGuiNET.ImGuiKey.Escape, false);
                transform.Apply(camera.Transform);
                camera.AspectRatio = aspect;
                camera.Orthographic = ortho;
            }
        });
        RunScene("Real ImGui Brush creation, conversion and Inspector editing use the shared history", () =>
        {
            var world = Game.Instance.World;
            Frame(Palette.Draw);
            for (var y = 850; y <= 895 && world.GetAllObjects(true).Length == 0; y += 2)
            {
                Frame(Palette.Draw, 35, y, true);
                Frame(Palette.Draw, 35, y, false);
            }
            Check(Selection.Object is Brush && UndoRedo.CanUndo);
            UndoRedo.Undo(); Check(world.GetAllObjects(true).Length == 0);
            var box = (BrushBox)SceneObjects.Create(PlaceableType.BrushBox);
            var reference = EditorObjectReference.Get(box);
            var convertPosition = Vector2.Zero;
            Frame(() =>
            {
                Inspector.Draw();
                ImGuiNET.ImGui.Begin("Inspector");
                var deletePosition = new Vector2(205, ImGuiNET.ImGui.GetCursorScreenPos().Y - ImGuiNET.ImGui.GetStyle().ItemSpacing.Y - ImGuiNET.ImGui.GetFrameHeight() * .5f);
                ImGuiNET.ImGui.End();
                convertPosition = deletePosition - new Vector2(0, ImGuiNET.ImGui.GetFrameHeightWithSpacing() + ImGuiNET.ImGui.GetStyle().ItemSpacing.Y + 1);
            });
            Frame(Inspector.Draw, convertPosition.X, convertPosition.Y, true);
            Frame(Inspector.Draw, convertPosition.X, convertPosition.Y, false);
            Check(box.IsDestroyed && reference.Current is Brush);
            Frame(Inspector.Draw);
            var brush = (Brush)reference.Current;
            var before = InspectorState.Capture(brush);
            // Locate a continuous numeric control by dragging through the texture-scale row.
            for (var y = 175; y <= 230 && InspectorState.Capture(brush) == before; y += 2)
            {
                Frame(Inspector.Draw, 30, y, true);
                Frame(Inspector.Draw, 50, y, true);
                Frame(Inspector.Draw, 50, y, false);
            }
            Check(InspectorState.Capture(brush) != before);
            UndoRedo.Undo(); Check(InspectorState.Capture(brush) == before);
            UndoRedo.Undo(); Check(reference.Current is BrushBox);
            UndoRedo.Redo(); Check(reference.Current is Brush);
        });
        RunScene("Real ImGui camera capture resolution editing participates in Undo/Redo", () =>
        {
            var capture = (CameraCaptureEntity)SceneObjects.Create(PlaceableType.Entity, "CameraCapture");
            UndoRedo.Clear();
            Frame(Inspector.Draw);
            for (var y = 170; y <= 270 && capture.Width == 256; y += 3)
            {
                Frame(Inspector.Draw, 30, y, true);
                Frame(Inspector.Draw, 70, y, true);
                Frame(Inspector.Draw, 110, y, true);
                Frame(Inspector.Draw, 110, y, false);
            }
            Check(capture.Width != 256 && UndoRedo.CanUndo);
            var width = capture.Width;
            UndoRedo.Undo(); Check(capture.Width == 256);
            UndoRedo.Redo(); Check(capture.Width == width);
        });
        Run("Real ImGui Environment sky checkbox joins the same undo history", () =>
        {
            UndoRedo.Clear();
            var open = true;
            void DrawEnvironment() => EnvironmentWindow.Draw(ref open);
            Frame(DrawEnvironment);
            var fog = Environment.SkyColorEnabled;
            for (var y = 35; y <= 65 && Environment.SkyColorEnabled == fog; y += 3)
            {
                Frame(DrawEnvironment,15,y,true);
                Frame(DrawEnvironment,15,y,false);
            }
            Check(Environment.SkyColorEnabled != fog && UndoRedo.CanUndo);
            UndoRedo.Undo();
            Check(Environment.SkyColorEnabled == fog && !UndoRedo.CanUndo);
            UndoRedo.Redo();
            Check(Environment.SkyColorEnabled != fog);
        });
        Run("Real ImGui editor errors have a wide, bounded message area", () =>
        {
            var drawPopups = typeof(Editor).GetMethod("DrawPopups",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
            var message = string.Join("\n", Enumerable.Repeat("Cannot create entity from asset Entities/Placeables/Missing.json.", 40));
            Editor.Execute(() => throw new InvalidOperationException(message));

            void DrawError()
            {
                ImGuiNET.ImGui.Begin("Error test host");
                drawPopups.Invoke(null, null);
                ImGuiNET.ImGui.End();
            }

            Frame(DrawError);
            Frame(DrawError);
            var drawData = ImGuiNET.ImGui.GetDrawData();
            var hasMessageArea = false;
            for (var i = 0; i < drawData.CmdListsCount; i++)
            {
                var commands = drawData.CmdLists[i].CmdBuffer;
                for (var j = 0; j < commands.Size; j++)
                {
                    var clip = commands[j].ClipRect;
                    hasMessageArea |= clip.Z - clip.X is > 450 and < 560 && clip.W - clip.Y is > 150 and < 260;
                }
            }

            Check(hasMessageArea);
        });
    }
    finally { ImGuiNET.ImGui.DestroyContext(context); }
}

Game.Instance.World.Clear();
Console.WriteLine("All editor checks passed.");

static void RunScene(string name, Action test)
{
    Run(name,()=> {
        var property = typeof(Application).GetProperty(nameof(Application.IsEditor))!;
        var previous = Application.IsEditor;
        property.SetValue(null,true);
        try { EditorLevelManager.NewLevel(); test(); }
        finally { EditorLevelManager.NewLevel(); property.SetValue(null,previous); }
    });
}

static void RecordInspector(GameObject obj, string field, Action change, bool editing = false)
{
    var before = InspectorState.Capture(obj);
    change();
    UndoRedo.RecordEdit(obj, field, before, InspectorState.Capture(obj), state => InspectorState.Apply(obj,state), editing);
}

static bool SameEnvironment(EnvironmentData a, EnvironmentData b) =>
    a.SkyColorEnabled == b.SkyColorEnabled && a.SkyColor.Equals(b.SkyColor) &&
    a.SkyLightingEnabled == b.SkyLightingEnabled && a.SkyLightingIntensity == b.SkyLightingIntensity &&
    a.AmbientColor.Equals(b.AmbientColor) && a.DynamicAmbientColorEnabled==b.DynamicAmbientColorEnabled && a.DynamicAmbientColor.Equals(b.DynamicAmbientColor) && a.IsFogEnabled == b.IsFogEnabled &&
    a.FogColor.Equals(b.FogColor) && a.FogNear == b.FogNear && a.FogFar == b.FogFar;

static void Run(string name, Action action) { action(); Console.WriteLine($"PASS: {name}"); }
static void Check(bool condition) { if (!condition) throw new Exception("Editor check failed"); }
static void Throws(Action action)
{
    try { action(); }
    catch { return; }
    throw new Exception("Expected operation to fail");
}

public sealed class CheckGame : Game
{
    // Tool fixtures have no GPU context; the normal Game.Load now also loads a postprocess program.
    public void LoadForTest()
    {
        typeof(Game).GetProperty(nameof(World))!.SetValue(this, new World());
        Layers.Load();
        Physics.Initialize();
        var ui = new ProjectShockGL.UI.UIManager();
        ui.Initialize();
        typeof(Game).GetProperty(nameof(UIManager))!.SetValue(this, ui);
    }
    public void UpdateForTest() => Update(0);
}
public sealed class SessionCheckState : ProjectOxygenGL.Core.GameState
{
    public int Score { get; set; }
}

public sealed class SessionCheckGame : ProjectOxygenGL.Core.Game
{
    public int Score { get; set; }

    protected override void OnCaptureState(ProjectOxygenGL.Core.GameState state)
    {
        ((SessionCheckState)state).Score = Score;
    }

    protected override void OnRestoreState(ProjectOxygenGL.Core.GameState state)
    {
        Score = ((SessionCheckState)state).Score;
    }
}

public sealed class SessionCheckCharacter : ProjectOxygenGL.Core.Character
{
    protected override bool IsSaveableByDefault => false;
    public Vector3? PositionAtStart { get; private set; }
    public Quaternion? RotationAtStart { get; private set; }

    public override void Start()
    {
        base.Start();
        PositionAtStart = Transform.Position;
        RotationAtStart = Transform.Rotation;
    }
}

public sealed class SaveCheckEntity : Entity
{
    [Editable] public int TemplateValue { get; set; }
    public int Progress { get; set; }
    public int? ProgressAtStart { get; private set; }
    public Guid GuidAtCreate { get; private set; }

    public override void Create()
    {
        GuidAtCreate = Guid;
        base.Create();
    }

    public override void Start()
    {
        base.Start();
        ProgressAtStart = Progress;
    }

    public override void OnCaptureState(IObjectStateWriter state)
    {
        state.Set("Progress", Progress);
    }

    public override void OnRestoreState(IObjectStateReader state)
    {
        Progress = state.Get<int>("Progress");
    }
}

[OutputEvent("OnFinished")]
[OutputEvent("OnReset")]
public sealed class OutputCheckTimer : ProjectShockGL.Placeables.TimerEvent
{
}

public class CheckEntity : Entity
{
    public int Starts;
    public Guid GuidSeenInCreate { get; private set; }
    public override void Start() { base.Start(); Starts++; }
    [Editable] public int Number { get; set; }
    [Editable] public List<int> Values { get; set; } = [];
    public override void Create()
    {
        GuidSeenInCreate = Guid;
        base.Create();
        AddComponent<SphereCollider>();
    }
}
public sealed class PhysicsPlatform : Entity
{
    public override void Create()
    {
        base.Create();
        AddComponent<BoxCollider>().HalfExtents = new Vector3(1f, 0.5f, 1f);
        AddComponent<Rigidbody>();
    }
}

public sealed class BrokenEntity : CheckEntity
{
    public override void Create() { base.Create(); throw new InvalidOperationException("Expected creation failure"); }
}
public sealed class ThrowingValue { public string Value => throw new InvalidOperationException("Expected serialization failure"); }
public sealed class RejectingEntity : Entity
{
    public static bool RejectWrites;
    private int _value;
    [Editable] public int Value
    {
        get => _value;
        set
        {
            if (RejectWrites) throw new InvalidOperationException("Expected duplicate failure");
            _value = value;
        }
    }
    public override void Create() { base.Create(); AddComponent<SphereCollider>(); }
}

public sealed class RuntimeProbe : Entity
{
    public int Starts, Updates, Enters;
    public override void Create() { base.Create(); AddComponent<SphereCollider>().IsTrigger = true; }
    public override void Start() { base.Start(); Starts++; }
    public override void Update(float dt) { base.Update(dt); Updates++; }
    public override void OnTriggerEnter(GameObject other) => Enters++;
}

public sealed class ThrowingDeleteEntity : CheckEntity
{
    public static bool RejectDestroy = true;
    public override void Destroy() { if (RejectDestroy) throw new InvalidOperationException("Destroy before base.Destroy"); base.Destroy(); }
}






public sealed class WorldAccessProbe : GameObject
{
    public World? WorldAtCreate;
    public GameObject? Spawned;
    public override void Create()
    {
        base.Create();
        WorldAtCreate = World;
        Spawned = World.Spawn<GameObject>();
        Spawned.Name = "CreatedInsideCreate";
    }
}

public sealed class FailingWorldAccessProbe : Entity
{
    public override void Create()
    {
        base.Create();
        _ = World;
        throw new InvalidOperationException("Creation failure");
    }
}
public sealed class SurfaceProbe : Entity
{
    public MeshComponent First = null!, Second = null!;
    public BillboardComponent Billboard = null!;
    public override void Create()
    {
        base.Create();
        First = AddComponent<MeshComponent>();
        Second = AddComponent<MeshComponent>();
        Billboard = AddComponent<BillboardComponent>();
        AddComponent<MeshComponent>().IsDebug = true;
    }
}
public class LinksProbeBase : Entity
{
    [Editable, ObjectName] public string TargetName { get; set; } = "";
}
public sealed class LinksProbe : LinksProbeBase
{
    public static int Creates;
    [Editable, ObjectName] public string ExternalName { get; set; } = "";
    [Editable] public string PlainText { get; set; } = "";
    public override void Create() { base.Create(); Creates++; }
}
public sealed class LogicToggleReceiver : Entity
{
    public int Changes, OnCount, OffCount;
    public bool State;
    [Input("Changed")] public void Changed(bool value) { State = value; Changes++; }
    [Input("On")] public void On() => OnCount++;
    [Input("Off")] public void Off() => OffCount++;
}
public sealed class LightmapCheckProgress(Action<ProjectShockGL.Rendering.LightmapBakeProgress> action)
    : IProgress<ProjectShockGL.Rendering.LightmapBakeProgress>
{
    public void Report(ProjectShockGL.Rendering.LightmapBakeProgress value) => action(value);
}
public class EditableWidgetBaseCheck : ProjectShockGL.UI.Text
{
    [Editable] public string Caption { get; set; } = "Default";
    [Editable] public new string Content { get; set; } = "";
}

public sealed class EditableWidgetCheck : EditableWidgetBaseCheck
{
    [Editable] public float Amount { get; set; } = 1;
    [Editable] public Color Tint { get; set; } = Color.White;
    [Editable] public new string Name { get; set; } = "";
    [Editable] public int Hidden { get; private set; }
    [Editable] public static int Global { get; set; }
    [Editable] public string this[int index] { get => ""; set { } }
}
public static class RegisteredActionCheck
{
    public static int Value;
    [ProjectShockGL.UI.UIAction("Check/Registered action")]
    public static void SetValue(int value) => Value = value;
}
public sealed class LeverEventReceiver : Entity
{
    public List<string> Events { get; } = [];
    [Input("Record")] public void Record(string value) => Events.Add(value);
}
public abstract class EntityPickerAbstractCheck : Entity { }
public sealed class EntityPickerGenericCheck<T> : Entity { }
public sealed class EntityPickerConstructorCheck : Entity { public EntityPickerConstructorCheck(int value) { } }
internal sealed class EntityPickerHiddenCheck : Entity { }
public sealed class EntityPickerInstanceCheck : Entity
{
    public static int Constructions;
    public EntityPickerInstanceCheck() { Constructions++; }
}