using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using ProjectShockGL.Core;
using ProjectShockGL.Tools;

namespace ProjectShockGLEditor;

internal sealed class BrushSliceAction : IUndoableAction
{
    private readonly EditorObjectReference _source;

    private readonly BrushData _before;
    private readonly BrushData _negative;

    private readonly Placeable _placement;

    private EditorObjectReference? _other;
    private SceneObjectAction? _creation;

    internal BrushSliceAction(Brush brush, BrushData negative, BrushData positive, string name)
    {
        _source = EditorObjectReference.Get(brush);
        _before = brush.CaptureData();
        _negative = negative;
        
        var serializer = JsonSerializer.Create(JsonHelper.GetSettings());
        var json = JObject.FromObject(EditorLevelManager.CaptureLevel([brush]).Placeables.Single(), serializer);
        
        json[nameof(Placeable.Name)] = name;
        json[nameof(Placeable.ConvexBrush)] = JToken.FromObject(positive, serializer);
        
        _placement = json.ToObject<Placeable>(serializer)!;
    }

    public void Redo()
    {
        var brush = _source.Current as Brush ?? throw new InvalidOperationException("Slice source is not a Brush.");

        if (brush.IsDestroyed)
        {
            throw new InvalidOperationException("Slice source no longer exists.");
        }
        
        if (_creation == null)
        {
            var other = (Brush)EditorLevelManager.CreatePlacement(_placement);
            
            try
            {
                other.Transform.Rotation = _placement.Rotation;
                
                _creation = new SceneObjectAction(other, brush, true);
                _other = EditorObjectReference.Get(other);
                
                brush.SetData(_negative);
                
                SceneFolders.Copy(brush.Guid, other.Guid, false);
            }
            catch
            {
                ProjectShockGL.Core.Game.Instance.World.Destroy(other);
                
                _creation = null;
                _other = null;
                
                brush.SetData(_before);
                
                throw;
            }
        }
        else
        {
            _creation.Redo();
            brush.SetData(_negative);
        }

        Selection.Set([brush, _other!.Current]);
        EditorLevelManager.RefreshDirty();
    }

    public void Undo()
    {
        if (_source.Current is not Brush { IsDestroyed: false } brush)
        {
            throw new InvalidOperationException("Slice source no longer exists.");
        }
        
        _creation!.Undo();
        
        brush.SetData(_before);
        
        Selection.Object = brush;
        EditorLevelManager.RefreshDirty();
    }
}