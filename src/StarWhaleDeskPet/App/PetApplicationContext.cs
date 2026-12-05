using System.Diagnostics;
using System.Drawing;
using StarWhaleDeskPet.Core;
using StarWhaleDeskPet.Native;
using StarWhaleDeskPet.Rendering;

namespace StarWhaleDeskPet.App;

public sealed class PetApplicationContext : ApplicationContext
{
    private readonly AppConfig _config;
    private readonly string _configPath;
    private readonly BoundedInputAggregator _aggregator = new();
    private readonly AssetManager _assets = new();
    private readonly StageRenderer _renderer;
    private readonly StageDirector _director;
    private readonly NativeStageHost _stageHost = new();
    private readonly RawInputActivityMonitor _inputMonitor = new();
    private readonly NotifyIcon _trayIcon;
    private readonly PetContextMenu _menu;
    private readonly PetSettingsCallbacks _settingsCallbacks;
    private PetSettingsForm? _settingsForm;
    private readonly Form _menuOwner = new()
    {
        AutoScaleMode = AutoScaleMode.None,
        FormBorderStyle = FormBorderStyle.None,
        ShowInTaskbar = false,
        StartPosition = FormStartPosition.Manual,
        Size = new Size(1, 1),
        Opacity = 0.01,
        TopMost = true
    };
    private readonly Icon _iconResource;
    private readonly System.Windows.Forms.Timer _frameTimer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private long _lastTickMs;
    private int _sleepFrameDivider;
    private bool _exiting;
    private bool _disposed;
    private CharacterVisualPose? _lastPrimaryPose;
    private (int Keystrokes, int Happiness) _lastSettingsHud;
    private readonly int? _smokeTestMs;
    private float _lastStageW;
    private float _lastStageH;
    private ScreenAnchorPlacement? _lastDragAnchor;
    private float _currentStageOpacity = 1f;
    private float _edgeOffsetX;
    private float _edgeOffsetY;
    private Point _lastAppliedVisualOffset;
    private float _edgeWakeHoldSec;
    private bool _isDraggingStage;
    private bool _isStageHidden;
    private HoverVanishState _hoverVanish;
    private IReadOnlyList<HitRegionRect> _lastHitRegions = Array.Empty<HitRegionRect>();

    internal bool IsStageHidden => _isStageHidden;
    internal PetSettingsForm? ActiveSettingsForm => _settingsForm is { IsDisposed: false } form ? form : null;

