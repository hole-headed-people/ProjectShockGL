using System.Numerics;
using ProjectShockGL;
using ProjectShockGL.Core;
using ProjectShockGL.Tools;
using Body = ProjectShockGL.Core.Object;

Physics.Initialize();

Run("Convex SAT is symmetric and distinguishes empty ramp bounds from actual volume", scene =>
{
    var ramp=scene.World.Spawn<Brush>();ramp.SetData(ConvexRamp());
    var second=scene.World.Spawn<Brush>();second.SetData(BrushData.CreateBox(new Vector3(.2f)));
    second.Transform.Position=new Vector3(.5f,1.5f,0);
    Check(!ramp.Collider!.Intersects(second.Collider!) && !second.Collider!.Intersects(ramp.Collider));
    second.Transform.Position=new Vector3(3,1,0);
    second.Transform.Rotation=Quaternion.CreateFromYawPitchRoll(.4f,.3f,.2f);
    Check(ramp.Collider.Intersects(second.Collider!) && second.Collider!.Intersects(ramp.Collider));
    var collider=(ConvexCollider)second.Collider!;
    collider.IsEnabled=false;
    var cube=scene.World.Spawn<Brush>();cube.SetData(BrushData.CreateBox(new Vector3(2)));
    cube.Transform.Position=new Vector3(-5,0,0);
    foreach(var direction in new[] {Vector3.UnitX,-Vector3.UnitX,Vector3.UnitY})
    {
        Check(Physics.Raycast(new Vector3(-4,0,0),direction,.5f,-1,out var boundary));
        NearFloat(boundary.Distance,0,.0001f);
    }
    cube.Collider!.Friction=1.25f;cube.Collider.SurfaceType="Metal";
    Check(cube.Collider.Friction==1.25f && cube.Collider.SurfaceType=="Metal");
});

Run("Convex Brush queries use its sloped faces rather than its bounds", scene =>
{
    var brush = scene.World.Spawn<Brush>(); brush.SetData(ConvexRamp());
    Check(brush.Collider is ConvexCollider);
    Check(Physics.Raycast(new Vector3(2,5,0),-Vector3.UnitY,10,-1,out var ray) && ray.Object == brush);
    NearFloat(ray.Point.Y,1,.0001f);
    Near(ray.Normal,Vector3.Normalize(new Vector3(-.5f,1,0)));
    Check(!Physics.Raycast(new Vector3(.5f,1.5f,-3),Vector3.UnitZ,6,-1,out _));
    Check(Physics.Raycast(new Vector3(2,0,0),Vector3.UnitY,3,-1,out var inside));
    NearFloat(inside.Distance,1,.0001f);
    Check(!Physics.OverlapSphere(new Vector3(.5f,1.5f,0),.1f,-1,out _));
    Check(Physics.OverlapSphere(new Vector3(3,1,0),.1f,-1,out var hit) && hit == brush.Collider);
    Check(!Physics.OverlapCapsule(new Vector3(.5f,1.5f,-1),new Vector3(.5f,1.5f,1),.1f,-1,out _));
    Check(Physics.OverlapCapsule(new Vector3(2,.9f,-1),new Vector3(2,.9f,1),.2f,-1,out _));
    var other = scene.Body(new Vector3(.5f,1.5f,0));
    var box = other.AddComponent<BoxCollider>(); box.HalfExtents = new Vector3(.1f);
    Check(!box.Intersects(brush.Collider!) && !brush.Collider!.Intersects(box));
    other.Transform.Position = new Vector3(3,1,0);
    Check(box.Intersects(brush.Collider!) && brush.Collider!.Intersects(box));
});
Run("Convex sphere and capsule overlap handle rounded edges without plane-offset false positives", scene =>
{
    var brush = scene.World.Spawn<Brush>(); brush.SetData(BrushData.CreateBox(new Vector3(2)));
    Check(!Physics.OverlapSphere(new Vector3(1.09f,1.09f,0),.1f,-1,out _));
    Check(Physics.OverlapSphere(new Vector3(1.07f,1.07f,0),.1f,-1,out _));
    Check(!Physics.OverlapCapsule(new Vector3(1.09f,1.09f,-.5f),new Vector3(1.09f,1.09f,.5f),.1f,-1,out _));
    Check(Physics.OverlapCapsule(new Vector3(1.07f,1.07f,-.5f),new Vector3(1.07f,1.07f,.5f),.1f,-1,out _));
});
Run("Convex transforms, shape replacement and queries respect filters and lifecycle", scene =>
{
    var brush = scene.World.Spawn<Brush>(); brush.SetData(ConvexRamp());
    brush.Transform.Position = new Vector3(10,3,-2);
    brush.Transform.Scale = new Vector3(-2,3,.5f);
    brush.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY,.6f);
    var collider = (ConvexCollider)brush.Collider!;
    collider.Center = new Vector3(.2f,0,.1f);
    var surface = brush.Transform.TransformPoint(new Vector3(2,1,0)+collider.Center);
    var normal = Vector3.Normalize(Vector3.Transform(new Vector3(-.5f/(-2),1f/3,0),brush.Transform.Rotation));
    Check(Physics.Raycast(surface+normal*2,-normal,3,-1,out var hit));
    Check(Vector3.Distance(hit.Point,surface)<.001f && Vector3.Dot(normal,hit.Normal)>.999f);
    collider.IsTrigger=true;
    Check(!Physics.Raycast(surface+normal*2,-normal,3,-1,out _,new PhysicsQueryFilter { IgnoreTriggers=true }));
    collider.IsTrigger=false;
    Check(!Physics.Raycast(surface+normal*2,-normal,3,-1,out _,new PhysicsQueryFilter { IgnoreObject=brush }));
    collider.IsEnabled=false;
    Check(!Physics.Raycast(surface+normal*2,-normal,3,-1,out _));
    collider.IsEnabled=true;
    brush.SetData(BrushData.CreateBox(new Vector3(2)));
    Check(brush.GetComponent<ConvexCollider>() == collider);
    collider.IsTrigger=true;
    var moving = scene.Sphere(collider.GetWorldCenter(),.1f);
    Physics.Update();
    Check(((EventBody)moving.Owner).Events.Contains("trigger-enter"));
});
Run("Controller climbs a convex ramp and rejects steep slopes", scene =>
{
    var brush=scene.World.Spawn<Brush>(); brush.SetData(ConvexRamp());
    var owner=scene.Body(new Vector3(.6f,2,0));
    var controller=owner.AddComponent<CharacterController>();
    controller.Radius=.2f; controller.Height=1; controller.StepOffset=.3f;
    controller.Move(new Vector3(0,-2,0));
    Check(controller.IsGrounded);
    var initial=owner.Transform.Position;
    controller.Move(new Vector3(2,0,0));
    Check(controller.IsGrounded && owner.Transform.Position.X>2.5f && owner.Transform.Position.Y>initial.Y+.8f);
    Near(controller.GroundNormal,Vector3.Normalize(new Vector3(-.5f,1,0)));
    owner.Transform.Position=new Vector3(.6f,2,0);
    controller.SlopeLimit=15;
    controller.Move(new Vector3(0,-2,0));
    Check(!controller.IsGrounded);
});
Run("Controller climbs convex steps, stops at thin convex walls and recovers overlaps", scene =>
{
    var floor=scene.World.Spawn<Brush>(); floor.SetData(BrushData.CreateBox(new Vector3(20,.2f,20)));
    floor.Transform.Position=new Vector3(0,-.1f,0);
    var stair=scene.World.Spawn<Brush>(); stair.SetData(BrushData.CreateBox(new Vector3(2,.2f,4)));
    stair.Transform.Position=new Vector3(2,.1f,0);
    var owner=scene.Body(new Vector3(0,1.2f,0));
    var controller=owner.AddComponent<CharacterController>();
    controller.Move(new Vector3(0,-1,0));
    controller.Move(new Vector3(2,0,0));
    Check(controller.IsGrounded && owner.Transform.Position.X>1.9f && owner.Transform.Position.Y>1.1f);
    var wall=scene.World.Spawn<Brush>(); wall.SetData(BrushData.CreateBox(new Vector3(.02f,10,10)));
    wall.Transform.Position=new Vector3(4,0,0);
    controller.Move(new Vector3(10,0,1));
    Check(owner.Transform.Position.X<3.6f && owner.Transform.Position.Z>.9f);
    owner.Transform.Position=new Vector3(4,1,0);
    Physics.Update();
    Check(!PhysicsHelper.CapsuleIntersectsCollider(controller.GetWorldSegment().a,controller.GetWorldSegment().b,
        controller.WorldRadius-controller.SkinWidth,wall.Collider!));
});
Run("Bepu sphere, box and capsule land on convex geometry and shape changes refresh the hull", scene =>
{
    var brush=scene.World.Spawn<Brush>(); brush.SetData(ConvexRamp());
    var bodies=new List<EventBody>();
    foreach(var z in new[] {-1f,0f,1f})
    {
        var owner=scene.Body(new Vector3(2,4,z));
        if(z<0) owner.AddComponent<SphereCollider>().Radius=.2f;
        else if(z==0) owner.AddComponent<BoxCollider>().HalfExtents=new Vector3(.2f);
        else {var capsule=owner.AddComponent<CapsuleCollider>();capsule.Radius=.2f;capsule.Height=.7f;}
        var body=owner.AddComponent<Rigidbody>(); body.Constraints=RigidbodyConstraints.FreezePositionX|RigidbodyConstraints.FreezePositionZ|RigidbodyConstraints.FreezeRotation;
        bodies.Add(owner);
    }
    for(var i=0;i<180;i++) Physics.Update(1f/60);
    Check(bodies.All(body=>body.Transform.Position.Y>1.1f && body.Transform.Position.Y<1.6f));
    brush.SetData(BrushData.CreateBox(new Vector3(8,.2f,8)));
    for(var i=0;i<180;i++) Physics.Update(1f/60);
    Check(bodies.All(body=>body.Transform.Position.Y<.6f && body.Transform.Position.Y>.25f));
});
Run("Movable Brush simulates a convex rigidbody, can stop simulation and keeps static defaults", scene =>
{
    var floor=scene.Body(new Vector3(0,-.5f,0));floor.IsStatic=true;
    floor.AddComponent<BoxCollider>().HalfExtents=new Vector3(20,.5f,20);
    var brush=scene.World.Spawn<Brush>();
    brush.SetData(BrushData.CreateBox() with { Movable=true,SimulatePhysics=true });
    brush.Transform.Position=new(0,4,0);
    var body=brush.GetComponent<Rigidbody>()!;
    body.Mass=2;body.AngularDamping=1;body.Constraints=RigidbodyConstraints.FreezeRotation;
    Check(brush.Movable && !brush.IsStatic && brush.Collider is ConvexCollider);
    for(var i=0;i<180;i++) Physics.Update(1f/60);
    Check(brush.Transform.Position.Y>.45f && brush.Transform.Position.Y<.55f);
    brush.SimulatePhysics=false;
    Check(brush.GetComponent<Rigidbody>()==null && brush.Movable);
    brush.Transform.Position=new(0,3,0);
    for(var i=0;i<10;i++) Physics.Update(1f/60);
    NearFloat(brush.Transform.Position.Y,3);
    brush.SimulatePhysics=true;
    for(var i=0;i<180;i++) Physics.Update(1f/60);
    Check(brush.Transform.Position.Y>.45f && brush.Transform.Position.Y<.55f);
    var staticBrush=scene.World.Spawn<Brush>();
    Check(staticBrush.IsStatic && !staticBrush.CaptureData().Movable && !staticBrush.CaptureData().SimulatePhysics);
});
Run("Bepu convex bodies preserve an offset shape origin and release hull resources repeatedly", scene =>
{
    var floor=scene.Body(new Vector3(0,-.5f,0));floor.IsStatic=true;
    floor.AddComponent<BoxCollider>().HalfExtents=new Vector3(20,.5f,20);
    var owner=scene.Body(new Vector3(0,4,0));
    var hull=owner.AddComponent<ConvexCollider>();
    var data=BrushData.CreateBox();
    data=data with {Vertices=data.Vertices.Select(v=>v with {Position=v.Position+Vector3.UnitX*2}).ToArray()};
    hull.SetGeometry(data);
    var body=owner.AddComponent<Rigidbody>();body.Constraints=RigidbodyConstraints.FreezeRotation;
    body.AddImpulse(Vector3.UnitY,new Vector3(2,4,0));
    for(var i=0;i<180;i++) Physics.Update(1f/60);
    Check(MathF.Abs(owner.Transform.Position.X)<.001f && owner.Transform.Position.Y>.45f && owner.Transform.Position.Y<.55f);
    for(var i=0;i<20;i++)
    {
        hull.SetGeometry(data);
        Physics.Update(1f/60);
    }
    Check(float.IsFinite(owner.Transform.Position.Y));
});

