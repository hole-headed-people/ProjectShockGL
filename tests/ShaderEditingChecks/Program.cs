using System.Numerics;
using ImGuiNET;
using ProjectShockGLEditor;

var count = 0;
void Check(bool value, string message)
{
    if (!value) throw new Exception($"Check {count + 1}: {message}");
    count++;
}

var plain = new ShaderSourceEditor.State("alpha\nbeta\ngamma", 10, 0, 11);
var indented = ShaderSourceEditor.Indent(plain, false);
Check(indented.Text == "    alpha\n    beta\ngamma", "Exclude a line selected only at its start");
Check(ShaderSourceEditor.Indent(indented, true) == plain, "Indentation preserves selection and cursor");
var reversed = plain with { Cursor = 0, SelectionStart = 11, SelectionEnd = 0 };
Check(ShaderSourceEditor.Indent(ShaderSourceEditor.Indent(reversed, false), true) == reversed, "Reverse selection");
var mixed = new ShaderSourceEditor.State("\talpha\r\n  beta", 14, 0, 14);
Check(ShaderSourceEditor.Indent(mixed, true).Text == "alpha\r\nbeta", "Remove a tab or up to four spaces");
var split = new ShaderSourceEditor.State("    alpha beta", 9, 9, 9);
Check(ShaderSourceEditor.NewLine(split).Text == "    alpha\n     beta", "Split keeps original leading whitespace");
var beforeIndent = new ShaderSourceEditor.State("    alpha", 2, 2, 2);
Check(ShaderSourceEditor.NewLine(beforeIndent).Text == "  \n    alpha", "Split within indentation");
var newlineSelection = new ShaderSourceEditor.State("    alpha beta", 14, 10, 14);
Check(ShaderSourceEditor.NewLine(newlineSelection).Text == "    alpha \n    ", "Replace selection with indented newline");
Check(ShaderSourceEditor.Indent(new("", 0, 0, 0), false).Text == "    ", "Indent empty line");

