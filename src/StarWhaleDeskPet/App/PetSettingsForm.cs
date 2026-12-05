using System.Drawing.Drawing2D;
using System.Drawing.Text;
using StarWhaleDeskPet.Core;
using StarWhaleDeskPet.Native;
using StarWhaleDeskPet.Rendering;

namespace StarWhaleDeskPet.App;

public sealed class PetSettingsForm : Form
{
    private const long ConfirmPulseWindowMs = 250;
    private static readonly int EnterKeyIndex = RawInputActivityMonitor.MapKeyIndex(0, (ushort)Keys.Enter, false);
    private static readonly int TabKeyIndex = RawInputActivityMonitor.MapKeyIndex(0, (ushort)Keys.Tab, false);
    private static readonly float[] ScaleOptions = [0.65f, 0.8f, 1.0f, 1.2f, 1.35f];

    private readonly AppConfig _config;
    private readonly CompanionService _companion;
    private readonly PetSettingsCallbacks _cb;
    private readonly bool _isWhale;
    private readonly SettingsTheme _theme;

    private readonly Font _titleFont;
    private readonly Font _subtitleFont;
    private readonly Font _sectionFont;
    private readonly Font _bodyFont;
    private readonly Font _boldBodyFont;
    private readonly Font _pillFont;
    private readonly Font _tipFont;

    private readonly Label _statsLabel;
    private readonly HeaderStatsPanel _headerCard;
    private readonly PillBadgeLabel _scaleValueBadge;
    private readonly SegmentedScaleBar _scaleBar;
    private readonly ModernToggleSwitch _alwaysOnTopSwitch;
    private readonly ModernToggleSwitch _showLabelsSwitch;
    private readonly ModernToggleSwitch _reducedMotionSwitch;
    private readonly RoundedFlatButton _pomodoroToggleButton;
    private readonly RoundedFlatButton _resetPomodoroButton;
    private readonly Label _waterReminderLabel;
    private readonly ModernToggleSwitch _waterReminderSwitch;
    private readonly RoundedFlatButton _randomActionButton;
    private readonly RoundedFlatButton _playSelectedActionButton;
    private readonly RoundedFlatButton _launchOtherButton;
    private readonly PillBadgeLabel _actionCountBadge;
    private readonly ComboBox _actionPickerCombo;
    private readonly Button[] _demoButtons;
    private IReadOnlyList<ActionClipEntry> _loadedActions = Array.Empty<ActionClipEntry>();

    private bool _syncing;
    private bool _isActivated;
    private (int KeyIndex, long TimestampMs)? _lastDemoConfirmPulse;
    private (int KeyIndex, long TimestampMs)? _pendingDemoConfirmPulse;

    internal Label StatsHeaderLabel => _statsLabel;
    internal ModernToggleSwitch AlwaysOnTopToggle => _alwaysOnTopSwitch;
    internal ModernToggleSwitch ShowKeycapLabelsToggle => _showLabelsSwitch;
    internal ModernToggleSwitch ReducedMotionToggle => _reducedMotionSwitch;
    internal ModernToggleSwitch WaterReminderToggle => _waterReminderSwitch;
    internal SegmentedScaleBar ScaleSegmentedBar => _scaleBar;
    internal PillBadgeLabel ScaleValueBadge => _scaleValueBadge;
    internal PillBadgeLabel ActionCountBadge => _actionCountBadge;

