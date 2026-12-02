using System.Numerics;
using ProjectOxygenGL.Core;
using ProjectShockGL;
using ProjectShockGL.Core;
using Object = ProjectShockGL.Core.Object;

namespace ProjectOxygenGL.Placeables;

[OutputEvent("OnPreActivated")]
[OutputEvent("OnActivated")]
[OutputEvent("OnDeactivated")]
public class Lever : Button
{
    [Editable] [ObjectName] public string Handle { get; set; } = "";

    [Editable] public Vector3 Axis { get; set; } = Vector3.UnitX;
    [Editable] public Vector3 Offset { get; set; }

    [Editable] public float ActivatedAngle { get; set; } = 90f;
    [Editable] public float DeactivatedAngle { get; set; }
    [Editable] public float AngleTolerance { get; set; } = 0.1f;
    [Editable] public float Speed { get; set; } = 5f;
    [Editable] public bool ActivatedOnStart { get; set; }
    
    private Object? _handle;
    
    private Quaternion _rotation = Quaternion.Identity;
    private Quaternion _targetRotation = Quaternion.Identity;

    public bool IsActivated { get; private set; }
    public bool IsRotating { get; private set; }
    
    public override void Start()
    {
        base.Start();

        IsActivated = ActivatedOnStart;
        IsRotating = false;
        
        _rotation = _targetRotation = GetRotation(IsActivated);
        _handle = string.IsNullOrWhiteSpace(Handle) ? null : World.Find(Handle);

        if (_handle == null)
        {
            Log.PrintWarning($"Lever '{Name}': handle '{Handle}' was not found.");
            return;
        }

        try
        {
            _handle.AttachTo(this);
        }
        catch (InvalidOperationException error)
        {
            Log.PrintWarning($"Lever '{Name}': cannot attach handle '{Handle}': {error.Message}");
            
            _handle = null;
            return;
        }

        _handle.Transform.Position = Transform.Position + Vector3.Transform(Offset, Transform.Rotation);
        
        ApplyRotation();
    }

    public override void Update(float deltaSeconds)
    {
        base.Update(deltaSeconds);

        if (IsDestroyed || !IsActive || !IsRotating)
        {
            return;
        }

        var amount = Math.Clamp(Speed * deltaSeconds, 0f, 1f);
        
        if (!float.IsFinite(amount) || amount <= 0f)
        {
            return;
        }

        _rotation = Quaternion.Lerp(_rotation, _targetRotation, amount);

        var difference = Quaternion.Normalize(Quaternion.Inverse(_rotation) * _targetRotation);
        
        var angle = 2f * MathF.Atan2(new Vector3(difference.X, difference.Y, difference.Z).Length(),
            MathF.Abs(difference.W)) * (180f / MathF.PI);

        if (angle <= MathF.Max(0f, AngleTolerance))
        {
            _rotation = _targetRotation;
            IsRotating = false;
        }

        ApplyRotation();

        if (!IsRotating && IsActivated)
        {
            InvokeEvent("OnActivated");
        }
    }

    protected override void OnClick(Character character)
    {
        if (!IsInteractable || IsDestroyed)
        {
            return;
        }
        
        InvokeEvent("OnClick");
        
        if (IsDestroyed || !IsActive)
        {
            return;
        }

        SetActivated(!IsActivated);

        if (!IsDestroyed && IsActivated && OnlyOnce)
        {
            IsInteractable = false;
        }
    }

    public void SetActivated(bool activated)
    {
        if (IsDestroyed || IsActivated == activated)
        {
            return;
        }

        var rotation = GetRotation(activated);
        
        IsActivated = activated;
        IsRotating = true;
        
        _targetRotation = rotation;

        InvokeEvent(activated ? "OnPreActivated" : "OnDeactivated");
    }

    private Quaternion GetRotation(bool activated)
    {
        var angle = activated ? ActivatedAngle : DeactivatedAngle;
        var length = Axis.LengthSquared();

        if (!float.IsFinite(length) || length <= 1e-12f || !float.IsFinite(angle))
        {
            Log.PrintWarning($"Lever '{Name}': axis must be finite and nonzero, and angle must be finite.");
            
            return Quaternion.Identity;
        }

        return Quaternion.CreateFromAxisAngle(Vector3.Normalize(Axis), angle * (MathF.PI / 180f));
    }

    private void ApplyRotation()
    {
        if (_handle is { IsDestroyed: false } && _handle.AttachmentTarget == this)
        {
            _handle.Transform.Rotation = Quaternion.Normalize(Transform.Rotation * _rotation);
        }
    }
}