var context = ImGui.CreateContext();
try
{
    var io = ImGui.GetIO();
    unsafe
    {
        io.NativePtr->IniFilename = null;
        io.NativePtr->LogFilename = null;
        io.Fonts.GetTexDataAsRGBA32(out byte* pixels, out int width, out int height);
    }
    io.DisplaySize = new Vector2(1000, 700);
    io.DeltaTime = 1f / 60;
    io.ConfigMacOSXBehaviors = false;
    var oldGet = io.GetClipboardTextFn;
    var oldSet = io.SetClipboardTextFn;
    var oldData = io.ClipboardUserData;
    var clipboardValue = "";
    using (var clipboard = new EditorClipboardBridge(() => clipboardValue, value => clipboardValue = value))
    {
        Check(io.GetClipboardTextFn != oldGet && io.SetClipboardTextFn != oldSet, "Clipboard callbacks installed");
        var editor = new ShaderSourceEditor();
        var text = "";
        void Frame()
        {
            ImGui.NewFrame();
            ImGui.SetNextWindowPos(new(10, 10));
            ImGui.SetNextWindowSize(new(850, 620));
            ImGui.Begin("Shader editing checks", ImGuiWindowFlags.NoSavedSettings);
            editor.Draw(ref text, new(800, 550));
            ImGui.End();
            ImGui.Render();
        }
        void Key(ImGuiKey key, bool ctrl = false, bool shift = false)
        {
            io.AddKeyEvent(ImGuiKey.ModCtrl, ctrl);
            io.AddKeyEvent(ImGuiKey.ModShift, shift);
            io.AddKeyEvent(key, true);
            Frame();
            io.AddKeyEvent(key, false);
            io.AddKeyEvent(ImGuiKey.ModCtrl, false);
            io.AddKeyEvent(ImGuiKey.ModShift, false);
            Frame();
        }
        void Click(float x, float y)
        {
            io.AddMousePosEvent(x, y); Frame();
            io.AddMouseButtonEvent(0, true); Frame();
            io.AddMouseButtonEvent(0, false); Frame();
        }
        void Load(string value)
        {
            Click(950, 680);
            text = value;
            editor.Reset(text);
            Frame();
            Click(80, 48);
            Key(ImGuiKey.Home, ctrl: true);
        }
        Frame(); Frame();
        Load("alpha beta");
        Check(io.WantCaptureKeyboard, "Source field captures shortcuts");
        Key(ImGuiKey.End);
        Key(ImGuiKey.LeftArrow, shift: true);
        Key(ImGuiKey.C, ctrl: true);
        Check(clipboardValue == "a", "Shift+Arrow selects one character");
        Key(ImGuiKey.LeftArrow, ctrl: true, shift: true);
        Key(ImGuiKey.C, ctrl: true);
        Check(clipboardValue == "beta", "Ctrl+Shift+Arrow selects a word");
        Key(ImGuiKey.X, ctrl: true);
        Check(text == "alpha ", "Ctrl+X");
        Key(ImGuiKey.Z, ctrl: true);
        Check(text == "alpha beta", "Undo cut");
        Key(ImGuiKey.Y, ctrl: true);
        Check(text == "alpha ", "Ctrl+Y redo");
        Key(ImGuiKey.Z, ctrl: true);
        Key(ImGuiKey.Z, ctrl: true, shift: true);
        Check(text == "alpha ", "Ctrl+Shift+Z redo");
        clipboardValue = "gamma";
        Key(ImGuiKey.V, ctrl: true);
        Check(text == "alpha gamma", "Ctrl+V reads host clipboard");
        Key(ImGuiKey.A, ctrl: true);
        Key(ImGuiKey.C, ctrl: true);
        Check(clipboardValue == text, "Ctrl+A / Ctrl+C");

        Load("alpha beta");
        Key(ImGuiKey.RightArrow, ctrl: true);
        Key(ImGuiKey.RightArrow, ctrl: true, shift: true);
        Key(ImGuiKey.C, ctrl: true);
        Check(clipboardValue == "beta", "Ctrl+Right word navigation");
        Load("// ёжик\n    return Color(1)");
        Key(ImGuiKey.A, ctrl: true); Key(ImGuiKey.C, ctrl: true);
        var unicode = text;
        Check(clipboardValue == unicode, "UTF-8 copy");
        Key(ImGuiKey.X, ctrl: true);
        Check(text == "", "UTF-8 cut");
        Key(ImGuiKey.V, ctrl: true);
        Check(text == unicode, "Paste preserves multiline text and indentation");
        Key(ImGuiKey.Z, ctrl: true); Check(text == "", "Undo multiline paste");
        Key(ImGuiKey.Y, ctrl: true); Check(text == unicode, "Redo multiline paste");

        Load("    alpha beta");
        Key(ImGuiKey.End);
        Key(ImGuiKey.Enter);
        Check(text == "    alpha beta\n    ", "Enter retains indentation, got: " + text.Replace("\n", "\\n"));
        Key(ImGuiKey.Z, ctrl: true);
        Check(text == "    alpha beta", "Enter is one undo operation");
        Key(ImGuiKey.Y, ctrl: true);
        Check(text == "    alpha beta\n    ", "Redo indented Enter");

        Load("alpha\nbeta\ngamma");
        Key(ImGuiKey.A, ctrl: true);
        Key(ImGuiKey.Tab);
        Check(text == "    alpha\n    beta\n    gamma", "Tab indents selected lines");
        Key(ImGuiKey.Z, ctrl: true); Check(text == "alpha\nbeta\ngamma", "Block indent is one undo");
        Key(ImGuiKey.Y, ctrl: true);
        Key(ImGuiKey.Tab, shift: true);
        Check(text == "alpha\nbeta\ngamma", "Shift+Tab unindents selected lines");
        Key(ImGuiKey.Z, ctrl: true); Check(text == "    alpha\n    beta\n    gamma", "Undo block unindent");
        Key(ImGuiKey.Y, ctrl: true);
        Key(ImGuiKey.End, ctrl: true);
        Key(ImGuiKey.Tab);
        Check(text == "alpha\nbeta\n    gamma", "Tab indents the current line");
        Key(ImGuiKey.Tab, shift: true);
        Check(text == "alpha\nbeta\ngamma", "Shift+Tab retains focus and unindents current line");

        Load("alpha\nbeta\ngamma");
        Key(ImGuiKey.DownArrow, shift: true); Key(ImGuiKey.C, ctrl: true);
        Check(clipboardValue == "alpha\n", "Shift+Down selects lines");
        Load("abc"); Key(ImGuiKey.End); Key(ImGuiKey.Backspace);
        Check(text == "ab", "Backspace");
        Key(ImGuiKey.Z, ctrl: true); Check(text == "abc", "Undo Backspace");

        var large = string.Join("\n", Enumerable.Repeat("    // русский комментарий", 200));
        Load(large); Key(ImGuiKey.A, ctrl: true); Key(ImGuiKey.Tab);
        Check(text.Length == large.Length + 800, "Large Unicode block indentation");
        Key(ImGuiKey.Z, ctrl: true); Check(text == large, "Undo exceeds native character undo capacity");
        Key(ImGuiKey.Y, ctrl: true); Check(text.Length == large.Length + 800, "Redo large block");
        Key(ImGuiKey.Tab, shift: true); Check(text == large, "Large block selection preserved");

        Load(new string('x', ShaderAssetDocument.MaximumLength));
        var atLimit = text;
        Key(ImGuiKey.Tab); Check(text == atLimit, "Size limit never truncates an indent");
        Key(ImGuiKey.Enter); Check(text == atLimit, "Size limit never truncates Enter");
        Key(ImGuiKey.Z, ctrl: true); Check(text == atLimit, "Rejected operation creates no undo");

        Load("safe");
        Key(ImGuiKey.A, ctrl: true);
        clipboardValue = new string('x', ShaderAssetDocument.MaximumLength + 1);
        Key(ImGuiKey.V, ctrl: true);
        Check(text == "safe", "Oversized paste cannot replace the selection or overflow Document.Text");
        Key(ImGuiKey.Z, ctrl: true);
        Check(text == "safe", "Rejected paste has no undo record");

        var largeUnicode = new string('я', 150000);
        Load(largeUnicode);
        io.AddInputCharactersUTF8("ё"); Frame();
        Check(text.Length == largeUnicode.Length + 1, "UTF-8 buffer supports Unicode beyond ASCII byte length");
        Key(ImGuiKey.Z, ctrl: true);
        Check(text == largeUnicode, "Large Unicode undo remains within native buffer capacity");

        Load("one");
        io.AddInputCharactersUTF8("x"); Frame();
        Key(ImGuiKey.Z, ctrl: true); Check(text == "one", "Undo typed text");
        // Opening a different document while the old InputText is active must not reapply stale native text.
        text = "two";
        editor.Reset(text);
        Frame();
        Check(text == "two", "Replacing an active document keeps the new source");
        Click(80, 48);
        Key(ImGuiKey.Z, ctrl: true); Check(text == "two", "New/Open starts independent history");
    }
    Check(io.GetClipboardTextFn == oldGet && io.SetClipboardTextFn == oldSet && io.ClipboardUserData == oldData,
        "Clipboard callbacks and user data restored");
}
finally { ImGui.DestroyContext(context); }
Console.WriteLine($"PASS: {count} Shader Editor editing checks: clipboard, selection, word navigation, indentation, Unicode and atomic Undo/Redo.");