    public PetApplicationContext(AppConfig config, string configPath, int? smokeTestMs = null)
    {
        _config = config;
        _configPath = configPath;
        _smokeTestMs = smokeTestMs;

        _config.StageMode = StageMode.Single;
        _config.Normalize();

        string assetsDir = ResolveAssetsDirectory();
        _assets.LoadFromDirectory(assetsDir);

        _renderer = new StageRenderer(_assets);
        _director = new StageDirector(_config, persistConfig: SaveConfigSafely);
        _director.SyncExternalActionPool(
            PetCharacterId.Whale,
            _assets.GetExternalActionIds(PetCharacterId.Whale),
            id => _assets.GetOrLoadActionClip(PetCharacterId.Whale, id)?.TotalDurationSec);
        _director.SyncExternalActionPool(
            PetCharacterId.Astra,
            _assets.GetExternalActionIds(PetCharacterId.Astra),
            id => _assets.GetOrLoadActionClip(PetCharacterId.Astra, id)?.TotalDurationSec);

        _lastStageW = _director.CurrentStageDipWidth;
        _lastStageH = _director.CurrentStageDipHeight;

        _stageHost.InitializeStage(
            _lastStageW,
            _lastStageH,
            _config.AnchorScreenDeviceName,
            _config.MarginRightDip,
            _config.MarginBottomDip,
            _config.AlwaysOnTop);

        _stageHost.EdgeSnapEnabled = _config.EdgeSnapEnabled;
        _hoverVanish.ResetHold(_config.Opacity);
        _stageHost.SetClickThrough(_config.OfficeClickThrough);
        _currentStageOpacity = _hoverVanish.Opacity;
        _stageHost.InteractionOccurred += OnHostInteraction;

        _aggregator.SetPrivacyPaused(_config.PrivacyPaused);
        _inputMonitor.SetPrivacyPaused(_config.PrivacyPaused);

        _settingsCallbacks = new PetSettingsCallbacks
        {
            LaunchOtherCharacter = HandleLaunchOtherCharacter,
            SetScale = HandleSetScale,
            SetAlwaysOnTop = HandleSetAlwaysOnTop,
            SetShowKeycapLabels = HandleSetShowKeycapLabels,
            SetReducedMotion = HandleSetReducedMotion,
            TogglePomodoro = HandleTogglePomodoro,
            ResetPomodoro = HandleResetPomodoro,
            ToggleWaterReminder = HandleToggleWaterReminder,
            TriggerRandomIdleActionDemo = () => QueueDemoEnsuringVisible(PendingMenuDemoKind.RandomIdleAction),
            GetActionCatalog = () => _assets.GetPlayableActionCatalog(_config.ActiveCharacter),
            TriggerExternalActionDemo = QueueExternalActionEnsuringVisible
        };

        var menuCallbacks = new PetMenuCallbacks
        {
            OpenSettings = () => _ = ShowOrActivateSettingsForm(),
            IsStageHidden = () => _isStageHidden,
            ToggleStageHidden = HandleToggleStageHidden,
            TogglePrivacyPaused = HandleTogglePrivacyPaused,
            ToggleClickThrough = HandleToggleClickThrough,
            ResetCornerPosition = HandleResetCornerPosition,
            RequestFarewellExit = RequestFarewellAndExit
        };

        string petName = _config.ActiveCharacter == PetCharacterId.Whale ? "Whale DeskPet" : "Astra DeskPet";
        _menu = PetMenuFactory.BuildMenu(_config, menuCallbacks, SetMenuSuspended);
        _ = _menuOwner.Handle;
        _menu.Opening += (_, e) => e.Cancel |= _exiting || _disposed || _director.IsFarewellRunning;

        _inputMonitor.PulseReceived += pulse =>
        {
            bool isUiConfirmOrNav = _menu.IsMenuInputPulse(pulse) ||
                (_settingsForm is { IsDisposed: false } sf && sf.IsDemoConfirmPulse(pulse));
            _aggregator.Enqueue(pulse with { IsMenuConfirmOrNav = isUiConfirmOrNav });
        };
        _inputMonitor.Start();

        _iconResource = TrayIconHelper.CreateTrayIcon(assetsDir, _config.ActiveCharacter);
        _trayIcon = new NotifyIcon
        {
            Icon = _iconResource,
            Text = BuildTrayText(petName),
            ContextMenuStrip = _menu,
            Visible = true
        };
        _trayIcon.MouseDoubleClick += (_, e) => HandleTrayMouseDoubleClick(e.Button);

        RenderAndPresentFrame(0.016f);

        _lastTickMs = _clock.ElapsedMilliseconds;
        _frameTimer = new System.Windows.Forms.Timer { Interval = 16 };
        _frameTimer.Tick += OnFrameTick;
        _frameTimer.Start();
    }

    private void OnFrameTick(object? sender, EventArgs e)
    {
        if (_exiting || _disposed) return;

        long nowMs = _clock.ElapsedMilliseconds;
        if (_smokeTestMs is { } limitMs && nowMs >= limitMs)
        {
            FinishExitNow();
            return;
        }

        if (_isStageHidden)
        {
            float hiddenWallDt = MathF.Max(0.004f, (nowMs - _lastTickMs) / 1000f);
            _lastTickMs = nowMs;
            StepHiddenBackgroundLogic(hiddenWallDt, nowMs);
            return;
        }

        if (!_director.IsFarewellRunning &&
            _director.GetController(_config.ActiveCharacter).Activity == CharacterActivity.Sleep &&
            !_aggregator.IsPrivacyPaused)
        {
            _sleepFrameDivider = (_sleepFrameDivider + 1) % 2;
            if (_sleepFrameDivider != 0)
            {
                return;
            }
        }

        float wallDt = MathF.Max(0.004f, (nowMs - _lastTickMs) / 1000f);
        _lastTickMs = nowMs;

        RenderAndPresentFrame(wallDt);
    }

    internal void StepHiddenBackgroundLogic(float wallDt, long? overrideNowMs = null)
    {
        long nowMs = overrideNowMs ?? _clock.ElapsedMilliseconds;
        bool privacyPaused = _inputMonitor.IsPrivacyPaused;
        var summary = _aggregator.DrainFrame(nowMs);
        long sysIdleMs = privacyPaused ? 0L : _inputMonitor.GetSystemIdleMilliseconds();
        var frame = _director.Step(wallDt, summary, DateTime.Now, sysIdleMs, privacyPaused, null);
        _lastPrimaryPose = frame.PrimaryPose;
        RefreshSettingsHudIfChanged(_settingsForm, frame.Hud, ref _lastSettingsHud);
    }