Run("RaycastAll is ordered and preserves filters, layers and invalid query behavior", scene =>
{
    var far = scene.Sphere(new Vector3(0, 0, 6));
    var near = scene.Sphere(new Vector3(0, 0, 2));
    var trigger = scene.Sphere(new Vector3(0, 0, 4));
    trigger.IsTrigger = true;
    far.Owner.Layer = 2;
    var all = Physics.RaycastAll(Vector3.Zero, Vector3.UnitZ * 5, 10, -1);
    Check(all.Length == 3 && all[0].Collider == near && all[1].Collider == trigger && all[2].Collider == far);
    NearFloat(all[0].Distance, 1.5f);
    Near(all[0].Point, new Vector3(0, 0, 1.5f));
    Check(Physics.RaycastAll(Vector3.Zero, Vector3.UnitZ, 10, -1,
        new PhysicsQueryFilter { IgnoreObject = near.Owner, IgnoreTriggers = true }).Single().Collider == far);
    Check(Physics.RaycastAll(Vector3.Zero, Vector3.UnitZ, 10, 2).Single().Collider == far);
    Check(Physics.RaycastAll(Vector3.Zero, Vector3.UnitZ, 10, -1,
        new PhysicsQueryFilter { IgnoreCollider = near, IgnoreTriggers = true }).Single().Collider == far);
    far.IsEnabled = false;
    near.Owner.SetActive(false);
    trigger.Owner.Destroy();
    Check(Physics.RaycastAll(Vector3.Zero, Vector3.UnitZ, 10, -1).Length == 0);
    Check(Physics.RaycastAll(Vector3.Zero, Vector3.Zero, 10, -1).Length == 0);
    Check(Physics.RaycastAll(Vector3.Zero, Vector3.UnitZ, -1, -1).Length == 0);
    Check(Physics.RaycastAll(new Vector3(float.NaN), Vector3.UnitZ, 10, -1).Length == 0);
});

