using System.Numerics;
using ProjectShockGL.Core;

namespace ProjectShockGL.Tools;

public static partial class PhysicsHelper
{
    private static DVector ConvexCross(DVector a, DVector b) => new(a.Y*b.Z-a.Z*b.Y, a.Z*b.X-a.X*b.Z, a.X*b.Y-a.Y*b.X);
    private static double PlaneDistance(ConvexCollider.FacePlane plane, Vector3 point) =>
        DVector.Dot(new DVector(plane.Normal), new DVector(point) - new DVector(plane.Point));

    private static bool RayConvex(Vector3 origin, Vector3 direction, float maxDistance, ConvexCollider convex,
        out float distance, out Vector3 normal)
    {
        double enter = 0, exit = maxDistance;
        var enterNormal = Vector3.Zero; var exitNormal = Vector3.Zero;
        var inside = true;
        foreach (var plane in convex.WorldGeometry.Planes)
        {
            var d = PlaneDistance(plane, origin);
            inside &= d < 0;
            if (d == 0) enterNormal = plane.Normal;
            var denominator = DVector.Dot(new DVector(plane.Normal), new DVector(direction));
            if (Math.Abs(denominator) < 1e-15)
            {
                if (d > 0) { distance = 0; normal = default; return false; }
                continue;
            }
            var t = -d / denominator;
            if (denominator < 0 && t >= enter) { enter = t; enterNormal = plane.Normal; }
            if (denominator > 0 && t <= exit) { exit = t; exitNormal = plane.Normal; }
            if (enter > exit) { distance = 0; normal = default; return false; }
        }
        var hit = inside ? exit : enter;
        normal = inside ? exitNormal : enterNormal;
        distance = (float)hit;
        return hit >= 0 && hit <= maxDistance && double.IsFinite(hit) && float.IsFinite(distance) && normal != Vector3.Zero;
    }

    private static bool SegmentInsideHull(Vector3 a, Vector3 b, ConvexCollider.HullGeometry hull)
    {
        double enter = 0, exit = 1;
        foreach (var plane in hull.Planes)
        {
            var da = PlaneDistance(plane, a); var db = PlaneDistance(plane, b);
            if (da > 0 && db > 0) return false;
            if (da <= 0 && db <= 0) continue;
            var t = da / (da - db);
            if (da > 0) enter = Math.Max(enter, t); else exit = Math.Min(exit, t);
            if (enter > exit) return false;
        }
        return true;
    }

