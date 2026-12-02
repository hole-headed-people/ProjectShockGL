using ProjectShockGL.Core;

namespace ProjectOxygenGL.Placeables;

[OutputEvent("OnBeginPlay")]
public class BeginPlayEvent : Entity
{
    public static void InvokeAll()
    {
        var all = Game.Instance.World.FindAll<BeginPlayEvent>();

        if (all.Length <= 0)
        {
            return;
        }

        foreach (var e in all)
        {
            if (e.IsActive)
            {
                e.InvokeEvent("OnBeginPlay");
            }
        }
    }
}