Run("Angular damping defaults to zero and rejects invalid values", scene =>
{
    var body = scene.Body(Vector3.Zero).AddComponent<Rigidbody>();
    Check(body.AngularDamping == 0f);
    body.AngularDamping = 2f;
    foreach (var invalid in new[] { -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        Throws(() => body.AngularDamping = invalid);
    Check(body.AngularDamping == 2f);
});

Run("Angular damping uses fixed-step exponential decay independently of frame rate", _ =>
{
    Vector3 Spin(float damping, int frames, RigidbodyConstraints constraints = RigidbodyConstraints.None,
        bool changeDuringSimulation = false)
    {
        using var scene = new Scene();
        var owner = scene.Body(new Vector3(0, 10, 0));
        owner.AddComponent<SphereCollider>();
        var body = owner.AddComponent<Rigidbody>();
        body.Constraints = constraints;
        body.AngularDamping = damping;
        body.LinearVelocity = Vector3.UnitX * 4;
        body.AngularVelocity = new Vector3(1, 2, 3);
        for (var i = 0; i < frames; i++)
        {
            if (changeDuringSimulation && i == frames / 2) body.AngularDamping = 2f;
            Physics.Update(1f / frames);
        }
        Check(MathF.Abs(body.LinearVelocity.X - 4f) < .001f);
        return body.AngularVelocity;
    }
    var initial = new Vector3(1, 2, 3);
    Near(Spin(0, 60), initial);
    var expected = initial * MathF.Exp(-1f);
    Check(Vector3.Distance(Spin(1, 30), expected) < .002f);
    Check(Vector3.Distance(Spin(1, 60), expected) < .002f);
    Check(Vector3.Distance(Spin(1, 120), expected) < .002f);
    Check(Vector3.Distance(Spin(0, 60, changeDuringSimulation: true), expected) < .002f);
    var locked = Spin(1, 60, RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ);
    Check(MathF.Abs(locked.X) < .001f && MathF.Abs(locked.Z) < .001f);
    Check(MathF.Abs(locked.Y - expected.Y) < .002f);
    Check(Spin(float.MaxValue, 60) == Vector3.Zero);
});

Run("Rigidbody constraints validate flags and filter velocities and impulses", scene =>
{
    var owner = scene.Body(new Vector3(0, 4, 0));
    owner.AddComponent<BoxCollider>();
    var body = owner.AddComponent<Rigidbody>();
    Check(body.Constraints == RigidbodyConstraints.None);
    body.Constraints = RigidbodyConstraints.FreezePositionX | RigidbodyConstraints.FreezeRotationZ;
    body.LinearVelocity = Vector3.One;
    body.AngularVelocity = Vector3.One;
    Near(body.LinearVelocity, new Vector3(0, 1, 1));
    Near(body.AngularVelocity, new Vector3(1, 1, 0));
    body.AddImpulse(new Vector3(3, 0, 0));
    Check(body.LinearVelocity.X == 0);
    body.AddImpulse(new Vector3(3, 0, 0), owner.Transform.Position + Vector3.UnitY);
    Check(body.LinearVelocity.X == 0 && body.AngularVelocity.Z == 0);
    Throws(() => body.Constraints = (RigidbodyConstraints)64);
    body.Constraints = RigidbodyConstraints.FreezeAll;
    Check(body.LinearVelocity == Vector3.Zero && body.AngularVelocity == Vector3.Zero);
});

Run("All 63 axis combinations constrain world motion during solver steps", _ =>
{
    for (var flags = 1; flags <= 63; flags++)
    {
        using var scene = new Scene();
        var owner = scene.Body(new Vector3(2, 4, 6));
        owner.Transform.Rotation = Quaternion.CreateFromYawPitchRoll(.4f, .2f, .3f);
        var shape = owner.AddComponent<SphereCollider>();
        var body = owner.AddComponent<Rigidbody>();
        body.Constraints = (RigidbodyConstraints)flags;
        body.LinearVelocity = new Vector3(1, 2, 3);
        body.AngularVelocity = new Vector3(.3f, .4f, .5f);
        for (var i = 0; i < 60; i++) Physics.Update(1f / 60);
        var displacement = owner.Transform.Position - new Vector3(2, 4, 6);
        for (var axis = 0; axis < 3; axis++)
        {
            if ((flags & (1 << axis)) != 0)
                Check(MathF.Abs(displacement[axis]) < 0.003f);
            else
                Check(MathF.Abs(displacement[axis]) > 0.1f);
            if ((flags & (1 << (axis + 3))) != 0)
                Check(MathF.Abs(body.AngularVelocity[axis]) < 0.001f);
            else
                Check(MathF.Abs(body.AngularVelocity[axis]) > 0.05f);
        }
        if ((body.Constraints & RigidbodyConstraints.FreezeRotation) == RigidbodyConstraints.FreezeRotation)
            Check(MathF.Abs(Quaternion.Dot(owner.Transform.Rotation,
                Quaternion.CreateFromYawPitchRoll(.4f, .2f, .3f))) > .99999f);
    }
});

Run("Locked body resists collisions and constraints can be removed or rebased", scene =>
{
    var locked = scene.Body(new Vector3(0, 3, 0));
    locked.AddComponent<BoxCollider>().HalfExtents = new Vector3(.5f);
    var body = locked.AddComponent<Rigidbody>();
    body.Constraints = RigidbodyConstraints.FreezeAll;
    var moving = scene.Body(new Vector3(-2, 3, 0));
    moving.AddComponent<BoxCollider>().HalfExtents = new Vector3(.5f);
    var other = moving.AddComponent<Rigidbody>();
    other.Constraints = RigidbodyConstraints.FreezePositionY | RigidbodyConstraints.FreezeRotation;
    other.LinearVelocity = Vector3.UnitX * 5;
    for (var i = 0; i < 90; i++) Physics.Update(1f / 60);
    Check(Vector3.Distance(locked.Transform.Position, new Vector3(0, 3, 0)) < .01f);
    Check(moving.Transform.Position.X < -.9f);
    locked.Transform.Position = new Vector3(10, 4, 0);
    for (var i = 0; i < 30; i++) Physics.Update(1f / 60);
    Check(Vector3.Distance(locked.Transform.Position, new Vector3(10, 4, 0)) < .01f);
    body.Mass = 3;
    Physics.Update(1f / 60);
    body.Constraints = RigidbodyConstraints.None;
    body.AddImpulse(Vector3.UnitX * 3);
    for (var i = 0; i < 30; i++) Physics.Update(1f / 60);
    Check(locked.Transform.Position.X > 10.1f && locked.Transform.Position.Y < 3.5f);
});

Run("Axis locks preserve an offset collider owner's origin while allowing yaw", scene =>
{
    var owner = scene.Body(new Vector3(2, 4, 6));
    owner.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, .6f);
    var collider = owner.AddComponent<CapsuleCollider>();
    collider.Center = new Vector3(.3f, .2f, -.4f);
    collider.LocalAxis = Vector3.UnitX;
    var body = owner.AddComponent<Rigidbody>();
    body.Constraints = RigidbodyConstraints.FreezePosition | RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
    body.AngularVelocity = new Vector3(0, 1, 0);
    var original = owner.Transform.Rotation;
    for (var i = 0; i < 60; i++) Physics.Update(1f / 60);
    Check(Vector3.Distance(owner.Transform.Position, new Vector3(2, 4, 6)) < .02f);
    Check(MathF.Abs(Quaternion.Dot(original, owner.Transform.Rotation)) < .99f);
    Check(MathF.Abs(body.AngularVelocity.X) < .001f && MathF.Abs(body.AngularVelocity.Z) < .001f);
});

Run("Collider friction defaults, validation and values above one", scene =>
{
    foreach (var collider in new Collider[] { new BoxCollider(), new SphereCollider(), new CapsuleCollider() })
    {
        Check(collider.Friction == 0.8f);
        collider.Friction = 2f;
        Check(collider.Friction == 2f);
        foreach (var invalid in new[] { -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            Throws(() => collider.Friction = invalid);
        Check(collider.Friction == 2f);
    }
});

Run("Bepu friction slows sliding and averages both surfaces", _ =>
{
    float Slide(float floorFriction, float bodyFriction, bool changeDuringSlide = false)
    {
        using var scene = new Scene();
        var floor = scene.Body(new Vector3(0, -0.5f, 0));
        floor.IsStatic = true;
        var floorCollider = floor.AddComponent<BoxCollider>();
        floorCollider.HalfExtents = new Vector3(100, 0.5f, 10);
        floorCollider.Friction = floorFriction;
        var box = scene.Body(new Vector3(0, 0.51f, 0));
        var collider = box.AddComponent<BoxCollider>();
        collider.HalfExtents = new Vector3(0.5f);
        collider.Friction = bodyFriction;
        var body = box.AddComponent<Rigidbody>();
        body.LinearVelocity = new Vector3(5, 0, 0);
        for (var i = 0; i < 60; i++)
        {
            if (changeDuringSlide && i == 30)
                floorCollider.Friction = collider.Friction = 0.8f;
            Physics.Update(1f / 60);
        }
        return body.LinearVelocity.X;
    }
    var free = Slide(0, 0);
    var normal = Slide(0.8f, 0.8f);
    var mixed = Slide(0, 0.8f);
    var swapped = Slide(0.8f, 0);
    var equivalent = Slide(0, 1.6f);
    Check(MathF.Abs(free - 5f) < 0.01f);
    Check(MathF.Abs(normal) < MathF.Abs(mixed) && MathF.Abs(mixed) < free);
    Check(MathF.Abs(mixed - swapped) < 0.01f);
    Check(MathF.Abs(normal - equivalent) < 0.01f);
    Check(Slide(0, 0, true) < free - 0.5f);
});

Run("Every query preserves defaults and consistently filters objects, colliders, triggers and layers", scene =>
{
    var owner = scene.Body(Vector3.Zero);
    var first = owner.AddComponent<SphereCollider>();
    var second = owner.AddComponent<SphereCollider>();
    second.Center = new Vector3(0, 0, 2);
    var trigger = scene.Sphere(new Vector3(0, 0, 4));
    trigger.IsTrigger = true;
    var solid = scene.Sphere(new Vector3(0, 0, 6));
    solid.Owner.Layer = 2;
    var combinations = new (PhysicsQueryFilter Filter, Collider[] Expected)[]
    {
        (default, [first, second, trigger, solid]),
        (new() { IgnoreObject = owner }, [trigger, solid]),
        (new() { IgnoreCollider = first }, [second, trigger, solid]),
        (new() { IgnoreTriggers = true }, [first, second, solid]),
        (new() { IgnoreObject = owner, IgnoreTriggers = true }, [solid]),
        (new() { IgnoreObject = owner, IgnoreCollider = solid, IgnoreTriggers = true }, [])
    };
    foreach (var (filter, expected) in combinations)
    {
        Check(Physics.OverlapSphereAll(Vector3.Zero, 20, -1, filter).SequenceEqual(expected));
        var sphereFound = Physics.OverlapSphere(Vector3.Zero, 20, -1, out var sphere, filter);
        var capsuleFound = Physics.OverlapCapsule(-Vector3.UnitY, Vector3.UnitY, 20, -1, out var capsule, filter);
        var rayFound = Physics.Raycast(new Vector3(0, 0, -3), Vector3.UnitZ, 30, -1, out var ray, filter);
        Check(sphereFound == (expected.Length > 0) && capsuleFound == sphereFound && rayFound == sphereFound);
        Check(sphere == expected.FirstOrDefault() && capsule == expected.FirstOrDefault());
        if (rayFound) Check(ray.Collider == expected[0] && ray.Object == expected[0].Owner);
    }
    Check(Physics.OverlapSphereAll(Vector3.Zero, 20, 2).SequenceEqual(new[] { solid }));
    Check(!Physics.OverlapSphere(Vector3.Zero, 20, 0, out _));
});

Run("Inactive, disabled and destroyed colliders are excluded from every query", scene =>
{
    var sphere = scene.Sphere(Vector3.Zero);
    void Missing()
    {
        Check(!Physics.OverlapSphere(Vector3.Zero, 2, -1, out _));
        Check(Physics.OverlapSphereAll(Vector3.Zero, 2, -1).Length == 0);
        Check(!Physics.OverlapCapsule(-Vector3.UnitY, Vector3.UnitY, 2, -1, out _));
        Check(!Physics.Raycast(new Vector3(-3, 0, 0), Vector3.UnitX, 10, -1, out _));
    }
    sphere.Owner.SetActive(false);
    Missing();
    sphere.Owner.SetActive(true);
    sphere.IsEnabled = false;
    Missing();
    sphere.IsEnabled = true;
    Check(Physics.OverlapSphere(Vector3.Zero, 2, -1, out _));
    sphere.Destroy();
    Missing();
});

Run("Duplicate registration and colliders on the same owner do not duplicate contacts", scene =>
{
    var owner = scene.Body(Vector3.Zero);
    var a = owner.AddComponent<SphereCollider>();
    owner.AddComponent<BoxCollider>();
    Physics.Register(a);
    Check(Physics.OverlapSphereAll(Vector3.Zero, 2, -1).Length == 2);
    Physics.Update();
    Check(owner.Events.Count == 0);
});

Run("Collider offsets and object bounds follow rotation, negative scale and translation", scene =>
{
    var owner = scene.Body(new Vector3(10, 20, 30));
    owner.Transform.Scale = new Vector3(-2, 3, 4);
    owner.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);
    var sphere = owner.AddComponent<SphereCollider>();
    sphere.Center = new Vector3(1, 2, 3);
    Near(sphere.GetWorldCenter(), new Vector3(22, 26, 32));
    Check(sphere.WorldRadius == 2);
    var bounds = sphere.GetWorldBounds();
    Near(bounds.min, sphere.GetWorldCenter() - new Vector3(2));
    Near(bounds.max, sphere.GetWorldCenter() + new Vector3(2));
    Check(owner.GetWorldBounds() == bounds);
    Check(Physics.OverlapSphere(sphere.GetWorldCenter(), 0, -1, out var found) && found == sphere);
});

Run("Static collider bounds update when transforms, centers or dimensions change", scene =>
{
    var owner = scene.Body(Vector3.Zero);
    owner.IsStatic = true;
    var box = owner.AddComponent<BoxCollider>();
    Check(box.GetWorldBounds().min == -Vector3.One);
    owner.Transform.Position = new Vector3(5, 0, 0);
    box.Center = Vector3.UnitX;
    box.HalfExtents = new Vector3(2, 1, 1);
    Check(box.GetWorldBounds().min == new Vector3(4, -1, -1));
    Check(owner.GetWorldBounds().max == new Vector3(8, 1, 1));
    Check(!Physics.OverlapSphere(Vector3.Zero, 0.5f, -1, out _));
    Check(Physics.OverlapSphere(new Vector3(6, 0, 0), 0, -1, out _));
});

Run("Capsules support arbitrary normalized local axes and their perpendicular scale", scene =>
{
    var owner = scene.Body(Vector3.Zero);
    owner.Transform.Scale = new Vector3(2, 3, 4);
    var capsule = owner.AddComponent<CapsuleCollider>();
    capsule.LocalAxis = new Vector3(10, 0, 0);
    capsule.Height = 3;
    Check(capsule.LocalAxis == Vector3.UnitX && capsule.WorldRadius == 2 && capsule.WorldHeight == 6);
    var (a, b) = capsule.GetWorldSegment();
    Near(a, -Vector3.UnitX);
    Near(b, Vector3.UnitX);
    Check(capsule.GetWorldBounds().min == new Vector3(-3, -2, -2));
    var local = capsule.GetLocalBounds();
    Check(local.min == new Vector3(-1.5f, -0.5f, -0.5f));
});

Run("A zero-length capsule behaves as a sphere in overlaps and raycasts", scene =>
{
    var capsule = scene.Body(Vector3.Zero).AddComponent<CapsuleCollider>();
    capsule.Height = 0;
    capsule.Radius = 1;
    Check(capsule.GetWorldSegment() == (Vector3.Zero, Vector3.Zero));
    Check(Physics.OverlapSphere(new Vector3(1.5f, 0, 0), 0.5f, -1, out _));
    Check(Physics.OverlapCapsule(new Vector3(1.5f, 0, 0), new Vector3(1.5f, 0, 0), 0.5f, -1, out _));
    Check(Physics.Raycast(new Vector3(-3, 0, 0), Vector3.UnitX, 2, -1, out var hit));
    NearFloat(hit.Distance, 2);
    Near(hit.Normal, -Vector3.UnitX);
    Check(capsule.GetWorldBounds().min == -Vector3.One);
});

Run("Zero-size shapes and tiny or zero-length segments produce finite results", scene =>
{
    var closest = PhysicsHelper.ClosestPointOnSegment(Vector3.Zero, Vector3.Zero, Vector3.One);
    Check(closest == Vector3.Zero);
    closest = PhysicsHelper.ClosestPointOnSegment(Vector3.Zero, new Vector3(1e-6f, 0, 0), new Vector3(0.75e-6f, 1e-6f, 0));
    NearFloat(closest.X, 0.75e-6f, 1e-12f);
    var points = PhysicsHelper.ClosestPointsBetweenSegments(Vector3.Zero, Vector3.Zero, Vector3.One, Vector3.One);
    Check(points == (Vector3.Zero, Vector3.One));
    var sphere = scene.Sphere(Vector3.Zero, 0);
    Check(Physics.Raycast(-Vector3.UnitX, Vector3.UnitX, 1, -1, out var hit));
    Check(hit.Collider == sphere && PhysicsHelper.IsFinite(hit.Normal));
});

Run("Invalid query inputs return a clean miss; invalid shape settings are rejected", scene =>
{
    var sphere = scene.Sphere(Vector3.Zero);
    Check(!Physics.Raycast(Vector3.Zero, Vector3.Zero, 10, -1, out _));
    Check(!Physics.Raycast(Vector3.Zero, new Vector3(float.NaN), 10, -1, out _));
    Check(!Physics.Raycast(Vector3.Zero, Vector3.UnitX, -1, -1, out _));
    Check(!Physics.OverlapSphere(Vector3.Zero, -1, -1, out var result) && result == null);
    Check(Physics.OverlapSphereAll(new Vector3(float.PositiveInfinity), 1, -1).Length == 0);
    Check(!Physics.OverlapCapsule(Vector3.Zero, new Vector3(float.NaN), 1, -1, out _));
    Throws(() => sphere.Radius = -1);
    Throws(() => sphere.Center = new Vector3(float.NaN));
    var capsule = scene.Body(Vector3.Zero).AddComponent<CapsuleCollider>();
    Throws(() => capsule.LocalAxis = Vector3.Zero);
    Throws(() => capsule.Height = -1);
    Throws(() => scene.Body(Vector3.Zero).AddComponent<BoxCollider>().HalfExtents = new Vector3(-1));
});

Run("Sphere rays return surface exits from inside and world distances for nonunit directions", scene =>
{
    scene.Sphere(Vector3.Zero, 1);
    Check(Physics.Raycast(Vector3.Zero, new Vector3(5, 0, 0), 1, -1, out var hit));
    NearFloat(hit.Distance, 1);
    Near(hit.Normal, Vector3.UnitX);
    Check(!Physics.Raycast(Vector3.Zero, Vector3.UnitX, 0.99f, -1, out _));
    Check(Physics.Raycast(new Vector3(-2, 0, 0), new Vector3(1e-25f, 0, 0), 1, -1, out hit));
    NearFloat(hit.Distance, 1);
    Near(hit.Normal, -Vector3.UnitX);
});

Run("Raycasts starting inside boxes use the exit face normal", scene =>
{
    var box = scene.Body(Vector3.Zero).AddComponent<BoxCollider>();
    Check(Physics.Raycast(new Vector3(0.9f, 0, 0), new Vector3(1, 2, 0), 10, -1, out var hit));
    Near(hit.Normal, Vector3.UnitX);
    NearFloat(hit.Distance, 0.1f * MathF.Sqrt(5));
    box.Owner.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
    Check(Physics.Raycast(new Vector3(0, 0.9f, 0), new Vector3(-2, 1, 0), 10, -1, out hit));
    Near(hit.Normal, Vector3.UnitY);
});

Run("Capsule rays hit between old sample points and respect maximum distance", scene =>
{
    var capsule = scene.Body(Vector3.Zero).AddComponent<CapsuleCollider>();
    capsule.Height = 10;
    capsule.Radius = 0.05f;
    Check(Physics.Raycast(new Vector3(-2, 0.3f, 0), Vector3.UnitX, 2, -1, out var hit));
    NearFloat(hit.Distance, 1.95f);
    Near(hit.Normal, -Vector3.UnitX);
    Check(!Physics.Raycast(new Vector3(-2, 0.3f, 0), Vector3.UnitX, 1.94f, -1, out _));
});

Run("Capsule rays handle axial, inside, cap and tangent intersections", scene =>
{
    var capsule = scene.Body(Vector3.Zero).AddComponent<CapsuleCollider>();
    capsule.Height = 4;
    capsule.Radius = 0.5f;
    Check(Physics.Raycast(new Vector3(0, 6, 0), -Vector3.UnitY, 10, -1, out var hit));
    NearFloat(hit.Distance, 4);
    Near(hit.Normal, Vector3.UnitY);
    Check(Physics.Raycast(Vector3.Zero, Vector3.UnitY, 10, -1, out hit));
    NearFloat(hit.Distance, 2);
    Near(hit.Normal, Vector3.UnitY);
    Check(Physics.Raycast(new Vector3(-2, 0, 0.5f), Vector3.UnitX, 10, -1, out hit));
    NearFloat(hit.Distance, 2);
    Near(hit.Normal, Vector3.UnitZ);
    Check(Physics.Raycast(new Vector3(-2, 2, 0), Vector3.UnitX, 10, -1, out hit));
    NearFloat(hit.Distance, 2);
    Near(hit.Normal, Vector3.UnitY);
});

Run("Capsule-box tests detect thin obstacles between samples and corner distances", scene =>
{
    var box = scene.Body(new Vector3(0, 0.37f, 0)).AddComponent<BoxCollider>();
    box.HalfExtents = new Vector3(0.05f, 0.02f, 0.05f);
    Check(Physics.OverlapCapsule(new Vector3(0, -10, 0), new Vector3(0, 10, 0), 0.01f, -1, out var hit) && hit == box);
    Check(Physics.OverlapCapsule(new Vector3(0, -10, 0), new Vector3(0, 10, 0), 0, -1, out _));
    box.Owner.Transform.Position = Vector3.Zero;
    box.HalfExtents = Vector3.One;
    Check(!Physics.OverlapCapsule(new Vector3(2, 2, -3), new Vector3(2, 2, 3), 1.4f, -1, out _));
    Check(Physics.OverlapCapsule(new Vector3(2, 2, -3), new Vector3(2, 2, 3), 1.42f, -1, out _));
    Check(Physics.OverlapCapsule(new Vector3(1.5f, -3, 0), new Vector3(1.5f, 3, 0), 0.5f, -1, out _));
    Check(!Physics.OverlapCapsule(new Vector3(1.501f, -3, 0), new Vector3(1.501f, 3, 0), 0.5f, -1, out _));
});

Run("Direct capsule-box intersections and overlap queries use the same rotated geometry", scene =>
{
    var box = scene.Body(Vector3.Zero).AddComponent<BoxCollider>();
    box.HalfExtents = new Vector3(0.1f, 0.01f, 0.1f);
    box.Owner.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.3f);
    var capsule = scene.Body(new Vector3(0, 0.37f, 0)).AddComponent<CapsuleCollider>();
    capsule.Height = 10;
    capsule.Radius = 0.02f;
    Check(capsule.Intersects(box) && box.Intersects(capsule));
    var (a, b) = capsule.GetWorldSegment();
    Check(Physics.OverlapCapsule(a, b, capsule.WorldRadius, -1, out var hit,
        new PhysicsQueryFilter { IgnoreObject = capsule.Owner }) && hit == box);
});

Run("Segment-box minimization agrees with dense independent samples", scene =>
{
    var random = new System.Random(17);
    for (var sample = 0; sample < 150; sample++)
    {
        Vector3 RandomPoint() => new((float)random.NextDouble() * 6 - 3,
            (float)random.NextDouble() * 6 - 3, (float)random.NextDouble() * 6 - 3);
        var a = RandomPoint();
        var b = RandomPoint();
        var exact = PhysicsHelper.SegmentAabbDistanceSquared(a, b, Vector3.One);
        var sampled = double.PositiveInfinity;
        for (var i = 0; i <= 1000; i++)
        {
            var point = Vector3.Lerp(a, b, i / 1000f);
            sampled = Math.Min(sampled, Vector3.DistanceSquared(point, Vector3.Clamp(point, -Vector3.One, Vector3.One)));
        }
        Check(exact >= 0 && exact <= sampled + 1e-5 && sampled - exact < 0.002);
    }
});

Run("Collision enter/exit are delivered once and disabled objects stop colliding", scene =>
{
    var a = scene.Sphere(Vector3.Zero);
    var b = scene.Sphere(Vector3.Zero);
    var ownerA = (EventBody)a.Owner;
    var ownerB = (EventBody)b.Owner;
    Physics.Update();
    Physics.Update();
    Check(ownerA.Events.SequenceEqual(new[] { "enter" }) && ownerB.Events.SequenceEqual(new[] { "enter" }));
    ownerB.SetActive(false);
    Physics.Update();
    Physics.Update();
    Check(ownerA.Events.SequenceEqual(new[] { "enter", "exit" }) && ownerB.Events.SequenceEqual(new[] { "enter", "exit" }));
    ownerB.SetActive(true);
    Physics.Update();
    Check(ownerA.Events.Count == 3);
});

Run("Trigger stay repeats only after enter and stops on exit", scene =>
{
    var a = scene.Sphere(Vector3.Zero);
    var b = scene.Sphere(Vector3.Zero);
    b.IsTrigger = true;
    var ownerA = (EventBody)a.Owner;
    var ownerB = (EventBody)b.Owner;

    Physics.Update();
    Check(ownerA.Events.SequenceEqual(new[] { "trigger-enter" }) && ownerB.Events.SequenceEqual(ownerA.Events));
    Physics.Update();
    Physics.Update();
    Check(ownerA.Events.SequenceEqual(new[] { "trigger-enter", "trigger-stay", "trigger-stay" }) &&
        ownerB.Events.SequenceEqual(ownerA.Events));

    ownerB.Transform.Position = Vector3.UnitX * 10;
    Physics.Update();
    Physics.Update();
    Check(ownerA.Events.SequenceEqual(new[] { "trigger-enter", "trigger-stay", "trigger-stay", "trigger-exit" }) &&
        ownerB.Events.SequenceEqual(ownerA.Events));
});

Run("Changing trigger mode ends the old event type before starting the new type", scene =>
{
    var a = scene.Sphere(Vector3.Zero);
    var b = scene.Sphere(Vector3.Zero);
    Physics.Update();
    b.IsTrigger = true;
    Physics.Update();
    b.IsTrigger = false;
    Physics.Update();
    Check(((EventBody)a.Owner).Events.SequenceEqual(new[] { "enter", "exit", "trigger-enter", "trigger-exit", "enter" }));
});

Run("Destroying the other object inside enter skips dead callbacks and balances the survivor", scene =>
{
    var a = scene.Sphere(Vector3.Zero);
    var b = scene.Sphere(Vector3.Zero);
    var ownerA = (EventBody)a.Owner;
    var ownerB = (EventBody)b.Owner;
    ownerA.Enter = other => scene.World.Destroy(other);
    Physics.Update();
    Physics.Update();
    Check(ownerA.Events.SequenceEqual(new[] { "enter", "exit" }));
    Check(ownerB.IsDestroyed && ownerB.Events.Count == 0);
});

Run("New colliders created by callbacks participate on the next step", scene =>
{
    var a = (EventBody)scene.Sphere(Vector3.Zero).Owner;
    var b = (EventBody)scene.Sphere(Vector3.Zero).Owner;
    EventBody? added = null;
    a.Enter = _ => { if (added == null) added = (EventBody)scene.Sphere(Vector3.Zero).Owner; };
    Physics.Update();
    Check(added != null && added.Events.Count == 0 && a.Events.Count == 1 && b.Events.Count == 1);
    Physics.Update();
    Check(added!.Events.Count == 2 && a.Events.Count == 2 && b.Events.Count == 2);
});

Run("Unregistering in callbacks and recursive Update do not corrupt contact iteration", scene =>
{
    var a = scene.Sphere(Vector3.Zero);
    var b = scene.Sphere(Vector3.Zero);
    var ownerA = (EventBody)a.Owner;
    ownerA.Enter = _ => { Physics.Update(); Physics.Unregister(a); };
    Physics.Update();
    Check(ownerA.Events.SequenceEqual(new[] { "enter", "exit" }));
    Check(((EventBody)b.Owner).Events.Count == 0);
    ownerA.Enter = null;
    Physics.Register(a);
    Physics.Update();
    Check(ownerA.Events.Count == 3 && ((EventBody)b.Owner).Events.Count == 1);
});

Run("Clearing the world from enter/exit handlers is safe", scene =>
{
    var a = (EventBody)scene.Sphere(Vector3.Zero).Owner;
    scene.Sphere(Vector3.Zero);
    a.Enter = _ => scene.World.Clear();
    Physics.Update();
    Check(scene.World.GetAllObjects(true).Length == 0);
    var c = (EventBody)scene.Sphere(Vector3.Zero).Owner;
    var d = scene.Sphere(Vector3.Zero);
    Physics.Update();
    c.Exit = _ => scene.World.Clear();
    d.Owner.Transform.Position = new Vector3(10);
    Physics.Update();
    Check(scene.World.GetAllObjects(true).Length == 0);
});

Run("Layer masks and static-static suppression are preserved for contact events", scene =>
{
    var a = (EventBody)scene.Sphere(Vector3.Zero).Owner;
    var b = (EventBody)scene.Sphere(Vector3.Zero).Owner;
    a.CollidesWith = 0;
    Physics.Update();
    Check(a.Events.Count == 0 && b.Events.Count == 0);
    a.CollidesWith = -1;
    a.IsStatic = b.IsStatic = true;
    Physics.Update();
    Check(a.Events.Count == 0 && b.Events.Count == 0);
});

Run("Controller moves by displacement, ignores itself and triggers, and has no automatic gravity", scene =>
{
    var owner = scene.Body(Vector3.Zero);
    var controller = owner.AddComponent<CharacterController>();
    scene.Sphere(Vector3.UnitX).IsTrigger = true;
    var flags = controller.Move(new Vector3(2, 3, 4));
    Near(owner.Transform.Position, new Vector3(2, 3, 4));
    Near(controller.LastDisplacement, new Vector3(2, 3, 4));
    Check(flags == CollisionFlags.None && !controller.IsGrounded && owner.Collider == controller);
    controller.Move(Vector3.Zero);
    Near(owner.Transform.Position, new Vector3(2, 3, 4));
});

Run("Controller lands, stays grounded while sliding, and leaves the floor upwards", scene =>
{
    var floor = scene.Body(new Vector3(0, -0.5f, 0)).AddComponent<BoxCollider>();
    floor.HalfExtents = new Vector3(20, 0.5f, 20);
    var owner = scene.Body(new Vector3(0, 3, 0));
    var controller = owner.AddComponent<CharacterController>();
    var flags = controller.Move(new Vector3(0, -5, 0));
    Check((flags & CollisionFlags.Below) != 0 && controller.IsGrounded);
    NearFloat(owner.Transform.Position.Y, 0.99f, 0.001f);
    controller.Move(new Vector3(2, 0, 0));
    Check(controller.IsGrounded);
    NearFloat(owner.Transform.Position.X, 2, 0.001f);
    controller.Move(Vector3.Zero);
    Check(controller.IsGrounded && controller.CollisionFlags == CollisionFlags.None);
    controller.Move(Vector3.UnitY);
    Check(!controller.IsGrounded);
});

Run("Controller stops at thin walls, slides along them and reports the ceiling", scene =>
{
    var wall = scene.Body(new Vector3(2, 0, 0)).AddComponent<BoxCollider>();
    wall.HalfExtents = new Vector3(0.005f, 20, 20);
    var owner = scene.Body(Vector3.Zero);
    var controller = owner.AddComponent<CharacterController>();
    var flags = controller.Move(new Vector3(10, 0, 3));
    Check((flags & CollisionFlags.Sides) != 0);
    NearFloat(owner.Transform.Position.X, 1.505f, 0.001f);
    NearFloat(owner.Transform.Position.Z, 3, 0.001f);
    var ceiling = scene.Body(new Vector3(0, 3, 0)).AddComponent<BoxCollider>();
    ceiling.HalfExtents = new Vector3(20, 0.1f, 20);
    flags = controller.Move(new Vector3(0, 10, 0));
    Check((flags & CollisionFlags.Above) != 0 && !controller.IsGrounded);
    NearFloat(owner.Transform.Position.Y, 1.91f, 0.001f);
});

Run("Controller respects masks, inactive obstacles, scaled offset capsules and disabled lifecycle", scene =>
{
    var owner = scene.Body(Vector3.Zero);
    var controller = owner.AddComponent<CharacterController>();
    controller.Center = new Vector3(1, 0, 0);
    owner.Transform.Scale = new Vector3(2);
    var wall = scene.Body(new Vector3(5, 0, 0)).AddComponent<BoxCollider>();
    wall.Owner.Layer = 2;
    controller.CollisionMask = 1;
    controller.Move(Vector3.UnitX);
    NearFloat(owner.Transform.Position.X, 1);
    controller.CollisionMask = -1;
    var flags = controller.Move(Vector3.UnitX * 3);
    Check((flags & CollisionFlags.Sides) != 0);
    NearFloat(owner.Transform.Position.X, 1.01f, 0.001f);
    wall.Owner.SetActive(false);
    controller.Move(Vector3.UnitX);
    NearFloat(owner.Transform.Position.X, 2.01f, 0.001f);
    controller.IsEnabled = false;
    controller.Move(Vector3.UnitX);
    NearFloat(owner.Transform.Position.X, 2.01f, 0.001f);
    Check(!controller.IsGrounded && controller.LastDisplacement == Vector3.Zero);
});

Run("Controller rejects invalid movement and excessive work without changing position", scene =>
{
    var owner = scene.Body(Vector3.Zero);
    var controller = owner.AddComponent<CharacterController>();
    Throws(() => controller.Move(new Vector3(float.NaN, 0, 0)));
    Throws(() => controller.Move(new Vector3(1000000, 0, 0)));
    Throws(() => controller.SkinWidth = -1);
    Near(owner.Transform.Position, Vector3.Zero);
});

Run("Controller climbs small stairs but rejects tall stairs and stairs without headroom", scene =>
{
    var floor = scene.Body(new Vector3(0, -0.5f, 0)).AddComponent<BoxCollider>();
    floor.HalfExtents = new Vector3(20, 0.5f, 20);
    var stair = scene.Body(new Vector3(2, 0.1f, 0)).AddComponent<BoxCollider>();
    stair.HalfExtents = new Vector3(1, 0.1f, 2);
    var owner = scene.Body(new Vector3(0, 1, 0));
    var controller = owner.AddComponent<CharacterController>();
    for (var i = 0; i < 40; i++) controller.Move(new Vector3(0.05f, -0.01f, 0));
    Check(owner.Transform.Position.X > 1.9f && controller.IsGrounded);
    NearFloat(owner.Transform.Position.Y, 1.19f, 0.002f);
    owner.Transform.Position = new Vector3(0, 1, 0);
    stair.HalfExtents = new Vector3(1, 0.3f, 2);
    stair.Owner.Transform.Position = new Vector3(2, 0.3f, 0);
    controller.Move(new Vector3(2, -0.01f, 0));
    Check(owner.Transform.Position.X < 1 && owner.Transform.Position.Y < 1.01f);
    stair.HalfExtents = new Vector3(1, 0.1f, 2);
    stair.Owner.Transform.Position = new Vector3(2, 0.1f, 0);
    owner.Transform.Position = new Vector3(0, 1, 0);
    var ceiling = scene.Body(new Vector3(0, 2.1f, 0)).AddComponent<BoxCollider>();
    ceiling.HalfExtents = new Vector3(10, 0.05f, 10);
    controller.Move(new Vector3(2, -0.01f, 0));
    Check(owner.Transform.Position.X < 1);
});

Run("Controller follows walkable slopes and rejects steep slopes regardless of stair setting", scene =>
{
    var ramp = scene.Body(Vector3.Zero).AddComponent<BoxCollider>();
    ramp.HalfExtents = new Vector3(10, 0.5f, 4);
    ramp.Owner.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 6);
    var owner = scene.Body(new Vector3(-2, 5, 0));
    var controller = owner.AddComponent<CharacterController>();
    controller.StepOffset = 0;
    controller.Move(new Vector3(0, -10, 0));
    Check(controller.IsGrounded);
    var before = owner.Transform.Position;
    for (var i = 0; i < 40; i++) controller.Move(new Vector3(0.05f, -0.01f, 0));
    Check(owner.Transform.Position.X > before.X + 1.9f && controller.IsGrounded);
    NearFloat(owner.Transform.Position.Y - before.Y, 2 * MathF.Tan(MathF.PI / 6), 0.01f);
    controller.SlopeLimit = 20;
    controller.StepOffset = 0.3f;
    before = owner.Transform.Position;
    for (var i = 0; i < 20; i++) controller.Move(new Vector3(0.05f, -0.01f, 0));
    Check(owner.Transform.Position.X < before.X + 0.05f && !controller.IsGrounded);
});