    private void RenderAndPresentFrame(float dt)
    {
        long nowMs = _clock.ElapsedMilliseconds;
        bool privacyPaused = _inputMonitor.IsPrivacyPaused;
        var summary = _aggregator.DrainFrame(nowMs);
        long sysIdleMs = privacyPaused ? 0L : _inputMonitor.GetSystemIdleMilliseconds();

        float stageW = _director.CurrentStageDipWidth;
        float stageH = _director.CurrentStageDipHeight;
        if (MathF.Abs(stageW - _lastStageW) > 0.5f || MathF.Abs(stageH - _lastStageH) > 0.5f)
        {
            _lastStageW = stageW;
            _lastStageH = stageH;
            _edgeOffsetX = 0f;
            _edgeOffsetY = 0f;
            _lastAppliedVisualOffset = Point.Empty;
            _stageHost.ResizeStage(stageW, stageH);
        }

        if (_stageHost.CurrentVisualOffset != _lastAppliedVisualOffset)
        {
            _lastAppliedVisualOffset = _stageHost.CurrentVisualOffset;
            _edgeOffsetX = _lastAppliedVisualOffset.X;
            _edgeOffsetY = _lastAppliedVisualOffset.Y;
        }

        float clampedDt = Math.Clamp(dt, 0.004f, 0.05f);
        var placement = _stageHost.CurrentPlacement;
        Win32Interop.Point cursor = default;
        bool hasCursor = Win32Interop.GetPhysicalCursorPos(out cursor);
        var cursorPt = new Point(cursor.X, cursor.Y);

        Point targetPeek = Point.Empty;
        if (_config.EdgeAutoHide && !_isDraggingStage && !_menu.Visible && !_director.IsFarewellRunning &&
            _stageHost.CurrentMonitor is { } monitor)
        {
            var fullPeek = ScreenWorkAreaHelper.ComputeEdgePeekTargetOffset(monitor, placement, _stageHost.CurrentMonitors);
            if (fullPeek != Point.Empty)
            {
                bool wakeByCursor = hasCursor &&
                    ScreenWorkAreaHelper.IsCursorNearVisibleStage(monitor, placement, _stageHost.CurrentVisualOffset, cursorPt);
                if (wakeByCursor)
                {
                    _edgeWakeHoldSec = 0.65f;
                }
                else
                {
                    _edgeWakeHoldSec = MathF.Max(0f, _edgeWakeHoldSec - clampedDt);
                }
                targetPeek = _edgeWakeHoldSec > 0f ? Point.Empty : fullPeek;
            }
            else
            {
                _edgeWakeHoldSec = 0f;
            }
        }
        else
        {
            _edgeWakeHoldSec = 0f;
        }

        float peekSpeed = targetPeek == Point.Empty ? 16f : 10f;
        float peekBlend = _config.ReducedMotion ? 1f : (1f - MathF.Exp(-peekSpeed * clampedDt));
        _edgeOffsetX += (targetPeek.X - _edgeOffsetX) * peekBlend;
        _edgeOffsetY += (targetPeek.Y - _edgeOffsetY) * peekBlend;
        if (MathF.Abs(targetPeek.X - _edgeOffsetX) < 0.6f) _edgeOffsetX = targetPeek.X;
        if (MathF.Abs(targetPeek.Y - _edgeOffsetY) < 0.6f) _edgeOffsetY = targetPeek.Y;
        var nextVisualOffset = new Point((int)MathF.Round(_edgeOffsetX), (int)MathF.Round(_edgeOffsetY));
        _stageHost.SetVisualOffset(nextVisualOffset.X, nextVisualOffset.Y);
        _lastAppliedVisualOffset = _stageHost.CurrentVisualOffset;

        var visualOffset = _stageHost.CurrentVisualOffset;
        int actualScreenX = placement.WindowScreenX + visualOffset.X;
        int actualScreenY = placement.WindowScreenY + visualOffset.Y;
        float dpiScale = MathF.Max(0.5f, placement.DpiScale > 0f ? placement.DpiScale : _stageHost.CurrentDpiScale);

        float rawWallDt = float.IsFinite(dt) ? MathF.Max(0f, dt) : 0f;
        bool clickThroughActive = AdvanceHoverState(
            rawWallDt, hasCursor, cursorPt, placement, visualOffset, stageW, stageH, dpiScale);

        (float X, float Y)? gaze = null;
        if (!privacyPaused && !_config.ReducedMotion && _lastPrimaryPose is { } lastPose && hasCursor)
        {
            var face = _renderer.GetFaceCenter(lastPose, stageW, stageH, _config.Scale);
            float dx = cursor.X - (actualScreenX + face.X * dpiScale);
            float dy = cursor.Y - (actualScreenY + face.Y * dpiScale);
            gaze = (MathF.Tanh(dx / (220f * dpiScale)), MathF.Tanh(dy / (180f * dpiScale)));
        }
        var frame = _director.Step(dt, summary, DateTime.Now, sysIdleMs, privacyPaused, gaze);
        _lastPrimaryPose = frame.PrimaryPose;
        RefreshSettingsHudIfChanged(_settingsForm, frame.Hud, ref _lastSettingsHud);
        var regions = _renderer.RenderFrame(
            frame,
            clampedDt,
            stageW,
            stageH,
            _config.Scale,
            _stageHost.CurrentDpiScale,
            _config.ShowKeycapLabels,
            _config.ReducedMotion,
            out var bgraSpan,
            out int pw,
            out int ph,
            placement.WindowPixelWidth > 0 ? placement.WindowPixelWidth : null,
            placement.WindowPixelHeight > 0 ? placement.WindowPixelHeight : null,
            null,
            _currentStageOpacity,
            clickThroughActive);

        _stageHost.PresentPremultipliedBgra(bgraSpan, pw, ph);
        _lastHitRegions = regions;
        _stageHost.UpdateHitRegions(regions);

        if (frame.IsFarewellCompleted)
        {
            FinishExitNow();
        }
    }

