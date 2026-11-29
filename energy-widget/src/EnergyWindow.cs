using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace AntigravityEnergy;

public sealed partial class EnergyWindow : Window
{
    private const double CompactWidth = 200;
    private const double DetailsWidth = 266;
    private const double OuterPadding = 12;

    private readonly AppSettings _settings;
    private readonly bool _previewMode;
    private readonly DispatcherTimer _pollTimer;
    private readonly DispatcherTimer _ctxTimer;

    private QuotaSnapshot _snapshot = new();
    private ContextSnapshot _context = ContextSnapshot.Sample();
    private List<ConversationSummary> _recentConversations = [];
    private string? _pinnedConversationId;
    private string _lastAutoConversationId = "";
    private DateTime _lastAutoActivityUtc = DateTime.MinValue;
    private string _lastCtxFingerprint = "";
    private bool _detailsOpen;
    private bool _fetching;
    private bool _fetchingCtx;

    // Root shell
    private readonly Grid _rootGrid;
    private readonly Border _cardShell;
    private readonly Border _auroraLayer;
    private readonly StackPanel _compactView;
    private readonly StackPanel _detailsView;
    private readonly Border _capsuleView;
    private readonly TextBlock _capsuleSummary;

    // Compact view elements
    private readonly TextBlock _poolStar;
    private readonly TextBlock _poolNameText;
    private readonly Border _poolSwitchChip;
    private readonly Border _planPill;
    private readonly TextBlock _planMiniBadge;

    private readonly TextBlock _fiveResetText;
    private readonly TextBlock _fivePctText;
    private readonly Border _fiveFill;

    private readonly TextBlock _weekResetText;
    private readonly TextBlock _weekPctText;
    private readonly Border _weekFill;

    private readonly System.Windows.Shapes.Path _ctxRingArc;
    private readonly TextBlock _ctxFooterText;
    private readonly TextBlock _creditsFooterText;