Run("Player-sized capsule negotiates stairs up to StepOffset with small frame movements", scene =>
{
    var floor = scene.Body(new Vector3(0, -0.5f, 0)).AddComponent<BoxCollider>();
    floor.HalfExtents = new Vector3(20, 0.5f, 20);
    var stair = scene.Body(Vector3.Zero).AddComponent<BoxCollider>();
    var owner = scene.Body(new Vector3(0, 1, 0));
    var controller = owner.AddComponent<CharacterController>();
    controller.Radius = 0.3f;
    foreach (var height in new[] { 0.1f, 0.2f, 0.29f, 0.3f })
    {
        stair.Owner.Transform.Position = new Vector3(2, height / 2, 0);
        stair.HalfExtents = new Vector3(1, height / 2, 2);
        owner.Transform.Position = new Vector3(0, 1, 0);
        for (var i = 0; i < 50; i++) controller.Move(new Vector3(0.04f, -0.003f, 0));
        if (owner.Transform.Position.X < 1.9f)
            throw new Exception($"Stair {height}: {owner.Transform.Position}, grounded={controller.IsGrounded}");
        Check(controller.IsGrounded);
    }
});

Run("Stair climbing can be disabled and never lifts an airborne or jumping character", scene =>
{
    var floor = scene.Body(new Vector3(0, -0.5f, 0)).AddComponent<BoxCollider>();
    floor.HalfExtents = new Vector3(20, 0.5f, 20);
    var stair = scene.Body(new Vector3(2, 0.1f, 0)).AddComponent<BoxCollider>();
    stair.HalfExtents = new Vector3(1, 0.1f, 2);
    var owner = scene.Body(new Vector3(0, 1, 0));
    var controller = owner.AddComponent<CharacterController>();
    controller.Radius = 0.3f;
    controller.StepOffset = 0;
    controller.Move(new Vector3(2, -0.01f, 0));
    Check(owner.Transform.Position.X < 1 && owner.Transform.Position.Y < 1.01f);
    controller.StepOffset = 0.3f;
    owner.Transform.Position = new Vector3(0, 1.05f, 0);
    controller.Move(new Vector3(2, 0, 0));
    NearFloat(owner.Transform.Position.Y, 1.05f);
    Check(owner.Transform.Position.X < 1 && !controller.IsGrounded);
    owner.Transform.Position = new Vector3(0, 1, 0);
    controller.Move(new Vector3(2, 0.05f, 0));
    NearFloat(owner.Transform.Position.Y, 1.05f);
    Check(owner.Transform.Position.X < 1 && !controller.IsGrounded);
});

