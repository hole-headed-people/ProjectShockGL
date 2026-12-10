using System.Numerics;
using ProjectShockGL.Core;
using ProjectShockGL.Rendering;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;
using Silk.NET.Maths;
using Shader = ProjectShockGL.Rendering.Shader;

var count = 0;
void Check(bool value, string message) { if (!value) throw new Exception(message); count++; }
string Template(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Shaders", name));
ShaderAssetSources Generate(string text, ShaderFunctionLibraries? libraries = null)
{
    var asset = ShaderAsset.Parse(text, "Render.shader", libraries);
    return ShaderAssetGenerator.Generate(asset, Template(asset.Surface + ".vert"), Template(asset.Surface + ".frag"));
}
var options=WindowOptions.Default;
options.IsVisible=false; options.Size=new Vector2D<int>(32,32);
options.API=new GraphicsAPI(ContextAPI.OpenGL,ContextProfile.Core,ContextFlags.Default,new APIVersion(3,3));
using var window=Window.Create(options);window.Initialize();using var gl=window.CreateOpenGL();
var vao=gl.GenVertexArray();var vbo=gl.GenBuffer();var fbo=gl.GenFramebuffer();var target=gl.GenTexture();var white=gl.GenTexture();
var programs=new List<uint>();
var sharedLibraryDirectory=Path.Combine(AppContext.BaseDirectory,"Shaders","ShaderLibraryChecks");
Directory.CreateDirectory(Path.Combine(sharedLibraryDirectory,"Nested"));
var sharedLibraryPath=Path.Combine(sharedLibraryDirectory,"Surface.shaderfunctions");
var sharedMathPath=Path.Combine(sharedLibraryDirectory,"Nested","Math.shaderfunctions");
const string sharedLibraryText="""
Functions
 SharedLibraryVector(value: Float): Vector3
 {
     doubled: Float = SharedLibraryTwice(value)
     return Vector3(doubled * 0.5)
 }
 SharedLibraryMove(position: Vector3): Vector3
 {
     return position + WorldNormal * 0.01
 }
 SharedLibraryUnused(): Float
 {
     return 0.0
 }
""";
File.WriteAllText(sharedLibraryPath,sharedLibraryText);
File.WriteAllText(sharedMathPath,"Functions\n SharedLibraryTwice(value: Float): Float\n {\n return value * 2\n }\n");
try
{
 gl.BindFramebuffer(FramebufferTarget.Framebuffer,fbo);
 gl.BindTexture(TextureTarget.Texture2D,target);
 unsafe { gl.TexImage2D(TextureTarget.Texture2D,0,InternalFormat.Rgba32f,32,32,0,PixelFormat.Rgba,PixelType.Float,null); }
 gl.FramebufferTexture2D(FramebufferTarget.Framebuffer,FramebufferAttachment.ColorAttachment0,TextureTarget.Texture2D,target,0);
 Check(gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer)==GLEnum.FramebufferComplete,"Framebuffer incomplete");
 gl.BindTexture(TextureTarget.Texture2D,white);
 unsafe { float* pixel=stackalloc float[]{1,1,1,1};gl.TexImage2D(TextureTarget.Texture2D,0,InternalFormat.Rgba32f,1,1,0,PixelFormat.Rgba,PixelType.Float,pixel); }
 gl.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureMinFilter,(int)TextureMinFilter.Nearest);
 gl.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureMagFilter,(int)TextureMagFilter.Nearest);
 gl.BindVertexArray(vao);gl.BindBuffer(BufferTargetARB.ArrayBuffer,vbo);
 unsafe
 {
  float* vertices=stackalloc float[]{-1,-1,0,3,-1,0,-1,3,0};
  gl.BufferData(BufferTargetARB.ArrayBuffer,9*sizeof(float),vertices,BufferUsageARB.StaticDraw);
  gl.VertexAttribPointer(0,3,VertexAttribPointerType.Float,false,3*sizeof(float),null);
 }
 gl.EnableVertexAttribArray(0);gl.VertexAttrib3(1,0f,0f,1f);gl.VertexAttrib2(2,.5f,.5f);
 gl.Viewport(0,0,32,32);gl.Disable(EnableCap.Blend);gl.Disable(EnableCap.DepthTest);
 uint Compile(string vertex,string fragment)
 {
  using var vs=new Shader(gl,ShaderType.VertexShader,vertex);using var fs=new Shader(gl,ShaderType.FragmentShader,fragment);
  var program=gl.CreateProgram();programs.Add(program);gl.AttachShader(program,vs.Handle);gl.AttachShader(program,fs.Handle);gl.LinkProgram(program);
  gl.GetProgram(program,ProgramPropertyARB.LinkStatus,out var linked);Check(linked!=0,gl.GetProgramInfoLog(program));
  gl.UseProgram(program);
  unsafe { var identity=Matrix4x4.Identity;foreach(var matrix in new[]{"uModel","uView","uProjection"})gl.UniformMatrix4(gl.GetUniformLocation(program,matrix),1,false,(float*)&identity); }
  gl.Uniform4(gl.GetUniformLocation(program,"uColor"),1f,1f,1f,1f);
  gl.Uniform4(gl.GetUniformLocation(program,"uUvRect"),0f,0f,1f,1f);
  gl.Uniform3(gl.GetUniformLocation(program,"uCameraPos"),0f,0f,1f);
  gl.Uniform3(gl.GetUniformLocation(program,"uLightDirection"),0f,0f,-1f);
  gl.Uniform3(gl.GetUniformLocation(program,"uLightColor"),1f,1f,1f);
  gl.Uniform1(gl.GetUniformLocation(program,"uLightIntensity"),1f);
  gl.Uniform1(gl.GetUniformLocation(program,"uMainLightEnabled"),1f);
  gl.Uniform1(gl.GetUniformLocation(program,"uSurfaceMode"),2);
  gl.Uniform1(gl.GetUniformLocation(program,"uAlphaCutoff"),.5f);
  return program;
 }
 float[] Draw()
 {
  gl.ClearColor(0,0,0,0);gl.Clear(ClearBufferMask.ColorBufferBit);gl.DrawArrays(PrimitiveType.Triangles,0,3);gl.Finish();
  var pixel=new float[4];unsafe{fixed(float* p=pixel)gl.ReadPixels(16,16,1,1,PixelFormat.Rgba,PixelType.Float,p);}return pixel;
 }
 void Pixel(float[] actual,params float[] expected)
 { for(int i=0;i<expected.Length;i++)Check(MathF.Abs(actual[i]-expected[i])<.002f,$"Pixel {i}: {actual[i]} != {expected[i]}"); }
 // Reference examples are compiled by the same generator and OpenGL driver as authored shaders.
 foreach (var example in ShaderBuiltinCatalog.Functions.Values.Select(entry => entry.Example)
     .Concat(ShaderBuiltinCatalog.Data.Values.Select(entry => entry.Example)))
 {
  var referenceSource = Generate(example.Source);
  Compile(referenceSource.VertexSource, referenceSource.FragmentSource);
 }
 // Members of parameters, locals, built-in/user call results and parenthesized expressions.
 foreach (var memberSurface in new[] { ShaderSurface.Lit, ShaderSurface.Unlit })
 {
  var memberSource=Generate($$"""
Surface = {{memberSurface}}
Fog = Off
Parameters
 Tint: Color = Color(.2,.3,.4,.5)
Functions
 GetTint(): Color
 {
     return Tint
 }
 Read(): Vector3
 {
     red: Float = GetTint().r
     return Vector3(red, (RGB(Tint) * 2).y, Tint.b)
 }
 Move(): Vector3
 {
     coordinate: Float = LocalPosition.x
     return Vector3(coordinate, LocalPosition.y, LocalPosition.z)
 }
Outputs
 BaseColor = Vector3(0)
 Emission = Read()
 Alpha = GetTint().a
 VertexPosition = Move()
""");
  var memberProgram=Compile(memberSource.VertexSource,memberSource.FragmentSource);
  Pixel(Draw(),.2f,.6f,.4f,.5f);
  gl.Uniform4(gl.GetUniformLocation(memberProgram,memberSource.ParameterUniforms["Tint"]),.4f,.2f,.1f,.8f);
  Pixel(Draw(),.4f,.4f,.1f,.8f);
 }
 var uvMemberSource=Generate("Surface = Unlit\nParameters\n Tex: Texture\nOutputs\n BaseColor = Vector3(UV.x, UV.y, Sample(Tex, UV).b)");
 Compile(uvMemberSource.VertexSource,uvMemberSource.FragmentSource);
 Pixel(Draw(),.5f,.5f,1,1);
 // Libraries share the existing GLSL generator, support both stages/instancing, and emit only dependencies.
 var sharedLibraries=ShaderFunctionLibraries.LoadDirectory(Path.Combine(AppContext.BaseDirectory,"Shaders"));
 foreach(var librarySurface in new[]{ShaderSurface.Lit,ShaderSurface.Unlit})
 {
  var libraryText=$$"""
Surface = {{librarySurface}}
Fog = Off
Outputs
 BaseColor = Vector3(0)
 Emission = SharedLibraryVector(0.25)
 VertexPosition = SharedLibraryMove(LocalPosition)
""";
  var sharedSources=Generate(libraryText,sharedLibraries);
  Compile(sharedSources.VertexSource,sharedSources.FragmentSource);
  Pixel(Draw(),.25f,.25f,.25f,1);
  var instanceAsset=ShaderAsset.Parse(libraryText,libraries:sharedLibraries);
  var sharedInstances=ShaderAssetGenerator.Generate(instanceAsset,Template("Instanced"+librarySurface+".vert"),Template(librarySurface+".frag"),true);
  Compile(sharedInstances.VertexSource,sharedInstances.FragmentSource);
  Check(!Generate("Surface = Unlit",sharedLibraries).FragmentSource.Contains("saFunction"),"Unused library functions were emitted");
 }
 var libraryExampleDirectory=Path.Combine(AppContext.BaseDirectory,"ShaderLibraryExamples");
 var libraryExample=Generate(File.ReadAllText(Path.Combine(libraryExampleDirectory,"LibraryGlow.shader")),
     ShaderFunctionLibraries.LoadDirectory(libraryExampleDirectory));
 Compile(libraryExample.VertexSource,libraryExample.FragmentSource);
 var uiExample=ShaderAsset.Read(Path.Combine(AppContext.BaseDirectory,"UIPulse.shader"));
 var uiExampleSources=ShaderAssetGenerator.Generate(uiExample,Template("Unlit.vert"),Template("Unlit.frag"),ui:true);
 Compile(uiExampleSources.VertexSource,uiExampleSources.FragmentSource);
 Pixel(Draw(),.75f,.75f,.75f,1);
 // Typed user functions are actual GLSL functions, with locals, forward calls and per-pass data.
 foreach (var functionSurface in new[] { ShaderSurface.Lit, ShaderSurface.Unlit })
 {
  var userSource = Generate($$"""
Surface = {{functionSurface}}
Fog = Off
Parameters
 Strength: Float = 0.5
Functions
 Glow(value: Float): Vector3
 {
     doubled: Float = Twice(value)
     tint: Vector3 = Vector3(doubled) * Strength
     return tint
 }
 Twice(value: Float): Float
 {
     return value * 2
 }
 Move(position: Vector3): Vector3
 {
     offset: Float = Sin(Time) * 2
     return position + Vector3(offset, 0, 0)
 }
Outputs
 BaseColor = Color(0, 0, 0, 0.75)
 Emission = Glow(0.25)
 VertexPosition = Move(LocalPosition)
""");
  Check(userSource.FragmentSource.Contains("vec3 saFunction") && userSource.FragmentSource.Contains("float saValue"),
   "User functions and local declarations were not emitted");
  var userProgram = Compile(userSource.VertexSource, userSource.FragmentSource);
  Pixel(Draw(), .25f, .25f, .25f, .75f);
  gl.Uniform1(gl.GetUniformLocation(userProgram, userSource.ParameterUniforms["Strength"]), 1f);
  Pixel(Draw(), .5f, .5f, .5f, .75f);
  gl.Uniform1(gl.GetUniformLocation(userProgram, "uTime"), MathF.PI / 2);
  Pixel(Draw(), 0, 0, 0, 0);
  // Implicit data must be evaluated at the call site, including inside the Lit emission helper.
  var contextSource = Generate($$"""
Surface = {{functionSurface}}
Fog = Off
Functions
 GetContext(): Vector3
 {
     direction: Vector3 = ViewDirection
     return WorldNormal * 0.1 + CameraPosition * 0.2 + direction * 0.3 + LocalNormal * 0.4
 }
Outputs
 BaseColor = Vector3(0)
 Emission = GetContext()
""");
  Compile(contextSource.VertexSource, contextSource.FragmentSource);
  var viewLength = MathF.Sqrt(1 + 2 * .03125f * .03125f);
  Pixel(Draw(), -.3f * .03125f / viewLength, -.3f * .03125f / viewLength, .7f + .3f / viewLength, 1);
  // Pixel-only functions can coexist with a vertex-safe function in the same asset.
  var sampleSource = Generate($$"""
Surface = {{functionSurface}}
Fog = Off
Parameters
 Tex: Texture
Functions
 Read(tex: Texture, uv: Vector2): Color
 {
     sampled: Color = Sample(tex, uv)
     return sampled
 }
 AtScreen(): Vector2
 {
     return ScreenUV
 }
 Position(): Vector3
 {
     return LocalPosition
 }
Outputs
 BaseColor = Read(Tex, AtScreen())
 VertexPosition = Position()
""");
  Compile(sampleSource.VertexSource, sampleSource.FragmentSource);
  Pixel(Draw(), 1, 1, 1, 1);
  var instanceAsset = ShaderAsset.Parse($$"""
Surface = {{functionSurface}}
Functions
 Position(): Vector3
 {
     position: Vector3 = LocalPosition + WorldNormal * Sin(UnscaledTime)
     return position
 }
Outputs
 VertexPosition = Position()
""");
  var instanceSource = ShaderAssetGenerator.Generate(instanceAsset, Template("Instanced" + functionSurface + ".vert"),
      Template(functionSurface + ".frag"), instanced: true);
  Compile(instanceSource.VertexSource, instanceSource.FragmentSource);
 }
 foreach(var surface in new[]{ShaderSurface.Lit,ShaderSurface.Unlit})
 {
  var source=Generate($"Surface = {surface}\nFog = Off\nOutputs\n BaseColor = Color(.2,.4,.6,.7)\n Emission = Vector3(.1,.2,.3)\n Alpha = .25");
  var program=Compile(source.VertexSource,source.FragmentSource);
  Pixel(Draw(),.3f,.6f,.9f,.25f);
  gl.Uniform1(gl.GetUniformLocation(program,"uFogEnabled"),1);
  gl.Uniform1(gl.GetUniformLocation(program,"uFogNear"),0f);gl.Uniform1(gl.GetUniformLocation(program,"uFogFar"),.1f);
  gl.Uniform3(gl.GetUniformLocation(program,"uFogColor"),0f,0f,1f);
  Pixel(Draw(),.3f,.6f,.9f,.25f); // Fog Off ignores the enabled environment fog.
  gl.Uniform1(gl.GetUniformLocation(program,"uFogEnabled"),0);
  gl.Uniform1(gl.GetUniformLocation(program,"uMainLightEnabled"),0f);
  Pixel(Draw(),surface==ShaderSurface.Lit?.1f:.3f,surface==ShaderSurface.Lit?.2f:.6f,surface==ShaderSurface.Lit?.3f:.9f,.25f);
  gl.Uniform1(gl.GetUniformLocation(program,"uSurfaceMode"),1);Pixel(Draw(),0,0,0,0);
  gl.Uniform1(gl.GetUniformLocation(program,"uSurfaceMode"),0);Check(MathF.Abs(Draw()[3]-1)<.001,"Opaque alpha");
  var controlled=Generate($"Surface = {surface}\nFog = ApplyFog\nParameters\n ApplyFog: Bool = true\n Strength: Float = .5\n Tint: Color = Color(.2,.4,.6,1)\nOutputs\n BaseColor = Tint\n Emission = Vector3(Strength)");
  program=Compile(controlled.VertexSource,controlled.FragmentSource);
  gl.Uniform1(gl.GetUniformLocation(program,"uFogEnabled"),1);gl.Uniform1(gl.GetUniformLocation(program,"uFogNear"),0f);gl.Uniform1(gl.GetUniformLocation(program,"uFogFar"),.1f);
  gl.Uniform3(gl.GetUniformLocation(program,"uFogColor"),0f,0f,1f);Pixel(Draw(),0,0,1,1);
  gl.Uniform1(gl.GetUniformLocation(program,controlled.ParameterUniforms["ApplyFog"]),0);Pixel(Draw(),.7f,.9f,1.1f,1);
  gl.Uniform1(gl.GetUniformLocation(program,controlled.ParameterUniforms["Strength"]),.1f);Pixel(Draw(),.3f,.5f,.7f,1);
  // Lightmap and direct light remain separate in Lit, without a second ambient term.
  if(surface==ShaderSurface.Lit)
  {
   gl.Uniform1(gl.GetUniformLocation(program,"uMainLightEnabled"),0f);
   gl.Uniform1(gl.GetUniformLocation(program,"uLightmapEnabled"),1);
   gl.Uniform3(gl.GetUniformLocation(program,"uAmbientColor"),5f,5f,5f);
   Pixel(Draw(),.3f,.5f,.7f,1);
  }
  var basic=Generate($"Surface = {surface}");
  program=Compile(basic.VertexSource,basic.FragmentSource);
  gl.Uniform4(gl.GetUniformLocation(program,"uColor"),.2f,.4f,.6f,.8f);
  Pixel(Draw(),.2f,.4f,.6f,.8f);
  gl.Uniform1(gl.GetUniformLocation(program,"uFogEnabled"),1);
  gl.Uniform1(gl.GetUniformLocation(program,"uFogNear"),0f);gl.Uniform1(gl.GetUniformLocation(program,"uFogFar"),.1f);
  gl.Uniform3(gl.GetUniformLocation(program,"uFogColor"),0f,0f,1f);Pixel(Draw(),0,0,1,.8f);
  // Old plain shaders and the existing @lit emission insertion still compile and retain their results.
  program=Compile(Template(surface+".vert"),Template(surface+".frag"));Pixel(Draw(),1,1,1,1);
 }
 var oldEffect=Template("Lit.frag").Replace("/* LIT_EMISSION */","#define LIT_HAS_EMISSION\nvec3 GetEmission(vec3 n,vec3 v){return vec3(.2,.3,.4);}");
 Compile(Template("Lit.vert"),oldEffect);Pixel(Draw(),1.2f,1.3f,1.4f,1);
 var alphaSource=Generate("Surface = Unlit\nOutputs\n BaseColor = Vector3(.2,.4,.6)");
 var alphaProgram=Compile(alphaSource.VertexSource,alphaSource.FragmentSource);
 gl.Uniform4(gl.GetUniformLocation(alphaProgram,"uColor"),1f,1f,1f,.4f);Pixel(Draw(),.2f,.4f,.6f,.4f);
 var colorSource=Generate("Surface = Unlit\nOutputs\n BaseColor = Color(.2,.4,.6,.3)");
 Compile(colorSource.VertexSource,colorSource.FragmentSource);Pixel(Draw(),.2f,.4f,.6f,.3f);
 var lerpSource=Generate("Surface = Unlit\nOutputs\n BaseColor = Vector3(Lerp(0,1,.5))");
 Compile(lerpSource.VertexSource,lerpSource.FragmentSource);Pixel(Draw(),.5f,.5f,.5f,1);
 var fresnelSource=Generate("Surface = Unlit\nParameters\n Power: Float = 3\n Strength: Float = .5\nOutputs\n BaseColor = Vector3(0)\n Emission = Vector3(Fresnel(WorldNormal, ViewDirection, Power) * Strength)");
 var fresnelProgram=Compile(fresnelSource.VertexSource,fresnelSource.FragmentSource);
 Pixel(Draw(),0,0,0,1);
 gl.VertexAttrib3(1,MathF.Sqrt(.75f),0f,.5f);
 var expectedRim=MathF.Pow(1-Vector3.Dot(Vector3.Normalize(new Vector3(MathF.Sqrt(.75f),0,.5f)),
     Vector3.Normalize(new Vector3(-1f/32,-1f/32,1))),3)*.5f;
 Pixel(Draw(),expectedRim,expectedRim,expectedRim,1);
 gl.VertexAttrib3(1,0f,0f,1f);
 foreach(var surface in new[]{ShaderSurface.Lit,ShaderSurface.Unlit})
 {
  var vertexSource=Generate($"Surface = {surface}\nFog = Off\nParameters\n Shift: Float = 0\nOutputs\n BaseColor = Vector3(1)\n VertexPosition = LocalPosition + Vector3(Shift + 2 * Sin(Time), 0, 0)");
  var vertexProgram=Compile(vertexSource.VertexSource,vertexSource.FragmentSource);
  Pixel(Draw(),1,1,1,1);
  gl.Uniform1(gl.GetUniformLocation(vertexProgram,vertexSource.ParameterUniforms["Shift"]),10f);Pixel(Draw(),0,0,0,0);
  gl.Uniform1(gl.GetUniformLocation(vertexProgram,vertexSource.ParameterUniforms["Shift"]),0f);
  gl.Uniform1(gl.GetUniformLocation(vertexProgram,"uTime"),MathF.PI/2);Pixel(Draw(),0,0,0,0);
  gl.Uniform1(gl.GetUniformLocation(vertexProgram,"uTime"),0f);
  gl.Uniform1(gl.GetUniformLocation(vertexProgram,"uUnscaledTime"),MathF.PI/2);Pixel(Draw(),1,1,1,1);
  var unscaled=Generate($"Surface = {surface}\nOutputs\n VertexPosition = LocalPosition + Vector3(2 * Sin(UnscaledTime), 0, 0)");
  var unscaledProgram=Compile(unscaled.VertexSource,unscaled.FragmentSource);
  gl.Uniform1(gl.GetUniformLocation(unscaledProgram,"uUnscaledTime"),MathF.PI/2);Pixel(Draw(),0,0,0,0);
  foreach(var position in new[]{"LocalPosition + WorldNormal * .1", "LocalPosition + LocalNormal * .1",
      "LocalPosition + CameraForward * .1", "LocalPosition + CameraRight * .1 + CameraUp * .1", "LocalPosition + CameraPosition * .1",
      "LocalPosition + WorldPosition * .1", "LocalPosition + Vector3(UV, 0) * .1", "LocalPosition + Vector3(ScreenSize, 0) * .001"})
  {
   var generated=Generate($"Surface = {surface}\nOutputs\n VertexPosition = {position}");Compile(generated.VertexSource,generated.FragmentSource);
  }
  var coordinates=Generate($"Surface = {surface}\nFog = Off\nOutputs\n BaseColor = LocalPosition + Vector3(.5)\n VertexPosition = LocalPosition + Vector3(0,0,.25)");
  var coordProgram=Compile(coordinates.VertexSource,coordinates.FragmentSource);
  Pixel(Draw(),.53125f,.53125f,.75f,1);
  unsafe { var model=Matrix4x4.CreateScale(2,.5f,1)*Matrix4x4.CreateTranslation(.2f,0,0);gl.UniformMatrix4(gl.GetUniformLocation(coordProgram,"uModel"),1,false,(float*)&model); }
  Pixel(Draw(),(.03125f-.2f)/2+.5f,.03125f/.5f+.5f,.75f,1);
 }
 foreach(var normalName in new[]{"LocalNormal","WorldNormal"})
 {
  var normalSource=Generate($"Surface = Unlit\nOutputs\n BaseColor = {normalName} * .5 + Vector3(.5)\n VertexPosition = LocalPosition + Vector3(0,0,.1)");
  var normalProgram=Compile(normalSource.VertexSource,normalSource.FragmentSource);
  gl.VertexAttrib3(1,.7071068f,.7071068f,0f);
  unsafe {var model=Matrix4x4.CreateScale(2,.5f,1);gl.UniformMatrix4(gl.GetUniformLocation(normalProgram,"uModel"),1,false,(float*)&model);}
  var expected=Vector3.Normalize(normalName=="LocalNormal"?new Vector3(1,1,0):new Vector3(.5f,2,0))*.5f+new Vector3(.5f);
  Pixel(Draw(),expected.X,expected.Y,expected.Z,1);
 }
 gl.VertexAttrib3(1,0f,0f,1f); var screenSource=Generate("Surface = Unlit\nOutputs\n BaseColor = Vector3(ScreenUV, 0)");
 var screenProgram=Compile(screenSource.VertexSource,screenSource.FragmentSource);
 gl.Viewport(4,8,16,16);gl.Uniform2(gl.GetUniformLocation(screenProgram,"uViewportOrigin"),4f,8f);
 gl.Uniform2(gl.GetUniformLocation(screenProgram,"uScreenSize"),16f,16f);
 Pixel(Draw(),12.5f/16,8.5f/16,0,1);gl.Viewport(0,0,32,32);
 // Compile every supported function, numeric promotion, constructor and prepared data mapping.
 foreach(var expression in new[]{
  "Vector3(1 + 2 * 3)","Vector3(8 / 2 / 2)","Vector3(1 + .5)","Vector3(-2147483648)",
  "RGB(Color(1, .5, 0))","RGB(Color(Vector3(1), 1))","RGB(Color(1))","Vector3(Vector2(1), 0)",
  "Vector3(Dot(UV, Vector2(1)))","Vector3(Sin(1) + Cos(Time))","Sin(Vector3(1))",
  "Vector3(Fresnel(WorldNormal, ViewDirection, 3))","Normalize(WorldNormal)",
  "Lerp(Vector3(0), Vector3(1), .5)","Vector3(Lerp(0,1,.5))","Clamp(Vector3(1), 0, 1)",
  "Vector3(Clamp(1,0,2))","Vector3(Clamp(1,0.0,2))","Clamp(Vector3(1), Vector3(0), Vector3(1))",
  "-Vector3(1) + 2","2 - Vector3(1)","Vector3(1) / 2","RGB(Color(1) * 2 + Color(0))",
  "Vector3(.5e+1,1e-2,1.)","CameraPosition + WorldPosition + LocalPosition + Normal",
  "Vector3(ScreenUV + ScreenSize, UnscaledTime)"})
 {
  var generated=Generate("Surface = Unlit\nOutputs\n Emission = "+expression);Compile(generated.VertexSource,generated.FragmentSource);
 }
 var windExample=Generate(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Wind.shader")));
 Compile(windExample.VertexSource,windExample.FragmentSource);
 var sampled=Generate("Surface = Unlit\nParameters\n Tex: Texture\nOutputs\n BaseColor = Sample(Tex, UV)");
 Compile(sampled.VertexSource,sampled.FragmentSource);Pixel(Draw(),1,1,1,1);
 try
 {
  var valid=ShaderAsset.Parse("Surface = Unlit\nOutputs\n Alpha = 1" + string.Concat(Enumerable.Repeat(" + 1",400)));
  ShaderAssetGenerator.Generate(valid,Template("Unlit.vert"),Template("Unlit.frag"));
  throw new Exception("Deep tree was not bounded");
 }
 catch(ShaderAssetException error){Check(error.Message.Contains("too deep"),"Wrong depth diagnostic");}
 // Exercise the real Renderer and RenderTexture path rather than assigning engine uniforms manually.
 File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"DefaultSettings.ini"),
     "[Game]\nName=ShaderAssetRenderChecks\n[Content]\nPath=.\n");
 ProjectShockGL.Settings.Initialize();ProjectShockGL.Content.Initialize(gl);
 var passSource=Generate("Surface = Unlit\nFog = Off\nOutputs\n BaseColor = CameraPosition * .1 + CameraForward * .01 + CameraRight * .001 + CameraUp * .0001 + Vector3(Time * .01, UnscaledTime * .01, Dot(ScreenSize, Vector2(.001)))");
 using(var passVS=new Shader(gl,ShaderType.VertexShader,passSource.VertexSource))
 using(var passFS=new Shader(gl,ShaderType.FragmentShader,passSource.FragmentSource))
 using(var passProgram=(ShaderProgram)Activator.CreateInstance(typeof(ShaderProgram),
     System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic,null,new object[]{gl,passVS,passFS},null)!)
 using(var mainRenderer=new Renderer(gl,32,32))
 using(var mainCamera=Camera.Create())
 using(var captureCamera=Camera.Create())
 using(var captureTarget=new RenderTexture(gl,64,16))
 {
  var mainGraphics=new Graphics(mainRenderer);
  mainCamera.Orthographic=true;mainCamera.OrthoSize=4;mainCamera.AspectRatio=1;mainCamera.Transform.Position=new Vector3(0,0,2);
  captureCamera.Orthographic=true;captureCamera.OrthoSize=4;captureCamera.Transform.Position=new Vector3(0,0,4);
  captureCamera.Transform.Rotation=Quaternion.CreateFromAxisAngle(Vector3.UnitY,.1f);
  var globalCamera=Camera.Active;
  var savedTime=ProjectShockGL.Time.ElapsedTime;var savedUnscaled=ProjectShockGL.Time.UnscaledElapsedTime;
  using var captureMesh = new Mesh(gl,
      new float[]{-.5f,-.5f,0,0,0,1,0,0, .5f,-.5f,0,0,0,1,1,0, .5f,.5f,0,0,0,1,1,1, -.5f,.5f,0,0,0,1,0,1},
      new uint[]{0,1,2,0,2,3});
  var world=new ProjectShockGL.World();
  try
  {
   ProjectShockGL.Time.ElapsedTime=10;ProjectShockGL.Time.UnscaledElapsedTime=20;
   mainGraphics.BeginDraw(mainCamera);
   mainGraphics.DrawQuad(Vector3.Zero,Quaternion.Identity,new Vector2(2),ProjectShockGL.Content.GetWhitePixel(),Color.White,
       shader:passProgram,surfaceMode:SurfaceMode.Opaque);
   float[] Uniform(string name,int size)
   {
    var result=new float[size];var location=gl.GetUniformLocation(passProgram.Handle,name);Check(location>=0,"Missing pass uniform "+name);
    unsafe{fixed(float* data=result)gl.GetUniform(passProgram.Handle,location,data);}return result;
   }
   Pixel(Uniform("uCameraPos",3),0,0,2);
   Pixel(Uniform("uTime",1),10);Pixel(Uniform("uUnscaledTime",1),20);
   Pixel(Uniform("uScreenSize",2),32,32);
   // A reduced world viewport must be reported instead of the window dimensions.
   gl.Viewport(0,0,12,8);
   mainGraphics.DrawQuad(Vector3.Zero,Quaternion.Identity,new Vector2(2),ProjectShockGL.Content.GetWhitePixel(),Color.White,
       shader:passProgram,surfaceMode:SurfaceMode.Opaque);
   Pixel(Uniform("uScreenSize",2),12,8);
   mainGraphics.EndDraw();
   var owner=world.Spawn<ProjectShockGL.Core.Object>();
   var mesh=owner.AddComponent<MeshComponent>();
   mesh.Mesh=captureMesh;mesh.Texture=ProjectShockGL.Content.GetWhitePixel();mesh.Shader=passProgram;
   mesh.Scale=2;mesh.SurfaceMode=SurfaceMode.Opaque;
   world.Update(0);
   captureTarget.Capture(world,captureCamera);
   Check(ReferenceEquals(Camera.Active,globalCamera),"Capture changed Camera.Active");
   Pixel(Uniform("uCameraPos",3),0,0,4);
   Pixel(Uniform("uScreenSize",2),64,16);
   var forward=captureCamera.Transform.Forward;Pixel(Uniform("uCameraForward",3),forward.X,forward.Y,forward.Z);
   var right=captureCamera.Transform.Right;Pixel(Uniform("uCameraRight",3),right.X,right.Y,right.Z);
   var up=captureCamera.Transform.Up;Pixel(Uniform("uCameraUp",3),up.X,up.Y,up.Z);
   Pixel(Uniform("uTime",1),10);Pixel(Uniform("uUnscaledTime",1),20);
   mainGraphics.BeginDraw(mainCamera);
   mainGraphics.DrawQuad(Vector3.Zero,Quaternion.Identity,new Vector2(2),ProjectShockGL.Content.GetWhitePixel(),Color.White,
       shader:passProgram,surfaceMode:SurfaceMode.Opaque);
   Pixel(Uniform("uCameraPos",3),0,0,2);Pixel(Uniform("uScreenSize",2),32,32);
   mainGraphics.EndDraw();
   var shaderPath=Path.Combine(AppContext.BaseDirectory,"Shaders","Integration.shader");
   File.WriteAllText(shaderPath,"Surface = Unlit\nFog = Off\nParameters\n MainTexture: Texture\n Tint: Color = Color(.2,.3,.4,1)\n Strength: Float = .1\nFunctions\n GetGlow(): Vector3\n {\n     glow: Vector3 = SharedLibraryVector(Strength)\n     return glow\n }\n Move(): Vector3\n {\n     return SharedLibraryMove(LocalPosition)\n }\nOutputs\n BaseColor = Sample(MainTexture, UV) * Tint\n Emission = GetGlow()\n VertexPosition = Move()");
   var integrated=ProjectShockGL.Content.LoadShaderAsset("Integration");
   Check(ReferenceEquals(integrated,ProjectShockGL.Content.LoadShaderAsset("Integration.shader")),"ShaderAsset cache");
   mesh.ShaderAsset=integrated; // Must override the existing GLSL assignment without destroying it.
   float[] CapturePixel()
   {
    captureTarget.Capture(world,captureCamera);
    var pixels=new float[captureTarget.Width*captureTarget.Height*4];
    gl.BindTexture(TextureTarget.Texture2D,captureTarget.Texture.Handle);
    unsafe{fixed(float* data=pixels)gl.GetTexImage(TextureTarget.Texture2D,0,PixelFormat.Rgba,PixelType.Float,data);}
    return pixels.Skip((captureTarget.Height/2*captureTarget.Width+captureTarget.Width/2)*4).Take(4).ToArray();
   }
   void Captured(params float[] expected)
   {
    var pixel=CapturePixel();for(var i=0;i<expected.Length;i++)Check(MathF.Abs(pixel[i]-expected[i])<.006f,$"Integrated pixel {i}: {pixel[i]} != {expected[i]}");
   }
   Captured(.3f,.4f,.5f,1);
   var getProgram=typeof(ProjectShockGL.Content).GetMethod("GetShaderAssetProgram",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!;
   var cachedProgram=(ShaderProgram)getProgram.Invoke(null,new object[]{integrated,false})!;
   var getUIProgram=typeof(ProjectShockGL.Content).GetMethod("GetUIShaderAssetProgram",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!;
   var uiProgram=(ShaderProgram)getUIProgram.Invoke(null,new object[]{integrated})!;
   Check(!ReferenceEquals(uiProgram,cachedProgram),"UI and world variants must not share a program");
   Check(ReferenceEquals(uiProgram,getUIProgram.Invoke(null,new object[]{integrated})),"UI program cache");
   mesh.ShaderParameters.Set("Strength",.25f);Captured(.45f,.55f,.65f,1);
   Check(ReferenceEquals(cachedProgram,getProgram.Invoke(null,new object[]{integrated,false})),"Parameter change recompiled program");
   mesh.ShaderParameters.Clear();Captured(.3f,.4f,.5f,1);
   using(var redTexture=ProjectShockGL.Rendering.Texture.CreateSolid(gl,255,0,0,255))
   {
    mesh.ShaderParameters.Set("MainTexture",redTexture);Captured(.3f,.1f,.1f,1);
    mesh.ShaderParameters.Set("MainTexture","WhitePixel");Captured(.3f,.4f,.5f,1);
    mesh.ShaderParameters.Remove("MainTexture");mesh.Texture=redTexture;Captured(.3f,.1f,.1f,1);
    mesh.Texture=ProjectShockGL.Content.GetWhitePixel();
    gl.ActiveTexture(TextureUnit.Texture2);gl.BindTexture(TextureTarget.Texture2D,redTexture.Handle);
    gl.ActiveTexture(TextureUnit.Texture3);Captured(.3f,.4f,.5f,1);
    Check(gl.GetInteger(GetPName.ActiveTexture)==(int)TextureUnit.Texture3,"Asset sampler changed active texture unit");
    gl.ActiveTexture(TextureUnit.Texture2);
    Check(gl.GetInteger(GetPName.TextureBinding2D)==redTexture.Handle,"Asset sampler did not restore binding");
    gl.BindTexture(TextureTarget.Texture2D,0);gl.ActiveTexture(TextureUnit.Texture0);
    mesh.ShaderParameters.Clear();
   }
   mesh.ShaderParameters.Set("Unknown",1f);
   try{CapturePixel();throw new Exception("Unknown parameter accepted");}catch(ArgumentException){}
   mesh.ShaderParameters.Clear();Captured(.3f,.4f,.5f,1);
   mesh.ShaderAsset=null;
   Check(ReferenceEquals(mesh.Shader,passProgram),"Legacy GLSL assignment lost");
   mesh.ShaderAsset=integrated;
   owner.SetActive(false);
   var billboardOwner=world.Spawn<ProjectShockGL.Core.Object>();var billboard=billboardOwner.AddComponent<BillboardComponent>();
   billboard.Texture=ProjectShockGL.Content.GetWhitePixel();billboard.ShaderAsset=integrated;billboard.Scale=2;
   world.Update(0);Captured(.3f,.4f,.5f,1);
   billboard.ShaderParameters.Set("Strength",.3f);Captured(.5f,.6f,.7f,1);
   world.Clear();
   var brush=world.Spawn<BrushBox>();brush.ShaderAsset=integrated;
   world.Update(0);Captured(.3f,.4f,.5f,1);
   brush.ShaderParameters.Set("Strength",.3f);Captured(.5f,.6f,.7f,1);
   world.Clear();
   Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"Meshes"));
   Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"Details"));
   File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"Meshes","Probe.obj"),"v -1 -1 0\nv 1 -1 0\nv 1 1 0\nv -1 1 0\nvt 0 0\nvt 1 0\nvt 1 1\nvt 0 1\nvn 0 0 1\nf 1/1/1 2/2/1 3/3/1 4/4/1\n");
   File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"Details","Probe.json"),"{\"Mesh\":\"Probe\",\"ShaderAsset\":\"Integration\",\"ShaderParameters\":{\"Strength\":0.15}}");
   world.Details.Add(new DetailPlacement{AssetPath="Probe"});
   world.Details.Add(new DetailPlacement{AssetPath="Probe",Position=new Vector3(10,0,0)});
   Captured(.35f,.45f,.55f,1);
   Check(captureTarget.Statistics.DrawCalls==1,"Details lost instancing");
   var detailAsset=ProjectShockGL.Content.LoadDetail("Probe")!;
   detailAsset.ShaderParameters["Strength"]=.35f;
   Captured(.55f,.65f,.75f,1);
   Check(captureTarget.Statistics.DrawCalls==1,"Runtime detail parameter broke instancing");
   var instancedProgram=(ShaderProgram)getProgram.Invoke(null,new object[]{integrated,true})!;
   Check(!ReferenceEquals(cachedProgram,instancedProgram),"Instanced variant shares incompatible vertex program");
   world.Clear();
   File.WriteAllText(shaderPath,"Surface = Lit\nFog = Off\nParameters\n MainTexture: Texture\n Tint: Color = Color(.2,.3,.4,1)\n Strength: Float = .1\nOutputs\n BaseColor = Vector3(0)\n Emission = RGB(Tint) * RGB(Sample(MainTexture,UV)) + Vector3(Strength)\n VertexPosition = LocalPosition + WorldNormal * .01");
   var litAsset=ProjectShockGL.Content.LoadShaderAsset("Integration",reload:true);
   Check(!ReferenceEquals(integrated,litAsset),"Reload did not replace metadata");
   world.Details.Add(new DetailPlacement{AssetPath="Probe"});
   world.Details.Add(new DetailPlacement{AssetPath="Probe",Position=new Vector3(10,0,0)});
   Captured(.55f,.65f,.75f,1);
   Check(captureTarget.Statistics.DrawCalls==1,"Lit Details lost instancing");
   var litInstancedProgram=(ShaderProgram)getProgram.Invoke(null,new object[]{litAsset,true})!;
   Check(litInstancedProgram.Handle!=0,"Lit instanced compilation failed");
   File.WriteAllText(shaderPath,"Surface = Invalid");
   try{ProjectShockGL.Content.LoadShaderAsset("Integration",reload:true);throw new Exception("Invalid reload accepted");}catch(InvalidDataException){}
   Check(ReferenceEquals(litAsset,ProjectShockGL.Content.LoadShaderAsset("Integration")),"Failed reload damaged cache");   Console.WriteLine("PASS: Content ShaderAsset cache, named parameters, textures, mesh/billboard/BrushBox, runtime Detail parameters and instancing");  }
  finally {world.Clear();ProjectShockGL.Time.ElapsedTime=savedTime;ProjectShockGL.Time.UnscaledElapsedTime=savedUnscaled;}
 }
 var cachedAssetPrograms=(System.Collections.IDictionary)typeof(ProjectShockGL.Content).GetField("AssetPrograms",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!.GetValue(null)!;
 var cachedUIPrograms=(System.Collections.IDictionary)typeof(ProjectShockGL.Content).GetField("UIAssetPrograms",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!.GetValue(null)!;
 var ownedPrograms=cachedAssetPrograms.Values.Cast<ShaderProgram>().Concat(cachedUIPrograms.Values.Cast<ShaderProgram>()).ToArray();
 Check(ownedPrograms.Length>=3,"Expected regular and instanced programs");
 ProjectShockGL.Content.UnloadAll();
 Check(ownedPrograms.All(p=>p.Handle==0),"Content left generated programs alive");
 Check(gl.GetError()==GLEnum.NoError,"OpenGL error");
 Console.WriteLine($"PASS: {count} generated and legacy GLSL checks: Lit/Unlit pixels, defaults, parameter changes, lightmaps, fog, alpha and all expression functions.");
}
finally
{
 Directory.Delete(sharedLibraryDirectory,recursive:true);
 foreach(var program in programs)gl.DeleteProgram(program);
 gl.DeleteTexture(white);gl.DeleteTexture(target);gl.DeleteFramebuffer(fbo);gl.DeleteBuffer(vbo);gl.DeleteVertexArray(vao);
}