    private void OnHostInteraction(HitInteractionEvent evt)
    {
        if (_exiting || _disposed || _director.IsFarewellRunning)
        {
            _lastDragAnchor = null;
            return;
        }

        if (evt.Kind == HitInteractionKind.ContextMenu)
        {
            _hoverVanish.ResetHold(_config.Opacity);
            _currentStageOpacity = _hoverVanish.Opacity;
            _menuOwner.BeginInvoke(() => ShowStageMenu(evt.ScreenX, evt.ScreenY));
            return;
        }

        if (evt.Kind == HitInteractionKind.DragStarted)
        {
            _isDraggingStage = true;
            _edgeOffsetX = 0f;
            _edgeOffsetY = 0f;
            _edgeWakeHoldSec = 0.8f;
            _hoverVanish.ResetHold(_config.Opacity);
            _currentStageOpacity = _hoverVanish.Opacity;
            _stageHost.SetClickThrough(false);
            _lastDragAnchor = _stageHost.CurrentPlacement;
            _director.HandleInteraction(evt);
            return;
        }

        if (evt.Kind == HitInteractionKind.DragDelta)
        {
            _lastDragAnchor = _stageHost.CurrentPlacement;
            _director.HandleInteraction(evt);
            return;
        }

        if (evt.Kind == HitInteractionKind.DragEnded)
        {
            _isDraggingStage = false;
            _edgeWakeHoldSec = 0.8f;
            _hoverVanish.ResetHold(_config.Opacity);
            _currentStageOpacity = _hoverVanish.Opacity;
            _stageHost.SetClickThrough(_config.OfficeClickThrough);
            CommitPendingDragAnchor(saveNow: true);
            _director.HandleInteraction(evt);
            return;
        }

        _hoverVanish.ResetHold(_config.Opacity);
        _currentStageOpacity = _hoverVanish.Opacity;
        _director.HandleInteraction(evt);
    }

    private void ShowStageMenu(int screenX, int screenY)
    {
        if (_exiting || _disposed || _director.IsFarewellRunning || _menu.Visible) return;
        try
        {
            SetMenuSuspended(true);
            _menuOwner.Location = new Point(-10000, -10000);
            _menuOwner.TopMost = true;
            if (!_menuOwner.Visible) _menuOwner.Show();
            _menuOwner.Activate();
            Win32Interop.SetForegroundWindow(_menuOwner.Handle);
            _menu.Show(new Point(screenX, screenY));
        }
        finally
        {
            if (!_menu.Visible) SetMenuSuspended(false);
        }
    }

    private void SetMenuSuspended(bool suspended)
    {
        if (_disposed) return;
        try
        {
            if (!suspended) _menuOwner.Hide();
        }
        finally
        {
            _stageHost.SetMenuSuspended(suspended);
        }
    }