Run("Controller follows stairs down from support but does not snap across a large drop", scene =>
{
    var floor = scene.Body(new Vector3(0, -0.5f, 0)).AddComponent<BoxCollider>();
    floor.HalfExtents = new Vector3(20, 0.5f, 20);
    var stair = scene.Body(new Vector3(2, 0.1f, 0)).AddComponent<BoxCollider>();
    stair.HalfExtents = new Vector3(1, 0.1f, 2);
    var owner = scene.Body(new Vector3(2, 1.2f, 0));
    var controller = owner.AddComponent<CharacterController>();
    controller.Radius = 0.3f;
    controller.Move(new Vector3(0, -0.02f, 0));
    for (var i = 0; i < 50; i++) controller.Move(new Vector3(-0.04f, 0, 0));
    Check(controller.IsGrounded);
    NearFloat(owner.Transform.Position.Y, 0.99f, 0.002f);
    stair.HalfExtents = new Vector3(1, 1, 2);
    stair.Owner.Transform.Position = new Vector3(2, 1, 0);
    owner.Transform.Position = new Vector3(2, 3, 0);
    controller.Move(new Vector3(0, -0.02f, 0));
    controller.Move(new Vector3(-2, 0, 0));
    Check(!controller.IsGrounded && owner.Transform.Position.Y > 2.5f);
});

