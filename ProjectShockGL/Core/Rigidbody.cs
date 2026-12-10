using System.Numerics;
using ProjectShockGL.Tools;

namespace ProjectShockGL.Core;

public sealed class Rigidbody : Component
{
    private float _mass = 1f;
    private float _angularDamping;

    public float AngularDamping
    {
        get => _angularDamping;
        set
        {
            if (!float.IsFinite(value) || value < 0f)
                throw new ArgumentOutOfRangeException(nameof(value), "Angular damping must be finite and nonnegative.");
            _angularDamping = value;
        }
    }
    private RigidbodyConstraints _constraints;

    public RigidbodyConstraints Constraints
    {
        get => _constraints;
        set
        {
            if ((value & ~RigidbodyConstraints.FreezeAll) != 0)
                throw new ArgumentOutOfRangeException(nameof(value));
            _constraints = value;
            _linearVelocity = ConstrainLinear(_linearVelocity);
            _angularVelocity = ConstrainAngular(_angularVelocity);
        }
    }

    internal Vector3 ConstrainLinear(Vector3 velocity) => new(
        (_constraints & RigidbodyConstraints.FreezePositionX) != 0 ? 0f : velocity.X,
        (_constraints & RigidbodyConstraints.FreezePositionY) != 0 ? 0f : velocity.Y,
        (_constraints & RigidbodyConstraints.FreezePositionZ) != 0 ? 0f : velocity.Z);

    internal Vector3 ConstrainAngular(Vector3 velocity) => new(
        (_constraints & RigidbodyConstraints.FreezeRotationX) != 0 ? 0f : velocity.X,
        (_constraints & RigidbodyConstraints.FreezeRotationY) != 0 ? 0f : velocity.Y,
        (_constraints & RigidbodyConstraints.FreezeRotationZ) != 0 ? 0f : velocity.Z);
    
    private Vector3 _linearVelocity;
    private Vector3 _angularVelocity;

    public override bool IsEnabled
    {
        get => base.IsEnabled;
        set
        {
            if (value && Owner?.AttachmentTarget != null)
            {
                throw new InvalidOperationException("Detach the object before enabling Rigidbody.");
            }
            base.IsEnabled = value;
        }
    }

    public override void Create()
    {
        base.Create();
        if (IsEnabled && Owner.AttachmentTarget != null)
        {
            throw new InvalidOperationException("Cannot add an enabled Rigidbody to an attached object.");
        }
    }
    public float Mass
    {
        get => _mass;
        set
        {
            if (value <= 0f || !float.IsFinite(value) || !float.IsFinite(1f / value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Mass must be finite and positive with a finite inverse.");
            }

            _mass = value;
        }
    }

    public Vector3 LinearVelocity
    {
        get => _linearVelocity;
        set
        {
            if (!PhysicsHelper.IsFinite(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Velocity must be finite.");
            }

            _linearVelocity = ConstrainLinear(value);
        }
    }
    
    public Vector3 AngularVelocity
    {
        get => _angularVelocity;
        set
        {
            if (!PhysicsHelper.IsFinite(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Angular velocity must be finite.");
            }

            _angularVelocity = ConstrainAngular(value);
        }
    }

    internal void SetSimulationVelocity(Vector3 linear, Vector3 angular)
    {
        // A rotating offset collider can need center-of-mass motion even with a fixed owner origin.
        _linearVelocity = linear;
        _angularVelocity = angular;
    }

    public void AddImpulse(Vector3 impulse)
    {
        LinearVelocity += impulse / Mass;
    }

    /// <summary>Applies an impulse at a world-space point.</summary>
    public void AddImpulse(Vector3 impulse, Vector3 worldPoint)
    {
        if (!PhysicsHelper.IsFinite(impulse))
        {
            throw new ArgumentOutOfRangeException(nameof(impulse));
        }

        if (!PhysicsHelper.IsFinite(worldPoint))
        {
            throw new ArgumentOutOfRangeException(nameof(worldPoint));
        }

        var velocity = BepuSimulation.CalculatePointImpulse(this, impulse, worldPoint);
        if (!PhysicsHelper.IsFinite(velocity.Linear) || !PhysicsHelper.IsFinite(velocity.Angular))
        {
            throw new ArgumentOutOfRangeException(nameof(impulse), "The impulse must produce finite velocities.");
        }

        _linearVelocity = ConstrainLinear(velocity.Linear);
        _angularVelocity = ConstrainAngular(velocity.Angular);
    }
}
