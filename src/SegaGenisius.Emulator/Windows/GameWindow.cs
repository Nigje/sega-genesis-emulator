using System.Runtime.InteropServices;

namespace SegaGenisius.Emulator;

internal sealed class GameWindow : IDisposable
{
    private const int DefaultWindowPosition = int.MinValue;
    private const uint OverlappedWindow = 0x00CF0000;
    private const int Show = 5;
    private const int ControllerA = 1 << 6;

    private static readonly (int Key, int Button)[] ControllerKeys =
    [
        (0x26, 1 << 0), (0x28, 1 << 1), (0x25, 1 << 2), (0x27, 1 << 3),
        ('X', 1 << 4), ('C', 1 << 5), ('Z', ControllerA), (0x20, ControllerA), (0x0D, 1 << 7)
    ];

    private readonly AudioOutput _audio = new();
    private readonly uint[] _pixels = new uint[320 * 240];
    private readonly WindowProcedure _procedure;
    private readonly nint _module;
    private readonly string _className = "SegaGenisius." + Guid.NewGuid().ToString("N");
    private nint _window;
    private bool _reset;
    private bool _debug;
    private bool _quit;
    private int _pressedSinceFrame;
    private int _frameWidth;
    private int _frameHeight;

    public GameWindow(string title)
    {
        _procedure = ProcessMessage;
        _module = GetModuleHandle(null);
        WindowClass windowClass = new()
        {
            Style = 3, // Redraw the entire client area when either dimension changes.
            Name = _className,
            Instance = _module,
            Procedure = Marshal.GetFunctionPointerForDelegate(_procedure),
            Cursor = LoadCursor(0, 32512)
        };
        if (RegisterClass(ref windowClass) == 0)
        {
            _audio.Dispose();
            throw new IOException("Unable to register the emulator window.");
        }
        _window = CreateWindowEx(0, _className, title, OverlappedWindow,
            DefaultWindowPosition, DefaultWindowPosition, 656, 519, 0, 0, _module, 0);
        if (_window == 0)
        {
            UnregisterClass(_className, _module);
            _audio.Dispose();
            throw new IOException("Unable to open the emulator window.");
        }

        ShowWindow(_window, Show);
        // The first show can inherit the launcher's hidden console setting.
        if (!IsWindowVisible(_window))
            ShowWindow(_window, Show);
    }

    private nint ProcessMessage(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        if (message == 0x000F) // WM_PAINT
        {
            nint dc = BeginPaint(hwnd, out PaintState paint);
            try
            {
                if (dc != 0)
                    PaintFrame(hwnd, dc);
            }
            finally
            {
                EndPaint(hwnd, ref paint);
            }
            return 0;
        }

        if (message == 0x0010)
        {
            _quit = true;
            return 0;
        }
        if (message == 0x0008) // WM_KILLFOCUS
            _pressedSinceFrame = 0;

        if (message == 0x0100 && (lParam & (1 << 30)) == 0)
        {
            foreach ((int key, int button) in ControllerKeys)
            {
                if ((nuint)key == wParam)
                    _pressedSinceFrame |= button;
            }
            switch (wParam)
            {
                case 0x1B:
                case 0x51: _quit = true; break;
                case 0x52: _reset = true; break;
                case 0x70: _debug = true; break;
            }
        }
        return DefWindowProc(hwnd, message, wParam, lParam);
    }

    public bool PumpEvents()
    {
        while (PeekMessage(out Message message, 0, 0, 0, 1))
        {
            TranslateMessage(ref message);
            DispatchMessage(ref message);
        }
        return !_quit;
    }

    public int ReadButtons()
    {
        int pressed = _pressedSinceFrame;
        _pressedSinceFrame = 0;
        if (GetForegroundWindow() != _window)
            return 0;
        foreach ((int key, int button) in ControllerKeys)
        {
            if ((GetAsyncKeyState(key) & 0x8000) != 0)
                pressed |= button;
        }
        return pressed;
    }