Run("GroundNormal describes the slope and descent keeps contact without applying gravity", scene =>
{
    var ramp = scene.Body(Vector3.Zero).AddComponent<BoxCollider>();
    ramp.HalfExtents = new Vector3(5, 0.5f, 5);
    ramp.Owner.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 6);
    var owner = scene.Body(new Vector3(0, 5, 0));
    var controller = owner.AddComponent<CharacterController>();
    controller.Move(new Vector3(0, -10, 0));
    Near(controller.GroundNormal, Vector3.Transform(Vector3.UnitY, ramp.Owner.Transform.Rotation));
    var before = owner.Transform.Position;
    for (var i = 0; i < 40; i++) controller.Move(new Vector3(0, 0, 0.05f));
    Check(controller.IsGrounded);
    NearFloat(owner.Transform.Position.Y - before.Y, -2 * MathF.Tan(MathF.PI / 6), 0.01f);
});

Run("Landing on a box edge provides support and allows climbing onto the top", scene =>
{
    var box = scene.Body(new Vector3(-1f, -.5f, 0f)).AddComponent<BoxCollider>();
    box.HalfExtents = new Vector3(1f, .5f, 2f);
    var body = scene.Body(new Vector3(.26f, 1.2f, 0f));
    var controller = body.AddComponent<CharacterController>();
    controller.Radius = .3f;
    controller.Move(new Vector3(0f, -.5f, 0f));
    Check(controller.IsGrounded);
    for (var i = 0; i < 10; i++) controller.Move(new Vector3(-.04f, -.003f, 0f));
    Check(controller.IsGrounded && body.Transform.Position.X < 0f && body.Transform.Position.Y > .98f);
    for (var i = 0; i < 20; i++) controller.Move(new Vector3(.04f, -.003f, 0f));
    Check(!controller.IsGrounded);
});