    private static DVector ClosestTriangle(DVector p, DVector a, DVector b, DVector c)
    {
        var ab = b-a; var ac = c-a; var ap = p-a;
        var d1 = DVector.Dot(ab, ap); var d2 = DVector.Dot(ac, ap);
        if (d1 <= 0 && d2 <= 0) return a;
        var bp = p-b; var d3 = DVector.Dot(ab,bp); var d4 = DVector.Dot(ac,bp);
        if (d3 >= 0 && d4 <= d3) return b;
        var vc = d1*d4-d3*d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0) return a+ab*(d1/(d1-d3));
        var cp = p-c; var d5 = DVector.Dot(ab,cp); var d6 = DVector.Dot(ac,cp);
        if (d6 >= 0 && d5 <= d6) return c;
        var vb = d5*d2-d1*d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0) return a+ac*(d2/(d2-d6));
        var va = d3*d6-d5*d4;
        if (va <= 0 && d4-d3 >= 0 && d5-d6 >= 0) return b+(c-b)*((d4-d3)/((d4-d3)+(d5-d6)));
        var denominator = 1d/(va+vb+vc);
        return a+ab*(vb*denominator)+ac*(vc*denominator);
    }

    private static (DVector A, DVector B) ClosestConvexSegments(DVector a, DVector b, DVector c, DVector d)
    {
        var u=b-a; var v=d-c; var r=a-c;
        var aa=u.LengthSquared; var ee=v.LengthSquared;
        double s=0,t=0;
        if (aa == 0 && ee == 0) return (a,c);
        if (aa == 0) t=Math.Clamp(DVector.Dot(v,r)/ee,0,1);
        else
        {
            var cc=DVector.Dot(u,r);
            if (ee == 0) s=Math.Clamp(-cc/aa,0,1);
            else
            {
                var bb=DVector.Dot(u,v); var ff=DVector.Dot(v,r); var denominator=aa*ee-bb*bb;
                if (denominator > 1e-15*aa*ee) s=Math.Clamp((bb*ff-cc*ee)/denominator,0,1);
                t=(bb*s+ff)/ee;
                if (t < 0) { t=0; s=Math.Clamp(-cc/aa,0,1); }
                else if (t > 1) { t=1; s=Math.Clamp((bb-cc)/aa,0,1); }
            }
        }
        return (a+u*s,c+v*t);
    }

    private static double SegmentHullDistance(Vector3 a, Vector3 b, ConvexCollider convex, out Vector3 separation, out Vector3 surface)
    {
        var hull=convex.WorldGeometry;
        separation=Vector3.Zero; surface=Vector3.Zero;
        if (SegmentInsideHull(a,b,hull)) return 0;
        var start=new DVector(a); var end=new DVector(b);
        var best=double.PositiveInfinity; var bestDelta=new DVector(); var bestPoint=new DVector();
        void Consider(DVector p, DVector q)
        {
            var delta=p-q; var distance=delta.LengthSquared;
            if (distance < best) { best=distance; bestDelta=delta; bestPoint=q; }
        }
        foreach (var face in hull.Faces)
        {
            var p=new DVector(hull.Vertices[face[0]]);
            for (var i=1;i<face.Length-1;i++)
            {
                var q=new DVector(hull.Vertices[face[i]]); var r=new DVector(hull.Vertices[face[i+1]]);
                if (ConvexCross(q-p,r-p).LengthSquared == 0) continue;
                Consider(start,ClosestTriangle(start,p,q,r)); Consider(end,ClosestTriangle(end,p,q,r));
                var pq=ClosestConvexSegments(start,end,p,q); Consider(pq.A,pq.B);
                var qr=ClosestConvexSegments(start,end,q,r); Consider(qr.A,qr.B);
                var rp=ClosestConvexSegments(start,end,r,p); Consider(rp.A,rp.B);
            }
        }
        separation=bestDelta.ToVector(); surface=bestPoint.ToVector();
        return best;
    }

    private static bool CapsuleConvex(Vector3 a, Vector3 b, float radius, ConvexCollider convex)
    {
        foreach (var plane in convex.WorldGeometry.Planes)
            if (Math.Min(PlaneDistance(plane,a),PlaneDistance(plane,b)) > radius) return false;
        return SegmentHullDistance(a,b,convex,out _,out _) <= (double)radius*radius;
    }

    private static Vector3 ConvexContactNormal(Vector3 a, Vector3 b, ConvexCollider convex)
    {
        SegmentHullDistance(a,b,convex,out var separation,out _);
        if (TryNormalize(separation,out var normal)) return normal;
        var best=double.NegativeInfinity;
        foreach (var plane in convex.WorldGeometry.Planes)
        {
            var depth=Math.Min(PlaneDistance(plane,a),PlaneDistance(plane,b));
            if (depth > best) { best=depth; normal=plane.Normal; }
        }
        return normal;
    }

    private static bool ConvexSeparated(Vector3 axis, Vector3[] a, Vector3[] b)
    {
        if (!TryNormalize(axis,out axis)) return false;
        var origin=new DVector(a[0]); var direction=new DVector(axis);
        double minA=double.PositiveInfinity,maxA=double.NegativeInfinity,minB=double.PositiveInfinity,maxB=double.NegativeInfinity;
        foreach (var point in a) { var t=DVector.Dot(new DVector(point)-origin,direction); minA=Math.Min(minA,t); maxA=Math.Max(maxA,t); }
        foreach (var point in b) { var t=DVector.Dot(new DVector(point)-origin,direction); minB=Math.Min(minB,t); maxB=Math.Max(maxB,t); }
        var tolerance=1e-6*Math.Max(maxA-minA,maxB-minB);
        return minA > maxB+tolerance || minB > maxA+tolerance;
    }

    internal static bool ConvexIntersectsBox(ConvexCollider convex, BoxCollider box)
    {
        var hull=convex.WorldGeometry; var corners=box.GetCorners();
        var axes=new[] { Vector3.Transform(Vector3.UnitX,box.Owner.Transform.Rotation),
            Vector3.Transform(Vector3.UnitY,box.Owner.Transform.Rotation),Vector3.Transform(Vector3.UnitZ,box.Owner.Transform.Rotation) };
        foreach (var plane in hull.Planes) if (ConvexSeparated(plane.Normal,hull.Vertices,corners)) return false;
        foreach (var axis in axes) if (ConvexSeparated(axis,hull.Vertices,corners)) return false;
        foreach (var edge in hull.Edges)
            foreach (var axis in axes)
                if (ConvexSeparated(Vector3.Cross(hull.Vertices[edge.B]-hull.Vertices[edge.A],axis),hull.Vertices,corners)) return false;
        return true;
    }

    internal static bool ConvexIntersectsConvex(ConvexCollider a, ConvexCollider b)
    {
        var first=a.WorldGeometry; var second=b.WorldGeometry;
        foreach (var plane in first.Planes.Concat(second.Planes))
            if (ConvexSeparated(plane.Normal,first.Vertices,second.Vertices)) return false;
        foreach (var x in first.Edges)
            foreach (var y in second.Edges)
                if (ConvexSeparated(Vector3.Cross(first.Vertices[x.B]-first.Vertices[x.A],second.Vertices[y.B]-second.Vertices[y.A]),
                    first.Vertices,second.Vertices)) return false;
        return true;
    }

    internal static bool TryGetConvexStairSupport(Vector3 a, Vector3 b, float radius, ConvexCollider convex, float maxRise, out Vector3 normal)
    {
        SegmentHullDistance(a,b,convex,out _,out var surface);
        var bounds=convex.GetWorldBounds();
        // Move infinitesimally inward from an edge to sample its supporting face rather than empty space.
        var center=(bounds.min+bounds.max)*.5f;
        var origin=new Vector3(surface.X+(center.X-surface.X)*.00001f,bounds.max.Y+MathF.Max(radius,.01f),
            surface.Z+(center.Z-surface.Z)*.00001f);
        normal=default;
        if (!RayIntersectsCollider(origin,-Vector3.UnitY,float.PositiveInfinity,convex,out var distance,out var candidate)) return false;
        var height=origin.Y-distance; var bottom=MathF.Min(a.Y,b.Y)-radius;
        if (height < bottom-radius*.001f || height-bottom > maxRise+radius*.001f) return false;
        normal=candidate; return true;
    }
}