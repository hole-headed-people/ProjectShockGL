using ProjectShockGL.Core;

namespace ProjectShockGL.Placeables;

public class InvisibleBox : Entity
{
    public override void Create()
    {
        base.Create();
        
        AddComponent<BoxCollider>();
    }
}