Run("Controller validates stair height and slope angles", scene =>
{
    var controller = scene.Body(Vector3.Zero).AddComponent<CharacterController>();
    Throws(() => controller.StepOffset = -0.1f);
    Throws(() => controller.StepOffset = float.PositiveInfinity);
    Throws(() => controller.SlopeLimit = -1);
    Throws(() => controller.SlopeLimit = 90);
    Throws(() => controller.SlopeLimit = float.NaN);
    controller.SlopeLimit = 0;
    controller.SlopeLimit = 89;
});

Run("Moving boxes push an idle controller and repeated updates remain stable", scene =>
{
    var controller = scene.Body(Vector3.Zero).AddComponent<CharacterController>();
    var box = scene.Body(new Vector3(-3, 0, 0)).AddComponent<BoxCollider>();
    box.HalfExtents = new Vector3(0.5f, 2, 2);
    Physics.Update();
    Near(controller.Owner.Transform.Position, Vector3.Zero);
    for (var i = 0; i < 10; i++)
    {
        box.Owner.Transform.Position = new Vector3(-0.8f + i * 0.1f, 0, 0);
        Physics.Update();
    }
    Check(controller.Owner.Transform.Position.X > 1f);
    NearFloat(controller.Owner.Transform.Position.Y, 0);
    var position = controller.Owner.Transform.Position;
    for (var i = 0; i < 20; i++) Physics.Update();
    Near(controller.Owner.Transform.Position, position);
});

Run("Blocked movement bounds unrelated obstacles once per move", scene =>
{
    var far = scene.Body(new Vector3(100, 0, 100)).AddComponent<BoundsCountingBox>();
    var floor = scene.Body(new Vector3(0, -1.5f, 0)).AddComponent<BoxCollider>();
    floor.HalfExtents = new Vector3(10, .5f, 10);
    var wall = scene.Body(new Vector3(1f, 0, 0)).AddComponent<BoxCollider>();
    wall.HalfExtents = new Vector3(.5f, 2, 2);
    var controller = scene.Body(Vector3.Zero).AddComponent<CharacterController>();

    controller.Move(new Vector3(.03f, -.003f, .01f));
    Check(far.BoundsQueries == 1);
    Check(controller.IsGrounded && controller.Owner.Transform.Position.X < .011f);
    far.Owner.Transform.Position = new Vector3(0, 0, 1.6f);
    controller.Move(new Vector3(0, -.003f, 1f));
    Check(controller.Owner.Transform.Position.Z < .62f);
});

Run("A controller wedged between opposing boxes escapes without oscillating", scene =>
{
    var controller = scene.Body(Vector3.Zero).AddComponent<CharacterController>();
    var floor = scene.Body(new Vector3(0, -1.5f, 0)).AddComponent<BoxCollider>();
    floor.HalfExtents = new Vector3(10, .5f, 10);
    var left = scene.Body(new Vector3(-.9f, 0, 0)).AddComponent<BoxCollider>();
    var right = scene.Body(new Vector3(.9f, 0, 0)).AddComponent<BoxCollider>();
    left.HalfExtents = right.HalfExtents = new Vector3(.5f, 2, .8f);

    Physics.Update();
    var (a, b) = controller.GetWorldSegment();
    var radius = controller.WorldRadius - .011f;
    Check(!PhysicsHelper.CapsuleIntersectsCollider(a, b, radius, left));
    Check(!PhysicsHelper.CapsuleIntersectsCollider(a, b, radius, right));
    Check(!PhysicsHelper.CapsuleIntersectsCollider(a, b, radius, floor));
    var position = controller.Owner.Transform.Position;
    for (var i = 0; i < 30; i++) Physics.Update();
    Near(controller.Owner.Transform.Position, position);
});

