using System.Text;
using ImGuiNET;

namespace ProjectShockGLEditor;

/// <summary>Native text selection/navigation with atomic editor-specific indentation and undo.</summary>
internal sealed unsafe class ShaderSourceEditor
{
    internal readonly record struct State(string Text, int Cursor, int SelectionStart, int SelectionEnd);
    
    private State _state = new("", 0, 0, 0);
    
    private readonly List<State> _undo = [];
    private readonly List<State> _redo = [];
    
    private readonly ImGuiInputTextCallback _callback;
    
    private bool _newLine;
    private int _documentId;

    internal ShaderSourceEditor() => _callback = Callback;
    internal int CursorLine => _state.Text.AsSpan(0, _state.Cursor).Count('\n');

    internal void Reset(string text)
    {
        _state = new(text, 0, 0, 0);
        
        _documentId++;
        
        _undo.Clear();
        _redo.Clear();
        
        _newLine = false;
    }

    internal bool Draw(ref string source, System.Numerics.Vector2 size)
    {
        if (source != _state.Text)
        {
            Reset(source);
        }
        
        _newLine = false;
        
        ImGui.PushID(_documentId);
        
        var changed = ImGui.InputTextMultiline("##Shader source", ref source, ShaderAssetDocument.MaximumLength * 3 + 1,
            size, ImGuiInputTextFlags.CallbackAlways | ImGuiInputTextFlags.CallbackCharFilter |
                  ImGuiInputTextFlags.CallbackCompletion | ImGuiInputTextFlags.NoUndoRedo, _callback);
        
        ImGui.PopID();
        
        return changed;
    }

    private int Callback(ImGuiInputTextCallbackData* pointer)
    {
        var io = ImGui.GetIO();
        
        if (pointer->EventFlag == ImGuiInputTextFlags.CallbackCharFilter)
        {
            // Only intercept a keyboard Enter. Pasted newlines must remain untouched.
            if (pointer->EventChar == '\n' && !io.KeyCtrl && !io.KeyAlt &&
                (Pressed(ImGuiKey.Enter) || Pressed(ImGuiKey.KeypadEnter)))
            {
                _newLine = true;
                
                return 1;
            }
            
            return 0;
        }

        var data = new ImGuiInputTextCallbackDataPtr(pointer);
        var bytes = new ReadOnlySpan<byte>(pointer->Buf, pointer->BufTextLen);
        
        var text = Encoding.UTF8.GetString(bytes);
        
        var current = new State(text, Encoding.UTF8.GetCharCount(bytes[..data.CursorPos]),
            Encoding.UTF8.GetCharCount(bytes[..data.SelectionStart]), Encoding.UTF8.GetCharCount(bytes[..data.SelectionEnd]));

        if (current.SelectionStart == current.SelectionEnd)
        {
            current = current with { SelectionStart = current.Cursor, SelectionEnd = current.Cursor };
        }
        
        var next = current;
        
        var undo = io.KeyCtrl && !io.KeyAlt && Pressed(ImGuiKey.Z) && !io.KeyShift;
        var redo = io.KeyCtrl && !io.KeyAlt &&
            (Pressed(ImGuiKey.Y) || io.KeyShift && Pressed(ImGuiKey.Z));
        
        if (current.Text.Length > ShaderAssetDocument.MaximumLength)
        {
            // Native paste may fit the UTF-8 buffer but exceed the document's character limit.
            next = _state;
        }
        else if (undo || redo)
        {
            if (current.Text != _state.Text)
            {
                Commit(current);
            }
            
            var from = undo ? _undo : _redo;
            var to = undo ? _redo : _undo;
            
            if (from.Count > 0)
            {
                to.Add(current);
                next = from[^1];
                from.RemoveAt(from.Count - 1);
            }
        }
        else
        {
            if (_newLine)
            {
                next = NewLine(current);
            }
            else if (!io.KeyCtrl && !io.KeyAlt && Pressed(ImGuiKey.Tab))
            {
                next = Indent(current, io.KeyShift);
            }

            // Never partially apply an indentation or discard a selected block at the size limit.
            if (next.Text.Length > ShaderAssetDocument.MaximumLength ||
                Encoding.UTF8.GetByteCount(next.Text) >= data.BufSize)
            {
                next = current;
            }
            
            Commit(next);
        }
        
        if (next.Text != current.Text)
        {
            data.DeleteChars(0, data.BufTextLen);
            data.InsertChars(0, next.Text);
        }
        
        data.CursorPos = Byte(next.Cursor);
        
        data.SelectionStart = Byte(next.SelectionStart);
        data.SelectionEnd = Byte(next.SelectionEnd);
        
        _state = next;
        
        return 0;

        int Byte(int position) => Encoding.UTF8.GetByteCount(next.Text.AsSpan(0, position));
    }

