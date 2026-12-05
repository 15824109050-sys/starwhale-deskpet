using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using StarWhaleDeskPet.Core;
using StarWhaleDeskPet.Native;
using StarWhaleDeskPet.Rendering;

namespace StarWhaleDeskPet.App;

public sealed class PetMenuCallbacks
{
    public required Action OpenSettings { get; init; }
    public required Func<bool> IsStageHidden { get; init; }
    public required Action ToggleStageHidden { get; init; }
    public required Action TogglePrivacyPaused { get; init; }
    public required Action ToggleClickThrough { get; init; }
    public required Action ResetCornerPosition { get; init; }
    public required Action RequestFarewellExit { get; init; }
}

public sealed class PetSettingsCallbacks
{
    public required Action LaunchOtherCharacter { get; init; }
    public required Action<float> SetScale { get; init; }
    public required Action<bool> SetAlwaysOnTop { get; init; }
    public required Action<bool> SetShowKeycapLabels { get; init; }
    public required Action<bool> SetReducedMotion { get; init; }
    public required Action<bool> TogglePomodoro { get; init; }
    public required Action ResetPomodoro { get; init; }
    public required Action<bool> ToggleWaterReminder { get; init; }
    public required Action TriggerRandomIdleActionDemo { get; init; }
    public Func<IReadOnlyList<ActionClipEntry>>? GetActionCatalog { get; init; }
    public Action<string>? TriggerExternalActionDemo { get; init; }
}

internal sealed class PetMenuColorTable(bool isWhale) : ProfessionalColorTable
{
    public override Color ToolStripDropDownBackground => isWhale
        ? Color.FromArgb(251, 253, 255)
        : Color.FromArgb(253, 251, 255);

    public override Color MenuBorder => isWhale
        ? Color.FromArgb(204, 220, 240)
        : Color.FromArgb(218, 206, 242);

    public override Color ImageMarginGradientBegin => ToolStripDropDownBackground;
    public override Color ImageMarginGradientMiddle => ToolStripDropDownBackground;
    public override Color ImageMarginGradientEnd => ToolStripDropDownBackground;
}