    internal void HandleTrayMouseDoubleClick(MouseButtons button)
    {
        if (button != MouseButtons.Left) return;
        if (_isStageHidden)
        {
            SetStageHidden(false);
        }
        _director.TriggerTrayAffectionPoke();
    }

    internal PetSettingsForm? ShowOrActivateSettingsForm()
    {
        if (_exiting || _disposed || _director.IsFarewellRunning) return null;

        if (_settingsForm is null || _settingsForm.IsDisposed)
        {
            _settingsForm = new PetSettingsForm(_config, _director.Companion, _settingsCallbacks);
            _settingsForm.FormClosed += (_, _) => _settingsForm = null;
        }

        _hoverVanish.ResetHold(_config.Opacity);
        _currentStageOpacity = _hoverVanish.Opacity;
        _lastSettingsHud = (_config.TodayStats.TotalKeystrokes, _config.TodayStats.Happiness);
        _settingsForm.RefreshState();
        _settingsForm.TopMost = _config.AlwaysOnTop;
        if (!_settingsForm.Visible)
        {
            _settingsForm.Show();
        }
        if (_settingsForm.WindowState == FormWindowState.Minimized)
        {
            _settingsForm.WindowState = FormWindowState.Normal;
        }
        _settingsForm.BringToFront();
        _settingsForm.Activate();
        return _settingsForm;
    }

    internal void HandleToggleStageHidden() => SetStageHidden(!_isStageHidden);

    internal void SetStageHidden(bool hidden)
    {
        if (_exiting || _disposed || _isStageHidden == hidden) return;

        if (hidden)
        {
            _isDraggingStage = false;
            CommitPendingDragAnchor(saveNow: true);
            _hoverVanish.ResetHold(_config.Opacity);
            _isStageHidden = true;
            _stageHost.SetStageHidden(true);
            _frameTimer.Interval = 200;
        }
        else
        {
            _isStageHidden = false;
            _hoverVanish.ResetHold(_config.Opacity);
            _currentStageOpacity = _hoverVanish.Opacity;
            _stageHost.SetStageHidden(false);
            _stageHost.SetClickThrough(_config.OfficeClickThrough);
            _frameTimer.Interval = 16;
            long nowMs = _clock.ElapsedMilliseconds;
            float wallDt = MathF.Max(0.004f, (nowMs - _lastTickMs) / 1000f);
            _lastTickMs = nowMs;
            RenderAndPresentFrame(wallDt);
        }
        _menu.RefreshMenuState();
    }

    internal void HandleTogglePrivacyPaused()
    {
        if (_exiting || _disposed) return;

        _config.PrivacyPaused = !_config.PrivacyPaused;
        _aggregator.SetPrivacyPaused(_config.PrivacyPaused);
        _inputMonitor.SetPrivacyPaused(_config.PrivacyPaused);
        if (_config.PrivacyPaused)
        {
            _director.CancelPendingMenuDemo();
        }
        _menu.RefreshMenuState();
        SaveConfigSafely();
    }

    internal void HandleToggleClickThrough()
    {
        if (_exiting || _disposed) return;

        _config.OfficeClickThrough = !_config.OfficeClickThrough;
        if (_config.OfficeClickThrough)
        {
            _isDraggingStage = false;
            _stageHost.SetClickThrough(true);
        }
        else
        {
            _hoverVanish.ResetHold(_config.Opacity);
            _currentStageOpacity = _hoverVanish.Opacity;
            _stageHost.SetClickThrough(false);
        }
        _menu.RefreshMenuState();
        SaveConfigSafely();
    }

    private void QueueDemoEnsuringVisible(PendingMenuDemoKind demo)
    {
        if (_isStageHidden)
        {
            SetStageHidden(false);
        }
        _director.QueueMenuDemo(demo);
    }

    private void QueueExternalActionEnsuringVisible(string actionId)
    {
        if (string.IsNullOrWhiteSpace(actionId)) return;
        if (_isStageHidden)
        {
            SetStageHidden(false);
        }
        _director.QueueExternalActionDemo(actionId);
    }