    public PetSettingsForm(AppConfig config, CompanionService companion, PetSettingsCallbacks callbacks)
    {
        _config = config;
        _companion = companion;
        _cb = callbacks;
        _isWhale = config.ActiveCharacter == PetCharacterId.Whale;
        _theme = SettingsTheme.For(_isWhale);

        string activeName = _isWhale ? "Whale" : "Astra";
        string otherName = _isWhale ? "Astra" : "Whale";

        _titleFont = new Font("Segoe UI", 12f, FontStyle.Bold);
        _subtitleFont = new Font("Segoe UI", 8.4f, FontStyle.Regular);
        _sectionFont = new Font("Segoe UI", 9.6f, FontStyle.Bold);
        _bodyFont = new Font("Segoe UI", 9.2f, FontStyle.Regular);
        _boldBodyFont = new Font("Segoe UI", 9.2f, FontStyle.Bold);
        _pillFont = new Font("Segoe UI", 8.5f, FontStyle.Bold);
        _tipFont = new Font("Segoe UI", 8.2f, FontStyle.Regular);

        Text = $"{activeName} DeskPet Settings";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Font;
        DoubleBuffered = true;
        Font = _bodyFont;
        BackColor = _theme.PageBg;
        ForeColor = _theme.TextPrimary;
        ClientSize = new Size(444, 590);
        TopMost = _config.AlwaysOnTop;

        _statsLabel = new Label { Visible = false, AutoSize = true };
        Controls.Add(_statsLabel);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(16, 14, 16, 10),
            BackColor = _theme.PageBg
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 78));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 174));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 120));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 170));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _headerCard = new HeaderStatsPanel(
            _isWhale,
            activeName,
            _theme,
            _titleFont,
            _subtitleFont,
            _pillFont)
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, 10)
        };
        root.Controls.Add(_headerCard, 0, 0);

        var appearanceCard = CreateSectionCard("Appearance");
        _scaleValueBadge = new PillBadgeLabel(_theme.AccentSoft, _theme.HeaderBorder, _theme.AccentText, _pillFont)
        {
            Text = "Current 100%",
            Location = new Point(312, 8),
            Size = new Size(84, 21)
        };
        appearanceCard.Controls.Add(_scaleValueBadge);

        var scaleHint = new Label
        {
            Text = "Scale",
            AutoSize = true,
            Location = new Point(16, 40),
            ForeColor = _theme.TextSecondary,
            BackColor = Color.Transparent,
            Font = _bodyFont
        };
        appearanceCard.Controls.Add(scaleHint);

        _scaleBar = new SegmentedScaleBar(ScaleOptions, _theme, _bodyFont, _boldBodyFont)
        {
            Location = new Point(90, 33),
            Size = new Size(306, 30)
        };
        _scaleBar.ScaleSelected += scaleValue =>
        {
            if (_syncing) return;
            _cb.SetScale(scaleValue);
            RefreshState();
        };
        appearanceCard.Controls.Add(_scaleBar);

        _alwaysOnTopSwitch = AddToggleRow(
            appearanceCard,
            "Always on top",
            y: 74,
            onToggled: checkedVal =>
            {
                if (_syncing) return;
                _cb.SetAlwaysOnTop(checkedVal);
                TopMost = _config.AlwaysOnTop;
                RefreshState();
            },
            out _);

        _showLabelsSwitch = AddToggleRow(
            appearanceCard,
            "Show key labels",
            y: 102,
            onToggled: checkedVal =>
            {
                if (_syncing) return;
                _cb.SetShowKeycapLabels(checkedVal);
                RefreshState();
            },
            out _);

        _reducedMotionSwitch = AddToggleRow(
            appearanceCard,
            "Reduce motion / save power",
            y: 130,
            onToggled: checkedVal =>
            {
                if (_syncing) return;
                _cb.SetReducedMotion(checkedVal);
                RefreshState();
            },
            out _);

        root.Controls.Add(appearanceCard, 0, 1);

        var companionCard = CreateSectionCard("Focus and reminders");
        _pomodoroToggleButton = CreateButton("Start focus timer", ButtonVisualStyle.Soft, new Point(16, 34), new Size(236, 32));
        _pomodoroToggleButton.Click += (_, _) =>
        {
            if (_syncing) return;
            _cb.TogglePomodoro(!_companion.IsPomodoroRunning);
            RefreshState();
        };

        _resetPomodoroButton = CreateButton("Reset timer", ButtonVisualStyle.Secondary, new Point(260, 34), new Size(136, 32));
        _resetPomodoroButton.Click += (_, _) =>
        {
            if (_syncing) return;
            _cb.ResetPomodoro();
            RefreshState();
        };

        _waterReminderSwitch = AddToggleRow(
            companionCard,
            $"Water and eye breaks ({_config.WaterReminderMinutes} min)",
            y: 76,
            onToggled: checkedVal =>
            {
                if (_syncing) return;
                _cb.ToggleWaterReminder(checkedVal);
                RefreshState();
            },
            out _waterReminderLabel);

        companionCard.Controls.AddRange([_pomodoroToggleButton, _resetPomodoroButton]);
        root.Controls.Add(companionCard, 0, 2);

        var actionCard = CreateSectionCard("Animation library");
        _actionCountBadge = new PillBadgeLabel(_theme.AccentSoft, _theme.HeaderBorder, _theme.AccentText, _pillFont)
        {
            Text = "0 loaded",
            Location = new Point(304, 10),
            Size = new Size(92, 22)
        };
        actionCard.Controls.Add(_actionCountBadge);

        _randomActionButton = CreateButton("Play a random action", ButtonVisualStyle.Primary, new Point(16, 38), new Size(380, 34));
        _randomActionButton.Click += (_, _) => _cb.TriggerRandomIdleActionDemo();

        _actionPickerCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = 24,
            Location = new Point(16, 80),
            Size = new Size(256, 30),
            Font = _bodyFont,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(248, 250, 254),
            ForeColor = _theme.TextPrimary
        };
        _actionPickerCombo.DrawItem += OnDrawActionComboItem;

        _playSelectedActionButton = CreateButton("Play selected", ButtonVisualStyle.Soft, new Point(280, 79), new Size(116, 30));
        _playSelectedActionButton.Click += (_, _) =>
        {
            int idx = _actionPickerCombo.SelectedIndex;
            if (idx >= 0 && idx < _loadedActions.Count)
            {
                _cb.TriggerExternalActionDemo?.Invoke(_loadedActions[idx].ActionId);
            }
        };

        _launchOtherButton = CreateButton($"Launch {otherName} in a separate window", ButtonVisualStyle.Secondary, new Point(16, 118), new Size(380, 30));
        _launchOtherButton.Click += (_, _) => _cb.LaunchOtherCharacter();

        _demoButtons = [_randomActionButton, _playSelectedActionButton];
        actionCard.Controls.AddRange([_randomActionButton, _actionPickerCombo, _playSelectedActionButton, _launchOtherButton]);
        root.Controls.Add(actionCard, 0, 3);

        var footerTip = new Label
        {
            Text = "Double-click for a new action. Auto-play runs every 2 minutes.",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = _tipFont,
            ForeColor = Color.FromArgb(124, 134, 156),
            BackColor = Color.Transparent
        };
        root.Controls.Add(footerTip, 0, 4);

        Controls.Add(root);
        RefreshState();
    }

    public void RefreshState()
    {
        if (IsDisposed) return;

        _syncing = true;
        try
        {
            RefreshHudText(_config.TodayStats.TotalKeystrokes, _config.TodayStats.Happiness);

            _scaleBar.SetSelectedScale(_config.Scale);
            _scaleValueBadge.Text = $"Current {MathF.Round(_config.Scale * 100f)}%";
            _alwaysOnTopSwitch.Checked = _config.AlwaysOnTop;
            _showLabelsSwitch.Checked = _config.ShowKeycapLabels;
            _reducedMotionSwitch.Checked = _config.ReducedMotion;
            TopMost = _config.AlwaysOnTop;

            _pomodoroToggleButton.Text = _companion.IsPomodoroRunning
                ? $"Stop timer ({_config.PomodoroWorkMinutes}m/{_config.PomodoroBreakMinutes}m)"
                : $"Start timer ({_config.PomodoroWorkMinutes}m focus)";
            _waterReminderSwitch.Checked = _config.WaterReminderEnabled;
            _waterReminderLabel.Text = $"Water and eye breaks ({_config.WaterReminderMinutes} min)";

            RefreshActionLibraryControls();
        }
        finally
        {
            _syncing = false;
        }
    }

    private void RefreshActionLibraryControls()
    {
        var catalog = _cb.GetActionCatalog?.Invoke() ?? Array.Empty<ActionClipEntry>();
        string? previousId = _actionPickerCombo.SelectedIndex >= 0 && _actionPickerCombo.SelectedIndex < _loadedActions.Count
            ? _loadedActions[_actionPickerCombo.SelectedIndex].ActionId
            : null;
        _loadedActions = catalog;
        _actionCountBadge.Text = $"{catalog.Count} loaded";

        _actionPickerCombo.BeginUpdate();
        try
        {
            _actionPickerCombo.Items.Clear();
            if (catalog.Count == 0)
            {
                _actionPickerCombo.Items.Add("No animation clips found");
                _actionPickerCombo.SelectedIndex = 0;
                _actionPickerCombo.Enabled = false;
                _playSelectedActionButton.Enabled = false;
            }
            else
            {
                int restoreIndex = 0;
                for (int i = 0; i < catalog.Count; i++)
                {
                    var entry = catalog[i];
                    _actionPickerCombo.Items.Add(FormatFriendlyActionDisplayName(entry));
                    if (previousId is not null && string.Equals(entry.ActionId, previousId, StringComparison.OrdinalIgnoreCase))
                    {
                        restoreIndex = i;
                    }
                }
                _actionPickerCombo.SelectedIndex = restoreIndex;
                _actionPickerCombo.Enabled = true;
                _playSelectedActionButton.Enabled = true;
            }
        }
        finally
        {
            _actionPickerCombo.EndUpdate();
        }
    }

    internal static string FormatFriendlyActionDisplayName(in ActionClipEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.DisplayName) &&
            !string.Equals(entry.DisplayName, entry.ActionId, StringComparison.OrdinalIgnoreCase))
        {
            return entry.DisplayName;
        }
        return ActionClipLibrary.ResolveDisplayName(entry.ActionId);
    }

    internal void RefreshHud(in CompanionHudSnapshot hud) => RefreshHudText(hud.TodayKeystrokes, hud.Happiness);

    private bool IsDemoButtonFocused =>
        Visible && !IsDisposed && ActiveControl is Button btn && Array.IndexOf(_demoButtons, btn) >= 0;

    internal bool IsDemoConfirmPulse(in AnonymousInputPulse pulse)
    {
        int keyIndex = pulse.KeyIndex;
        if (_isActivated && Visible && !IsDisposed && keyIndex == TabKeyIndex)
        {
            return true;
        }

        bool isConfirmKey = keyIndex == EnterKeyIndex || keyIndex == KeyboardLayout63.SpaceKeyIndex;
        if (!isConfirmKey) return false;

        if (_isActivated && IsDemoButtonFocused)
        {
            _lastDemoConfirmPulse = (keyIndex, pulse.TimestampMs);
            if (_pendingDemoConfirmPulse is { } paired && paired.KeyIndex == keyIndex)
            {
                _pendingDemoConfirmPulse = null;
            }
            return true;
        }

        if (_pendingDemoConfirmPulse is { } pending && pending.KeyIndex == keyIndex &&
            pulse.TimestampMs - pending.TimestampMs is >= 0 and <= ConfirmPulseWindowMs)
        {
            _pendingDemoConfirmPulse = null;
            return true;
        }

        return false;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if ((keyData == Keys.Enter || keyData == Keys.Space) && IsDemoButtonFocused)
        {
            int keyIndex = keyData == Keys.Enter ? EnterKeyIndex : KeyboardLayout63.SpaceKeyIndex;
            long nowMs = Environment.TickCount64;
            bool pulseAlreadySeen = _lastDemoConfirmPulse is { } last && last.KeyIndex == keyIndex &&
                nowMs - last.TimestampMs is >= 0 and <= ConfirmPulseWindowMs;
            _lastDemoConfirmPulse = null;
            if (!pulseAlreadySeen)
            {
                _pendingDemoConfirmPulse = (keyIndex, nowMs);
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnActivated(EventArgs e)
    {
        _isActivated = true;
        base.OnActivated(e);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        _isActivated = false;
        _lastDemoConfirmPulse = null;
        base.OnDeactivate(e);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        if (!Visible)
        {
            _isActivated = false;
            _lastDemoConfirmPulse = null;
        }
        base.OnVisibleChanged(e);
    }

    private void RefreshHudText(int keystrokes, int happiness)
    {
        if (IsDisposed) return;
        _statsLabel.Text = $"Keys today: {keystrokes} · Happiness: {happiness}%";
        _headerCard.UpdateStats(keystrokes, happiness);
    }

    private RoundedCardPanel CreateSectionCard(string title)
    {
        var panel = new RoundedCardPanel(_theme.CardBg, _theme.CardBorder, 12)
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, 10)
        };
        var titleLbl = new Label
        {
            Text = title,
            Font = _sectionFont,
            ForeColor = _theme.AccentText,
            BackColor = Color.Transparent,
            AutoSize = true,
            Location = new Point(16, 10)
        };
        panel.Controls.Add(titleLbl);
        return panel;
    }

    private ModernToggleSwitch AddToggleRow(
        Control parent,
        string labelText,
        int y,
        Action<bool> onToggled,
        out Label rowLabel)
    {
        var lbl = new Label
        {
            Text = labelText,
            AutoSize = true,
            Location = new Point(16, y + 2),
            ForeColor = _theme.TextPrimary,
            BackColor = Color.Transparent,
            Font = _bodyFont,
            Cursor = Cursors.Hand
        };
        var sw = new ModernToggleSwitch(_theme.Accent, _theme.AccentHover)
        {
            Location = new Point(354, y),
            Size = new Size(42, 22),
            AccessibleName = labelText
        };
        sw.CheckedChanged += (_, _) => onToggled(sw.Checked);
        lbl.Click += (_, _) => sw.Toggle();

        parent.Controls.Add(lbl);
        parent.Controls.Add(sw);
        rowLabel = lbl;
        return sw;
    }

    private RoundedFlatButton CreateButton(string text, ButtonVisualStyle style, Point location, Size size) =>
        new(_theme, style, style == ButtonVisualStyle.Primary ? _boldBodyFont : _bodyFont)
        {
            Text = text,
            Location = location,
            Size = size
        };

    private void OnDrawActionComboItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _actionPickerCombo.Items.Count) return;

        bool selected = (e.State & DrawItemState.Selected) != 0;
        bool disabled = (e.State & DrawItemState.Disabled) != 0;
        Color bg = disabled
            ? Color.FromArgb(245, 247, 251)
            : (selected ? _theme.AccentSoft : Color.White);
        Color fg = disabled
            ? Color.FromArgb(148, 156, 174)
            : (selected ? _theme.AccentText : _theme.TextPrimary);

        using var bgBrush = new SolidBrush(bg);
        e.Graphics.FillRectangle(bgBrush, e.Bounds);

        string text = _actionPickerCombo.Items[e.Index]?.ToString() ?? string.Empty;
        var textRect = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 12), e.Bounds.Height);
        TextRenderer.DrawText(
            e.Graphics,
            text,
            _bodyFont,
            textRect,
            fg,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _titleFont.Dispose();
            _subtitleFont.Dispose();
            _sectionFont.Dispose();
            _bodyFont.Dispose();
            _boldBodyFont.Dispose();
            _pillFont.Dispose();
            _tipFont.Dispose();
        }
        base.Dispose(disposing);
    }

    internal readonly record struct SettingsTheme(
        Color PageBg,
        Color HeaderBg,
        Color HeaderBorder,
        Color CardBg,
        Color CardBorder,
        Color Accent,
        Color AccentHover,
        Color AccentPress,
        Color AccentSoft,
        Color AccentText,
        Color TextPrimary,
        Color TextSecondary,
        Color GoldAccent,
        Color GoldSoft,
        Color GoldBorder)
    {
        public static SettingsTheme For(bool isWhale) => isWhale
            ? new SettingsTheme(
                PageBg: Color.FromArgb(243, 248, 254),
                HeaderBg: Color.FromArgb(231, 243, 255),
                HeaderBorder: Color.FromArgb(186, 216, 250),
                CardBg: Color.White,
                CardBorder: Color.FromArgb(218, 230, 245),
                Accent: Color.FromArgb(41, 121, 228),
                AccentHover: Color.FromArgb(30, 103, 202),
                AccentPress: Color.FromArgb(22, 84, 172),
                AccentSoft: Color.FromArgb(226, 240, 255),
                AccentText: Color.FromArgb(24, 86, 174),
                TextPrimary: Color.FromArgb(32, 42, 62),
                TextSecondary: Color.FromArgb(92, 104, 128),
                GoldAccent: Color.FromArgb(186, 120, 18),
                GoldSoft: Color.FromArgb(255, 247, 228),
                GoldBorder: Color.FromArgb(244, 218, 164))
            : new SettingsTheme(
                PageBg: Color.FromArgb(248, 245, 254),
                HeaderBg: Color.FromArgb(242, 235, 255),
                HeaderBorder: Color.FromArgb(212, 192, 248),
                CardBg: Color.White,
                CardBorder: Color.FromArgb(229, 220, 246),
                Accent: Color.FromArgb(123, 80, 214),
                AccentHover: Color.FromArgb(104, 62, 196),
                AccentPress: Color.FromArgb(86, 46, 174),
                AccentSoft: Color.FromArgb(239, 231, 255),
                AccentText: Color.FromArgb(88, 48, 174),
                TextPrimary: Color.FromArgb(36, 34, 58),
                TextSecondary: Color.FromArgb(100, 94, 126),
                GoldAccent: Color.FromArgb(184, 126, 20),
                GoldSoft: Color.FromArgb(255, 247, 224),
                GoldBorder: Color.FromArgb(242, 214, 146));
    }

    internal enum ButtonVisualStyle { Primary, Soft, Secondary }

    internal sealed class RoundedCardPanel : Panel
    {
        private readonly Color _fillColor;
        private readonly Color _borderColor;
        private readonly int _radius;

        public RoundedCardPanel(Color fillColor, Color borderColor, int radius = 12)
        {
            _fillColor = fillColor;
            _borderColor = borderColor;
            _radius = radius;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = fillColor;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color outerBg = Parent?.BackColor ?? Color.FromArgb(245, 248, 253);
            using var outerBrush = new SolidBrush(outerBg);
            g.FillRectangle(outerBrush, ClientRectangle);

            if (Width <= 2 || Height <= 2) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var cardRect = new Rectangle(0, 0, Width - 1, Height - 1);
            using var path = PetMenuRenderer.CreateRoundedRect(cardRect, _radius);
            using var fillBrush = new SolidBrush(_fillColor);
            using var borderPen = new Pen(_borderColor, 1f);
            g.FillPath(fillBrush, path);
            g.DrawPath(borderPen, path);
        }
    }

    private sealed class HeaderStatsPanel : Panel
    {
        private readonly bool _isWhale;
        private readonly string _roleName;
        private readonly SettingsTheme _theme;
        private readonly Font _titleFont;
        private readonly Font _subtitleFont;
        private readonly Font _pillFont;
        private int _keystrokes;
        private int _happiness = 60;

        public HeaderStatsPanel(
            bool isWhale,
            string roleName,
            SettingsTheme theme,
            Font titleFont,
            Font subtitleFont,
            Font pillFont)
        {
            _isWhale = isWhale;
            _roleName = roleName;
            _theme = theme;
            _titleFont = titleFont;
            _subtitleFont = subtitleFont;
            _pillFont = pillFont;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        }

        public void UpdateStats(int keystrokes, int happiness)
        {
            if (_keystrokes == keystrokes && _happiness == happiness) return;
            _keystrokes = keystrokes;
            _happiness = happiness;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color outerBg = Parent?.BackColor ?? _theme.PageBg;
            using var outerBrush = new SolidBrush(outerBg);
            g.FillRectangle(outerBrush, ClientRectangle);

            if (Width <= 4 || Height <= 4) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            var cardRect = new Rectangle(0, 0, Width - 1, Height - 1);
            using var cardPath = PetMenuRenderer.CreateRoundedRect(cardRect, 12);
            using var cardBrush = new SolidBrush(_theme.HeaderBg);
            using var cardPen = new Pen(_theme.HeaderBorder, 1f);
            g.FillPath(cardBrush, cardPath);
            g.DrawPath(cardPen, cardPath);

            var emblemRect = new Rectangle(14, (Height - 40) / 2, 40, 40);
            using var emblemBrush = new SolidBrush(_theme.Accent);
            g.FillEllipse(emblemBrush, emblemRect);
            DrawRoleGlyph(g, emblemRect, _isWhale);

            var titleRect = new Rectangle(64, 13, 150, 24);
            TextRenderer.DrawText(g, _roleName, _titleFont, titleRect, _theme.AccentText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            var subRect = new Rectangle(64, 37, 156, 18);
            TextRenderer.DrawText(g, "Animated desktop pet", _subtitleFont, subRect, _theme.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            var keysPill = new Rectangle(Width - 178, 11, 164, 21);
            DrawStatPill(g, keysPill, $"Keys: {_keystrokes}", Color.White, _theme.HeaderBorder, _theme.AccentText);

            var happyPill = new Rectangle(Width - 178, 36, 164, 21);
            DrawStatPill(g, happyPill, $"Happy: {_happiness}%", _theme.GoldSoft, _theme.GoldBorder, _theme.GoldAccent);
        }

        private void DrawStatPill(Graphics g, Rectangle rect, string text, Color fill, Color border, Color textColor)
        {
            using var path = PetMenuRenderer.CreateRoundedRect(rect, rect.Height / 2);
            using var brush = new SolidBrush(fill);
            using var pen = new Pen(border, 1f);
            g.FillPath(brush, path);
            g.DrawPath(pen, path);
            TextRenderer.DrawText(g, text, _pillFont, rect, textColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        private static void DrawRoleGlyph(Graphics g, Rectangle badge, bool isWhale)
        {
            float cx = badge.Left + badge.Width * 0.5f;
            float cy = badge.Top + badge.Height * 0.5f;
            if (isWhale)
            {
                using var whiteBrush = new SolidBrush(Color.White);
                g.FillEllipse(whiteBrush, cx - 10f, cy - 6f, 16f, 13f);
                PointF[] tail =
                [
                    new(cx + 4f, cy + 1f),
                    new(cx + 12f, cy - 6f),
                    new(cx + 10f, cy + 1f),
                    new(cx + 12f, cy + 6f)
                ];
                g.FillPolygon(whiteBrush, tail);
                using var eyeBrush = new SolidBrush(Color.FromArgb(41, 121, 228));
                g.FillEllipse(eyeBrush, cx - 6.5f, cy - 1.5f, 3f, 3f);
            }
            else
            {
                PointF[] star =
                [
                    new(cx, cy - 11f),
                    new(cx + 3.4f, cy - 3.4f),
                    new(cx + 11f, cy),
                    new(cx + 3.4f, cy + 3.4f),
                    new(cx, cy + 11f),
                    new(cx - 3.4f, cy + 3.4f),
                    new(cx - 11f, cy),
                    new(cx - 3.4f, cy - 3.4f)
                ];
                using var starBrush = new SolidBrush(Color.FromArgb(255, 232, 166));
                g.FillPolygon(starBrush, star);
            }
        }
    }

    internal sealed class PillBadgeLabel : Control
    {
        private readonly Color _fill;
        private readonly Color _border;
        private readonly Color _textColor;

        public PillBadgeLabel(Color fill, Color border, Color textColor, Font font)
        {
            _fill = fill;
            _border = border;
            _textColor = textColor;
            Font = font;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color outerBg = Parent?.BackColor ?? Color.White;
            using var outer = new SolidBrush(outerBg);
            g.FillRectangle(outer, ClientRectangle);

            if (Width <= 4 || Height <= 4) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using var path = PetMenuRenderer.CreateRoundedRect(rect, rect.Height / 2);
            using var fillBrush = new SolidBrush(_fill);
            using var borderPen = new Pen(_border, 1f);
            g.FillPath(fillBrush, path);
            g.DrawPath(borderPen, path);

            TextRenderer.DrawText(g, Text, Font, rect, _textColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class ModernToggleSwitch : Control
    {
        private readonly Color _accentOn;
        private readonly Color _accentHover;
        private bool _checked;
        private bool _hovered;

        public event EventHandler? CheckedChanged;

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Checked
        {
            get => _checked;
            set
            {
                if (_checked == value) return;
                _checked = value;
                Invalidate();
                CheckedChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public ModernToggleSwitch(Color accentOn, Color accentHover)
        {
            _accentOn = accentOn;
            _accentHover = accentHover;
            TabStop = true;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        }

        public void Toggle() => Checked = !Checked;

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            Focus();
            Toggle();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode is Keys.Space or Keys.Enter)
            {
                Toggle();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            base.OnKeyDown(e);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hovered = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hovered = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            Invalidate();
            base.OnGotFocus(e);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            Invalidate();
            base.OnLostFocus(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color outerBg = Parent?.BackColor ?? Color.White;
            using var bg = new SolidBrush(outerBg);
            g.FillRectangle(bg, ClientRectangle);

            if (Width < 16 || Height < 12) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var trackRect = new Rectangle(1, 1, Width - 3, Height - 3);
            Color trackColor = _checked
                ? (_hovered ? _accentHover : _accentOn)
                : (_hovered ? Color.FromArgb(186, 198, 216) : Color.FromArgb(204, 213, 228));

            using var trackPath = PetMenuRenderer.CreateRoundedRect(trackRect, trackRect.Height / 2);
            using var trackBrush = new SolidBrush(trackColor);
            g.FillPath(trackBrush, trackPath);

            if (Focused)
            {
                using var focusPen = new Pen(Color.FromArgb(150, _accentOn), 1.5f);
                g.DrawPath(focusPen, trackPath);
            }

            int knobSize = Math.Max(10, trackRect.Height - 4);
            int knobX = _checked ? (trackRect.Right - knobSize - 2) : (trackRect.Left + 2);
            int knobY = trackRect.Top + (trackRect.Height - knobSize) / 2;
            var knobRect = new Rectangle(knobX, knobY, knobSize, knobSize);

            using var shadowBrush = new SolidBrush(Color.FromArgb(28, 18, 28, 48));
            g.FillEllipse(shadowBrush, knobRect.X, knobRect.Y + 1, knobRect.Width, knobRect.Height);
            using var knobBrush = new SolidBrush(Color.White);
            g.FillEllipse(knobBrush, knobRect);
        }
    }

    internal sealed class SegmentedScaleBar : Control
    {
        private readonly float[] _options;
        private readonly string[] _labels;
        private readonly SettingsTheme _theme;
        private readonly Font _normalFont;
        private readonly Font _selectedFont;
        private float _currentScale = 1.0f;
        private int _selectedIndex = 2;
        private int _hoverIndex = -1;

        public event Action<float>? ScaleSelected;
        public int SelectedIndex => _selectedIndex;
        public float SelectedScale => _selectedIndex >= 0 ? _options[_selectedIndex] : _currentScale;

        public SegmentedScaleBar(float[] options, SettingsTheme theme, Font normalFont, Font selectedFont)
        {
            _options = options;
            _labels = options
                .Select(static v => MathF.Abs(v - 0.65f) < 0.01f ? "65%" : $"{MathF.Round(v * 100f)}%")
                .ToArray();
            _theme = theme;
            _normalFont = normalFont;
            _selectedFont = selectedFont;
            TabStop = true;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        }

        public void SetSelectedScale(float scale)
        {
            _currentScale = scale;
            int matched = Array.IndexOf(_options, scale);
            if (_selectedIndex != matched)
            {
                _selectedIndex = matched;
                Invalidate();
            }
        }

        internal void SelectIndex(int index)
        {
            if (index < 0 || index >= _options.Length) return;
            _selectedIndex = index;
            _currentScale = _options[index];
            Invalidate();
            ScaleSelected?.Invoke(_options[index]);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int idx = HitSegment(e.X);
            if (idx != _hoverIndex)
            {
                _hoverIndex = idx;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_hoverIndex != -1)
            {
                _hoverIndex = -1;
                Invalidate();
            }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                Focus();
                int idx = HitSegment(e.X);
                if (idx >= 0) SelectIndex(idx);
            }
            base.OnMouseDown(e);
        }

        protected override bool IsInputKey(Keys keyData) =>
            keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left)
            {
                int target = _selectedIndex < 0 ? _options.Length - 1 : _selectedIndex - 1;
                if (target >= 0) SelectIndex(target);
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Right)
            {
                int target = _selectedIndex < 0 ? 0 : _selectedIndex + 1;
                if (target < _options.Length) SelectIndex(target);
                e.Handled = true;
            }
            base.OnKeyDown(e);
        }

        private int HitSegment(int x)
        {
            if (Width <= 6 || _options.Length == 0) return -1;
            int innerW = Width - 6;
            int idx = (int)Math.Floor((x - 3) * (double)_options.Length / innerW);
            return Math.Clamp(idx, 0, _options.Length - 1);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color outerBg = Parent?.BackColor ?? Color.White;
            using var bg = new SolidBrush(outerBg);
            g.FillRectangle(bg, ClientRectangle);

            if (Width <= 10 || Height <= 10) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var trackRect = new Rectangle(0, 0, Width - 1, Height - 1);
            using var trackPath = PetMenuRenderer.CreateRoundedRect(trackRect, 10);
            using var trackBrush = new SolidBrush(Color.FromArgb(238, 242, 249));
            using var trackPen = new Pen(Color.FromArgb(218, 226, 240), 1f);
            g.FillPath(trackBrush, trackPath);
            g.DrawPath(trackPen, trackPath);

            int innerLeft = 3;
            int innerTop = 3;
            int innerHeight = Height - 6;
            float segW = (Width - 6f) / _options.Length;

            for (int i = 0; i < _options.Length; i++)
            {
                int x0 = innerLeft + (int)MathF.Round(i * segW);
                int x1 = innerLeft + (int)MathF.Round((i + 1) * segW);
                var segRect = new Rectangle(x0, innerTop, Math.Max(1, x1 - x0), innerHeight);

                bool isSelected = i == _selectedIndex;
                bool isHover = !isSelected && i == _hoverIndex;
                if (isSelected || isHover)
                {
                    using var pillPath = PetMenuRenderer.CreateRoundedRect(segRect, 7);
                    using var pillBrush = new SolidBrush(isSelected ? _theme.Accent : Color.FromArgb(226, 233, 244));
                    g.FillPath(pillBrush, pillPath);
                }

                TextRenderer.DrawText(
                    g,
                    _labels[i],
                    isSelected ? _selectedFont : _normalFont,
                    segRect,
                    isSelected ? Color.White : _theme.TextPrimary,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }
    }

    internal sealed class RoundedFlatButton : Button
    {
        private readonly SettingsTheme _theme;
        private readonly ButtonVisualStyle _style;
        private bool _hovered;
        private bool _pressed;

        public RoundedFlatButton(SettingsTheme theme, ButtonVisualStyle style, Font font)
        {
            _theme = theme;
            _style = style;
            Font = font;
            Cursor = Cursors.Hand;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hovered = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hovered = false;
            _pressed = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs mevent)
        {
            if (mevent.Button == MouseButtons.Left)
            {
                _pressed = true;
                Invalidate();
            }
            base.OnMouseDown(mevent);
        }

        protected override void OnMouseUp(MouseEventArgs mevent)
        {
            _pressed = false;
            Invalidate();
            base.OnMouseUp(mevent);
        }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            var g = pevent.Graphics;
            Color outerBg = Parent?.BackColor ?? Color.White;
            using var outer = new SolidBrush(outerBg);
            g.FillRectangle(outer, ClientRectangle);

            if (Width <= 4 || Height <= 4) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color fill, border, fg;
            if (!Enabled)
            {
                fill = Color.FromArgb(242, 244, 249);
                border = Color.FromArgb(224, 230, 240);
                fg = Color.FromArgb(156, 164, 180);
            }
            else if (_style == ButtonVisualStyle.Primary)
            {
                fill = _pressed ? _theme.AccentPress : (_hovered ? _theme.AccentHover : _theme.Accent);
                border = fill;
                fg = Color.White;
            }
            else if (_style == ButtonVisualStyle.Soft)
            {
                fill = _pressed
                    ? _theme.HeaderBorder
                    : (_hovered ? _theme.HeaderBg : _theme.AccentSoft);
                border = _theme.HeaderBorder;
                fg = _theme.AccentText;
            }
            else
            {
                fill = _pressed
                    ? Color.FromArgb(230, 236, 246)
                    : (_hovered ? Color.FromArgb(238, 243, 250) : Color.FromArgb(246, 248, 253));
                border = Color.FromArgb(212, 220, 236);
                fg = _theme.TextPrimary;
            }

            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using var path = PetMenuRenderer.CreateRoundedRect(rect, 9);
            using var fillBrush = new SolidBrush(fill);
            using var borderPen = new Pen(Focused && Enabled ? _theme.Accent : border, Focused && Enabled ? 1.4f : 1f);
            g.FillPath(fillBrush, path);
            g.DrawPath(borderPen, path);

            TextRenderer.DrawText(
                g,
                Text,
                Font,
                rect,
                fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }
}