Run("A fully enclosed controller stays stable instead of tunneling through its enclosure", scene =>
{
    var controller = scene.Body(Vector3.Zero).AddComponent<CharacterController>();
    var left = scene.Body(new Vector3(-.9f, 0, 0)).AddComponent<BoxCollider>();
    var right = scene.Body(new Vector3(.9f, 0, 0)).AddComponent<BoxCollider>();
    left.HalfExtents = right.HalfExtents = new Vector3(.5f, 2, .8f);
    var front = scene.Body(new Vector3(0, 0, -1.4f)).AddComponent<BoxCollider>();
    var back = scene.Body(new Vector3(0, 0, 1.4f)).AddComponent<BoxCollider>();
    front.HalfExtents = back.HalfExtents = new Vector3(3, 4, .5f);
    var floor = scene.Body(new Vector3(0, -1.5f, 0)).AddComponent<BoxCollider>();
    floor.HalfExtents = new Vector3(10, .5f, 10);
    var ceiling = scene.Body(new Vector3(0, 2.1f, 0)).AddComponent<BoxCollider>();
    ceiling.HalfExtents = new Vector3(10, .1f, 10);
    var outerLeft = scene.Body(new Vector3(-2.5f, 0, 0)).AddComponent<BoxCollider>();
    var outerRight = scene.Body(new Vector3(2.5f, 0, 0)).AddComponent<BoxCollider>();
    outerLeft.HalfExtents = outerRight.HalfExtents = new Vector3(.25f, 4, 3);

    for (var i = 0; i < 30; i++)
    {
        controller.Move(new Vector3(0, -5f, 0));
        Physics.Update();
        Near(controller.Owner.Transform.Position, Vector3.Zero);
    }
});

Run("Idle recovery supports rotated boxes, spheres, capsules and deep overlap", scene =>
{
    var controller = scene.Body(Vector3.Zero).AddComponent<CharacterController>();
    var box = scene.Body(Vector3.Zero).AddComponent<BoxCollider>();
    box.HalfExtents = new Vector3(1, 3, 2);
    box.Owner.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, .7f);
    Physics.Update();
    var (a, b) = controller.GetWorldSegment();
    Check(!PhysicsHelper.CapsuleIntersectsCollider(a, b, controller.WorldRadius - .011f, box));
    box.Owner.SetActive(false);
    controller.Owner.Transform.Position = Vector3.Zero;
    var sphere = scene.Sphere(new Vector3(.4f, 0, 0));
    Physics.Update();
    Check(controller.Owner.Transform.Position.X < -.5f);
    sphere.Owner.SetActive(false);
    controller.Owner.Transform.Position = Vector3.Zero;
    var capsule = scene.Body(new Vector3(.4f, 0, 0)).AddComponent<CapsuleCollider>();
    Physics.Update();
    Check(controller.Owner.Transform.Position.X < -.5f);
});

Run("Idle recovery respects filters, disabled owners and controller state", scene =>
{
    var controller = scene.Body(Vector3.Zero).AddComponent<CharacterController>();
    var own = controller.Owner.AddComponent<BoxCollider>();
    var box = scene.Body(new Vector3(.4f, 0, 0)).AddComponent<BoxCollider>();
    box.IsTrigger = true;
    Physics.Update(); Near(controller.Owner.Transform.Position, Vector3.Zero);
    box.IsTrigger = false; box.IsEnabled = false;
    Physics.Update(); Near(controller.Owner.Transform.Position, Vector3.Zero);
    box.IsEnabled = true; box.Owner.SetActive(false);
    Physics.Update(); Near(controller.Owner.Transform.Position, Vector3.Zero);
    box.Owner.SetActive(true); box.Owner.Layer = 2; controller.CollisionMask = 1;
    Physics.Update(); Near(controller.Owner.Transform.Position, Vector3.Zero);
    controller.CollisionMask = -1; box.Owner.CollidesWith = 0;
    Physics.Update(); Near(controller.Owner.Transform.Position, Vector3.Zero);
    box.Owner.CollidesWith = -1; controller.IsEnabled = false;
    Physics.Update(); Near(controller.Owner.Transform.Position, Vector3.Zero);
    controller.IsEnabled = true; controller.Owner.SetActive(false);
    Physics.Update(); Near(controller.Owner.Transform.Position, Vector3.Zero);
    controller.Owner.SetActive(true); Physics.Update();
    Check(controller.Owner.Transform.Position.X < 0);
});

Run("Idle recovery preserves floor support and does not run in editor", scene =>
{
    var floor = scene.Body(new Vector3(0, -1.5f, 0)).AddComponent<BoxCollider>();
    floor.HalfExtents = new Vector3(10, .5f, 10);
    var controller = scene.Body(Vector3.Zero).AddComponent<CharacterController>();
    controller.Move(new Vector3(0, -.1f, 0));
    Check(controller.IsGrounded);
    var box = scene.Body(new Vector3(-.7f, 0, 0)).AddComponent<BoxCollider>();
    box.HalfExtents = new Vector3(.5f, 2, 2);
    var before = controller.Owner.Transform.Position;
    var property = typeof(Application).GetProperty(nameof(Application.IsEditor))!;
    var editor = Application.IsEditor;
    try
    {
        property.SetValue(null, true);
        Physics.Update();
        Near(controller.Owner.Transform.Position, before);
    }
    finally { property.SetValue(null, editor); }
    Physics.Update();
    Check(controller.Owner.Transform.Position.X > before.X && controller.IsGrounded);
    NearFloat(controller.Owner.Transform.Position.Y, before.Y);
});

Console.WriteLine("All physics checks passed.");

static BrushData ConvexRamp()
{
    Vector2[] outline=[new(0,-1),new(4,-1),new(4,2),new(0,0)];
    var vertices=outline.Select(p=>new Vector3(p,-2)).Concat(outline.Select(p=>new Vector3(p,2)))
        .Select(p=>new BrushVertexData {Id=Guid.NewGuid(),Position=p}).ToArray();
    int[][] loops=[[3,2,1,0],[4,5,6,7],[0,1,5,4],[1,2,6,5],[2,3,7,6],[3,0,4,7]];
    return new BrushData {Vertices=vertices,Faces=loops.Select(loop=>new BrushPolygonData
        {Id=Guid.NewGuid(),VertexIds=loop.Select(i=>vertices[i].Id).ToArray()}).ToArray()};
}
static void Run(string name, Action<Scene> test)
{
    using var scene = new Scene();
    test(scene);
    Console.WriteLine($"PASS: {name}");
}
static void Check(bool condition) { if (!condition) throw new Exception("Physics check failed"); }
static void NearFloat(float actual, float expected, float tolerance = 0.0002f) =>
    Check(float.IsFinite(actual) && MathF.Abs(actual - expected) <= tolerance);
static void Near(Vector3 actual, Vector3 expected) => Check(PhysicsHelper.IsFinite(actual) && Vector3.Distance(actual, expected) < 0.0002f);
static void Throws(Action action)
{
    try { action(); }
    catch (ArgumentOutOfRangeException) { return; }
    throw new Exception("Expected invalid shape settings to be rejected");
}

public sealed class Scene : IDisposable
{
    public World World { get; } = new();
    public EventBody Body(Vector3 position)
    {
        var body = World.Spawn<EventBody>();
        body.Transform.Position = position;
        return body;
    }
    public SphereCollider Sphere(Vector3 position, float radius = 0.5f)
    {
        var collider = Body(position).AddComponent<SphereCollider>();
        collider.Radius = radius;
        return collider;
    }
    public void Dispose() { World.Clear(); Physics.Update(); }
}

public sealed class BoundsCountingBox : BoxCollider
{
    public int BoundsQueries { get; private set; }

    public override (Vector3 min, Vector3 max) CalculateWorldBounds()
    {
        BoundsQueries++;
        return base.CalculateWorldBounds();
    }
}

public sealed class EventBody : Body
{
    public List<string> Events { get; } = [];
    public Action<Body>? Enter, Exit;
    public override void OnCollisionEnter(Body other) { Events.Add("enter"); Enter?.Invoke(other); }
    public override void OnCollisionExit(Body other) { Events.Add("exit"); Exit?.Invoke(other); }
    public override void OnTriggerEnter(Body other) { Events.Add("trigger-enter"); Enter?.Invoke(other); }
    public override void OnTriggerStay(Body other) => Events.Add("trigger-stay");
    public override void OnTriggerExit(Body other) { Events.Add("trigger-exit"); Exit?.Invoke(other); }
}