    private void HandleLaunchOtherCharacter()
    {
        if (_exiting || _disposed) return;
        try
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exePath)) return;
            string otherArg = _config.ActiveCharacter == PetCharacterId.Whale ? "astra" : "whale";
            using var _ = Process.Start(new ProcessStartInfo(exePath, $"--character {otherArg}")
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory
            });
        }
        catch
        {
        }
    }

    internal static void RefreshSettingsHudIfChanged(PetSettingsForm? settingsForm, in CompanionHudSnapshot hud,
        ref (int Keystrokes, int Happiness) lastHud)
    {
        var current = (hud.TodayKeystrokes, hud.Happiness);
        if (settingsForm is null || settingsForm.IsDisposed || !settingsForm.Visible || current == lastHud) return;

        settingsForm.RefreshHud(hud);
        lastHud = current;
    }

    internal static string BuildTrayText(string petName)
    {
        const int maxLength = 63;
        const string prompt = " · Double-click to shuffle · Right-click menu";
        return petName[..Math.Min(petName.Length, maxLength - prompt.Length)] + prompt;
    }

    internal struct HoverVanishState
    {
        internal const float GrabGraceSeconds = 0.38f;
        internal const float ClickThroughDelaySeconds = 0.62f;
        internal const float FadeOutDurationSeconds = 1.0f;
        internal const float FadeInDurationSeconds = 0.25f;

        private float _vanishProgress;
        private float _baseOpacity;
        private bool _wasHovering;

        internal float HoverSeconds { get; private set; }
        internal bool IsClickThrough { get; private set; }
        internal readonly float Opacity => (_baseOpacity > 0f ? _baseOpacity : 1f) * (1f - _vanishProgress);

        internal void ResetHold(float baseOpacity = 1f)
        {
            _baseOpacity = float.IsFinite(baseOpacity) ? Math.Clamp(baseOpacity, 0.35f, 1f) : 1f;
            HoverSeconds = 0f;
            _vanishProgress = 0f;
            _wasHovering = false;
            IsClickThrough = false;
        }

        internal void Update(
            float dt,
            bool cursorOverVisiblePet,
            bool interactionProtected,
            bool hoverEnabled,
            bool reducedMotion,
            float baseOpacity = 1f)
        {
            _baseOpacity = float.IsFinite(baseOpacity) ? Math.Clamp(baseOpacity, 0.35f, 1f) : 1f;
            float stepDt = float.IsFinite(dt) ? MathF.Max(0f, dt) : 0f;

            if (interactionProtected)
            {
                ResetHold(_baseOpacity);
                return;
            }

            if (!hoverEnabled || !cursorOverVisiblePet)
            {
                HoverSeconds = 0f;
                _wasHovering = false;
                IsClickThrough = false;
                _vanishProgress = reducedMotion
                    ? 0f
                    : MathF.Max(0f, _vanishProgress - stepDt / FadeInDurationSeconds);
                return;
            }

            if (!_wasHovering)
            {
                _wasHovering = true;
                HoverSeconds = 0f;
                IsClickThrough = false;
                _vanishProgress = reducedMotion
                    ? 0f
                    : MathF.Max(0f, _vanishProgress - stepDt / FadeInDurationSeconds);
                return;
            }

            HoverSeconds += stepDt;

            if (HoverSeconds < GrabGraceSeconds)
            {
                IsClickThrough = false;
                _vanishProgress = reducedMotion
                    ? 0f
                    : MathF.Max(0f, _vanishProgress - stepDt / FadeInDurationSeconds);
                return;
            }

            if (reducedMotion)
            {
                bool vanished = HoverSeconds >= ClickThroughDelaySeconds;
                _vanishProgress = vanished ? 1f : 0f;
                IsClickThrough = vanished;
                return;
            }

            float fadeT = Math.Clamp((HoverSeconds - GrabGraceSeconds) / FadeOutDurationSeconds, 0f, 1f);
            float smoothVanish = fadeT * fadeT * (3f - 2f * fadeT);
            _vanishProgress = fadeT >= 1f ? 1f : MathF.Max(_vanishProgress, smoothVanish);
            IsClickThrough = HoverSeconds >= ClickThroughDelaySeconds || Opacity < 0.5f;
        }
    }

    internal bool AdvanceHoverState(
        float rawWallDt,
        bool hasCursor,
        Point cursorScreenPt,
        ScreenAnchorPlacement placement,
        Point visualOffset,
        float stageW,
        float stageH,
        float dpiScale)
    {
        int actualScreenX = placement.WindowScreenX + visualOffset.X;
        int actualScreenY = placement.WindowScreenY + visualOffset.Y;
        bool activeInteractionHold = _isDraggingStage || _stageHost.HasActivePress;
        bool settingsOpen = _settingsForm is { IsDisposed: false, Visible: true };
        bool interactionProtected = activeInteractionHold || _menu.Visible || settingsOpen || _director.IsFarewellRunning;
        bool cursorOverVisiblePet = hasCursor && !interactionProtected &&
            cursorScreenPt.X >= actualScreenX && cursorScreenPt.X < actualScreenX + placement.WindowPixelWidth &&
            cursorScreenPt.Y >= actualScreenY && cursorScreenPt.Y < actualScreenY + placement.WindowPixelHeight &&
            IsCursorOverVisiblePet(
                (cursorScreenPt.X - actualScreenX) / dpiScale,
                (cursorScreenPt.Y - actualScreenY) / dpiScale,
                stageW,
                stageH,
                _config.Scale,
                _lastPrimaryPose,
                _lastHitRegions);
        _hoverVanish.Update(
            rawWallDt,
            cursorOverVisiblePet,
            interactionProtected,
            _config.HoverSeeThrough,
            _config.ReducedMotion,
            _config.Opacity);
        bool clickThroughActive = _config.OfficeClickThrough || _hoverVanish.IsClickThrough;
        _stageHost.SetClickThrough(clickThroughActive);
        _currentStageOpacity = _hoverVanish.Opacity;
        return clickThroughActive;
    }

    internal static bool IsCursorOverVisiblePet(
        float cursorDipX,
        float cursorDipY,
        float stageDipWidth,
        float stageDipHeight,
        float userScale,
        in CharacterVisualPose? lastPose = null,
        IReadOnlyList<HitRegionRect>? activeHitRegions = null,
        float padDip = 7f)
    {
        if (activeHitRegions is not null)
        {
            for (int i = 0; i < activeHitRegions.Count; i++)
            {
                var r = activeHitRegions[i];
                if (r.Width > 0f && r.Height > 0f &&
                    cursorDipX >= r.X && cursorDipX <= r.X + r.Width &&
                    cursorDipY >= r.Y && cursorDipY <= r.Y + r.Height)
                {
                    return true;
                }
            }
        }

        float s = Math.Clamp(userScale, 0.6f, 1.5f);
        float pad = MathF.Max(0f, padDip) * s;
        float centerX = stageDipWidth * 0.53f;
        float deskY = stageDipHeight - 94f * s;

        float poseOffsetX = lastPose?.OffsetXDip ?? 0f;
        float poseOffsetY = lastPose?.OffsetYDip ?? 0f;
        float chairX = lastPose is { ShowSwivelChair: true } p ? p.ChairOffsetXDip : poseOffsetX;
        float anchorX = centerX + (8f + poseOffsetX) * s;
        float chairAnchorX = centerX + (8f + chairX) * s;
        float baseDrop = lastPose?.CharacterId == PetCharacterId.Astra ? 16.5f : 10f;
        float anchorY = deskY + (baseDrop + poseOffsetY) * s;

        float charLeft = MathF.Min(anchorX, chairAnchorX) - 82f * s - pad;
        float charRight = MathF.Max(anchorX, chairAnchorX) + 92f * s + pad;
        float charTop = anchorY - 207f * s - pad;
        float charBottom = anchorY + 4f * s + pad;
        if (cursorDipX >= charLeft && cursorDipX <= charRight && cursorDipY >= charTop && cursorDipY <= charBottom)
        {
            return true;
        }

        float kbLeft = centerX - 102f * s - pad;
        float kbRight = centerX + 126f * s + pad;
        float kbTop = deskY - 11f * s - pad;
        float kbBottom = deskY + 64f * s + pad;
        if (cursorDipX >= kbLeft && cursorDipX <= kbRight && cursorDipY >= kbTop && cursorDipY <= kbBottom)
        {
            return true;
        }

        float mouseLeft = centerX - 146f * s - pad;
        float mouseRight = centerX - 110f * s + pad;
        float mouseTop = deskY + 4f * s - pad;
        float mouseBottom = deskY + 49f * s + pad;
        return cursorDipX >= mouseLeft && cursorDipX <= mouseRight &&
               cursorDipY >= mouseTop && cursorDipY <= mouseBottom;
    }

    private void HandleSetScale(float scale)
    {
        _config.Scale = Math.Clamp(scale, 0.6f, 1.5f);
        SaveConfigSafely();
    }

    private void HandleSetAlwaysOnTop(bool alwaysOnTop)
    {
        _config.AlwaysOnTop = alwaysOnTop;
        _stageHost.SetAlwaysOnTop(alwaysOnTop);
        if (_settingsForm is { IsDisposed: false } sf)
        {
            sf.TopMost = alwaysOnTop;
        }
        SaveConfigSafely();
    }

    private void HandleSetShowKeycapLabels(bool show)
    {
        _config.ShowKeycapLabels = show;
        SaveConfigSafely();
    }

    private void HandleSetReducedMotion(bool reduced)
    {
        _config.ReducedMotion = reduced;
        SaveConfigSafely();
    }

    private void HandleTogglePomodoro(bool enabled)
    {
        _director.Companion.TogglePomodoro(enabled);
        _director.GetController(_config.ActiveCharacter).Say(
            enabled ? $"Focus timer started: {_config.PomodoroWorkMinutes} minutes." : "Focus timer paused.",
            2.8f);
        SaveConfigSafely();
    }

    private void HandleResetPomodoro()
    {
        _director.Companion.ResetPomodoro();
        _director.GetController(_config.ActiveCharacter).Say("Focus timer reset.", 2.0f);
    }

    private void HandleToggleWaterReminder(bool enabled)
    {
        _config.WaterReminderEnabled = enabled;
        SaveConfigSafely();
    }

    internal void HandleResetCornerPosition()
    {
        if (_isStageHidden)
        {
            SetStageHidden(false);
        }
        _config.AnchorScreenDeviceName = null;
        _config.MarginRightDip = _config.ActiveCharacter == PetCharacterId.Whale ? 24f : 408f;
        _config.MarginBottomDip = 12f;
        _edgeOffsetX = 0f;
        _edgeOffsetY = 0f;
        _edgeWakeHoldSec = 0f;
        _hoverVanish.ResetHold(_config.Opacity);
        _currentStageOpacity = _hoverVanish.Opacity;
        _stageHost.SetClickThrough(_config.OfficeClickThrough);
        _stageHost.MoveToScreenCorner(null, _config.MarginRightDip, _config.MarginBottomDip);
        _menu.RefreshMenuState();
        SaveConfigSafely();
    }

    internal void RequestFarewellAndExit()
    {
        if (_exiting || _disposed || _director.IsFarewellRunning) return;
        CommitPendingDragAnchor(saveNow: false);
        if (_settingsForm is { IsDisposed: false } sf)
        {
            sf.Close();
        }
        if (_isStageHidden)
        {
            long nowMs = _clock.ElapsedMilliseconds;
            float wallDt = MathF.Max(0.004f, (nowMs - _lastTickMs) / 1000f);
            _lastTickMs = nowMs;
            StepHiddenBackgroundLogic(wallDt, nowMs);
            FinishExitNow();
            return;
        }
        _hoverVanish.ResetHold(_config.Opacity);
        _lastTickMs = _clock.ElapsedMilliseconds;
        _aggregator.SetPrivacyPaused(true);
        _inputMonitor.SetPrivacyPaused(true);
        _director.RequestFarewell();
        _stageHost.UpdateHitRegions(Array.Empty<HitRegionRect>());
        SaveConfigSafely();
    }

    private void CommitPendingDragAnchor(bool saveNow)
    {
        if (_lastDragAnchor is not { } anchor) return;
        _config.AnchorScreenDeviceName = anchor.DeviceName;
        _config.MarginRightDip = anchor.MarginRightDip;
        _config.MarginBottomDip = anchor.MarginBottomDip;
        _lastDragAnchor = null;
        if (saveNow)
        {
            SaveConfigSafely();
        }
    }

    private void FinishExitNow()
    {
        if (_exiting) return;
        _exiting = true;
        Dispose(true);
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            _disposed = true;
            _exiting = true;
            if (disposing)
            {
                _frameTimer.Stop();
                _frameTimer.Dispose();
                SaveConfigSafely();

                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                if (_settingsForm is { IsDisposed: false } sf)
                {
                    sf.Close();
                    sf.Dispose();
                }
                _settingsForm = null;
                _menu.Dispose();
                _menuOwner.Dispose();
                _iconResource.Dispose();
                _inputMonitor.Dispose();
                _stageHost.Dispose();
                _renderer.Dispose();
                _assets.Dispose();
            }
        }
        base.Dispose(disposing);
    }

    private void SaveConfigSafely()
    {
        if (_smokeTestMs is not null) return;
        try { _config.Save(_configPath); } catch { /* Avoid crashing if the settings file is temporarily locked. */ }
    }

    private static string ResolveAssetsDirectory()
    {
        string nextToExe = Path.Combine(AppContext.BaseDirectory, "Assets");
        if (Directory.Exists(nextToExe))
        {
            return nextToExe;
        }

        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Assets"));
    }
}
