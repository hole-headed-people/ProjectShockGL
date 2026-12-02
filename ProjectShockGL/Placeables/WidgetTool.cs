using ProjectShockGL.Core;
using ProjectShockGL.UI;

namespace ProjectShockGL.Placeables;

public class WidgetTool : Entity
{
    [Editable] public string WidgetName { get; set; } = "";
    
    [Input("AddToCanvas")]
    public void AddToCanvas()
    {
        if (string.IsNullOrWhiteSpace(WidgetName))
        {
            ProjectShockGL.Log.PrintWarning("No Widget Name specified");
            
            return;
        }
        
        var canvas = Game.Instance.UIManager.Canvas;
        
        Content.LoadWidgetAsset(WidgetName).Instantiate(canvas);
    }

    [Input("RemoveFromCanvas")]
    public void RemoveFromCanvas()
    {
        if (string.IsNullOrWhiteSpace(WidgetName))
        {
            ProjectShockGL.Log.PrintWarning("No Widget Name specified");
            
            return;
        }
        
        var canvas = Game.Instance.UIManager.Canvas;
        var widget = canvas.Find<Widget>(WidgetName);

        if (widget == null)
        {
            ProjectShockGL.Log.PrintWarning("Widget not found: " + WidgetName);
            
            return;
        }
        
        canvas.Detach(widget);
    }

    [Input("SetVisible")]
    public void SetVisible(bool visible)
    {
        if (string.IsNullOrWhiteSpace(WidgetName))
        {
            ProjectShockGL.Log.PrintWarning("No Widget Name specified");
            
            return;
        }
        
        var canvas = Game.Instance.UIManager.Canvas;
        var widget = canvas.Find<Widget>(WidgetName);

        if (widget == null)
        {
            ProjectShockGL.Log.PrintWarning("Widget not found: " + WidgetName);
            
            return;
        }
        
        widget.Visible = visible;
    }
}