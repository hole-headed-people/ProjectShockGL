using System.Numerics;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using ProjectShockGL;
using ProjectShockGL.Core;
using ProjectShockGL.Tools;
using Object = ProjectShockGL.Core.Object;

namespace ProjectShockGLEditor;

internal sealed class BrushConversionAction : IUndoableAction
{
    private readonly EditorObjectReference _reference;
    private readonly Placeable _before;
    private readonly Placeable _after;

    internal BrushConversionAction(BrushBox source)
    {
        if (source.IsDestroyed)
        {
            throw new InvalidOperationException("Cannot convert a destroyed BrushBox.");
        }

        if (!Application.IsEditor)
        {
            throw new InvalidOperationException("Brush conversion is available only in the editor.");
        }

        _reference = EditorObjectReference.Get(source);
        _before = EditorLevelManager.CaptureLevel([source]).Placeables.Single();
        
        var box = _before.Brush!;
        var shape = BrushData.CreateBox(box.Size);
        var data = shape with
        {
            Movable = box.Movable, SimulatePhysics = box.SimulatePhysics,
            Texture = box.Texture, TextureFormat = box.TextureFormat,
            TextureScale = new Vector2(box.TextureScale), Color = box.Color, Lit = box.Lit,
            SurfaceMode = box.SurfaceMode, AlphaCutoff = box.AlphaCutoff,
            Faces = shape.Faces.Select((face, index) => face with
            {
                Settings = box.Faces.TryGetValue((BrushFace)index, out var settings) ? settings with { } : new()
            }).ToArray()
        };
        
        data.Validate();
        
        var serializer = JsonSerializer.Create(JsonHelper.GetSettings());
        var json = JObject.FromObject(_before, serializer);
        
        json[nameof(Placeable.Type)] = (int)PlaceableType.Brush;
        json[nameof(Placeable.Path)] = "Brush";
        json[nameof(Placeable.Brush)] = JValue.CreateNull();
        json[nameof(Placeable.ConvexBrush)] = JToken.FromObject(data, serializer);
        
        _after = json.ToObject<Placeable>(serializer)!;
    }

    public void Undo()
    {
        Replace(_before);
    }

    public void Redo()
    {
        Replace(_after);
    }

    private void Replace(Placeable placement)
    {
        var world = ProjectShockGL.Core.Game.Instance.World;
        var current = _reference.Current;
        
        var index = Array.IndexOf(world.GetAllObjects(true), current);

        if (current.IsDestroyed || index < 0)
        {
            throw new InvalidOperationException("The brush is no longer in the scene.");
        }

        // Prepare the replacement before deleting the original: missing assets leave the scene intact.
        var replacement = EditorLevelManager.CreatePlacement(placement);
        
        try
        {
            replacement.Transform.Rotation = placement.Rotation;
            world.Destroy(current);

            if (!current.IsDestroyed)
            {
                throw new InvalidOperationException("Cannot replace the brush in the editor world.");
            }
        }
        catch
        {
            world.Destroy(replacement);
            
            throw;
        }
        
        replacement.Guid = current.Guid;
        
        world.MoveToIndex(replacement, index);
        
        _reference.Replace(replacement);
        
        Selection.Object = replacement;
        EditorLevelManager.RefreshDirty();
    }
}