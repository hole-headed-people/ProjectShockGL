using System.Runtime.InteropServices;
using ImGuiNET;
using ProjectShockGL;

namespace ProjectShockGLEditor;

/// <summary>Connects ImGui to the host clipboard. Dispose before destroying the ImGui context.</summary>
internal sealed unsafe class EditorClipboardBridge : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint GetText(void* userData);
    
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SetText(void* userData, byte* text);

    private readonly nint _context;
    private readonly nint _previousGet;
    private readonly nint _previousSet;
    private readonly nint _previousData;
    
    private readonly GetText _get;
    private readonly SetText _set;
    
    private readonly Func<string> _read;
    private readonly Action<string> _write;
    
    private nint _utf8;
    private bool _disposed;

    internal EditorClipboardBridge(Func<string> read, Action<string> write)
    {
        _context = ImGui.GetCurrentContext();
        
        if (_context == 0)
        {
            throw new InvalidOperationException("Create the ImGui context before connecting its clipboard.");
        }
        
        _read = read;
        _write = write;
        
        var io = ImGui.GetIO();
        
        _previousGet = io.GetClipboardTextFn;
        _previousSet = io.SetClipboardTextFn;
        _previousData = (nint)io.ClipboardUserData;
        
        _get = Read;
        _set = Write;
        
        io.GetClipboardTextFn = Marshal.GetFunctionPointerForDelegate(_get);
        io.SetClipboardTextFn = Marshal.GetFunctionPointerForDelegate(_set);
        
        io.ClipboardUserData = 0;
    }

    private nint Read(void* userData)
    {
        try
        {
            var text = _read() ?? "";
            var pointer = Marshal.StringToCoTaskMemUTF8(text);
            
            Marshal.FreeCoTaskMem(_utf8);
            
            _utf8 = pointer;
        }
        catch (Exception error)
        {
            Log.PrintWarning("Cannot read the editor clipboard: " + error.Message);
            return 0;
        }
        
        return _utf8;
    }

    private void Write(void* userData, byte* text)
    {
        try
        {
            _write(Marshal.PtrToStringUTF8((nint)text) ?? "");
        }
        catch (Exception error)
        {
            Log.PrintWarning("Cannot write the editor clipboard: " + error.Message);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        
        _disposed = true;
        
        var current = ImGui.GetCurrentContext();
        
        ImGui.SetCurrentContext(_context);
        
        var io = ImGui.GetIO();
        
        io.GetClipboardTextFn = _previousGet;
        io.SetClipboardTextFn = _previousSet;
        io.ClipboardUserData = _previousData;
        
        ImGui.SetCurrentContext(current);
        
        Marshal.FreeCoTaskMem(_utf8);
        
        _utf8 = 0;
        
        GC.KeepAlive(_get);
        GC.KeepAlive(_set);
    }
}