    public EnergyWindow(AppSettings settings, bool previewMode = false)
    {
        _settings = settings;
        _previewMode = previewMode;

        Title = "AntigravityEnergy";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        _rootGrid = new Grid
        {
            Margin = new Thickness(OuterPadding),
            Background = Brushes.Transparent
        };

        _auroraLayer = new Border
        {
            CornerRadius = new CornerRadius(15),
            IsHitTestVisible = false
        };

        // 1. Compact View (200 DIP content + 12+12 margin = 224 DIP card, flush inside Antigravity left sidebar)
        _compactView = new StackPanel
        {
            Width = CompactWidth,
            Margin = new Thickness(12, 10, 12, 10)
        };

        // Header row: Star-emblem Pool switcher pill + Champagne Pro tag
        var header = new Grid { Margin = new Thickness(0, 0, 0, 9) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var chipStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _poolStar = MakeLabel("✦", "#9894F2", 11.5, FontWeights.Bold, new Thickness(0, -1, 4, 0));
        _poolNameText = MakeLabel("Gemini", "#F4F0FA", 11.5, FontWeights.SemiBold, new Thickness(0, 0, 4, 0));
        var swapHint = MakeLabel("⇄", "#A8A0CA", 10, FontWeights.Normal, new Thickness(0));
        chipStack.Children.Add(_poolStar);
        chipStack.Children.Add(_poolNameText);
        chipStack.Children.Add(swapHint);

        _poolSwitchChip = new Border
        {
            Padding = new Thickness(7, 2, 7, 2),
            CornerRadius = new CornerRadius(8),
            Background = EnergyPalette.Brush("#248884E0"),
            BorderBrush = EnergyPalette.Brush("#44EDD5A2"),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            ToolTip = "点击切换 Gemini / Claude 模型池",
            Child = chipStack
        };
        _poolSwitchChip.MouseLeftButtonDown += OnPoolSwitchClick;
        Grid.SetColumn(_poolSwitchChip, 0);
        header.Children.Add(_poolSwitchChip);

        _planMiniBadge = MakeLabel("", "#F4E2BC", 10, FontWeights.SemiBold, new Thickness(0));
        _planPill = new Border
        {
            Padding = new Thickness(6.5, 1.5, 6.5, 1.5),
            CornerRadius = new CornerRadius(7),
            Background = EnergyPalette.Brush("#22EDD5A2"),
            BorderBrush = EnergyPalette.Brush("#44EDD5A2"),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _planMiniBadge
        };
        Grid.SetColumn(_planPill, 2);
        header.Children.Add(_planPill);
        var foldButton = MakeFoldButton();
        Grid.SetColumn(foldButton, 3);
        header.Children.Add(foldButton);
        _compactView.Children.Add(header);

        // Track 1: 5h Short-Term Energy
        _compactView.Children.Add(BuildCompactTrack(
            "5h",
            CompactWidth,
            out _fiveResetText,
            out _fivePctText,
            out _fiveFill,
            bottomMargin: 9));

        // Track 2: Weekly Energy
        _compactView.Children.Add(BuildCompactTrack(
            "周",
            CompactWidth,
            out _weekResetText,
            out _weekPctText,
            out _weekFill,
            bottomMargin: 9));

        // Starry champagne hairline separator
        var sepGrad = new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString("#08EDD5A2"),
            (Color)ColorConverter.ConvertFromString("#38EDD5A2"),
            new Point(0, 0.5),
            new Point(0.5, 0.5))
        { SpreadMethod = GradientSpreadMethod.Reflect };
        sepGrad.Freeze();
        _compactView.Children.Add(new Border
        {
            Height = 1,
            Background = sepGrad,
            Margin = new Thickness(0, 0, 0, 8)
        });

        // Footer micro-strip: Live Context Ring + Champagne AI Credits
        var footer = new Grid();
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var ctxStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var ringBox = new Grid { Width = 14, Height = 14, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
        ringBox.Children.Add(new Ellipse
        {
            Width = 13,
            Height = 13,
            Stroke = EnergyPalette.Brush("#34B8AEF0"),
            StrokeThickness = 2.0
        });
        _ctxRingArc = new System.Windows.Shapes.Path
        {
            Stroke = EnergyPalette.Brush("#22C55E"),
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        ringBox.Children.Add(_ctxRingArc);
        ctxStack.Children.Add(ringBox);

        _ctxFooterText = MakeLabel("上下文 74%", "#DFDAEE", 10.5, FontWeights.Medium, new Thickness(0));
        ctxStack.Children.Add(_ctxFooterText);
        Grid.SetColumn(ctxStack, 0);
        footer.Children.Add(ctxStack);

        _creditsFooterText = MakeLabel("✦ 500", "#F2DAA6", 10.5, FontWeights.SemiBold, new Thickness(0));
        Grid.SetColumn(_creditsFooterText, 2);
        footer.Children.Add(_creditsFooterText);
        _compactView.Children.Add(footer);

        // 2. Expanded Details View
        _detailsView = new StackPanel
        {
            Width = DetailsWidth,
            Margin = new Thickness(14, 12, 14, 12),
            Visibility = Visibility.Collapsed
        };

        _capsuleSummary = MakeLabel("", "#F4E2BC", 10.5, FontWeights.SemiBold, new Thickness(0));
        _capsuleSummary.HorizontalAlignment = HorizontalAlignment.Center;
        _capsuleView = new Border
        {
            Width = 139,
            Height = 26,
            ToolTip = "5 小时额度与上下文用量 · 单击展开，拖动调整位置",
            Child = _capsuleSummary
        };

        var innerHost = new Grid();
        innerHost.Children.Add(_auroraLayer);
        innerHost.Children.Add(_compactView);
        innerHost.Children.Add(_detailsView);
        innerHost.Children.Add(_capsuleView);

        // Star-Orbit velvet indigo shell + champagne-gold-to-lavender fine border
        var shellGrad = new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString("#E413122C"),
            (Color)ColorConverter.ConvertFromString("#F01C1A3C"),
            new Point(0.15, 0),
            new Point(0.85, 1));
        shellGrad.Freeze();

        var borderGrad = new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString("#52EDD5A2"),
            (Color)ColorConverter.ConvertFromString("#309694E8"),
            new Point(0.1, 0),
            new Point(0.9, 1));
        borderGrad.Freeze();

        _cardShell = new Border
        {
            CornerRadius = new CornerRadius(13),
            Background = shellGrad,
            BorderBrush = borderGrad,
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            Effect = new DropShadowEffect
            {
                Color = (Color)ColorConverter.ConvertFromString("#070614"),
                BlurRadius = 18,
                ShadowDepth = 4,
                Opacity = 0.56
            },
            Child = innerHost
        };
        _cardShell.MouseEnter += (_, _) => _cardShell.BorderBrush = EnergyPalette.Brush("#7AF4DCA8");
        _cardShell.MouseLeave += (_, _) => _cardShell.BorderBrush = borderGrad;
        _cardShell.MouseLeftButtonDown += OnCardMouseDown;
        _cardShell.MouseMove += OnCardMouseMove;
        _cardShell.MouseLeftButtonUp += OnCardMouseUp;
        _cardShell.LostMouseCapture += (_, _) => CancelCardPress();
        _cardShell.MouseRightButtonUp += OnCardRightClick;

        _rootGrid.Children.Add(_cardShell);
        Content = _rootGrid;

        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Clamp(_settings.PollIntervalSeconds, 10, 300)) };
        _pollTimer.Tick += async (_, _) => await RefreshQuotaOnlyAsync();

        _ctxTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _ctxTimer.Tick += async (_, _) => await RefreshContextFastAsync();

        UpdateCardMode();
        ApplyData(_snapshot, _context);
    }

    private static StackPanel BuildCompactTrack(
        string badgeText,
        double trackWidth,
        out TextBlock resetText,
        out TextBlock pctText,
        out Border fillBorder,
        double bottomMargin)
    {
        var wrap = new StackPanel { Margin = new Thickness(0, 0, 0, bottomMargin) };
        var topRow = new Grid { Margin = new Thickness(0, 0, 0, 5) };
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Pearl-ivory 5h / 周 label
        var lbl = MakeLabel(badgeText, "#F2EEFA", 12, FontWeights.SemiBold, new Thickness(0, 0, 5, 0));
        Grid.SetColumn(lbl, 0);
        topRow.Children.Add(lbl);

        // Soft lavender clock reset time
        resetText = MakeLabel("", "#B8B2D6", 11, FontWeights.Medium, new Thickness(0, 0, 6, 0));
        resetText.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(resetText, 1);
        topRow.Children.Add(resetText);

        pctText = MakeLabel("--", "#B8B2D6", 12.5, FontWeights.Bold, new Thickness(0));
        Grid.SetColumn(pctText, 2);
        topRow.Children.Add(pctText);

        wrap.Children.Add(topRow);
        wrap.Children.Add(MakeProgressBar(trackWidth, out fillBorder, height: 5.5));
        return wrap;
    }

    private void OnPoolSwitchClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        SwitchPool();
    }

    private void SwitchPool()
    {
        if (_snapshot.Groups.Count < 2) return;
        int idx = _snapshot.Groups.FindIndex(g => string.Equals(g.Id, _settings.ActiveGroupId, StringComparison.OrdinalIgnoreCase));
        int next = (idx + 1) % _snapshot.Groups.Count;
        _settings.ActiveGroupId = _snapshot.Groups[next].Id;
        _settings.Save();
        ApplyData(_snapshot, _context);
    }

    private void OnCardRightClick(object sender, MouseButtonEventArgs e)
    {
        var menu = BuildDarkContextMenu();
        menu.PlacementTarget = _cardShell;
        menu.Placement = PlacementMode.MousePoint;
        _cardMenu = menu;
        menu.Closed += (_, _) =>
        {
            _cardMenu = null;
            QueuePlacementRefresh();
        };
        menu.IsOpen = true;
    }

    private ContextMenu BuildDarkContextMenu()
    {
        var menu = new ContextMenu
        {
            Background = EnergyPalette.Brush("#F5151430"),
            Foreground = EnergyPalette.Brush("#F2EEFA"),
            BorderBrush = EnergyPalette.Brush("#44EDD5A2"),
            BorderThickness = new Thickness(1)
        };

        MenuItem Item(string header, Action click, bool isChecked = false)
        {
            var mi = new MenuItem
            {
                Header = isChecked ? $"✓  {header}" : $"    {header}",
                Foreground = EnergyPalette.Brush("#E4E4E7"),
                Background = Brushes.Transparent,
                FontSize = 12.5,
                Padding = new Thickness(6, 5, 12, 5)
            };
            mi.Click += (_, _) => click();
            return mi;
        }

        menu.Items.Add(Item("立即刷新额度与上下文", async () => await RefreshAllAsync()));
        if (VisibleMode == WidgetDisplayMode.Expanded)
            menu.Items.Add(Item(_detailsOpen ? "收起上下文详情" : "展开上下文详情", () => ToggleDetails(!_detailsOpen)));
        menu.Items.Add(Item("切换模型池 (Gemini / Claude)", SwitchPool));
        menu.Items.Add(new Separator { Background = EnergyPalette.Brush("#20FFFFFF") });

        (string Key, string Label)[] corners =
        [
            ("sidebar-bottom", "吸附：左侧边栏底部（推荐 · 浑然天成）"),
            ("bottom-right", "吸附：聊天区右下角"),
            ("bottom-left", "吸附：聊天区左下角"),
            ("top-right", "吸附：聊天区右上角"),
            ("top-left", "吸附：聊天区左上角")
        ];
        foreach (var (key, label) in corners)
        {
            menu.Items.Add(Item(label, () =>
            {
                SelectAnchor(key);
            }, _settings.Anchor == key));
        }

        menu.Items.Add(new Separator { Background = EnergyPalette.Brush("#20FFFFFF") });
        menu.Items.Add(Item(VisibleMode == WidgetDisplayMode.Expanded ? "微缩折叠能量条" : "展开能量条", ToggleFold));
        menu.Items.Add(Item("退出能量条", Close));
        return menu;
    }

    public void ToggleDetails(bool open)
    {
        if (_detailsOpen == open) return;
        _detailsOpen = open;
        UpdateCardMode();
        SyncToHost();
    }

    public async Task RefreshAllAsync()
    {
        await RefreshContextFastAsync(force: true);
        await RefreshQuotaOnlyAsync();
    }

    private async Task RefreshQuotaOnlyAsync()
    {
        if (_closed || _fetching || _quotaLifetime.IsCancellationRequested) return;
        _fetching = true;
        try
        {
            var snap = await QuotaProbe.FetchAsync(_quotaLifetime.Token);
            if (_closed || _quotaLifetime.IsCancellationRequested) return;
            if (snap.Error is null || _snapshot.Groups.Count == 0)
                _snapshot = snap;
            else
                _snapshot.Error = snap.Error;
            ApplyData(_snapshot, _context);
        }
        finally
        {
            _fetching = false;
        }
    }

    private async Task RefreshContextFastAsync(bool force = false)
    {
        if (_fetchingCtx || _previewMode) return;
        _fetchingCtx = true;
        try
        {
            string? pinned = _pinnedConversationId;
            var res = await Task.Run(() => TranscriptContextReader.Scan(pinned));

            // If a conversation receives new activity (user sent a message / switched & replied), auto-follow it immediately
            bool hasNewActivity = _lastAutoActivityUtc != DateTime.MinValue
                && (res.AutoLatestActivityUtc > _lastAutoActivityUtc
                    || !string.Equals(res.AutoLatestConversationId, _lastAutoConversationId, StringComparison.OrdinalIgnoreCase));

            if (hasNewActivity && _pinnedConversationId is not null)
            {
                _pinnedConversationId = null;
                res = await Task.Run(() => TranscriptContextReader.Scan(null));
            }

            if (res.AutoLatestActivityUtc > DateTime.MinValue)
            {
                _lastAutoActivityUtc = res.AutoLatestActivityUtc;
                _lastAutoConversationId = res.AutoLatestConversationId;
            }

            _recentConversations = res.Recent;

            if (!force && string.Equals(res.Fingerprint, _lastCtxFingerprint, StringComparison.Ordinal))
                return;

            _lastCtxFingerprint = res.Fingerprint;
            _context = res.Active;
            ApplyData(_snapshot, _context);
        }
        finally
        {
            _fetchingCtx = false;
        }
    }

    private async void CycleConversation(int delta)
    {
        if (_recentConversations.Count < 2) return;
        string currentId = _context.ConversationId;
        int idx = _recentConversations.FindIndex(c => c.ConversationId.Equals(currentId, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) idx = 0;
        int next = (idx + delta + _recentConversations.Count) % _recentConversations.Count;
        _pinnedConversationId = next == 0 ? null : _recentConversations[next].ConversationId;
        await RefreshContextFastAsync(force: true);
    }

    public void ApplyData(QuotaSnapshot snap, ContextSnapshot ctx)
    {
        _snapshot = snap;
        _context = ctx;
        var active = snap.FindGroup(_settings.ActiveGroupId);

        bool isGemini = active?.AccentKey.Equals("gemini", StringComparison.OrdinalIgnoreCase) ?? true;
        UpdateAuroraAccent(isGemini);

        string plan = snap.AccountPlan ?? "";
        string planShort = plan.Contains("Ultra", StringComparison.OrdinalIgnoreCase) ? "Ultra"
            : plan.Contains("Pro", StringComparison.OrdinalIgnoreCase) ? "Pro"
            : plan.Contains("Free", StringComparison.OrdinalIgnoreCase) ? "Free" : "";
        _planMiniBadge.Text = planShort;
        _planPill.Visibility = planShort.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

        _poolNameText.Text = active is null ? "Antigravity" :
            string.IsNullOrWhiteSpace(active.ShortLabel) ? active.DisplayName : active.ShortLabel;
        _poolStar.Foreground = EnergyPalette.Brush(isGemini ? "#9894F2" : "#F4C97A");
        _poolSwitchChip.Background = EnergyPalette.Brush(isGemini ? "#248884E0" : "#24D99A3A");
        _poolSwitchChip.BorderBrush = EnergyPalette.Brush(isGemini ? "#48EDD5A2" : "#54F4C97A");
        SetQuotaTrack(active?.FiveHour, _fivePctText, _fiveResetText, _fiveFill, weekly: false);
        SetQuotaTrack(active?.Weekly, _weekPctText, _weekResetText, _weekFill, weekly: true);

        string? quotaMessage = snap.Error;
        if (active is null) _fiveResetText.Text = quotaMessage is null ? "读取中" : "额度不可用";
        else if (quotaMessage is not null)
        {
            _fiveResetText.Text = "待更新";
            quotaMessage = $"额度刷新失败，显示上次数据（{snap.FetchedAt?.ToLocalTime():HH:mm}）\n{quotaMessage}";
        }
        _fiveResetText.ToolTip = quotaMessage;
        _poolSwitchChip.ToolTip = quotaMessage ?? "点击切换模型池";

        // Context ring in compact footer: fuller = closer to red, emptier = green
        if (ctx.HasData)
        {
            double usedPct = Math.Clamp((double)ctx.ContextTokens / _settings.ContextLimitTokens * 100.0, 0, 100);
            double roomLeft = 100.0 - usedPct;
            var ctxColor = EnergyPalette.At(Math.Max(22, roomLeft));
            _ctxRingArc.Stroke = EnergyPalette.Brush(ctxColor);
            _ctxRingArc.Data = BuildArcGeometry(7.5, 7.5, 6, Math.Max(3, usedPct));
            _ctxFooterText.Text = $"上下文 {Math.Round(usedPct):0}%";
            _ctxFooterText.Foreground = EnergyPalette.Brush(usedPct >= 80 ? ctxColor : (Color)ColorConverter.ConvertFromString("#D4D4D8"));
        }
        else
        {
            _ctxRingArc.Data = Geometry.Empty;
            _ctxFooterText.Text = "上下文 --";
            _ctxFooterText.Foreground = EnergyPalette.Brush("#9CA3AF");
        }

        _creditsFooterText.Text = snap.AiCredits is double c ? $"✦ {Math.Round(c):0}" : "";
        string capsuleQuota = snap.Error is null ? $"✦  5h {_fivePctText.Text}"
            : active is null ? "额度不可用" : $"↻  5h {_fivePctText.Text}";
        _capsuleSummary.Text = $"{capsuleQuota}  ·  {_ctxFooterText.Text}";
        _capsuleView.ToolTip = quotaMessage ?? "5 小时额度与上下文用量 · 单击展开，拖动调整位置";
        RebuildDetailsView(snap, ctx);
    }

    private static string QuotaPercentLabel(QuotaBucket? bucket) =>
        bucket is null ? "--" : $"{Math.Round(bucket.RemainingPercent):0}%";

    private static void SetQuotaTrack(QuotaBucket? bucket, TextBlock percent, TextBlock reset, Border fill, bool weekly)
    {
        double remaining = bucket?.RemainingPercent ?? 0;
        UpdateBar(fill, remaining, CompactWidth);
        percent.Text = QuotaPercentLabel(bucket);
        percent.Foreground = bucket is null ? EnergyPalette.Brush("#B8B2D6") : EnergyPalette.Brush(EnergyPalette.At(remaining));
        reset.Text = bucket is null ? "" : $"↻{bucket.FormatResetClock(weekly)}";
    }

    private void UpdateAuroraAccent(bool isGemini)
    {
        var accent = (Color)ColorConverter.ConvertFromString(isGemini ? "#268E8AE8" : "#22E8B86A");
        var clear = Color.FromArgb(0, accent.R, accent.G, accent.B);
        var grad = new RadialGradientBrush(accent, clear)
        {
            GradientOrigin = new Point(0.14, 0.06),
            Center = new Point(0.14, 0.06),
            RadiusX = 0.90,
            RadiusY = 0.80
        };
        grad.Freeze();
        _auroraLayer.Background = grad;
    }

    private void RebuildDetailsView(QuotaSnapshot snap, ContextSnapshot ctx)
    {
        _detailsView.Children.Clear();

        // Header
        var header = new Grid { Margin = new Thickness(0, 0, 0, 11) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var title = MakeLabel("上下文与用量", "#F4F4F5", 13.5, FontWeights.SemiBold, new Thickness(0, 0, 8, 0));
        Grid.SetColumn(title, 0);
        header.Children.Add(title);

        var planBadge = new Border
        {
            Padding = new Thickness(7, 2, 7, 2),
            CornerRadius = new CornerRadius(8),
            Background = EnergyPalette.Brush("#24818CF8"),
            BorderBrush = EnergyPalette.Brush("#40818CF8"),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = string.IsNullOrWhiteSpace(snap.AccountPlan) ? Visibility.Collapsed : Visibility.Visible,
            Child = MakeLabel(snap.AccountPlan ?? "", "#C7D2FE", 10.5, FontWeights.SemiBold, new Thickness(0))
        };
        Grid.SetColumn(planBadge, 1);
        header.Children.Add(planBadge);

        var closeBtn = new TextBlock
        {
            Text = "✕",
            Foreground = EnergyPalette.Brush("#9CA3AF"),
            FontSize = 12,
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(6, 2, 2, 2)
        };
        closeBtn.MouseLeftButtonDown += (_, e) => { e.Handled = true; ToggleDetails(false); };
        var titleActions = new StackPanel { Orientation = Orientation.Horizontal };
        titleActions.Children.Add(closeBtn);
        titleActions.Children.Add(MakeFoldButton());
        Grid.SetColumn(titleActions, 3);
        header.Children.Add(titleActions);
        _detailsView.Children.Add(header);

        // Context Hero Card
        double usedPct = ctx.HasData ? Math.Clamp((double)ctx.ContextTokens / _settings.ContextLimitTokens * 100.0, 0, 100) : 0;
        double roomLeft = 100.0 - usedPct;
        var ctxColor = EnergyPalette.At(Math.Max(22, roomLeft));

        var ctxCard = new Border
        {
            Margin = new Thickness(0, 0, 0, 10),
            Padding = new Thickness(12, 10, 12, 10),
            CornerRadius = new CornerRadius(11),
            Background = EnergyPalette.Brush("#10FFFFFF"),
            BorderBrush = EnergyPalette.Brush("#1CFFFFFF"),
            BorderThickness = new Thickness(1)
        };
        var ctxBody = new StackPanel();

        // Active conversation tracker bar (shows which conversation is tracked + ‹ › quick switch)
        var convRow = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        convRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        convRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        convRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        bool isPinned = !string.IsNullOrEmpty(_pinnedConversationId);
        var convDot = new Ellipse
        {
            Width = 5.5,
            Height = 5.5,
            Fill = EnergyPalette.Brush(isPinned ? "#F59E0B" : "#22C55E"),
            Margin = new Thickness(0, 0, 5, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(convDot, 0);
        convRow.Children.Add(convDot);

        string convLabelText = ctx.HasData && !string.IsNullOrWhiteSpace(ctx.Title)
            ? ctx.Title
            : "等待对话记录";
        var convTitle = new TextBlock
        {
            Text = convLabelText,
            Foreground = EnergyPalette.Brush("#C4C4CC"),
            FontSize = 10.5,
            FontWeight = FontWeights.Medium,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
            ToolTip = isPinned ? "手动查看历史对话（发新消息会自动切回最新）" : "自动追踪当前活跃对话（每 1.5 秒刷新）"
        };
        Grid.SetColumn(convTitle, 1);
        convRow.Children.Add(convTitle);

        var convControls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (isPinned)
        {
            var autoChip = new Border
            {
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(0, 0, 4, 0),
                CornerRadius = new CornerRadius(5),
                Background = EnergyPalette.Brush("#2822C55E"),
                BorderBrush = EnergyPalette.Brush("#5022C55E"),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                ToolTip = "恢复自动追踪最新对话",
                Child = MakeLabel("自动", "#86EFAC", 9.5, FontWeights.SemiBold, new Thickness(0))
            };
            autoChip.MouseLeftButtonDown += async (_, e) =>
            {
                e.Handled = true;
                _pinnedConversationId = null;
                await RefreshContextFastAsync(force: true);
            };
            convControls.Children.Add(autoChip);
        }

        if (_recentConversations.Count > 1 || _previewMode)
        {
            int curIdx = Math.Max(0, _recentConversations.FindIndex(c => c.ConversationId.Equals(ctx.ConversationId, StringComparison.OrdinalIgnoreCase)));
            int totalConvs = _previewMode && _recentConversations.Count == 0 ? 3 : _recentConversations.Count;
            var idxLabel = MakeLabel($"{curIdx + 1}/{totalConvs}", "#71717A", 9.5, FontWeights.Medium, new Thickness(0, 0, 4, 0));
            convControls.Children.Add(idxLabel);

            Border MakeStepBtn(string glyph, string tip, int delta)
            {
                var b = new Border
                {
                    Width = 17,
                    Height = 16,
                    Margin = new Thickness(2, 0, 0, 0),
                    CornerRadius = new CornerRadius(4),
                    Background = EnergyPalette.Brush("#16FFFFFF"),
                    BorderBrush = EnergyPalette.Brush("#22FFFFFF"),
                    BorderThickness = new Thickness(1),
                    Cursor = Cursors.Hand,
                    ToolTip = tip,
                    Child = new TextBlock
                    {
                        Text = glyph,
                        Foreground = EnergyPalette.Brush("#D4D4D8"),
                        FontSize = 10.5,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, -1, 0, 0)
                    }
                };
                b.MouseLeftButtonDown += (_, e) =>
                {
                    e.Handled = true;
                    CycleConversation(delta);
                };
                return b;
            }

            convControls.Children.Add(MakeStepBtn("‹", "切换到更近的对话", -1));
            convControls.Children.Add(MakeStepBtn("›", "切换到更早的对话", 1));
        }

        Grid.SetColumn(convControls, 2);
        convRow.Children.Add(convControls);
        ctxBody.Children.Add(convRow);

        var ctxTop = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        ctxTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ctxTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ctxTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var ctxLbl = MakeLabel("当前上下文", "#E4E4E7", 12, FontWeights.SemiBold, new Thickness(0));
        Grid.SetColumn(ctxLbl, 0);
        ctxTop.Children.Add(ctxLbl);

        var ctxRatio = MakeLabel(
            ctx.HasData ? $"{ContextSnapshot.FormatCompact(ctx.ContextTokens)} / {ContextSnapshot.FormatCompact(_settings.ContextLimitTokens)}" : "--",
            "#B4B4BE", 11, FontWeights.Medium, new Thickness(0, 0, 8, 0));
        ctxRatio.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(ctxRatio, 1);
        ctxTop.Children.Add(ctxRatio);

        var ctxPctTxt = MakeLabel(ctx.HasData ? $"{Math.Round(usedPct):0}%" : "--", ctxColor, 13, FontWeights.Bold, new Thickness(0));
        Grid.SetColumn(ctxPctTxt, 2);
        ctxTop.Children.Add(ctxPctTxt);
        ctxBody.Children.Add(ctxTop);

        double innerBarW = DetailsWidth - 26;
        var ctxTrack = MakeProgressBar(innerBarW, out var ctxFill, height: 6);
        UpdateBarWithColor(ctxFill, usedPct, innerBarW, ctxColor);
        ctxBody.Children.Add(ctxTrack);

        // Context custom ceiling selector (128k / 150k / 200k / 300k)
        var capRow = new Grid { Margin = new Thickness(0, 9, 0, 0) };
        capRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        capRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        capRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var capTitle = MakeLabel("省钱上限", "#9CA3AF", 11, FontWeights.Normal, new Thickness(0));
        Grid.SetColumn(capTitle, 0);
        capRow.Children.Add(capTitle);

        var capPills = new StackPanel { Orientation = Orientation.Horizontal };
        (int Tokens, string Label)[] caps =
        [
            (128_000, "128k"),
            (150_000, "150k"),
            (200_000, "200k"),
            (300_000, "300k")
        ];
        foreach (var (tokens, label) in caps)
        {
            bool selected = _settings.ContextLimitTokens == tokens;
            var pill = new Border
            {
                Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(4, 0, 0, 0),
                CornerRadius = new CornerRadius(6),
                Background = EnergyPalette.Brush(selected ? "#34818CF8" : "#12FFFFFF"),
                BorderBrush = EnergyPalette.Brush(selected ? "#66818CF8" : "#1AFFFFFF"),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Child = MakeLabel(label, selected ? "#E0E7FF" : "#A1A1AA", 10.5, selected ? FontWeights.SemiBold : FontWeights.Normal, new Thickness(0))
            };
            pill.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                _settings.ContextLimitTokens = tokens;
                _settings.Save();
                ApplyData(_snapshot, _context);
            };
            capPills.Children.Add(pill);
        }
        Grid.SetColumn(capPills, 2);
        capRow.Children.Add(capPills);
        ctxBody.Children.Add(capRow);

        ctxCard.Child = ctxBody;
        _detailsView.Children.Add(ctxCard);

        // Session Telemetry rows (compact, genuinely useful stats)
        var statsBox = new StackPanel { Margin = new Thickness(2, 0, 2, 10) };
        statsBox.Children.Add(MakeStatRow("上次回复", ctx.HasData ? ContextSnapshot.FormatCompact(ctx.LastInputTokens + ctx.LastOutputTokens) : "--"));
        statsBox.Children.Add(MakeStatRow("缓存命中率", ctx.HasData ? $"{ctx.CacheHitRatio:0.0}%" : "--"));
        statsBox.Children.Add(MakeStatRow("本对话累计", ctx.HasData ? $"{ContextSnapshot.FormatCompact(ctx.TotalTokens)} · {ctx.ModelTurns} 轮" : "--"));

        var active = snap.FindGroup(_settings.ActiveGroupId);
        if (snap.Error is not null)
        {
            var status = MakeStatRow("额度", active is null ? "不可用" : "显示上次数据");
            status.ToolTip = snap.Error;
            statsBox.Children.Add(status);
        }
        var secondary = snap.Groups.FirstOrDefault(g => g != active);
        if (secondary is not null)
        {
            string secName = string.IsNullOrWhiteSpace(secondary.ShortLabel) ? secondary.DisplayName : secondary.ShortLabel;
            string secVal = $"5h {QuotaPercentLabel(secondary.FiveHour)} · 周 {QuotaPercentLabel(secondary.Weekly)}";
            statsBox.Children.Add(MakeStatRow(secName, secVal));
        }
        _detailsView.Children.Add(statsBox);

        // Action bar: One-click Copy "/compact" button
        var compactLabel = MakeLabel("复制 /compact 压缩上下文", "#E0E7FF", 11.5, FontWeights.SemiBold, new Thickness(0));
        compactLabel.HorizontalAlignment = HorizontalAlignment.Center;
        var compactBtn = new Border
        {
            Margin = new Thickness(0, 0, 0, 10),
            Padding = new Thickness(0, 6.5, 0, 6.5),
            CornerRadius = new CornerRadius(9),
            Background = EnergyPalette.Brush("#26818CF8"),
            BorderBrush = EnergyPalette.Brush("#44818CF8"),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            Child = compactLabel
        };
        compactBtn.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            try { Clipboard.SetText("/compact"); } catch { }
            compactLabel.Text = "✓ 已复制 /compact（粘贴回车即可压缩）";
            var resetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            resetTimer.Tick += (_, _) =>
            {
                resetTimer.Stop();
                compactLabel.Text = "复制 /compact 压缩上下文";
            };
            resetTimer.Start();
        };
        _detailsView.Children.Add(compactBtn);

        // Footer: Credits + 4-corner buttons + Refresh
        var footer = new Grid();
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        string creditsStr = snap.AiCredits is double c ? $"⚡{Math.Round(c):0}" : "⚡--";
        string timeStr = snap.FetchedAt is DateTimeOffset t ? $" · {t.ToLocalTime():HH:mm}" : "";
        var meta = MakeLabel(creditsStr + timeStr, "#9CA3AF", 11, FontWeights.Normal, new Thickness(0));
        Grid.SetColumn(meta, 0);
        footer.Children.Add(meta);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        (string Key, string Icon, string Tip)[] cornerBtns =
        [
            ("sidebar-bottom", "◧", "吸附到左侧边栏底部（推荐）"),
            ("top-left", "↖", "吸附到左上角"),
            ("top-right", "↗", "吸附到右上角"),
            ("bottom-left", "↙", "吸附到左下角"),
            ("bottom-right", "↘", "吸附到右下角")
        ];
        foreach (var (key, icon, tip) in cornerBtns)
        {
            bool activeCorner = _settings.Anchor == key;
            var btn = new Border
            {
                Width = 22,
                Height = 20,
                Margin = new Thickness(0, 0, 3, 0),
                CornerRadius = new CornerRadius(5),
                Background = EnergyPalette.Brush(activeCorner ? "#30818CF8" : "#12FFFFFF"),
                BorderBrush = EnergyPalette.Brush(activeCorner ? "#60818CF8" : "#1AFFFFFF"),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                ToolTip = tip,
                Child = new TextBlock
                {
                    Text = icon,
                    Foreground = EnergyPalette.Brush(activeCorner ? "#E0E7FF" : "#9CA3AF"),
                    FontSize = 10.5,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            btn.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                SelectAnchor(key);
                RebuildDetailsView(_snapshot, _context);
            };
            actions.Children.Add(btn);
        }

        var refreshBtn = new Border
        {
            Padding = new Thickness(7, 2.5, 7, 2.5),
            Margin = new Thickness(3, 0, 0, 0),
            CornerRadius = new CornerRadius(6),
            Background = EnergyPalette.Brush("#1AFFFFFF"),
            Cursor = Cursors.Hand,
            Child = MakeLabel("↻", "#E4E4E7", 11, FontWeights.SemiBold, new Thickness(0))
        };
        refreshBtn.MouseLeftButtonDown += async (_, e) => { e.Handled = true; await RefreshAllAsync(); };
        actions.Children.Add(refreshBtn);

        Grid.SetColumn(actions, 2);
        footer.Children.Add(actions);
        _detailsView.Children.Add(footer);
    }

    private static Grid MakeStatRow(string label, string value)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 5) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var l = MakeLabel(label, "#9CA3AF", 11.5, FontWeights.Normal, new Thickness(0));
        Grid.SetColumn(l, 0);
        g.Children.Add(l);

        var v = MakeLabel(value, "#E4E4E7", 11.5, FontWeights.SemiBold, new Thickness(0));
        Grid.SetColumn(v, 2);
        g.Children.Add(v);
        return g;
    }

    private Dictionary<string, Point> ComputeCornerAnchors(double hostW, double hostH, double winW, double winH)
    {
        double sidebar = Math.Min(_settings.SidebarEstimate, Math.Max(40, hostW - 340));
        double chatLeft = sidebar;
        double chatTop = 44;
        double chatW = Math.Max(260, hostW - sidebar);
        double chatH = Math.Max(200, hostH - 44);

        double inset = 14;
        double left = chatLeft + inset - OuterPadding;
        double right = Math.Max(left, chatLeft + chatW - inset - winW + OuterPadding);

        double composerW = Math.Min(740, chatW - 48);
        bool fitsBesideComposer = (chatW - composerW) / 2.0 >= (winW - OuterPadding * 2) + 20;
        double bottomInset = fitsBesideComposer ? 16 : 118;
        double top = chatTop + 12 - OuterPadding;
        double bottom = Math.Max(top, chatTop + chatH - bottomInset - winH + OuterPadding);

        double sidebarLeft = 8 - OuterPadding;
        double sidebarBottom = Math.Max(52 - OuterPadding, hostH - 46 - winH + OuterPadding);

        return new Dictionary<string, Point>
        {
            ["sidebar-bottom"] = new(sidebarLeft, sidebarBottom),
            ["top-left"] = new(left, top),
            ["top-right"] = new(right, top),
            ["bottom-left"] = new(left, bottom),
            ["bottom-right"] = new(right, bottom)
        };
    }

    private static TextBlock MakeLabel(string text, string hex, double size, FontWeight weight, Thickness margin)
        => MakeLabel(text, (Color)ColorConverter.ConvertFromString(hex), size, weight, margin);

    private static TextBlock MakeLabel(string text, Color color, double size, FontWeight weight, Thickness margin)
        => new()
        {
            Text = text,
            Foreground = EnergyPalette.Brush(color),
            FontSize = size,
            FontWeight = weight,
            Margin = margin,
            VerticalAlignment = VerticalAlignment.Center
        };

    private static Border MakeProgressBar(double width, out Border fill, double height = 6)
    {
        fill = new Border
        {
            Width = width,
            Height = height,
            CornerRadius = new CornerRadius(height / 2),
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = EnergyPalette.Brush("#22C55E")
        };
        return new Border
        {
            Width = width,
            Height = height,
            CornerRadius = new CornerRadius(height / 2),
            Background = EnergyPalette.Brush("#342C295A"),
            VerticalAlignment = VerticalAlignment.Center,
            ClipToBounds = true,
            Child = fill
        };
    }

    private static void UpdateBar(Border fill, double percent, double fullWidth)
        => UpdateBarWithColor(fill, percent, fullWidth, EnergyPalette.At(percent));

    private static void UpdateBarWithColor(Border fill, double percent, double fullWidth, Color color)
    {
        double clamped = Math.Clamp(percent, 0, 100);
        fill.Width = clamped <= 0.1 ? 0 : Math.Max(6, fullWidth * clamped / 100.0);
        var lighter = Color.FromRgb(
            (byte)Math.Min(255, color.R + 28),
            (byte)Math.Min(255, color.G + 28),
            (byte)Math.Min(255, color.B + 28));
        var brush = new LinearGradientBrush(color, lighter, new Point(0, 0.5), new Point(1, 0.5));
        brush.Freeze();
        fill.Background = brush;
    }

    private static Geometry BuildArcGeometry(double cx, double cy, double r, double percent)
    {
        double clamped = Math.Clamp(percent, 0, 100);
        if (clamped <= 0.5) return Geometry.Empty;
        if (clamped >= 99.5) clamped = 99.5;

        double angle = clamped / 100.0 * 360.0;
        double rad = (angle - 90.0) * Math.PI / 180.0;
        var start = new Point(cx, cy - r);
        var end = new Point(cx + r * Math.Cos(rad), cy + r * Math.Sin(rad));

        var fig = new PathFigure { StartPoint = start, IsClosed = false };
        fig.Segments.Add(new ArcSegment(end, new Size(r, r), 0, angle > 180, SweepDirection.Clockwise, true));
        var geo = new PathGeometry([fig]);
        geo.Freeze();
        return geo;
    }

    public static void ExportPreviews(QuotaSnapshot snapshot, ContextSnapshot context, string compactPath, string detailsPath)
    {
        RenderState(snapshot, context, openDetails: false, compactPath);
        RenderState(snapshot, context, openDetails: true, detailsPath);
    }

    private static void RenderState(QuotaSnapshot snapshot, ContextSnapshot context, bool openDetails, string outputPath)
    {
        var win = new EnergyWindow(new AppSettings(), previewMode: true)
        {
            ShowActivated = false,
            Left = -10000,
            Top = -10000
        };
        win.ApplyData(snapshot, context);
        if (openDetails) win.ToggleDetails(true);
        win.Show();
        win.UpdateLayout();

        const double scale = 2.0;
        var element = win._rootGrid;
        int pxW = Math.Max(1, (int)Math.Ceiling((element.ActualWidth + OuterPadding * 2) * scale));
        int pxH = Math.Max(1, (int)Math.Ceiling((element.ActualHeight + OuterPadding * 2) * scale));

        var rtb = new RenderTargetBitmap(pxW, pxH, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(EnergyPalette.Brush("#121129"), null, new Rect(0, 0, pxW / scale, pxH / scale));
            dc.DrawRectangle(new VisualBrush(element) { Stretch = Stretch.None }, null, new Rect(OuterPadding, OuterPadding, element.ActualWidth, element.ActualHeight));
        }
        rtb.Render(dv);

        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outputPath)!);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(outputPath);
        encoder.Save(fs);
        win.Close();
    }
}
