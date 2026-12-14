using System.Numerics;
using Newtonsoft.Json.Linq;
using ProjectShockGL;
using ProjectShockGL.Animation;
using ProjectShockGL.Core;
using ProjectShockGL.Rendering;
using Silk.NET.OpenGL;
using Silk.NET.Maths;
using Silk.NET.Windowing;
using GameObject = ProjectShockGL.Core.Object;
using Env = ProjectShockGL.Environment;

var count = 0;
void Check(bool v, string message = "Skinning check failed") { count++; if (!v) throw new Exception($"{message} ({count})"); }
void Near(float a, float b) => Check(MathF.Abs(a - b) < .0001f, $"{a} != {b}");
var directory = Path.Combine(Path.GetTempPath(), "ShockGL-Skinning-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
try
{
    var f = new SkinFixture();
    var mesh = SkeletalMesh.Read(f.Write(directory));
    Check(mesh.Primitives.Count == 1);
    var primitive = mesh.Primitives[0];
    Check(primitive.Vertices.Count == 3 && primitive.Indices.SequenceEqual(new uint[] { 0,1,2 }));
    var vertex = primitive.Vertices[0];
    Check(vertex.Joints == new JointIndices(4,3,2,1));
    Near(vertex.Weights.X, .3f / .75f); Near(vertex.Weights.Y, .2f / .75f);
    Near(vertex.Weights.Z, .15f / .75f); Near(vertex.Weights.W, .1f / .75f);
    Near(vertex.Weights.X + vertex.Weights.Y + vertex.Weights.Z + vertex.Weights.W, 1);
    Check(vertex.Normal == Vector3.UnitZ && primitive.Vertices[2].TexCoord == new Vector2(.5f,1));
    Check(SkeletalMesh.Read(f.Write(directory, "Skin.glb")).Primitives.Count == 1);
    try { ((IList<uint>)primitive.Indices)[0] = 8; throw new Exception("Mutable geometry"); }
    catch (NotSupportedException) { count++; }
    var pose = mesh.Skeleton.CreatePose();
    var matrices = new Matrix4x4[8];
    mesh.CopyJointMatrices(pose, matrices);
    Check(matrices.All(m => m == Matrix4x4.Identity), "Do not apply the mesh node's +100 translation");
    pose.GetBone("Root").LocalPosition = new Vector3(2,0,0);
    mesh.CopyJointMatrices(pose, matrices);
    Check(matrices.All(m => m.Translation == new Vector3(2,0,0)));
    try { mesh.CopyJointMatrices(new Skeleton([]).CreatePose(), matrices); throw new Exception("Wrong pose accepted"); }
    catch (ArgumentException) { count++; }
    try { mesh.CopyJointMatrices(pose, new Matrix4x4[1]); throw new Exception("Short palette accepted"); }
    catch (ArgumentException) { count++; }

    var bound = new SkinFixture();
    bound.Root["nodes"]![0]!["translation"] = new JArray(2,0,0);
    var inverse = Enumerable.Range(0,8).SelectMany(_ => new float[] {1,0,0,0, 0,1,0,0, 0,0,1,0, -2,0,0,1}).ToArray();
    bound.Root["skins"]![0]!["inverseBindMatrices"] = bound.Floats(inverse,"MAT4");
    var boundMesh = SkeletalMesh.Read(bound.Write(directory));
    var boundPose = boundMesh.Skeleton.CreatePose();
    boundMesh.CopyJointMatrices(boundPose,matrices);
    Check(matrices.All(m => m == Matrix4x4.Identity),"Inverse bind must cancel the authored rest translation");
    boundPose.GetBone("Root").LocalPosition = new Vector3(3,0,0);
    boundMesh.CopyJointMatrices(boundPose,matrices);
    Check(matrices.All(m => m.Translation == Vector3.UnitX),"Only displacement from the bind pose should remain");
    foreach (var component in new[] { 5121, 5123 })
    {
        var quantized = new SkinFixture();
        var max = component == 5121 ? 255u : 65535u;
        quantized.Attributes.Remove("JOINTS_1"); quantized.Attributes.Remove("WEIGHTS_1");
        quantized.Attributes["WEIGHTS_0"] = quantized.Unsigned(SkinFixture.Repeat<uint>([max,0,0,0]), "VEC4", component, true);
        var v = SkeletalMesh.Read(quantized.Write(directory)).Primitives[0].Vertices[0];
        Near(v.Weights.X, 1); Check(v.Joints.X == 0);
    }
    var flat = new SkinFixture(); flat.Attributes.Remove("NORMAL"); flat.Attributes.Remove("TEXCOORD_0"); flat.Primitive.Remove("indices");
    Check(SkeletalMesh.Read(flat.Write(directory)).Primitives[0].Vertices.All(v => v.Normal == Vector3.UnitZ && v.TexCoord == Vector2.Zero));
    var strided = new SkinFixture();
    strided.Attributes["POSITION"] = strided.Floats([-.4f,-.4f,0, .4f,-.4f,0, 0,.4f,0], "VEC3", stride: true);
    Near(SkeletalMesh.Read(strided.Write(directory)).Primitives[0].Vertices[0].Position.X, -.4f);
    foreach (var mode in new[] { 5,6 })
    {
        var topology = new SkinFixture(); topology.Primitive["mode"] = mode;
        Check(SkeletalMesh.Read(topology.Write(directory)).Primitives[0].Indices.Count == 3);
    }
    void Bad(Action<SkinFixture> mutate, string expected)
    {
        var fixture = new SkinFixture(); mutate(fixture);
        try { SkeletalMesh.Read(fixture.Write(directory)); throw new Exception("Accepted invalid data: " + expected); }
        catch (InvalidDataException e) { Check(e.Message.Contains(expected, StringComparison.OrdinalIgnoreCase), e.Message); }
    }
    Bad(t => t.Attributes.Remove("WEIGHTS_0"), "WEIGHTS_0");
    Bad(t => { t.Attributes.Remove("JOINTS_0"); t.Attributes.Remove("WEIGHTS_0"); }, "require");
    Bad(t => t.Attributes["JOINTS_2"] = t.Joints1, "consecutive");
    Bad(t => t.Attributes["JOINTS_0"] = t.Unsigned(SkinFixture.Repeat<uint>([9,1,2,3]), "VEC4", 5121), "joint index");
    Bad(t => t.Attributes["WEIGHTS_0"] = t.Floats(SkinFixture.Repeat<float>([-1,0,0,0]), "VEC4"), "weight");
    Bad(t => { t.Attributes.Remove("JOINTS_1"); t.Attributes.Remove("WEIGHTS_1"); t.Attributes["WEIGHTS_0"] = t.Floats(new float[12], "VEC4"); }, "positive weight");
    Bad(t => t.Root["accessors"]![t.Weights0]!["count"] = 2, "vertex count");
    Bad(t => t.Attributes["JOINTS_0"] = t.Weights0, "unsigned");
    Bad(t => t.Attributes["NORMAL"] = t.Floats(new float[9], "VEC3"), "nonzero");
    Bad(t => t.Primitive["indices"] = t.Unsigned([0,1,99], "SCALAR", 5125), "vertex range");
    Bad(t => t.Primitive["mode"] = 1, "triangle");
    Bad(t => t.Primitive["targets"] = new JArray(new JObject { ["POSITION"] = t.Position }), "Morph");
    Bad(t => t.Primitive["material"] = 99, "material");
    Bad(t => t.Attributes["JOINTS_1"] = t.Joints0, "duplicate");

    if (args.Contains("--render")) Render(mesh);
    Console.WriteLine($"All {count} skinning checks passed.");
}
finally { Directory.Delete(directory, recursive: true); }

void Render(SkeletalMesh mesh)
{
    var options = WindowOptions.Default;
    options.IsVisible = false; options.Size = new Vector2D<int>(96,96);
    options.API = new GraphicsAPI(ContextAPI.OpenGL, ContextProfile.Core, ContextFlags.Default, new APIVersion(3,3));
    using var window = Window.Create(options); window.Initialize(); using var gl = window.CreateOpenGL();
    Directory.CreateDirectory(Path.Combine(directory,"Shaders"));
    foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory,"Shaders")))
        File.Copy(file, Path.Combine(directory,"Shaders",Path.GetFileName(file)));
    File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"DefaultSettings.ini"), "[Content]\nCustomPath="+directory+"\n");
    Settings.Initialize(); Content.Initialize(gl);
    var world = new World();
    try
    {
        var obj = world.Spawn<GameObject>();
        var player = obj.AddComponent<AnimationPlayerComponent>(); player.Mesh = mesh;
        var skin = obj.AddComponent<SkinnedMeshComponent>(); skin.Mesh = mesh; skin.Lit = false; skin.Color = Color.Red; skin.BackfaceCulling = false;
        using var camera = Camera.Create(); camera.Orthographic = true; camera.OrthoSize = 2; camera.Transform.Position = new Vector3(0,0,3);
        using var target = new RenderTexture(gl,96,96);
        byte[] Capture()
        {
            target.Capture(world,camera); gl.Finish();
            var pixels = new byte[96*96*4]; gl.BindTexture(TextureTarget.Texture2D,target.Texture.Handle);
            unsafe { fixed (byte* p = pixels) gl.GetTexImage(TextureTarget.Texture2D,0,PixelFormat.Rgba,PixelType.UnsignedByte,p); }
            Check(gl.GetError() == GLEnum.NoError, "OpenGL error");
            return pixels;
        }
        float Center(byte[] pixels)
        {
            var sum = 0f; var n = 0;
            for (var y=0;y<96;y++) for(var x=0;x<96;x++) if(pixels[(y*96+x)*4]>100) {sum+=x;n++;}
            Check(n>100,"Skinned triangle missing"); return sum/n;
        }
        world.Update(0);
        var before = Center(Capture());
        var move = new AnimationClip("Move",1,[new("Root",position:new([new(0,Vector3.Zero),new(1,new Vector3(.5f,0,0))]))]);
        player.Play(move); player.Update(1);
        var after = Center(Capture()); Check(after-before>20,"GPU must apply the animated joint translation");
        var returnClip = new AnimationClip("Return",2,[new("Root",position:new([new(0,Vector3.Zero)]))]);
        player.CrossFade(returnClip,1); player.Update(.5f);
        var blended = Center(Capture());
        Check(blended-before>10 && blended-before<14,"GPU must use the halfway blended pose");
        player.Pause(); player.Update(.5f);
        Check(MathF.Abs(Center(Capture())-blended)<.1f,"Paused CrossFade must preserve the rendered pose");
        player.Resume(); player.Update(.5f);
        Check(!player.IsFading && MathF.Abs(Center(Capture())-before)<.1f,"CrossFade must reach the target pose on GPU");
        player.Stop();
        // A single highest-weight joint should move the triangle by its normalized contribution.
        player.SetBoneRotation("Root", Quaternion.Identity);
        player.Pose!.GetBone("Bone4").LocalPosition = new Vector3(.5f,0,0);
        var weighted = Center(Capture());
        Check(weighted-before>8 && weighted-before<12,"GPU did not use the normalized strongest weights");
        player.Stop();
        var other = world.Spawn<GameObject>(); other.Transform.Position = new Vector3(-.6f,0,0);
        var otherPlayer=other.AddComponent<AnimationPlayerComponent>(); otherPlayer.Mesh=mesh;
        var otherSkin=other.AddComponent<SkinnedMeshComponent>(); otherSkin.Mesh=mesh; otherSkin.Lit=false; otherSkin.Color=Color.Green; otherSkin.BackfaceCulling=false;
        world.Update(0);
        var two = Capture(); Check(two.Where((v,i)=>i%4==1 && v>100).Count()>100,"Independent second pose missing");
        world.Destroy(other);
        player.Stop(); skin.Lit=true; skin.Color=Color.White;
        Env.AmbientColor=Color.Black; Env.DynamicAmbientColorEnabled=true; Env.DynamicAmbientColor=Color.Green;
        var ambient=Capture(); Check(ambient.Where((v,i)=>i%4==1 && v>100).Count()>100,"Dynamic ambient not applied");
        Env.DynamicAmbientColorEnabled=false;
        var light=world.Spawn<Light>(); light.Type=LightType.Directional;
        world.Update(0);
        player.SetBoneRotation("Root",Quaternion.CreateFromAxisAngle(Vector3.UnitY,MathF.PI/3));
        obj.Transform.Scale=new Vector3(2,1,.5f);
        var normalPixels=Capture();
        var intensities=normalPixels.Where((v,i)=>i%4==0 && v>0).Select(v=>(float)v).ToArray();
        Check(intensities.Length>100 && intensities.Average()>220 && intensities.Average()<245,"Skinned normal must use inverse transpose with nonuniform owner scale");
        world.Destroy(light); obj.Transform.Scale=Vector3.One; player.ClearBoneOverrides();
        Env.DynamicAmbientColorEnabled=true;
        Env.IsFogEnabled=true; Env.FogColor=Color.Blue; Env.FogNear=0; Env.FogFar=1;
        var fog=Capture(); Check(fog.Where((v,i)=>i%4==2 && v>200).Count()>100,"Fog not applied");
        Env.IsFogEnabled=false;
        skin.Lit=false; skin.Color=Color.Red;
        var large = new SkinFixture();
        var nodes = new JArray(new JObject { ["name"]="Root", ["children"]=JArray.FromObject(Enumerable.Range(1,299)) });
        for (var i=1;i<300;i++) nodes.Add(new JObject { ["name"]="Bone"+i });
        nodes.Add(new JObject { ["name"]="Mesh", ["skin"]=0, ["mesh"]=0 });
        large.Root["nodes"]=nodes;
        large.Root["skins"]![0]!["joints"]=JArray.FromObject(Enumerable.Range(0,300));
        large.Attributes.Remove("JOINTS_1"); large.Attributes.Remove("WEIGHTS_1");
        large.Attributes["JOINTS_0"]=large.Unsigned(SkinFixture.Repeat<uint>([299,0,0,0]),"VEC4",5123);
        large.Attributes["WEIGHTS_0"]=large.Floats(SkinFixture.Repeat<float>([1,0,0,0]),"VEC4");
        var largeMesh=SkeletalMesh.Read(large.Write(directory,"Large.gltf"));
        player.Mesh=largeMesh; skin.Mesh=largeMesh;
        var largeBefore=Center(Capture());
        player.Pose!.GetBone("Bone299").LocalPosition=new Vector3(.5f,0,0);
        Check(Center(Capture())-largeBefore>20,"Joint 299 must work beyond a small uniform array");
        player.Mesh=mesh; skin.Mesh=mesh;

        var previousBuffer=gl.GenBuffer(); var previousTexture=gl.GenTexture();
        gl.ActiveTexture(TextureUnit.Texture2); gl.BindTexture(TextureTarget.TextureBuffer,previousTexture);
        gl.BindBuffer(BufferTargetARB.TextureBuffer,previousBuffer); gl.ActiveTexture(TextureUnit.Texture5);
        Capture();
        Check(gl.GetInteger(GetPName.ActiveTexture)==(int)TextureUnit.Texture5,"Active texture was not restored");
        Check(gl.GetInteger((GetPName)0x8C2A)==previousBuffer,"Texture buffer binding was not restored");
        gl.ActiveTexture(TextureUnit.Texture2);
        Check(gl.GetInteger(GetPName.TextureBindingBuffer)==previousTexture,"Joint texture binding was not restored");
        gl.BindTexture(TextureTarget.TextureBuffer,0); gl.BindBuffer(BufferTargetARB.TextureBuffer,0);
        gl.DeleteTexture(previousTexture); gl.DeleteBuffer(previousBuffer); gl.ActiveTexture(TextureUnit.Texture0);
        var cached = Content.GetSkeletalMeshes(mesh); var program = Content.GetSkinningProgram(false);
        Check(ReferenceEquals(cached,Content.GetSkeletalMeshes(mesh)),"GPU mesh should be shared");
        Content.UnloadAll(); Check(cached.All(m=>m.IsDisposed) && program.Handle==0,"Content must release skeletal GPU resources");
        skin.Lit=false; skin.Color=Color.Red;
        Check(Center(Capture())>30,"Render after Content unload should rebuild GPU data");
    }
    finally { world.Clear(); Content.UnloadAll(); }
}