    // The active InputText owns Enter/Tab. Query repeat counts without bypassing its focus routing.
    private static bool Pressed(ImGuiKey key)
    {
        var io = ImGui.GetIO();
        return ImGui.GetKeyPressedAmount(key, io.KeyRepeatDelay, io.KeyRepeatRate) > 0;
    }
    
    private void Commit(State next)
    {
        if (next.Text != _state.Text)
        {
            _undo.Add(_state);
            _redo.Clear();
            
            // Bound history independently of native stb_textedit's short character undo buffer.
            var characters = _undo.Sum(s => (long)s.Text.Length) + next.Text.Length;
            
            while (_undo.Count > 128 || characters > 8 * 1024 * 1024 && _undo.Count > 1)
            {
                characters -= _undo[0].Text.Length;
                _undo.RemoveAt(0);
            }
        }
    }

    internal static State NewLine(State state)
    {
        var start = state.SelectionStart == state.SelectionEnd ? state.Cursor : Math.Min(state.SelectionStart, state.SelectionEnd);
        var end = state.SelectionStart == state.SelectionEnd ? state.Cursor : Math.Max(state.SelectionStart, state.SelectionEnd);
        
        var line = LineStart(state.Text, start);
        
        var indentEnd = line;

        while (indentEnd < start && state.Text[indentEnd] is ' ' or '\t')
        {
            indentEnd++;
        }
        
        var insertion = "\n" + state.Text[line..indentEnd];
        var text = state.Text[..start] + insertion + state.Text[end..];
        var cursor = start + insertion.Length;
        
        return new(text, cursor, cursor, cursor);
    }

    internal static State Indent(State state, bool remove)
    {
        var text = state.Text;
        
        var selectionStart = state.SelectionStart == state.SelectionEnd ? state.Cursor : Math.Min(state.SelectionStart, state.SelectionEnd);
        var selectionEnd = state.SelectionStart == state.SelectionEnd ? state.Cursor : Math.Max(state.SelectionStart, state.SelectionEnd);
        
        var first = LineStart(text, selectionStart);
        
        // A selection ending at the start of the next line does not include that line.
        var lastPosition = selectionEnd > selectionStart && selectionEnd > 0 && text[selectionEnd - 1] == '\n'
            ? selectionEnd - 1 : selectionEnd;
        
        var last = LineStart(text, lastPosition);
        var edits = new List<(int Position, int Removed, string Inserted)>();
        
        for (var line = first;;)
        {
            var count = 0;
            
            if (remove)
            {
                if (line < text.Length && text[line] == '\t')
                {
                    count = 1;
                }
                else
                {
                    while (count < 4 && line + count < text.Length && text[line + count] == ' ')
                    {
                        count++;
                    }
                }
            }

            if (!remove || count > 0)
            {
                edits.Add((line, count, remove ? "" : "    "));
            }

            if (line >= last)
            {
                break;
            }
            
            var newline = text.IndexOf('\n', line);

            if (newline < 0)
            {
                break;
            }
            
            line = newline + 1;
        }
        
        var result = new StringBuilder(text);

        foreach (var edit in edits.AsEnumerable().Reverse())
        {
            result.Remove(edit.Position, edit.Removed).Insert(edit.Position, edit.Inserted);
        }
        
        return new(result.ToString(), Map(state.Cursor), Map(state.SelectionStart), Map(state.SelectionEnd));

        int Map(int position)
        {
            var mapped = position;
            
            foreach (var edit in edits)
            {
                if (position >= edit.Position)
                {
                    mapped += edit.Inserted.Length - Math.Min(edit.Removed, position - edit.Position);
                }
            }
            
            return mapped;
        }
    }

    private static int LineStart(string text, int position)
    {
        return position == 0 ? 0 : text.LastIndexOf('\n', position - 1) + 1;
    }
}