    public bool TakeReset() { bool value = _reset; _reset = false; return value; }
    public bool TakeDebug() { bool value = _debug; _debug = false; return value; }

    public void Present(ReadOnlySpan<byte> rgba, int width, int height, ReadOnlySpan<short> samples)
    {
        for (int i = 0; i < width * height; i++)
        {
            int offset = i * 4;
            _pixels[i] = ((uint)rgba[offset] << 16) | ((uint)rgba[offset + 1] << 8) | rgba[offset + 2];
        }
        _frameWidth = width;
        _frameHeight = height;
        _audio.Play(samples);
        InvalidateRect(_window, 0, false);
    }

    private unsafe void PaintFrame(nint hwnd, nint dc)
    {
        if (!GetClientRect(hwnd, out Rectangle rectangle))
            return;
        if (_frameWidth == 0)
        {
            PatBlt(dc, 0, 0, rectangle.Right, rectangle.Bottom, 0x00000042);
            return;
        }
        int targetWidth = Math.Min(rectangle.Right, (rectangle.Bottom * 4) / 3);
        int targetHeight = targetWidth * 3 / 4;
        if (targetWidth <= 0 || targetHeight <= 0)
            return;

        int left = (rectangle.Right - targetWidth) / 2;
        int top = (rectangle.Bottom - targetHeight) / 2;
        BitmapInfo info = new() { Size = 40, Width = _frameWidth, Height = -_frameHeight, Planes = 1, Bits = 32 };
        PatBlt(dc, 0, 0, rectangle.Right, top, 0x00000042);
        PatBlt(dc, 0, top + targetHeight, rectangle.Right, rectangle.Bottom - top - targetHeight, 0x00000042);
        PatBlt(dc, 0, top, left, targetHeight, 0x00000042);
        PatBlt(dc, left + targetWidth, top, rectangle.Right - left - targetWidth, targetHeight, 0x00000042);
        fixed (uint* pixels = _pixels)
            StretchDIBits(dc, left, top, targetWidth, targetHeight, 0, 0, _frameWidth, _frameHeight, (nint)pixels, ref info, 0, 0x00CC0020);
    }

    public void Dispose()
    {
        if (_window == 0)
            return;
        _audio.Dispose();
        DestroyWindow(_window);
        UnregisterClass(_className, _module);
        _window = 0;
        GC.KeepAlive(_procedure);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public uint Style;
        public nint Procedure;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public string? Menu;
        public string Name;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rectangle { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct PaintState
    {
        public nint Dc;
        public int Erase;
        public Rectangle Bounds;
        public int Restore, IncrementalUpdate;
        public fixed byte Reserved[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public nint Window;
        public uint Id;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public int X, Y;
        public uint Private;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, Bits;
        public uint Compression, ImageSize;
        public int XResolution, YResolution;
        public uint UsedColors, ImportantColors;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint WindowProcedure(nint hwnd, uint message, nuint wParam, nint lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandle(string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClass(ref WindowClass windowClass);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool UnregisterClass(string name, nint instance);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWindowEx(uint exStyle, string cls, string name, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameters);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int command);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint DefWindowProc(nint hwnd, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool PeekMessage(out Message message, nint hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref Message message);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint DispatchMessage(ref Message message);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint LoadCursor(nint instance, nint name);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint hwnd, out Rectangle rectangle);
    [DllImport("user32.dll")] private static extern nint BeginPaint(nint hwnd, out PaintState paint);
    [DllImport("user32.dll")] private static extern bool EndPaint(nint hwnd, ref PaintState paint);
    [DllImport("user32.dll")] private static extern bool InvalidateRect(nint hwnd, nint rectangle, bool erase);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("gdi32.dll")] private static extern bool PatBlt(nint dc, int x, int y, int width, int height, uint rop);
    [DllImport("gdi32.dll")] private static extern int StretchDIBits(nint dc, int x, int y, int w, int h, int sx, int sy, int sw, int sh, nint bits, ref BitmapInfo info, uint usage, uint rop);
}