internal sealed class PetMenuRenderer(PetCharacterId characterId)
    : ToolStripProfessionalRenderer(new PetMenuColorTable(characterId == PetCharacterId.Whale))
{
    private readonly bool _isWhale = characterId == PetCharacterId.Whale;

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var bg = new SolidBrush(ColorTable.ToolStripDropDownBackground);
        g.FillRectangle(bg, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new Rectangle(0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
        using var path = CreateRoundedRect(rect, 8);
        using var pen = new Pen(ColorTable.MenuBorder, 1f);
        g.DrawPath(pen, path);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool isExit = string.Equals(e.Item.Text, "Exit", StringComparison.Ordinal);
        Color fillColor = isExit
            ? Color.FromArgb(255, 236, 240)
            : (_isWhale ? Color.FromArgb(228, 242, 255) : Color.FromArgb(239, 231, 255));
        Color strokeColor = isExit
            ? Color.FromArgb(245, 196, 205)
            : (_isWhale ? Color.FromArgb(182, 214, 248) : Color.FromArgb(204, 184, 246));

        var rect = new Rectangle(6, 2, e.Item.Width - 13, e.Item.Height - 5);
        using var path = CreateRoundedRect(rect, 8);
        using var brush = new SolidBrush(fillColor);
        using var pen = new Pen(strokeColor, 1f);
        g.FillPath(brush, path);
        g.DrawPath(pen, path);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        bool isExit = string.Equals(e.Item.Text, "Exit", StringComparison.Ordinal);
        if (!e.Item.Enabled)
        {
            e.TextColor = Color.FromArgb(148, 156, 172);
        }
        else if (e.Item.Selected)
        {
            e.TextColor = isExit
                ? Color.FromArgb(196, 48, 66)
                : (_isWhale ? Color.FromArgb(22, 76, 146) : Color.FromArgb(82, 44, 152));
        }
        else
        {
            e.TextColor = isExit
                ? Color.FromArgb(174, 56, 72)
                : Color.FromArgb(32, 40, 60);
        }
        base.OnRenderItemText(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = e.ImageRectangle;
        int size = Math.Min(bounds.Width, bounds.Height) - 2;
        if (size < 13) size = 15;
        var badge = new Rectangle(
            bounds.X + (bounds.Width - size) / 2,
            bounds.Y + (bounds.Height - size) / 2,
            size,
            size);

        Color badgeBg = _isWhale ? Color.FromArgb(41, 121, 228) : Color.FromArgb(123, 80, 214);
        using var fill = new SolidBrush(badgeBg);
        using var checkPen = new Pen(Color.White, 1.85f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
        g.FillEllipse(fill, badge);

        PointF p1 = new(badge.Left + badge.Width * 0.27f, badge.Top + badge.Height * 0.53f);
        PointF p2 = new(badge.Left + badge.Width * 0.44f, badge.Top + badge.Height * 0.70f);
        PointF p3 = new(badge.Left + badge.Width * 0.74f, badge.Top + badge.Height * 0.34f);
        g.DrawLines(checkPen, [p1, p2, p3]);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        Color lineColor = _isWhale ? Color.FromArgb(224, 234, 246) : Color.FromArgb(232, 224, 246);
        using var pen = new Pen(lineColor, 1f);
        e.Graphics.DrawLine(pen, 14, y, e.Item.Width - 14, y);
    }

    internal static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
    {
        int r = Math.Max(1, Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2));
        int d = r * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

public sealed class PetContextMenu : ContextMenuStrip
{
    private const long ConfirmPulseWindowMs = 250;
    private static readonly int EnterKeyIndex = RawInputActivityMonitor.MapKeyIndex(0, (ushort)Keys.Enter, false);
    private static readonly int TabKeyIndex = RawInputActivityMonitor.MapKeyIndex(0, (ushort)Keys.Tab, false);

    private readonly Action<bool>? _setSuspended;
    private readonly Font _menuFont;
    private Action? _refreshItems;
    private (int KeyIndex, long TimestampMs)? _lastVisibleConfirmPulse;
    private (int KeyIndex, long TimestampMs)? _pendingConfirmPulse;

    internal PetContextMenu(Action<bool>? setSuspended, PetCharacterId characterId = PetCharacterId.Whale)
    {
        _setSuspended = setSuspended;
        _menuFont = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        Font = _menuFont;
        Renderer = new PetMenuRenderer(characterId);
        ShowImageMargin = false;
        ShowCheckMargin = true;
        DropShadowEnabled = true;
        Padding = new Padding(5, 7, 5, 7);
    }

    internal void BindRefresh(Action refreshItems)
    {
        _refreshItems = refreshItems;
    }

    public void RefreshMenuState() => _refreshItems?.Invoke();

    internal bool IsMenuInputPulse(in AnonymousInputPulse pulse)
    {
        int keyIndex = pulse.KeyIndex;
        bool isConfirmKey = keyIndex == EnterKeyIndex || keyIndex == KeyboardLayout63.SpaceKeyIndex;
        if (Visible)
        {
            if (isConfirmKey) _lastVisibleConfirmPulse = (keyIndex, pulse.TimestampMs);
            return isConfirmKey || keyIndex == TabKeyIndex || (KeyboardLayout63.IsValidIndex(keyIndex) &&
                KeyboardLayout63.Keys[keyIndex].Accent == KeyCapAccent.Arrow);
        }

        if (_pendingConfirmPulse is { } pending && pending.KeyIndex == keyIndex &&
            pulse.TimestampMs - pending.TimestampMs is >= 0 and <= ConfirmPulseWindowMs)
        {
            _pendingConfirmPulse = null;
            return true;
        }

        return false;
    }

    protected override bool ProcessDialogKey(Keys keyData)
    {
        if (!Visible || keyData is not (Keys.Enter or Keys.Space)) return base.ProcessDialogKey(keyData);

        int keyIndex = keyData == Keys.Enter ? EnterKeyIndex : KeyboardLayout63.SpaceKeyIndex;
        long nowMs = Environment.TickCount64;
        bool pulseAlreadySeen = _lastVisibleConfirmPulse is { } last && last.KeyIndex == keyIndex &&
            nowMs - last.TimestampMs is >= 0 and <= ConfirmPulseWindowMs;
        _lastVisibleConfirmPulse = null;

        bool handled = base.ProcessDialogKey(keyData == Keys.Space ? Keys.Enter : keyData);
        if (handled && !Visible && !pulseAlreadySeen)
        {
            _pendingConfirmPulse = (keyIndex, Environment.TickCount64);
        }
        return handled;
    }

    protected override void OnOpening(CancelEventArgs e)
    {
        _lastVisibleConfirmPulse = null;
        _pendingConfirmPulse = null;
        bool opened = false;
        try
        {
            _setSuspended?.Invoke(true);
            RefreshMenuState();
            base.OnOpening(e);
            opened = !e.Cancel;
        }
        finally
        {
            if (!opened) _setSuspended?.Invoke(false);
        }
    }

    protected override void OnClosed(ToolStripDropDownClosedEventArgs e)
    {
        try { base.OnClosed(e); }
        finally { _setSuspended?.Invoke(false); }
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (Width > 16 && Height > 16)
        {
            using var path = PetMenuRenderer.CreateRoundedRect(new Rectangle(0, 0, Width, Height), 8);
            var oldRegion = Region;
            Region = new Region(path);
            oldRegion?.Dispose();
        }
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Win32Interop.WsExTopmost;
            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        Win32Interop.PreventTopmostDemotion(ref m);
        base.WndProc(ref m);
    }

    protected override void OnOpened(EventArgs e)
    {
        MakeTopmost(this);
        base.OnOpened(e);
    }

    protected override void SetVisibleCore(bool visible)
    {
        base.SetVisibleCore(visible);
        if (visible && Visible && IsHandleCreated)
        {
            MakeTopmost(this);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _menuFont.Dispose();
        }
        base.Dispose(disposing);
    }

    internal static void MakeTopmost(ToolStripDropDown dropdown)
    {
        if (dropdown.IsHandleCreated)
        {
            Win32Interop.SetWindowPos(dropdown.Handle, Win32Interop.HwndTopmost, 0, 0, 0, 0,
                Win32Interop.SwpNoMove | Win32Interop.SwpNoSize | Win32Interop.SwpNoActivate);
        }
    }
}

public static class PetMenuFactory
{
    public static PetContextMenu BuildMenu(
        AppConfig config,
        PetMenuCallbacks cb,
        Action<bool>? setSuspended = null)
    {
        var menu = new PetContextMenu(setSuspended, config.ActiveCharacter);

        ToolStripMenuItem Item(string text, Action action)
        {
            var item = new ToolStripMenuItem(text, null, (_, _) => action())
            {
                Padding = new Padding(8, 6, 22, 6)
            };
            item.MouseUp += (_, e) =>
            {
                if (e.Button != MouseButtons.Right || !menu.Visible || !item.Enabled || item.HasDropDownItems) return;
                menu.Close(ToolStripDropDownCloseReason.ItemClicked);
                item.PerformClick();
            };
            return item;
        }

        var settingsItem = Item("Settings...", cb.OpenSettings);
        var hideItem = Item("Hide pet", cb.ToggleStageHidden);
        var pauseItem = Item("Pause input reactions", cb.TogglePrivacyPaused);
        var clickThroughItem = Item("Enable click-through", cb.ToggleClickThrough);
        var resetPosItem = Item("Reset position", cb.ResetCornerPosition);
        var exitItem = Item("Exit", cb.RequestFarewellExit);

        menu.Items.AddRange([
            settingsItem,
            new ToolStripSeparator(),
            hideItem,
            pauseItem,
            clickThroughItem,
            resetPosItem,
            new ToolStripSeparator(),
            exitItem
        ]);

        menu.BindRefresh(() =>
        {
            bool hidden = cb.IsStageHidden();
            hideItem.Text = hidden ? "Show pet" : "Hide pet";

            pauseItem.Checked = config.PrivacyPaused;
            pauseItem.Text = config.PrivacyPaused ? "Resume input reactions" : "Pause input reactions";

            clickThroughItem.Checked = config.OfficeClickThrough;
            clickThroughItem.Text = config.OfficeClickThrough ? "Disable click-through" : "Enable click-through";
        });

        menu.RefreshMenuState();
        return menu;
    }
}
