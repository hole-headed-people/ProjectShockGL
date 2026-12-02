using Silk.NET.Input;

namespace ProjectShockGL.UI;

internal sealed class ConsoleCommandLine
{
    private readonly List<string> _history = [];
    
    private int _historyIndex;
    private string _draft = "";
    
    internal string Value { get; private set; } = "";
    internal int Cursor { get; private set; }
    internal void Insert(char character)
    {
        if (char.IsControl(character) || Value.Length >= 4096)
        {
            return;
        }
        
        Value = Value.Insert(Cursor++, character.ToString());
    }
    
    internal void Key(Key key)
    {
        switch (key)
        {
            case Silk.NET.Input.Key.Left: 
                Cursor = Math.Max(0, Cursor - 1); 
                break;
            case Silk.NET.Input.Key.Right: 
                Cursor = Math.Min(Value.Length, Cursor + 1); 
                break;
            case Silk.NET.Input.Key.Home: 
                Cursor = 0; 
                break;
            case Silk.NET.Input.Key.End: 
                Cursor = Value.Length; 
                break;
            case Silk.NET.Input.Key.Backspace when Cursor > 0: 
                Value = Value.Remove(--Cursor, 1); 
                break;
            case Silk.NET.Input.Key.Delete when Cursor < Value.Length: 
                Value = Value.Remove(Cursor, 1); 
                break;
            case Silk.NET.Input.Key.Up:
                if (_historyIndex == _history.Count)
                {
                    _draft = Value;
                }

                if (_historyIndex > 0)
                {
                    Value = _history[--_historyIndex];
                }
                
                Cursor = Value.Length;
                
                break;
            case Silk.NET.Input.Key.Down:
                if (_historyIndex < _history.Count)
                {
                    Value = ++_historyIndex == _history.Count ? _draft : _history[_historyIndex];
                }
                
                Cursor = Value.Length;
                
                break;
            case Silk.NET.Input.Key.Enter:
                var command = Value.Trim();
                
                Value = ""; Cursor = 0; _draft = "";
                
                if (command.Length > 0)
                {
                    if (_history.Count == 0 || _history[^1] != command)
                    {
                        _history.Add(command);
                    }

                    if (_history.Count > 100)
                    {
                        _history.RemoveAt(0);
                    }
                    
                    _historyIndex = _history.Count;
                    
                    Log.Print("> " + command);
                    ConsoleCommands.Execute(command);
                }
                break;
        }
    }
}
