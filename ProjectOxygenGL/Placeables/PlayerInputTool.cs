using ProjectOxygenGL.Core;
using ProjectShockGL;
using ProjectShockGL.Core;
using Game = ProjectShockGL.Core.Game;

namespace ProjectOxygenGL.Placeables;

public class PlayerInputTool : Entity
{
    private static void SetInputMode(InputMode mode)
    {
        if (Game.Instance is not Core.Game game)
        {
            return;
        }

        var player = game.GetPlayer();

        if (player == null)
        {
            Log.PrintWarning("Player not found");
            
            return;
        }
        
        player.SetInputMode(mode);
    }
    
    [Input("SetInputEnabled")]
    public void SetInputEnabled(bool isEnabled)
    {
        if (Game.Instance is not Core.Game game)
        {
            return;
        }

        var player = game.GetPlayer();

        if (player == null)
        {
            Log.PrintWarning("Player not found");
            
            return;
        }
        
        player.SetInputEnabled(isEnabled);
    }

    [Input("SetGameInputMode")]
    public void SetGameInputMode()
    {
        SetInputMode(InputMode.Game);
    }
    
    [Input("SetUIInputMode")]
    public void SetUIInputMode()
    {
        SetInputMode(InputMode.UI);
    }
}