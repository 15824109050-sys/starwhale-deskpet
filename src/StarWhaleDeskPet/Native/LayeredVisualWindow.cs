using System.ComponentModel;
using static StarWhaleDeskPet.Native.Win32Interop;

namespace StarWhaleDeskPet.Native;

internal sealed class LayeredVisualWindow : Form
{
    private nint _memoryDc;
    private nint _bitmap;
    private nint _pixels;
    private int _pixelWidth;
    private int _pixelHeight;

    internal event Action? DisplayGeometryChanged;

    internal LayeredVisualWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= WsExLayered | WsExTransparent | WsExNoActivate | WsExToolWindow;
            return parameters;
        }
    }

    internal unsafe void PresentPremultipliedBgra(ReadOnlySpan<byte> bgraPremulPixels,
        int pixelWidth, int pixelHeight, int screenX, int screenY)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelHeight);
        if ((long)pixelWidth * pixelHeight != bgraPremulPixels.Length / 4 || bgraPremulPixels.Length % 4 != 0)
        {
            throw new ArgumentException("The BGRA32 buffer length must equal width times height times four.", nameof(bgraPremulPixels));
        }

        EnsureSurface(pixelWidth, pixelHeight);
        bgraPremulPixels.CopyTo(new Span<byte>((void*)_pixels, bgraPremulPixels.Length));

        var destination = new Win32Interop.Point(screenX, screenY);
        var size = new Win32Interop.Size(pixelWidth, pixelHeight);
        var source = new Win32Interop.Point(0, 0);
        var blend = new BlendFunction { SourceConstantAlpha = 255, AlphaFormat = AcSrcAlpha };
        if (!UpdateLayeredWindow(Handle, 0, in destination, in size, _memoryDc, in source, 0, in blend, UlwAlpha))
        {
            throw new Win32Exception();
        }
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WmMouseActivate:
                m.Result = MaNoActivate;
                return;
            case WmNcHitTest:
                m.Result = HtTransparent;
                return;
            case WmDpiChanged:
                // The host applies physical bounds to both windows together.
                DisplayGeometryChanged?.Invoke();
                m.Result = 0;
                return;
            case WmSettingChange when m.WParam == SpiSetWorkArea:
                DisplayGeometryChanged?.Invoke();
                break;
        }
        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (_memoryDc != 0)
        {
            DeleteDC(_memoryDc);
            _memoryDc = 0;
        }
        if (_bitmap != 0)
        {
            DeleteObject(_bitmap);
            _bitmap = 0;
        }
        base.Dispose(disposing);
    }

    private unsafe void EnsureSurface(int width, int height)
    {
        if (_bitmap != 0 && width == _pixelWidth && height == _pixelHeight)
        {
            return;
        }

        if (_memoryDc == 0)
        {
            _memoryDc = CreateCompatibleDC(0);
            if (_memoryDc == 0)
            {
                throw new Win32Exception();
            }
        }

        var info = new BitmapInfo
        {
            Header = new BitmapInfoHeader
            {
                Size = (uint)sizeof(BitmapInfoHeader),
                Width = width,
                Height = -height,
                Planes = 1,
                BitCount = 32
            }
        };
        nint bitmap = CreateDIBSection(_memoryDc, in info, 0, out nint pixels, 0, 0);
        if (bitmap == 0)
        {
            throw new Win32Exception();
        }

        nint previous = SelectObject(_memoryDc, bitmap);
        if (previous == 0 || previous == -1)
        {
            var error = new Win32Exception();
            DeleteObject(bitmap);
            throw error;
        }

        if (_bitmap != 0)
        {
            DeleteObject(_bitmap);
        }
        _bitmap = bitmap;
        _pixels = pixels;
        _pixelWidth = width;
        _pixelHeight = height;
    }
}
