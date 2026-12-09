using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PuJiang.V1.Application;
using PuJiang.Domain;
using PuJiang.V1.Persistence;
using ZupuPaiBan.Services;
using System.Windows.Shapes;
using System.Windows.Data;
using System.Globalization;

namespace ZupuPaiBan.Views;

// Isolated sample surface. The existing workbench and its legacy data path remain untouched.
public sealed partial class V1FirstRootWindow : Window
{
    private readonly FirstRootApplication _app;
    private readonly ChildApplication? _children;
    private readonly SpouseApplication? _spouses;
    private readonly PersonProfileApplication? _profiles;
    private readonly PersonArchiveApplication? _archive;
    private readonly IsolatedPortraitStore? _portraits;
    private readonly IsolatedMarriageDescriptionStore? _marriageDescriptions;
    private V1PersonArchiveEditor? _archiveEditor;
    private readonly IsolatedPlacementAnnotationStore? _annotations;
    private V1PlacementAnnotationsEditor? _annotationEditor;
    private bool _marriageOpen;
    private Guid? _selectedSpouseId;
    private readonly GenerationApplication? _generations;
    private readonly ChildOrderApplication? _childOrders;
    private readonly BranchApplication? _branches;
    private readonly SuccessionApplication? _succession;
    private readonly TiaoApplication? _tiao;
    private CreateTiao? _pendingTiao;
    private SetTiaoMothers? _pendingTiaoMothers;
    private bool _tiaoUnknown;
    private CreateSuccession? _pendingSuccession;
    private SetHeirMother? _pendingHeirMother;
    private bool _successionUnknown;
    private (Guid Lineage, Guid Source, Guid Target)? _lastSuccessionSelection;
    private readonly Dictionary<Guid, ChildOrderSnapshot> _orderSnapshots = new();
    private readonly Dictionary<Guid, string> _orderIssues = new();
    private MoveChildOrder? _pendingChildOrder;
    private DetachBranch? _pendingDetach;
    private AttachBranch? _pendingAttach;
    private (Guid Lineage, Guid Source, Guid Target)? _lastAttachSelection;
    private DeleteBranch? _pendingDelete;
    private DeleteSpouse? _pendingSpouseDelete;
    private UpdateRootParents? _pendingRootParents;
    private TextBox? _rootFatherInput, _rootMotherInput;
    private bool _branchUnknown;
    private bool _childOrderUnknown;
    private Point? _childDragStart;
    private ChildOrderSnapshot? _childDragSnapshot;
    private readonly Guid _genealogy;
    private Guid _lineage;
    private readonly LineageApplication? _lineages;
    private readonly ListBox _lineageList = new() { DisplayMemberPath = "Label", Margin = new Thickness(0, 8, 0, 0), MaxHeight = 180 };
    private readonly StackPanel _home = new() { Margin = new Thickness(8), Visibility = Visibility.Collapsed };
    private DockPanel? _canvasPanel;
    private bool _navigation;
    private readonly string _surname;
    private readonly Canvas _canvas = new() { Background = Brushes.White, MinWidth = 650, MinHeight = 360 };
    private readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly Canvas _generationHeader = new() { Height = 26, Background = Brushes.WhiteSmoke, ClipToBounds = true, IsHitTestVisible = false };
    private int? _headerFirstGeneration, _headerLastGeneration;
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly TextBlock _status = new() { Margin = new Thickness(8), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _details = new() { Text = "未选中人物", TextWrapping = TextWrapping.Wrap };
    private readonly Button _create = new() { Content = "添加首节点", Padding = new Thickness(6) };
    private readonly Button _reload = new() { Content = "重新读取", Padding = new Thickness(6), Margin = new Thickness(5, 0, 0, 0) };
    private readonly Button _retry = new() { Content = "重试保存", Padding = new Thickness(6), Margin = new Thickness(5, 0, 0, 0), Visibility = Visibility.Collapsed };
    private readonly Button _abandonOrder = new() { Content = "放弃排行调整", Padding = new Thickness(6), Margin = new Thickness(5, 0, 0, 0), Visibility = Visibility.Collapsed };
    private readonly Button _rebindChild = new() { Content = "重新绑定子女草稿", Padding = new Thickness(6), Margin = new Thickness(5, 0, 0, 0), Visibility = Visibility.Collapsed };
    private readonly Button _addChild = new() { Content = "添加子女", Padding = new Thickness(6), Margin = new Thickness(5, 0, 0, 0) };
    private readonly Button _addSibling = new() { Content = "添加兄弟姐妹", Padding = new Thickness(6), Margin = new Thickness(5, 0, 0, 0) };
    private readonly Button _addSpouse = new() { Content = "添加配偶", Padding = new Thickness(6), Margin = new Thickness(5, 0, 0, 0) };
    private readonly StackPanel _familyDetails = new();
    private readonly ColumnDefinition _profileColumn = new() { Width = new GridLength(300) };
    private readonly Button _panelToggle = new() { Content = "展开面板", Padding = new Thickness(8, 3, 8, 3), HorizontalAlignment = HorizontalAlignment.Right };
    private ScrollViewer? _personDetailsScroll;
    private bool _panelExpanded;
    private TextBox? _input;
    private TextBox? _generationInput;
    private TextBlock? _generationLabel;
    private int? _draftParentGeneration;
    private StackPanel? _inputHost;
    private AddFirstRoot? _pending;
    private AddChild? _pendingChild;
    private AddSibling? _pendingSibling;
    private AddSibling? _siblingDraft;
    private AddSpouse? _pendingSpouse;
    private SetChildMother? _pendingMother;
    private UpdatePersonProfile? _pendingProfile;
    private MoveSpouse? _pendingMove;
    private bool _profileDirty;
    private PersonSex? _selectedSex;
    private int _detailsVersion;
    private bool _detailsReadFailed;
    private enum InputKind { Root, Child, Sibling, Spouse }
    private InputKind _inputKind;
    private IReadOnlyList<RootNode> _rootNodes = Array.Empty<RootNode>();
    private IReadOnlyList<ChildNode> _childNodes = Array.Empty<ChildNode>();
    private IReadOnlyList<SpouseNode> _visibleSpouses = Array.Empty<SpouseNode>();
    private Point? _draftLocation;
    private readonly Guid _draftId = Guid.NewGuid();
    private bool HasPending => _marriageOpen || (_annotationEditor?.HasUnsavedWork ?? false) || (_archiveEditor?.HasUnsavedWork ?? false) || _expansionBusy || _pendingExpansion is not null || _pending is not null || _pendingChild is not null || _pendingSibling is not null || _pendingSpouse is not null || _pendingMother is not null || _pendingProfile is not null || _pendingMove is not null || _pendingChildOrder is not null || _pendingDetach is not null || _pendingAttach is not null || _pendingDelete is not null || _pendingSpouseDelete is not null || _pendingRootParents is not null || _pendingSuccession is not null || _pendingHeirMother is not null || _pendingTiao is not null || _pendingTiaoMothers is not null;
    private bool _saving, _uncertain, _hasRoot, _loadedOk;
    private Guid? _personId, _placementId;
    private Point? _panStart;
    private Point _panOffset;
    private bool _dragged;
    private long _spouseRevision, _draftSpouseRevision, _dragSpouseRevision;
    private Point? _spouseDragStart;
    private double _contentWidth = 650, _contentHeight = 360;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal V1FirstRootWindow(FirstRootApplication app, Guid genealogy, Guid lineage, string surname, ChildApplication? children = null, SpouseApplication? spouses = null, PersonProfileApplication? profiles = null, LineageApplication? lineages = null, GenerationApplication? generations = null, ChildOrderApplication? childOrders = null, BranchApplication? branches = null, SuccessionApplication? succession = null, TiaoApplication? tiao = null, SearchLocationApplication? search = null, IsolatedExpansionStore? expansion = null, IsolatedViewportStore? viewport = null, PersonArchiveApplication? archive = null, IsolatedPortraitStore? portraits = null, IsolatedMarriageDescriptionStore? marriageDescriptions = null, IsolatedPlacementAnnotationStore? annotations = null)
    {
        _archive = archive; _portraits = portraits; _marriageDescriptions = marriageDescriptions; _annotations = annotations;
        _app = app; _genealogy = genealogy; _lineage = lineage; _surname = surname;
        _children = children; _spouses = spouses; _profiles = profiles; _lineages = lineages; _generations = generations; _childOrders = childOrders; _branches = branches; _succession = succession; _tiao = tiao; _searchApp = search;
        _expansion = expansion;
        _viewportStore = viewport;
        Title = "世系编修工作台 — V1 虚构隔离样本"; Width = 1100; Height = 720; MinWidth = 760; MinHeight = 480;
        var outer = new DockPanel(); DockPanel.SetDock(_status, Dock.Bottom); outer.Children.Add(_status);
        DockPanel.SetDock(_retryExpansion, Dock.Bottom); outer.Children.Add(_retryExpansion); _retryExpansion.Click += async (_, _) => await RetryExpansionAsync();
        DockPanel.SetDock(_retryViewport, Dock.Bottom); outer.Children.Add(_retryViewport); _retryViewport.Click += async (_, _) => await FlushViewportAsync(true);
        _viewportTimer.Tick += async (_, _) => await FlushViewportAsync();
        var grid = new Grid(); grid.ColumnDefinitions.Add(new() { Width = new GridLength(210) }); grid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) }); grid.ColumnDefinitions.Add(_profileColumn);
        var left = new StackPanel { Margin = new Thickness(12) }; left.Children.Add(new TextBlock { Text = "谱系管理", FontSize = 17 }); left.Children.Add(new TextBlock { Text = "虚构修谱项目", Margin = new Thickness(0, 12, 0, 0) });
        if (_lineages is not null) { var addLineage = new Button { Content="新建谱系", Margin=new Thickness(0,8,0,0), Padding=new Thickness(6) }; left.Children.Add(addLineage); left.Children.Add(_lineageList); addLineage.Click += async (_,_) => await CreateLineageAsync(); _lineageList.SelectionChanged += async (_,_) => { if (!_navigation && _lineageList.SelectedItem is LineageSummary item && item.Id != _lineage) await SwitchLineageAsync(item.Id); }; }
        AddSearchControls(left);
        grid.Children.Add(left);
        var center = new DockPanel { Margin = new Thickness(8) }; _canvasPanel = center; Grid.SetColumn(center, 1);
        var notice = new TextBlock { Text = "隔离虚构样本；重新进入时可打开上次使用的样本。", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) }; DockPanel.SetDock(notice, Dock.Top); center.Children.Add(notice);
        var tools = new WrapPanel(); tools.Children.Add(_create); tools.Children.Add(_addChild); tools.Children.Add(_addSibling); tools.Children.Add(_addSpouse); tools.Children.Add(_reload); tools.Children.Add(_retry); tools.Children.Add(_abandonOrder); tools.Children.Add(_rebindChild); DockPanel.SetDock(tools, Dock.Top); center.Children.Add(tools);
        DockPanel.SetDock(_generationHeader, Dock.Top); center.Children.Add(_generationHeader);
        _canvas.LayoutTransform = _scale; _scroll.Content = _canvas; center.Children.Add(_scroll); grid.Children.Add(center); Grid.SetColumn(_home, 1); grid.Children.Add(_home);
        _scroll.SizeChanged += (_, _) => FillCanvasViewport();
        _scroll.ScrollChanged += (_, e) => { FillCanvasViewport(); UpdateGenerationHeader(); if (e.HorizontalChange != 0 || e.VerticalChange != 0) QueueViewportSave(); };
        _generationHeader.SizeChanged += (_, _) => UpdateGenerationHeader();
        var right = new StackPanel { Margin = new Thickness(12) };
        var rightHeading = new DockPanel(); DockPanel.SetDock(_panelToggle, Dock.Right); rightHeading.Children.Add(_panelToggle); rightHeading.Children.Add(new TextBlock { Text = "人物资料", FontSize = 17, VerticalAlignment = VerticalAlignment.Center });
        right.Children.Add(rightHeading); right.Children.Add(_details); right.Children.Add(_familyDetails); var rightScroll = new ScrollViewer { Content = right, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }; Grid.SetColumn(rightScroll, 2); grid.Children.Add(rightScroll);
        _panelToggle.Click += (_, _) => SetPanelExpanded(!_panelExpanded);
        SizeChanged += (_, _) => UpdatePanelWidth();
        outer.Children.Add(grid); Content = outer;
        _create.Click += (_, _) => BeginNamed();
        _reload.Click += async (_, _) => await ReloadAsync();
        _addChild.Click += async (_, _) => { try { await BeginChildInputAsync(); } catch (Exception error) { _status.Text = $"无法打开子女草稿：{error.Message}"; } };
        _addSibling.Click += (_, _) => BeginSiblingInput();
        _addSpouse.Click += (_, _) => BeginFamilyInput(InputKind.Spouse);
        _retry.Click += async (_, _) => { if (_pendingTiao is not null || _pendingTiaoMothers is not null) await SubmitTiaoAsync(); else if (_pendingSuccession is not null || _pendingHeirMother is not null) await SubmitSuccessionAsync(); else if (_pendingDetach is not null || _pendingAttach is not null || _pendingDelete is not null || _pendingSpouseDelete is not null || _pendingRootParents is not null) await SubmitBranchAsync(); else if (_pendingChildOrder is not null) await SubmitChildOrderAsync(); else if (_pending is not null) await SubmitPendingAsync(); else await SubmitFamilyAsync(); };
        _abandonOrder.Click += async (_, _) => { if (_saving || _childOrderUnknown || _tiaoUnknown) return; _pendingChildOrder=null; _pendingTiao=null; _pendingTiaoMothers=null; UpdateButtons(); try { await ReloadCoreAsync(); _status.Text="已放弃未保存操作并重新读取。"; } catch(Exception error) { _status.Text=$"重新读取失败：{error.Message}"; } };
        _rebindChild.Click += async (_, _) => await RebindChildAsync();
        _canvas.MouseRightButtonDown += (_, e) => { if (e.OriginalSource != _canvas || _hasRoot || _saving || _pending is not null) return; e.Handled = true; var menu = new ContextMenu(); var item = new MenuItem { Header = "添加首节点" }; item.Click += (_, _) => BeginNamed(); menu.Items.Add(item); menu.PlacementTarget = _canvas; menu.IsOpen = true; };
        _scroll.PreviewMouseWheel += (_, e) => { var point = e.GetPosition(_scroll); var old = _scale.ScaleX; var next = Math.Clamp(old * (e.Delta > 0 ? 1.15 : 1 / 1.15), 0.4, 2.5); var x = (_scroll.HorizontalOffset + point.X) / old; var y = (_scroll.VerticalOffset + point.Y) / old; _scale.ScaleX = _scale.ScaleY = next; _scroll.UpdateLayout(); _scroll.ScrollToHorizontalOffset(x * next - point.X); _scroll.ScrollToVerticalOffset(y * next - point.Y); UpdateGenerationHeader(); QueueViewportSave(); e.Handled = true; };
        _canvas.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource != _canvas || _saving) return; _panStart = e.GetPosition(_scroll); _panOffset = new(_scroll.HorizontalOffset, _scroll.VerticalOffset); _dragged = false; _canvas.CaptureMouse(); e.Handled = true; };
        _canvas.MouseMove += (_, e) => { if (_panStart is not Point start || e.LeftButton != MouseButtonState.Pressed) return; var delta = e.GetPosition(_scroll) - start; if (Math.Abs(delta.X) >= SystemParameters.MinimumHorizontalDragDistance || Math.Abs(delta.Y) >= SystemParameters.MinimumVerticalDragDistance) _dragged = true; if (_dragged) { _scroll.ScrollToHorizontalOffset(_panOffset.X - delta.X); _scroll.ScrollToVerticalOffset(_panOffset.Y - delta.Y); } };
        _canvas.MouseLeftButtonUp += async (_, e) => { if (_panStart is null) return; _panStart = null; _canvas.ReleaseMouseCapture(); e.Handled = true; if (_dragged || _expansionBusy || _pendingExpansion is not null) return; if (_input is not null && !_uncertain) await ConfirmNamedAsync(); else if (_input is null && !_uncertain && !_profileDirty) ClearFocus(); };
        _canvas.LostMouseCapture += (_, _) => _panStart = null;
        Loaded += async (_, _) => { try { await ReloadAsync(); await InitializeViewportAsync(); if (_lineages is not null) await ReloadLineagesAsync(); } finally { _ready.TrySetResult(); } };
        Closing += OnViewportClosing;
    }

    private async Task ReloadLineagesAsync()
    {
        if (_lineages is null) return;
        var items=await _lineages.ListAsync(_genealogy); _navigation=true;
        try { _lineageList.ItemsSource=items; _lineageList.SelectedItem=items.FirstOrDefault(x=>x.Id==_lineage); }
        finally { _navigation=false; }
    }
    private async Task<bool> PrepareNavigationAsync()
    {
        if (_saving || HasPending || _uncertain) { _status.Text="请等待或重试当前保存。"; return false; }
        if (_input is not null || _profileDirty)
        {
            if (MessageBox.Show(this,"当前有未保存信息，是否保存后切换？", "保存提示",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes) return false;
            if (_input is not null) await ConfirmNamedAsync();
            if (_input is not null || _profileDirty || HasPending || _saving) { _status.Text="请完成当前输入并保存后再切换。"; return false; }
        }
        if (!await ConfirmViewportDepartureAsync()) return false;
        return true;
    }
    private async Task CreateLineageAsync()
    {
        if (_lineages is null || _navigation || !await PrepareNavigationAsync()) return;
        var dialog=new V1LineageCreateDialog(_lineages,_genealogy,_surname) { Owner=this }; if (dialog.ShowDialog()!=true || dialog.Command is null) return;
        var previous=_lineage;
        try { _navigation=true; _lineage=dialog.CreatedId; _viewportTimer.Stop(); _viewportCoordinator=null; InvalidateSearch(); ClearFocus(); await ReloadCoreAsync(); _home.Visibility=Visibility.Collapsed; if(_canvasPanel is not null)_canvasPanel.Visibility=Visibility.Visible; await InitializeViewportAsync(); _navigation=false; await ReloadLineagesAsync(); await PromptRootAsync(); }
        catch(Exception error) { _lineage=previous; try { await ReloadCoreAsync(); await ReloadLineagesAsync(); } catch { _loadedOk=false; UpdateButtons(); } _status.Text=$"谱系已创建，但读取失败：{error.Message}。请重新选择。"; }
        finally { _navigation=false; }
    }
    private async Task SwitchLineageAsync(Guid target)
    {
        if (_lineages is null || _navigation) return;
        _navigation=true; _lineageList.IsEnabled=false;
        try { if (!await PrepareNavigationAsync()) return; var home=await _lineages.ReadHomeAsync(_genealogy,target); _lineage=target; _viewportTimer.Stop(); _viewportCoordinator=null; InvalidateSearch(); ClearFocus(); _rootNodes=Array.Empty<RootNode>(); _childNodes=Array.Empty<ChildNode>(); _loadedOk=false; ShowLineageHome(home); }
        catch(Exception error) { _status.Text=$"切换失败：{error.Message}"; }
        finally { _navigation=false; _lineageList.IsEnabled=true; await ReloadLineagesAsync(); }
    }
    private void ShowLineageHome(LineageHome home)
    {
        _home.Children.Clear(); if(_canvasPanel is not null)_canvasPanel.Visibility=Visibility.Collapsed; _home.Visibility=Visibility.Visible;
        _home.Children.Add(new TextBlock { Text=home.Name, FontSize=20 });
        var edit=new Button { Content="修改谱系资料", HorizontalAlignment=HorizontalAlignment.Left, Padding=new Thickness(6) }; _home.Children.Add(edit);
        edit.Click += async (_,_) => { if(_lineages is null || _navigation)return; var dialog=new V1LineageEditDialog(_lineages,_genealogy,home) {Owner=this}; if(dialog.ShowDialog()==true){ try {ShowLineageHome(await _lineages.ReadHomeAsync(_genealogy,_lineage)); await ReloadLineagesAsync();}catch(Exception error){_status.Text=$"已保存，重新读取失败：{error.Message}";} } };
        _home.Children.Add(new TextBlock { Text=$"分类：{home.Category}　地区：{home.Region}\n主题：{home.Topic}　项目姓氏：{home.Surname}\n郡望堂号：{home.Hall}\n备注：{home.Notes}", TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,8,0,8) });
        var male=home.Total==0?0:(double)home.Male/home.Total*100; var female=home.Total==0?0:(double)home.Female/home.Total*100;
        _home.Children.Add(new TextBlock { Text=$"人物总数：{home.Total}　男：{home.Male}（{male:0.#}%）　女：{home.Female}（{female:0.#}%）　未知：{home.Unknown}" });
        var enter=new Button { Content="进入修谱", Margin=new Thickness(0,10,0,5), Padding=new Thickness(6), HorizontalAlignment=HorizontalAlignment.Left }; _home.Children.Add(enter); enter.Click += async (_,_) => await EnterCanvasAsync(null);
        _home.Children.Add(new TextBlock { Text="首节点", Margin=new Thickness(0,8,0,4), FontWeight=FontWeights.Bold });
        if(home.Roots.Count==0) _home.Children.Add(new TextBlock { Text="暂无首节点" });
        foreach(var root in home.Roots) { var button=new Button { Content=(root.Name.Length==0?"（空姓名）":root.Name)+(root.IsBirthReference?"（出生引用）":root.IsHeirPosition?"（已拆嗣位）":""), Margin=new Thickness(0,2,0,2), HorizontalAlignment=HorizontalAlignment.Left }; _home.Children.Add(button); button.Click += async (_,_) => await EnterCanvasAsync(root); }
        _home.Children.Add(new TextBlock { Text="操作日志（记录谱系、首节点创建及分支挂接）", Margin=new Thickness(0,10,0,4), TextWrapping=TextWrapping.Wrap, FontWeight=FontWeights.Bold });
        if(home.Activities.Count==0) _home.Children.Add(new TextBlock { Text="暂无记录" });
        foreach(var item in home.Activities) _home.Children.Add(new TextBlock { Text=$"{item.OccurredAt.ToLocalTime():yyyy-MM-dd HH:mm}　{item.Kind}　{ActivityDetail(item)}", TextWrapping=TextWrapping.Wrap });
        _details.Text="未选中人物"; _familyDetails.Children.Clear(); _status.Text="已切换谱系。"; UpdateButtons();
    }
    private static string ActivityDetail(LineageActivityView item)
    {
        if (item.Kind != "挂接分支") return item.Detail;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(item.Detail);
            var root = doc.RootElement;
            var oldFather = root.GetProperty("PreviousParents").EnumerateArray().Where(x => x.GetProperty("Role").GetInt32() == (int)ParentRole.Father).Select(x => x.GetProperty("Name").GetString()).FirstOrDefault();
            return $"{root.GetProperty("ChildName").GetString()}：生父由 {oldFather ?? "未记录"} 改为 {root.GetProperty("NewFather").GetString()}";
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { return "挂接记录无法显示详情"; }
    }
    private async Task EnterCanvasAsync(RootNode? root)
    {
        try { await ReloadCoreAsync(); _home.Visibility=Visibility.Collapsed; if(_canvasPanel is not null)_canvasPanel.Visibility=Visibility.Visible; await InitializeViewportAsync(); if(root is not null) { _personId=root.PersonId; _placementId=root.PlacementId; UpdateSelection(); await RefreshFamilyDetailsAsync(); RenderCanvas(); } else if(!_hasRoot) await PromptRootAsync(); }
        catch(Exception error) { _status.Text=$"画布读取失败：{error.Message}"; }
    }
    private async Task PromptRootAsync()
    {
        var dialog=new V1RootDetailsDialog(_app,_genealogy,_lineage,_surname) { Owner=this }; if(dialog.ShowDialog()!=true || dialog.Command is null) return;
        if (dialog.Created is { } created) { _personId=created.PersonId; _placementId=created.PlacementId; }
        await ReloadCoreAsync();
    }

    private void BeginNamed()
    {
        if (!_loadedOk || _saving || _hasRoot || _pending is not null || _input is not null) return;
        _inputKind = InputKind.Root;
        ShowInput(true);
    }
    private void ShowInput(bool showSurname)
    {
        if (_inputKind is InputKind.Child or InputKind.Sibling) RenderCanvas(true);
        _input = new TextBox { Width = showSurname ? 78 : 110, Height = 34, Text = "", ToolTip = showSurname ? "输入名字（不含项目姓氏）" : "输入配偶完整姓名" };
        _inputHost = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.White, Width = 110, Height = 34 };
        if (showSurname) _inputHost.Children.Add(new TextBlock { Text = _surname, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0) });
        _inputHost.Children.Add(_input);
        var selectedCard = _canvas.Children.OfType<Border>().FirstOrDefault(card => card.Tag switch
        {
            RootNode root => root.PersonId == _personId && root.PlacementId == _placementId,
            ChildNode child => child.PersonId == _personId && child.PlacementId == _placementId,
            _ => false
        });
        var left = _inputKind is InputKind.Child or InputKind.Sibling && _draftLocation is Point d ? d.X : selectedCard is null || _inputKind == InputKind.Root ? 20 : Canvas.GetLeft(selectedCard);
        var top = _inputKind is InputKind.Child or InputKind.Sibling && _draftLocation is Point p ? p.Y : selectedCard is null || _inputKind == InputKind.Root ? 50 : Canvas.GetTop(selectedCard) + 42 + _visibleSpouses.Count * 38;
        Canvas.SetLeft(_inputHost, left); Canvas.SetTop(_inputHost, top); _canvas.Children.Add(_inputHost);
        if (_inputKind != InputKind.Spouse)
        {
            _draftParentGeneration = _inputKind switch
            {
                InputKind.Child => _rootNodes.Where(x => x.PlacementId == _placementId).Select(x => x.Generation).Concat(_childNodes.Where(x => x.PlacementId == _placementId).Select(x => x.Generation)).SingleOrDefault(),
                InputKind.Sibling => _rootNodes.Where(x => x.PlacementId == _siblingDraft?.ParentPlacementId).Select(x => x.Generation).Concat(_childNodes.Where(x => x.PlacementId == _siblingDraft?.ParentPlacementId).Select(x => x.Generation)).SingleOrDefault(),
                _ => null
            };
            if (_inputKind == InputKind.Root) {
            _generationLabel = new TextBlock { Text = "世代", Background = Brushes.White, Width = 36, Height = 26, Padding = new Thickness(3, 4, 0, 0) };
            Canvas.SetLeft(_generationLabel, left); Canvas.SetTop(_generationLabel, top + 35); _canvas.Children.Add(_generationLabel);
            _generationInput = new TextBox { Width = 74, Height = 26, ToolTip = "主线世代（正整数）", Text = _draftParentGeneration is int n && n < int.MaxValue ? (n + 1).ToString() : "" };
            Canvas.SetLeft(_generationInput, left + 36); Canvas.SetTop(_generationInput, top + 35); _canvas.Children.Add(_generationInput);
            _generationInput.PreviewKeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; if (!_uncertain) await ConfirmNamedAsync(); } else if (e.Key == Key.Escape && !_uncertain && !_saving) { e.Handled = true; CancelInput(); } };
            }
        }
        _input.PreviewKeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; if (!_uncertain) await ConfirmNamedAsync(); } else if (e.Key == Key.Escape && !_uncertain && !_saving) { e.Handled = true; CancelInput(); } };
        _input.Focus(); _status.Text = _inputKind == InputKind.Root ? "输入名字及主世系，Enter 或单击画布空白提交；Esc 取消。" : "输入名字，Enter 或单击画布空白提交；Esc 取消。";
    }
    private void FillCanvasViewport()
    {
        if (_scroll.ViewportWidth <= 0 || _scroll.ViewportHeight <= 0) return;
        _canvas.MinWidth = Math.Max(_contentWidth, (_scroll.ViewportWidth - 1) / _scale.ScaleX);
        _canvas.MinHeight = Math.Max(_contentHeight, (_scroll.ViewportHeight - 1) / _scale.ScaleY);
    }
    private void UpdateGenerationHeader()
    {
        _generationHeader.Children.Clear();
        if (_headerFirstGeneration is not int first || _headerLastGeneration is null || _generationHeader.ActualWidth <= 0) return;
        var step = 174 * _scale.ScaleX;
        var start = Math.Max(0L, (long)Math.Floor((_scroll.HorizontalOffset - 20 * _scale.ScaleX) / step) - 1);
        var end = Math.Min((long)int.MaxValue - first, (long)Math.Ceiling((_scroll.HorizontalOffset + _generationHeader.ActualWidth) / step));
        for (var col = start; col <= end; col++)
        {
            var text = new TextBlock { Text = $"第 {(long)first + col} 世", FontWeight = FontWeights.SemiBold };
            Canvas.SetLeft(text, (20 + col * 174) * _scale.ScaleX - _scroll.HorizontalOffset); Canvas.SetTop(text, 4); _generationHeader.Children.Add(text);
        }
    }
    private async Task ConfirmNamedAsync()
    {
        if (_input is null || _saving || _uncertain || _expansionBusy || _pendingExpansion is not null) return;
        var name = _input.Text.Trim();
        if (name.Length == 0) { _status.Text = "请输入姓名后保存，或按 Esc 取消。"; _input.Focus(); return; }
        int generation = 0;
        if (_inputKind == InputKind.Root && (!int.TryParse(_generationInput?.Text, out generation) || generation <= 0)) { _status.Text = "请输入有效的主世系。输入已保留。"; _generationInput?.Focus(); return; }
        if (_inputKind is InputKind.Child or InputKind.Sibling) { if (_draftParentGeneration is null or <= 0 or int.MaxValue) { _status.Text = "父亲世代无法确定下一世，输入已保留。"; return; } generation = _draftParentGeneration.Value + 1; }
        if (_inputKind == InputKind.Root) { _pending = new(Guid.NewGuid(), _genealogy, _lineage, RootNameMode.Named, _surname + name, generation); await SubmitPendingAsync(); }
        else if (_personId is Guid person && _placementId is Guid placement)
        {
            if (_inputKind == InputKind.Child) { var tiao = _childNodes.SingleOrDefault(x => x.PlacementId == placement && x.PersonId == person && x.PositionKind == ChildPositionKind.Tiao); _pendingChild = new(Guid.NewGuid(), _genealogy, _lineage, person, tiao?.TiaoSourcePlacementId ?? placement, RootNameMode.Named, _surname + name, _draftSpouseRevision, generation, _draftParentGeneration, tiao?.PlacementId); }
            else if (_inputKind == InputKind.Sibling) { if (_siblingDraft is null) { _status.Text = "兄弟姐妹草稿已失效，请取消后重新选择。"; return; } _pendingSibling = _siblingDraft with { OperationId = Guid.NewGuid(), Name = _surname + name, Generation = generation, ExpectedParentGeneration = _draftParentGeneration }; }
            else _pendingSpouse = new(Guid.NewGuid(), _genealogy, _lineage, person, placement, RootNameMode.Named, name);
            await SubmitFamilyAsync();
        }
    }
    private void BeginSiblingInput()
    {
        if (!_loadedOk || _selectedSpouseId is not null || _saving || HasPending || _profileDirty || _input is not null || _children is null || _personId is not Guid person || _placementId is not Guid placement) return;
        var source = _childNodes.SingleOrDefault(x => x.PersonId == person && x.PlacementId == placement);
        if (source is null) { _status.Text = "当前为独立根节点，不能添加兄弟姐妹。"; return; }
        var parent = _rootNodes.Where(x => x.PlacementId == source.ParentPlacementId).Select(x => (Guid?)x.PersonId)
            .Concat(_childNodes.Where(x => x.PlacementId == source.ParentPlacementId).Select(x => (Guid?)x.PersonId)).SingleOrDefault();
        if (parent is null) { _status.Text = "父位置失效，请重新读取。"; return; }
        _siblingDraft = new(Guid.Empty, _genealogy, _lineage, person, placement, parent.Value, source.ParentPlacementId, source.FatherRelationshipId, source.MotherId, source.MotherExplicitlyCleared, "");
        _inputKind = InputKind.Sibling; ShowInput(true);
    }
    private void BeginFamilyInput(InputKind kind)
    {
        if (_rootNodes.Any(x => x.IsBirthReference && x.PersonId == _personId && x.PlacementId == _placementId)) { _status.Text = "出生引用不承接后代，请选择承接位置。"; return; }
        if (!_loadedOk || _selectedSpouseId is not null || _saving || HasPending || _profileDirty || _input is not null || _personId is null || _placementId is null || _profiles is not null && _selectedSex != PersonSex.Male) return;
        if (kind == InputKind.Child && _children is null || kind == InputKind.Spouse && _spouses is null) return;
        _rebindChild.Content = "重新绑定子女草稿"; _rebindChild.Visibility = Visibility.Collapsed; _inputKind = kind; if (kind == InputKind.Child) _draftSpouseRevision = _spouseRevision; ShowInput(kind == InputKind.Child);
    }
    private async Task RebindChildAsync()
    {
        if (_inputKind == InputKind.Sibling && !_saving && !HasPending && _input is not null && _siblingDraft is { } original && _children is not null)
        {
            try
            {
                var refreshed = (await _children.ReadAsync(_genealogy, _lineage)).SingleOrDefault(x => x.PersonId == original.SourcePersonId && x.PlacementId == original.SourcePlacementId)
                    ?? throw new InvalidOperationException("来源位置已失效，请取消后重新选择。");
                if (refreshed.ParentPlacementId != original.ParentPlacementId) throw new InvalidOperationException("父位置已变化，请取消后重新选择。");
                var roots = await _app.ReadAsync(_genealogy, _lineage);
                var allChildren = await _children.ReadAsync(_genealogy, _lineage);
                _draftParentGeneration = roots.Nodes.Where(x => x.PlacementId == original.ParentPlacementId && x.PersonId == original.ParentPersonId).Select(x => x.Generation).Concat(allChildren.Where(x => x.PlacementId == original.ParentPlacementId && x.PersonId == original.ParentPersonId).Select(x => x.Generation)).SingleOrDefault() ?? throw new InvalidOperationException("父人物世代无法确认。");
                _siblingDraft = original with { ExpectedFatherRelationshipId = refreshed.FatherRelationshipId, ExpectedMotherId = refreshed.MotherId, ExpectedMotherCleared = refreshed.MotherExplicitlyCleared };
                _rebindChild.Visibility = Visibility.Collapsed; _status.Text = $"已重新读取来源资料，父亲为第 {_draftParentGeneration} 世；输入保留，请确认后提交。"; _input.Focus();
            }
            catch (Exception error) { _status.Text = $"无法重新绑定：{error.Message}。草稿已保留。"; }
            return;
        }
        if (_saving || HasPending || _input is null || _inputKind != InputKind.Child || _spouses is null || _personId is not Guid person || _placementId is not Guid place) return;
        try
        {
            var snapshot = await _spouses.ReadSnapshotAsync(_genealogy, _lineage, person, place);
            var roots = await _app.ReadAsync(_genealogy, _lineage);
            var allChildren = _children is null ? Array.Empty<ChildNode>() : await _children.ReadAsync(_genealogy, _lineage);
            _draftParentGeneration = roots.Nodes.Where(x => x.PlacementId == place && x.PersonId == person).Select(x => x.Generation).Concat(allChildren.Where(x => x.PlacementId == place && x.PersonId == person).Select(x => x.Generation)).SingleOrDefault() ?? throw new InvalidOperationException("父人物世代无法确认。");
            _spouseRevision = _draftSpouseRevision = snapshot.Revision;
            _rebindChild.Visibility = Visibility.Collapsed;
            _status.Text = $"已重新绑定配偶顺序及父亲第 {_draftParentGeneration} 世，输入保留，请确认后提交。";
            _input.Focus();
        }
        catch (Exception error) { _status.Text = $"无法重新绑定：{error.Message}。草稿已保留。"; }
    }
    private async Task SubmitFamilyAsync()
    {
        if (_saving || !HasPending) return;
        var restoreSpouse = _pendingProfile is { } profileToSave && profileToSave.PersonId == _selectedSpouseId ? _selectedSpouseId : null;
        _saving = true; UpdateButtons(); if (_input is not null) _input.IsReadOnly = true; if (_generationInput is not null) _generationInput.IsReadOnly = true;
        try
        {
            try
            {
                if (_pendingChild is { } child && _children is not null)
                {
                    var saved = await _children.ExecuteAsync(child);
                    _personId = saved.PersonId; _placementId = saved.PlacementId; _pendingChild = null;
                }
                else if (_pendingSibling is { } sibling && _children is not null)
                {
                    var saved = await _children.ExecuteSiblingAsync(sibling);
                    _personId = saved.PersonId; _placementId = saved.PlacementId; _pendingSibling = null;
                }
                else if (_pendingSpouse is { } spouse && _spouses is not null) { await _spouses.AddAsync(spouse); _pendingSpouse = null; }
                else if (_pendingMother is { } mother && _spouses is not null) { await _spouses.SetMotherAsync(mother); _pendingMother = null; }
                else if (_pendingProfile is { } profile && _profiles is not null) { await _profiles.UpdateAsync(profile); _pendingProfile = null; _profileDirty = false; }
                else if (_pendingMove is { } move && _spouses is not null) { await _spouses.MoveAsync(move); _pendingMove = null; }
                else return;
            }
            catch (Exception error)
            {
                try
                {
                    var committed = _pendingChild is { } c && _children is not null ? await _children.HasReceiptAsync(c.OperationId)
                        : _pendingSibling is { } sibling && _children is not null ? await _children.HasSiblingReceiptAsync(sibling.OperationId)
                        : _pendingSpouse is { } s && _spouses is not null ? await _spouses.HasReceiptAsync(s.OperationId, false)
                        : _pendingMother is { } m && _spouses is not null ? await _spouses.HasReceiptAsync(m.OperationId, true)
                        : _pendingProfile is { } p && _profiles is not null ? await _profiles.HasReceiptAsync(p.OperationId)
                        : _pendingMove is { } order && _spouses is not null ? await _spouses.HasOrderReceiptAsync(order.OperationId)
                        : true;
                    if (!committed)
                    {
                        var failedChild = _pendingChild; var failedSibling = _pendingSibling;
                        _pendingChild = null; _pendingSibling = null; _pendingSpouse = null; _pendingMother = null; _pendingProfile = null; _pendingMove = null; _uncertain = false;
                        if (_input is not null) _input.IsReadOnly = false; if (_generationInput is not null) _generationInput.IsReadOnly = false;
                        _status.Text = $"未保存：{error.Message}。草稿已保留，可修改后重试。";
                        if (failedSibling is not null && _input is not null) { _rebindChild.Content = "重新读取兄弟姐妹草稿"; _rebindChild.Visibility = Visibility.Visible; }
                        if (failedChild is not null && _input is not null && _spouses is not null)
                        {
                            _rebindChild.Visibility = Visibility.Visible;
                            try { var current = await _spouses.ReadSnapshotAsync(_genealogy, _lineage, failedChild.ParentPersonId, failedChild.ParentPlacementId); if (current.Revision != failedChild.ExpectedSpouseRevision) { _rebindChild.Visibility = Visibility.Visible; _status.Text = "配偶顺序已变化，草稿已保留；请重新绑定后确认提交。"; } }
                            catch { /* Preserve the original error and draft if the current context cannot be read. */ }
                        }
                        return;
                    }
                }
                catch { /* Receipt lookup failed: retain the same operation for a safe retry. */ }
                _uncertain = true; _status.Text = $"保存未确认：{error.Message}。草稿已保留，请重试同一操作。"; return;
            }
            _uncertain = false;
            if (_inputHost is not null) _canvas.Children.Remove(_inputHost);
            if (_generationInput is not null) _canvas.Children.Remove(_generationInput); if (_generationLabel is not null) _canvas.Children.Remove(_generationLabel); _generationInput = null; _generationLabel = null;
            _inputHost = null; _input = null; _siblingDraft = null;
            _rebindChild.Visibility = Visibility.Collapsed;
            try { await ReloadCoreAsync(); _status.Text = "已保存并重新读取。"; }
            catch (Exception error) { _status.Text = $"已保存，但画布读取失败：{error.Message}。请重新读取。"; }
        }
        finally { _saving = false; UpdateButtons(); }
        if (restoreSpouse is Guid spouseToRestore && _personId is Guid owner && _placementId is Guid ownerPlace && _visibleSpouses.Any(x => x.PersonId == spouseToRestore)) await SelectSpouseAsync(spouseToRestore, owner, ownerPlace);
    }
    private async Task SubmitPendingAsync()
    {
        if (_saving || _pending is not { } command) return;
        _saving = true; UpdateButtons(); if (_input is not null) _input.IsReadOnly = true; if (_generationInput is not null) _generationInput.IsReadOnly = true;
        try
        {
            RootCreated saved;
            try { saved = await _app.ExecuteAsync(command); }
            catch (Exception error)
            {
                // A completed read of an empty isolated lineage proves this attempt did not commit.
                // If reading fails or a root exists, retain the operation ID and replay it unchanged.
                try
                {
                    if ((await _app.ReadAsync(_genealogy, _lineage)).Nodes.Count == 0)
                    {
                        _pending = null; _uncertain = false;
                        if (_input is not null) _input.IsReadOnly = false; if (_generationInput is not null) _generationInput.IsReadOnly = false;
                        _status.Text = $"未保存：{error.Message}。输入已保留，可修改后重试。";
                        return;
                    }
                }
                catch { /* The write outcome is still unknown; do not generate a new operation. */ }
                _uncertain = true; _status.Text = $"保存未确认：{error.Message}。输入已保留，请重试同一操作。"; return;
            }
            _pending = null; _uncertain = false; _personId = saved.PersonId; _placementId = saved.PlacementId; _hasRoot = true;
            if (_inputHost is not null) _canvas.Children.Remove(_inputHost);
            if (_generationInput is not null) _canvas.Children.Remove(_generationInput); if (_generationLabel is not null) _canvas.Children.Remove(_generationLabel); _generationInput = null; _generationLabel = null;
            _inputHost = null; _input = null;
            try { await ReloadCoreAsync(); _status.Text = "首节点已保存并选中。"; }
            catch (Exception error) { _status.Text = $"已保存，但画布读取失败：{error.Message}。请重新读取。"; }
        }
        finally { _saving = false; UpdateButtons(); }
    }
    private async Task ReloadAsync()
    {
        if (_saving || HasPending || _input is not null || _profileDirty) { _status.Text = "请先完成当前输入。"; return; }
        InvalidateSearch();
        _saving = true; UpdateButtons();
        try { await ReloadCoreAsync(); _status.Text = _focusLostOnReload ? "原选中位置已失效，已清除选中。" : "已读取隔离样本。"; }
        catch (Exception error) { _status.Text = $"读取失败：{error.Message}"; }
        finally { _saving = false; UpdateButtons(); }
    }
    private async Task ReloadCoreAsync()
    {
        var anchor = CaptureViewportAnchor();
        _focusLostOnReload = false;
        var result = await _app.ReadAsync(_genealogy, _lineage);
        var children = _children is null ? Array.Empty<ChildNode>() : await _children.ReadAsync(_genealogy, _lineage);
        _rootNodes = result.Nodes; _childNodes = children;
        if (_expansion is not null && await _expansion.IsSupportedAsync())
        {
            var firstRoot = await _expansion.InitializeNewLineageAsync(_genealogy, _lineage, ExpansionView);
            if (firstRoot is Guid rootPlace && _personId is null && _placementId is null)
            {
                var root = _rootNodes.Single(x => x.PlacementId == rootPlace);
                _personId = root.PersonId; _placementId = root.PlacementId;
            }
        }
        await LoadExpansionAsync();
        _orderSnapshots.Clear(); _orderIssues.Clear();
        if (_childOrders is not null) foreach (var group in children.GroupBy(x => x.ParentPlacementId))
        {
            try { var snapshot=await _childOrders.ReadAsync(_genealogy,_lineage,group.Key); if(snapshot.Items.Select(x=>(x.PlacementId,x.PersonId,x.Sex,x.Position)).SequenceEqual(group.OrderBy(x=>x.Position).Select(x=>(x.PlacementId,x.PersonId,x.Sex,x.Position)))) _orderSnapshots[group.Key]=snapshot; else _orderIssues[group.Key]="同胞资料读取期间已变化，请重新读取。"; }
            catch (InvalidOperationException error) { _orderIssues[group.Key]=error.Message; }
        }
        _hasRoot = _rootNodes.Count > 0; _loadedOk = true;
        if (_personId is Guid person && _placementId is Guid placement &&
            !_rootNodes.Any(n => n.PersonId == person && n.PlacementId == placement) &&
            !_childNodes.Any(n => n.PersonId == person && n.PlacementId == placement)) { _focusLostOnReload = true; ClearFocus(); }
        UpdateSelection(); await RefreshFamilyDetailsAsync(); RenderCanvas(); RestoreViewportAnchor(anchor);
    }
    private void RenderCanvas(bool previewChild = false)
    {
        var draftHost = _inputHost;
        var focusedInput = _input?.IsKeyboardFocusWithin == true;
        var focusedGeneration = _generationInput?.IsKeyboardFocusWithin == true;
        var previousLeft = draftHost is null ? 20 : Canvas.GetLeft(draftHost);
        var previousTop = draftHost is null ? 50 : Canvas.GetTop(draftHost);
        if (draftHost is not null && _inputKind is InputKind.Child or InputKind.Sibling) previewChild = true;
        try
        {
        _canvas.Children.Clear(); _draftLocation = null;
        var previewParent = _inputKind == InputKind.Sibling ? _siblingDraft?.ParentPlacementId : _childNodes.FirstOrDefault(x => x.PlacementId == _placementId && x.PositionKind == ChildPositionKind.Tiao)?.TiaoSourcePlacementId ?? _placementId;
        var draftOrder = previewChild && previewParent is Guid parent
            ? _childNodes.Count(n => n.ParentPlacementId == parent && n.Sex == PersonSex.Male) + 1 : 0;
        var entries = _rootNodes.Select(n => new DisplayNode(n.PersonId, n.PlacementId, null, n.Name, 0, null, n, n.Generation))
            .Concat(_childNodes.Select(n => new DisplayNode(n.PersonId, n.PlacementId, n.ParentPlacementId, n.Name,
                previewChild && n.ParentPlacementId == previewParent && n.Position >= draftOrder ? n.Position + 1 : n.Position, n.FatherRelationshipId, n, n.Generation))).ToList();
        if (previewChild && previewParent is Guid parentPlace)
            entries.Add(new DisplayNode(_draftId, _draftId, parentPlace, "", draftOrder, _draftId, null));
        var byPlace = entries.ToDictionary(x => x.Placement);
        var topology = new V1PlacementProjection(entries.Select(x => (x.Placement, x.Parent)));
        var visible = topology.Visible(_expansionSnapshot?.Collapsed ?? new HashSet<Guid>());
        var highlighted = _placementId is Guid selected && byPlace.ContainsKey(selected)
            ? topology.PathEdges(selected) : new HashSet<Guid>();
        var generation = new Dictionary<Guid, int>();
        int GetGeneration(DisplayNode item, HashSet<Guid> seen)
        {
            if (generation.TryGetValue(item.Placement, out var existing)) return existing;
            if (!seen.Add(item.Placement)) throw new InvalidOperationException("位置存在循环，无法显示。");
            var parentGeneration = item.Parent is Guid parent ? byPlace.TryGetValue(parent, out var p) ? (int?)GetGeneration(p, seen) : throw new InvalidOperationException("父位置缺失，无法显示。") : null;
            var value = item.Generation ?? (item.Placement == _draftId && parentGeneration is int pg ? checked(pg + 1) : throw new InvalidOperationException("主线人物世代缺失，请先核实。"));
            if (parentGeneration is int previous && value <= previous && item.Original is not ChildNode { PositionKind: ChildPositionKind.Succession or ChildPositionKind.Tiao }) throw new InvalidOperationException("人物世代与父位置冲突，无法显示。");
            seen.Remove(item.Placement); return generation[item.Placement] = value;
        }
        var firstGeneration = entries.Count == 0 ? 0 : entries.Min(x => GetGeneration(x, new()));
        _headerFirstGeneration = entries.Count == 0 ? null : firstGeneration;
        _headerLastGeneration = entries.Count == 0 ? null : entries.Max(x => GetGeneration(x, new()));
        UpdateGenerationHeader();
        var people = entries.Where(x => visible.Contains(x.Placement)).Select(x => new HorizontalLayoutPerson(x.Placement, GetGeneration(x, new()) - firstGeneration, x.Order, 110, 34,
            x.Placement == _placementId ? _visibleSpouses.Count * 38 : 0)).ToArray();
        var edges = entries.Where(x => visible.Contains(x.Placement) && x.Parent is Guid p && visible.Contains(p) && GetGeneration(x, new()) > GetGeneration(byPlace[p], new())).Select(x => new HorizontalLayoutRelationship(x.Relationship!.Value, x.Parent!.Value, x.Placement)).ToArray();
        var layout = HorizontalLineageLayout.Calculate(people, edges, visible, allowSkippedGenerations: true);
        foreach (var edge in layout.Edges.OrderBy(x => highlighted.Contains(x.ChildId)))
        {
            var isHighlighted = highlighted.Contains(edge.ChildId);
            var line = new Polyline { Stroke = isHighlighted ? Brushes.DodgerBlue : Brushes.Gray, StrokeThickness = isHighlighted ? 2.6 : 1.3, IsHitTestVisible = false };
            line.Tag = edge.ChildId;
            Panel.SetZIndex(line, isHighlighted ? 1 : 0);
            foreach (var point in edge.Points) line.Points.Add(new Point(point.X + 20, point.Y + 50));
            _canvas.Children.Add(line);
        }
        var layoutByPlace = layout.Nodes.ToDictionary(x => x.PersonId);
        foreach (var item in entries.Where(x => visible.Contains(x.Placement) && x.Parent is Guid p && visible.Contains(p) && GetGeneration(x, new()) <= GetGeneration(byPlace[p], new())).OrderBy(x => highlighted.Contains(x.Placement)))
        {
            var parentNode = layoutByPlace[item.Parent!.Value]; var childNode = layoutByPlace[item.Placement];
            var left = Math.Max(2, Math.Min(parentNode.X, childNode.X) + 5);
            var isHighlighted = highlighted.Contains(item.Placement);
            var line = new Polyline { Stroke = isHighlighted ? Brushes.DodgerBlue : Brushes.Gray, StrokeThickness = isHighlighted ? 2.6 : 1.3, IsHitTestVisible = false };
            line.Tag = item.Placement;
            Panel.SetZIndex(line, isHighlighted ? 1 : 0);
            line.Points.Add(new Point(parentNode.X + 20, parentNode.Y + 50 + parentNode.Height / 2));
            line.Points.Add(new Point(left, parentNode.Y + 50 + parentNode.Height / 2));
            line.Points.Add(new Point(left, childNode.Y + 50 + childNode.Height / 2));
            line.Points.Add(new Point(childNode.X + 20, childNode.Y + 50 + childNode.Height / 2));
            _canvas.Children.Add(line);
        }
        foreach (var item in layout.Nodes)
        {
            var node = byPlace[item.PersonId];
            if (previewChild && node.Placement == _draftId) { _draftLocation = new Point(item.X + 20, item.Y + 50); continue; }
            var recordedName = node.Original switch { RootNode root => root.GenealogyName, ChildNode child => child.GenealogyName, _ => null };
            var visibleName = recordedName ?? (node.Name.Length == 0 ? "" : node.Name.StartsWith(_surname, StringComparison.Ordinal) ? node.Name[_surname.Length..] : node.Name);
            if (node.Original is ChildNode { PositionKind: ChildPositionKind.BirthReference }) visibleName += "（出嗣）";
            if (node.Original is RootNode { IsBirthReference: true }) visibleName += "（出生引用）";
            if (node.Original is RootNode { IsHeirPosition: true }) visibleName += "（已拆嗣位）";
            if (node.Original is ChildNode { PositionKind: ChildPositionKind.Succession }) visibleName += "（嗣）";
            if (node.Original is ChildNode { PositionKind: ChildPositionKind.Tiao }) visibleName += "（祧）";
            var card = new Border { Width = item.Width, Height = item.Height, Background = _selectedSpouseId is null && node.Person == _personId && node.Placement == _placementId ? Brushes.DarkOrange : Brushes.WhiteSmoke, BorderBrush = node.Name.Length == 0 ? Brushes.SlateGray : Brushes.Transparent, BorderThickness = node.Name.Length == 0 ? new Thickness(1) : new Thickness(0), Padding = new Thickness(4), Child = new TextBlock { Text = visibleName, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }, Tag = node.Original };
            Canvas.SetLeft(card, item.X + 20); Canvas.SetTop(card, item.Y + 50); _canvas.Children.Add(card);
            if (_expansionSnapshot is not null && entries.Any(x => x.Parent == node.Placement && x.Placement != _draftId))
            {
                var children = entries.Where(x => x.Parent == node.Placement && x.Placement != _draftId).ToArray();
                var regular = children.Where(x => GetGeneration(x, new()) > GetGeneration(node, new())).ToArray();
                double junctionX;
                double startX;
                if (regular.Length != 0)
                {
                    startX = item.X + 20 + item.Width;
                    var firstChildX = regular.Min(x => (GetGeneration(x, new()) - firstGeneration) * (item.Width + HorizontalLineageLayout.ColumnGap) + 20);
                    junctionX = startX + (firstChildX - startX) / 2;
                }
                else
                {
                    startX = item.X + 20;
                    var childX = children.Min(x => (GetGeneration(x, new()) - firstGeneration) * (item.Width + HorizontalLineageLayout.ColumnGap));
                    junctionX = Math.Max(2, Math.Min(item.X, childX) + 5) + 20;
                }
                var junctionY = item.Y + 50 + item.Height / 2;
                if (_expansionSnapshot.Collapsed.Contains(node.Placement))
                    _canvas.Children.Add(new Line { X1 = startX, X2 = junctionX, Y1 = junctionY, Y2 = junctionY, Stroke = Brushes.Gray, StrokeThickness = 1.3, IsHitTestVisible = false });
                var fold = new Button { Content = _expansionSnapshot.Collapsed.Contains(node.Placement) ? "+" : "−", Width = 20, Height = 20, Padding = new Thickness(0), Focusable = false, ToolTip = _expansionSnapshot.Collapsed.Contains(node.Placement) ? "展开后代" : "折叠后代" };
                fold.Tag = node.Placement;
                Canvas.SetLeft(fold, junctionX - fold.Width / 2); Canvas.SetTop(fold, junctionY - fold.Height / 2); Panel.SetZIndex(fold, 2); _canvas.Children.Add(fold);
                fold.Click += async (_, _) => { try { await ToggleExpansionAsync(node.Placement); } catch (Exception error) { _status.Text = $"展开操作失败：{error.Message}"; } };
            }
            card.MouseLeftButtonDown += async (_, e) => { e.Handled = true; await SelectCanvasPositionAsync(node.Person, node.Placement); };
            if (node.Original is ChildNode orderChild && _childOrders is not null && _orderSnapshots.TryGetValue(orderChild.ParentPlacementId, out var orderSnapshot))
            {
                card.AllowDrop=true;
                card.PreviewMouseLeftButtonDown += (_,e) => { if(_saving || HasPending || _input is not null || _profileDirty || _placementId!=orderChild.PlacementId) return; _childDragStart=e.GetPosition(card); _childDragSnapshot=orderSnapshot; card.CaptureMouse(); };
                card.PreviewMouseLeftButtonUp += (_,_) => { _childDragStart=null; if(card.IsMouseCaptured) card.ReleaseMouseCapture(); };
                card.PreviewMouseMove += (_,e) => { if(_childDragStart is not Point start || e.LeftButton!=MouseButtonState.Pressed) return; var pt=e.GetPosition(card); if(Math.Abs(pt.X-start.X)<SystemParameters.MinimumHorizontalDragDistance && Math.Abs(pt.Y-start.Y)<SystemParameters.MinimumVerticalDragDistance) return; _childDragStart=null; if(card.IsMouseCaptured) card.ReleaseMouseCapture(); DragDrop.DoDragDrop(card,new DataObject("PuJiang.V1.ChildPlacement",orderChild.PlacementId.ToString("D")),DragDropEffects.Move); };
                card.DragOver += (_,e) => { e.Effects=e.Data.GetDataPresent("PuJiang.V1.ChildPlacement") ? DragDropEffects.Move : DragDropEffects.None; e.Handled=true; };
                card.Drop += async (_,e) => { e.Handled=true; if(_saving || HasPending || _profileDirty || _input is not null || _childDragSnapshot is null || e.Data.GetData("PuJiang.V1.ChildPlacement") is not string id || !Guid.TryParse(id,out var source)) return; await BeginChildOrderAsync(_childDragSnapshot,source,orderChild.PlacementId); };
            }
            if (_children is not null && _spouses is not null)
            {
                var menu = new ContextMenu();
                menu.Closed += (_, _) => { if (_input is null && !_saving) RenderCanvas(); };
                menu.Opened += async (_, _) =>
                {
                    if (_saving || HasPending || _profileDirty || _input is not null) { menu.IsOpen = false; return; }
                    _personId = node.Person; _placementId = node.Placement; UpdateSelection(); await RefreshFamilyDetailsAsync();
                };
                var special = node.Original is ChildNode { PositionKind: not ChildPositionKind.Ordinary };
                var reference = node.Original is ChildNode { PositionKind: ChildPositionKind.BirthReference } or RootNode { IsBirthReference: true };
                var detachedHeir = node.Original is RootNode { IsHeirPosition: true };
                var addChild = new MenuItem { Header = "添加子女", IsEnabled = !reference }; addChild.Click += async (_, _) => { try { await BeginChildInputAsync(); } catch (Exception error) { _status.Text = $"无法打开子女草稿：{error.Message}"; } }; menu.Items.Add(addChild);
                var addSibling = new MenuItem { Header = "添加兄弟姐妹", IsEnabled = node.Parent is not null && !special }; addSibling.Click += (_, _) => BeginSiblingInput(); menu.Items.Add(addSibling);
                var addSpouse = new MenuItem { Header = "添加配偶", IsEnabled = !reference && node.Original is not ChildNode { PositionKind: ChildPositionKind.Tiao } }; addSpouse.Click += (_, _) => BeginFamilyInput(InputKind.Spouse); menu.Items.Add(addSpouse);
                if (_succession is not null && node.Original is ChildNode { PositionKind: ChildPositionKind.Ordinary } source)
                {
                    var inherit = new MenuItem { Header = "挂接为嗣子" };
                    inherit.Click += async (_, _) => await BeginSuccessionAsync(source.PersonId, source.PlacementId);
                    menu.Items.Add(inherit);
                }
                if (_tiao is not null && (node.Original is ChildNode { PositionKind: ChildPositionKind.Ordinary or ChildPositionKind.Succession or ChildPositionKind.BirthReference } || node.Original is RootNode { IsHeirPosition: true } or RootNode { IsBirthReference: true }) && !_childNodes.Any(x => x.PersonId == node.Person && x.PositionKind == ChildPositionKind.Tiao))
                {
                    var itemTiao = new MenuItem { Header = "挂接为祧子" }; itemTiao.Click += async (_, _) => await BeginTiaoAsync(node.Person, node.Placement); menu.Items.Add(itemTiao);
                }
                if (_succession is not null && detachedHeir)
                {
                    var inherit = new MenuItem { Header = "挂接为嗣子" };
                    inherit.Click += async (_, _) => await BeginSuccessionAsync(node.Person, node.Placement);
                    menu.Items.Add(inherit);
                }
                if (_branches is not null)
                {
                    if (node.Original is RootNode && !detachedHeir)
                    {
                        var attach = new MenuItem { Header = "挂接此分支" };
                        attach.Click += async (_, _) => await BeginAttachAsync(node.Person, node.Placement);
                        menu.Items.Add(attach);
                    }
                    if (node.Original is ChildNode { PositionKind: ChildPositionKind.Ordinary or ChildPositionKind.Succession or ChildPositionKind.BirthReference } detachable && _orderSnapshots.TryGetValue(detachable.ParentPlacementId, out var detachGroup))
                    {
                        var detach = new MenuItem { Header = "拆支" };
                        detach.Click += async (_, _) => { if (_saving || HasPending || _profileDirty || _input is not null) return; _pendingDetach = new(Guid.NewGuid(), _genealogy, _lineage, detachable.PersonId, detachable.PlacementId, detachable.ParentPlacementId, detachGroup.Revision, detachGroup.Evidence, detachable.PositionKind == ChildPositionKind.BirthReference, detachable.PositionKind == ChildPositionKind.BirthReference ? detachable.SuccessionId : null); await SubmitBranchAsync(); };
                        menu.Items.Add(detach);
                    }
                    var delete = new MenuItem { Header = node.Original is ChildNode { PositionKind: ChildPositionKind.Tiao } ? "删除祧子关系" : "删除此分支", IsEnabled = !reference };
                    delete.Click += async (_, _) => await BeginDeleteBranchAsync(node.Person, node.Placement); menu.Items.Add(delete);
                }
                if(node.Original is ChildNode childNode && _childOrders is not null && _orderSnapshots.TryGetValue(childNode.ParentPlacementId,out var group))
                {
                    var peers=group.Items.Where(x=>x.Sex==childNode.Sex).OrderBy(x=>x.Position).ToArray(); var idx=Array.FindIndex(peers,x=>x.PlacementId==childNode.PlacementId);
                    var up=new MenuItem {Header="上移",IsEnabled=idx>0}; if(idx>0) up.Click+=async(_,_)=>await BeginChildOrderAsync(group,childNode.PlacementId,peers[idx-1].PlacementId); menu.Items.Add(up);
                    var down=new MenuItem {Header="下移",IsEnabled=idx>=0 && idx+1<peers.Length}; if(idx>=0 && idx+1<peers.Length) down.Click+=async(_,_)=>await BeginChildOrderAsync(group,childNode.PlacementId,peers[idx+1].PlacementId); menu.Items.Add(down);
                }
                card.ContextMenu = menu;
            }
            if (node.Person == _personId && node.Placement == _placementId)
            {
                for (var index = 0; index < _visibleSpouses.Count; index++)
                {
                    var spouse = _visibleSpouses[index]; var top = item.Y + 50 + 34 + 8 + index * 38;
                    _canvas.Children.Add(new Line { X1 = item.X + 75, X2 = item.X + 75, Y1 = top - 8, Y2 = top, Stroke = Brushes.SlateGray, StrokeThickness = 1.5, IsHitTestVisible = false, Tag = "V1SpouseLink" });
                    var partner = new Border { Width = 110, Height = 34, Background = _selectedSpouseId == spouse.PersonId ? Brushes.DarkOrange : Brushes.WhiteSmoke, Padding = new Thickness(4), Tag = spouse,
                        Child = new TextBlock { Text = spouse.Name, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis } };
                    if (_branches is not null)
                    {
                        var spouseMenu = new ContextMenu(); var deleteSpouse = new MenuItem { Header = "删除配偶" };
                        deleteSpouse.Click += async (_, _) => await BeginDeleteSpouseAsync(node.Person, node.Placement, spouse);
                        spouseMenu.Items.Add(deleteSpouse); partner.ContextMenu = spouseMenu;
                    }
                    partner.MouseLeftButtonUp += async (_, e) =>
                    {
                        if (_spouseDragStart is null || _saving || HasPending || _input is not null || _profileDirty || _profiles is null) return;
                        e.Handled = true; _spouseDragStart = null;
                        await SelectSpouseAsync(spouse.PersonId, node.Person, node.Placement);
                    };
                    partner.AllowDrop = true;
                    partner.PreviewMouseLeftButtonDown += (_, e) => { if (_saving || HasPending || _input is not null || _profileDirty) return; _spouseDragStart = e.GetPosition(partner); _dragSpouseRevision = _spouseRevision; partner.CaptureMouse(); };
                    partner.PreviewMouseLeftButtonUp += (_, _) => { if (partner.IsMouseCaptured) partner.ReleaseMouseCapture(); };
                    partner.PreviewMouseMove += (_, e) =>
                    {
                        if (_spouseDragStart is not Point start || e.LeftButton != MouseButtonState.Pressed) return;
                        var point = e.GetPosition(partner);
                        if (Math.Abs(point.X - start.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(point.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                        _spouseDragStart = null; if (partner.IsMouseCaptured) partner.ReleaseMouseCapture();
                        DragDrop.DoDragDrop(partner, new DataObject("PuJiang.V1.SpouseUnion", spouse.UnionId.ToString("D")), DragDropEffects.Move);
                    };
                    partner.DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent("PuJiang.V1.SpouseUnion") ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true; };
                    partner.Drop += async (_, e) =>
                    {
                        e.Handled = true;
                        if (_saving || HasPending || _input is not null || _profileDirty || _personId is not Guid father || _placementId is not Guid place) return;
                        if (e.Data.GetData("PuJiang.V1.SpouseUnion") is not string value || !Guid.TryParse(value, out var source) || source == spouse.UnionId) return;
                        _pendingMove = new(Guid.NewGuid(), _genealogy, _lineage, father, place, source, spouse.UnionId, _dragSpouseRevision);
                        await SubmitFamilyAsync();
                    };
                    Canvas.SetLeft(partner, item.X + 20); Canvas.SetTop(partner, top); _canvas.Children.Add(partner);
                }
            }
        }
        _contentWidth = Math.Max(650, layout.Nodes.Select(n => n.X + n.Width + 100).DefaultIfEmpty(0).Max());
        _contentHeight = Math.Max(360, layout.Nodes.Select(n => n.Y + n.Height + (n.PersonId == _placementId ? _visibleSpouses.Count * 38 : 0) + 100).DefaultIfEmpty(0).Max());
        if (draftHost is not null)
        {
            var selectedLayout = layout.Nodes.FirstOrDefault(n => n.PersonId == _placementId);
            var left = _draftLocation?.X ?? (_inputKind == InputKind.Spouse && selectedLayout is not null ? selectedLayout.X + 20 : previousLeft);
            var top = _draftLocation?.Y ?? (_inputKind == InputKind.Spouse && selectedLayout is not null ? selectedLayout.Y + 92 + _visibleSpouses.Count * 38 : previousTop);
            Canvas.SetLeft(draftHost, left); Canvas.SetTop(draftHost, top); _canvas.Children.Add(draftHost);
            if (_generationLabel is not null) { Canvas.SetLeft(_generationLabel, left); Canvas.SetTop(_generationLabel, top + 35); _canvas.Children.Add(_generationLabel); }
            if (_generationInput is not null) { Canvas.SetLeft(_generationInput, left + 36); Canvas.SetTop(_generationInput, top + 35); _canvas.Children.Add(_generationInput); }
            if (focusedInput) _input?.Focus(); else if (focusedGeneration) _generationInput?.Focus();
        }
        FillCanvasViewport();
        }
        finally
        {
            // A failed layout must not strand the live editor outside the visual tree.
            if (draftHost is not null && !_canvas.Children.Contains(draftHost))
            {
                Canvas.SetLeft(draftHost, previousLeft); Canvas.SetTop(draftHost, previousTop); _canvas.Children.Add(draftHost);
                if (_generationLabel is not null && !_canvas.Children.Contains(_generationLabel)) _canvas.Children.Add(_generationLabel);
                if (_generationInput is not null && !_canvas.Children.Contains(_generationInput)) _canvas.Children.Add(_generationInput);
                if (focusedInput) _input?.Focus(); else if (focusedGeneration) _generationInput?.Focus();
            }
        }
    }
    private sealed record DisplayNode(Guid Person, Guid Placement, Guid? Parent, string Name, int Order, Guid? Relationship, object? Original, int? Generation = null);
    private sealed record AttachTarget(Guid PersonId, Guid PlacementId, string Label, string Evidence);
    private IReadOnlyList<Guid>? SelectTiaoMothers(string title, string description, IReadOnlyList<MotherCandidate> candidates, IReadOnlyCollection<Guid> selected)
    {
        var dialog = new Window { Title = title, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize };
        var panel = new StackPanel { Margin = new Thickness(16), MinWidth = 320, MaxWidth = 480 };
        panel.Children.Add(new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        var checks = candidates.Select(x => (x.PersonId, Control: new CheckBox { Content = x.Name, IsChecked = selected.Contains(x.PersonId), Margin = new Thickness(0, 3, 0, 3) })).ToArray();
        if (checks.Length == 0) panel.Children.Add(new TextBlock { Text = "祧父暂无可选配偶，祧母暂空。" });
        foreach (var item in checks) panel.Children.Add(item.Control);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var ok = new Button { Content = "确认保存", IsDefault = true, Padding = new Thickness(10, 4, 10, 4) }; ok.Click += (_, _) => dialog.DialogResult = true;
        var cancel = new Button { Content = "取消", IsCancel = true, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 0, 0, 0) }; buttons.Children.Add(ok); buttons.Children.Add(cancel); panel.Children.Add(buttons); dialog.Content = panel;
        return dialog.ShowDialog() == true ? checks.Where(x => x.Control.IsChecked == true).Select(x => x.PersonId).ToArray() : null;
    }
    private async Task BeginTiaoAsync(Guid person, Guid placement)
    {
        if (_tiao is null || _saving || HasPending || _profileDirty || _input is not null || _personId != person || _placementId != placement) return;
        var choice = ChooseAttachTarget("选择祧父", "tiao", person, placement,
            (id, ct) => _tiao.PreviewAsync(_genealogy, _lineage, person, placement, id, ct));
        if (choice is null) return;
        var target = choice.Target;
        try
        {
            var preview = choice.Preview;
            if (_personId != person || _placementId != placement || HasPending || _profileDirty || _input is not null) { _status.Text = "选择或草稿已变化，请重新操作。"; return; }
            var heirCarrier = _childNodes.Any(x => x.PersonId == person && x.PlacementId == preview.CarrierPlacementId && x.PositionKind == ChildPositionKind.Succession) || _rootNodes.Any(x => x.PersonId == person && x.PlacementId == preview.CarrierPlacementId && x.IsHeirPosition);
            var carrierNotice = heirCarrier ? "后代继续由嗣位承接。" : "后代继续由原位置承接。";
            var selected = SelectTiaoMothers("确认承祧影响", $"人物：{preview.ChildName}\n祧父：{preview.FatherName}\n原位置及 {preview.Descendants} 位后代保持不变，新增祧子位置。\n{carrierNotice}\n选择祧母：", preview.Mothers, preview.Mothers.Select(x => x.PersonId).ToArray());
            if (selected is null) { _status.Text = "已取消承祧。"; return; }
            _pendingTiao = new(Guid.NewGuid(), _genealogy, _lineage, person, placement, target.PlacementId, selected, preview.Evidence); await SubmitTiaoAsync();
        }
        catch (Exception error) { _status.Text = $"无法办理承祧：{error.Message}"; }
    }
    private async Task SubmitTiaoAsync()
    {
        if (_tiao is null || _saving || (_pendingTiao is null && _pendingTiaoMothers is null)) return;
        _saving = true; UpdateButtons();
        try
        {
            var operationId = _pendingTiao?.OperationId ?? _pendingTiaoMothers!.OperationId;
            TiaoCreated? result = null;
            try { if (_pendingTiao is { } command) result = await _tiao.CreateAsync(command); else await _tiao.SetMothersAsync(_pendingTiaoMothers!); }
            catch (Exception error)
            {
                bool committed; try { committed = await _tiao.HasReceiptAsync(operationId); }
                catch { _tiaoUnknown = true; _status.Text = $"保存结果尚未确认：{error.Message}。请重试同一操作。"; return; }
                if (!committed) { _tiaoUnknown = false; _status.Text = $"未保存：{error.Message}。已保留操作，可重试或放弃。"; return; }
                if (_pendingTiao is { } retry) result = await _tiao.CreateAsync(retry);
            }
            if (result is not null && _pendingTiao is { } created) { _personId = created.ChildId; _placementId = result.PlacementId; }
            _pendingTiao = null; _pendingTiaoMothers = null; _tiaoUnknown = false;
            InvalidateSearch();
            try { await ReloadCoreAsync(); _status.Text = "承祧操作已保存并重新读取。"; } catch (Exception error) { _loadedOk = false; _status.Text = $"已保存，但重新读取失败：{error.Message}"; }
        }
        finally { _saving = false; UpdateButtons(); }
    }
    private async Task BeginSuccessionAsync(Guid person, Guid placement)
    {
        if (_succession is null || _saving || HasPending || _profileDirty || _input is not null || _personId != person || _placementId != placement) return;
        var choice = ChooseAttachTarget("选择嗣父", "succession", person, placement,
            (id, ct) => _succession.PreviewAsync(_genealogy, _lineage, person, placement, id, ct));
        if (choice is null) return;
        var target = choice.Target;
        _lastSuccessionSelection = (_lineage, placement, target.PlacementId);
        try
        {
            var preview = choice.Preview;
            if (_personId != person || _placementId != placement || _profileDirty || _input is not null || HasPending) { _status.Text = "选择或草稿已变化，请重新操作。"; return; }
            var text = $"人物：{preview.ChildName}\n生父：{preview.BirthFatherName}（保留出生位置和生父母）\n嗣父：{preview.HeirFatherName}\n嗣母：{preview.HeirMotherName ?? "暂不记录"}\n后代：{preview.DescendantCount} 人转由嗣子位置承接，世代不变。\n\n确认承嗣？";
            if (MessageBox.Show(this, text, "确认承嗣影响", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) { _status.Text = "已取消承嗣。"; return; }
            _pendingSuccession = new(Guid.NewGuid(), _genealogy, _lineage, person, placement, target.PlacementId, preview.Evidence);
            await SubmitSuccessionAsync();
        }
        catch (Exception error) { _status.Text = $"无法办理承嗣：{error.Message}"; }
    }
    private async Task SubmitSuccessionAsync()
    {
        if (_succession is null || _saving || (_pendingSuccession is null && _pendingHeirMother is null)) return;
        _saving = true; UpdateButtons();
        try
        {
            SuccessionCreated? result = null;
            try
            {
                if (_pendingSuccession is { } command) result = await _succession.CreateAsync(command);
                else await _succession.SetMotherAsync(_pendingHeirMother!);
            }
            catch (Exception error)
            {
                bool committed;
                try { committed = _pendingSuccession is { } c ? await _succession.HasReceiptAsync(c.OperationId) : await _succession.HasMotherReceiptAsync(_pendingHeirMother!.OperationId); }
                catch { _successionUnknown = true; _status.Text = $"保存结果尚未确认：{error.Message}。请重试同一操作。"; return; }
                if (!committed) { _pendingSuccession = null; _pendingHeirMother = null; _successionUnknown = false; _status.Text = $"未保存：{error.Message}。请选择原目标重新操作。"; return; }
                if (_pendingSuccession is { } retry)
                {
                    try { result = await _succession.CreateAsync(retry); }
                    catch (Exception reloadError) { _pendingSuccession = null; _successionUnknown = false; _loadedOk = false; _status.Text = $"承嗣已保存，但结果读取失败：{reloadError.Message}。请重新读取。"; return; }
                }
            }
            if (result is not null && _pendingSuccession is { } created) { _personId = created.ChildId; _placementId = result.HeirPlacementId; }
            _pendingSuccession = null; _pendingHeirMother = null; _successionUnknown = false;
            try { await ReloadCoreAsync(); _status.Text = "操作已保存并重新读取。"; }
            catch (Exception error) { _loadedOk = false; _status.Text = $"操作已保存，但重新读取失败：{error.Message}。"; }
        }
        finally { _saving = false; UpdateButtons(); }
    }
    private async Task BeginAttachAsync(Guid person, Guid placement)
    {
        if (_branches is null || _saving || HasPending || _profileDirty || _input is not null || _personId != person || _placementId != placement) return;
        var choice = ChooseAttachTarget("选择新父亲", "birth", person, placement,
            (id, ct) => _branches.PreviewAttachAsync(_genealogy, _lineage, person, placement, id, ct));
        if (choice is null) return;
        var target = choice.Target;
        _lastAttachSelection = (_lineage, placement, target.PlacementId);
        try
        {
            var preview = choice.Preview;
            if (_personId != person || _placementId != placement || _profileDirty || _input is not null || HasPending) { _status.Text = "选择或草稿已变化，请重新操作。"; return; }
            var text = $"挂接分支：{preview.SourceName}（共 {preview.PeopleCount} 人）\n新父亲：{preview.TargetName}\n原生父：{preview.OldFatherName ?? "未记录"}；原生母：{preview.OldMotherName ?? "未记录"}\n新生母：{preview.NewMotherName ?? "暂不记录"}\n首节点世代：第 {preview.OldGeneration} 世 → 第 {preview.NewGeneration} 世\n后代世代按相同差值调整，人物追加到目标同性别组末尾。\n\n确认挂接？";
            if (preview.IsBirthReference) text = text.Replace("\n\n确认挂接？", "\n嗣位及嗣父母保持，后代继续由嗣位承接。\n\n确认挂接？");
            else if (preview.HasTiao) text = text.Replace("\n\n确认挂接？", "\n祧位及祧父母保持，后代继续由原承接位置承接。\n\n确认挂接？");
            if (MessageBox.Show(this, text, "确认挂接影响", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) { _status.Text = "已取消挂接。"; return; }
            _pendingAttach = new(Guid.NewGuid(), _genealogy, _lineage, person, placement, target.PlacementId, preview.Evidence);
            await SubmitBranchAsync();
        }
        catch (Exception error) { _status.Text = $"无法挂接：{error.Message}"; }
    }
    private async Task BeginDeleteBranchAsync(Guid person, Guid placement)
    {
        if (_branches is null || _saving || HasPending || _profileDirty || _input is not null || _personId != person || _placementId != placement) return;
        try
        {
            var preview = await _branches.PreviewDeleteAsync(_genealogy, _lineage, person, placement);
            if (_personId != person || _placementId != placement) { _status.Text = "选择已变化，请重新操作。"; return; }
            var isTiao = _childNodes.Any(x => x.PlacementId == placement && x.PositionKind == ChildPositionKind.Tiao);
            var text = (isTiao ? "将删除选中的祧子关系。\n" + preview.HeirNotice : preview.HeirNotice is null ? "将移除所选分支及其配偶。" : "将移除所选承接分支。\n" + preview.HeirNotice) + "\n分支内移除位置的人物：" + (preview.People.Count == 0 ? "无" : string.Join("、", preview.People)) + "\n相关配偶：" + (preview.Spouses.Count == 0 ? "无" : string.Join("、", preview.Spouses)) + "\n因保留关系而留存档案：" + (preview.RetainedPeople.Count == 0 ? "无" : string.Join("、", preview.RetainedPeople)) + "\n失去最后引用后自动清理的关联档案：" + (preview.AutoCleanedPeople.Count == 0 ? "无" : string.Join("、", preview.AutoCleanedPeople)) + "\n\n已拆出的分支保留。确定删除？";
            if (MessageBox.Show(this, text, "确认删除分支", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) { _status.Text = "已取消删除。"; return; }
            _pendingDelete = new(Guid.NewGuid(), _genealogy, _lineage, person, placement, preview.Evidence); await SubmitBranchAsync();
        }
        catch (Exception error) { _status.Text = $"无法确认删除范围：{error.Message}"; }
    }
    private async Task BeginDeleteSpouseAsync(Guid father, Guid placement, SpouseNode spouse)
    {
        if (_branches is null || _saving || HasPending || _profileDirty || _input is not null || _personId != father || _placementId != placement) return;
        try
        {
            var preview = await _branches.PreviewSpouseAsync(_genealogy, _lineage, father, placement, spouse.PersonId, spouse.UnionId);
            if (_personId != father || _placementId != placement) { _status.Text = "选择已变化，请重新操作。"; return; }
            var text = $"将删除配偶 {preview.SpouseName}，保留子女。" + (preview.AffectedChildren.Count == 0 ? "" : "\n以下子女的生母暂时留空：" + string.Join("、", preview.AffectedChildren)) + "\n\n确定删除？";
            if (MessageBox.Show(this, text, "确认删除配偶", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) { _status.Text = "已取消删除。"; return; }
            _pendingSpouseDelete = new(Guid.NewGuid(), _genealogy, _lineage, father, placement, spouse.PersonId, spouse.UnionId, preview.Evidence); await SubmitBranchAsync();
        }
        catch (Exception error) { _status.Text = $"无法确认配偶删除范围：{error.Message}"; }
    }
    private async Task SubmitBranchAsync()
    {
        if (_branches is null || _saving || (_pendingDetach is null && _pendingAttach is null && _pendingDelete is null && _pendingSpouseDelete is null && _pendingRootParents is null)) return;
        _saving = true; if (_pendingRootParents is not null) { if (_rootFatherInput is not null) _rootFatherInput.IsReadOnly = true; if (_rootMotherInput is not null) _rootMotherInput.IsReadOnly = true; } UpdateButtons(); var wasDelete = _pendingDelete is not null;
        try
        {
            try
            {
                if (_pendingDetach is { } detach) await _branches.DetachAsync(detach);
                else if (_pendingAttach is { } attach) await _branches.AttachAsync(attach);
                else if (_pendingDelete is { } delete) await _branches.DeleteAsync(delete);
                else if (_pendingSpouseDelete is { } spouse) await _branches.DeleteSpouseAsync(spouse);
                else if (_pendingRootParents is { } parents) await _branches.UpdateRootParentsAsync(parents);
            }
            catch (Exception error)
            {
                bool committed;
                try { committed = _pendingDetach is { } d ? await _branches.HasDetachReceiptAsync(d.OperationId) : _pendingAttach is { } a ? await _branches.HasAttachReceiptAsync(a.OperationId) : _pendingDelete is { } b ? await _branches.HasDeleteReceiptAsync(b.OperationId) : _pendingSpouseDelete is { } s ? await _branches.HasSpouseDeleteReceiptAsync(s.OperationId) : await _branches.HasRootParentsReceiptAsync(_pendingRootParents!.OperationId); }
                catch { _branchUnknown = true; if (_rootFatherInput is not null) _rootFatherInput.IsReadOnly = true; if (_rootMotherInput is not null) _rootMotherInput.IsReadOnly = true; _status.Text = $"操作结果尚未确认：{error.Message}。请重试同一操作。"; return; }
                if (!committed) { _pendingDetach = null; _pendingAttach = null; _pendingDelete = null; _pendingSpouseDelete = null; _pendingRootParents = null; _branchUnknown = false; _status.Text = $"操作未保存：{error.Message}。输入已保留，请核实后重试。"; return; }
            }
            _pendingDetach = null; _pendingAttach = null; _pendingDelete = null; _pendingSpouseDelete = null; _pendingRootParents = null; _branchUnknown = false; _profileDirty = false;
            InvalidateSearch();
            if (wasDelete) ClearFocus();
            try { await ReloadCoreAsync(); _status.Text = "操作已保存并重新读取。"; }
            catch (Exception error) { _loadedOk = false; _status.Text = $"操作已保存，但读取失败：{error.Message}。请重新读取。"; }
        }
        finally { _saving = false; if (!_branchUnknown) { if (_rootFatherInput is not null) _rootFatherInput.IsReadOnly = false; if (_rootMotherInput is not null) _rootMotherInput.IsReadOnly = false; } UpdateButtons(); }
    }
    private static string RankName(int rank, PersonSex sex)
    {
        string[] digits={"零","一","二","三","四","五","六","七","八","九"};
        var prefix=rank==1?"长":rank==2?"次":rank<10?digits[rank]:rank<100?(rank<20?"十":digits[rank/10]+"十")+(rank%10==0?"":digits[rank%10]):$"第{rank}";
        return prefix+(sex==PersonSex.Male?"子":"女");
    }
    private async Task BeginChildOrderAsync(ChildOrderSnapshot snapshot, Guid source, Guid target)
    {
        if(_saving || HasPending || _input is not null || _profileDirty || _childOrders is null || source==target) return;
        var a=snapshot.Items.SingleOrDefault(x=>x.PlacementId==source); var b=snapshot.Items.SingleOrDefault(x=>x.PlacementId==target);
        if(a is null || b is null || a.Sex!=b.Sex) { _status.Text="只能调整同一父位置、同性别组的排行。"; return; }
        _personId=a.PersonId; _placementId=a.PlacementId;
        _pendingChildOrder=new(Guid.NewGuid(),_genealogy,_lineage,snapshot.ParentPlacementId,source,target,snapshot.Revision,snapshot.Evidence);
        await SubmitChildOrderAsync();
    }
    private async Task SubmitChildOrderAsync()
    {
        if(_saving || _pendingChildOrder is not { } command || _childOrders is null) return;
        _saving=true; UpdateButtons();
        try
        {
            try { await _childOrders.MoveAsync(command); _pendingChildOrder=null; _childOrderUnknown=false; }
            catch(Exception error)
            {
                try { _childOrderUnknown=await _childOrders.HasReceiptAsync(command.OperationId); }
                catch { _childOrderUnknown=true; }
                _status.Text=_childOrderUnknown ? $"排行保存结果未确认：{error.Message}。请重试同一操作。" : $"排行未保存：{error.Message}。调整意图已保留，可重试或放弃后重新读取。";
                return;
            }
            try { await ReloadCoreAsync(); _status.Text="排行已保存并重新读取。"; }
            catch(Exception error) { _status.Text=$"排行已保存，但画布读取失败：{error.Message}。请重新读取。"; }
        }
        finally { _saving=false; UpdateButtons(); }
    }
    private void UpdateSelection()
    {
        foreach (var card in _canvas.Children.OfType<Border>())
        {
            var match = card.Tag switch { RootNode root => root.PersonId == _personId && root.PlacementId == _placementId, ChildNode child => child.PersonId == _personId && child.PlacementId == _placementId, _ => false };
            card.Background = match ? Brushes.DarkOrange : Brushes.WhiteSmoke;
        }
        var name = _rootNodes.FirstOrDefault(n => n.PersonId == _personId && n.PlacementId == _placementId)?.Name ??
                   _childNodes.FirstOrDefault(n => n.PersonId == _personId && n.PlacementId == _placementId)?.Name;
        _details.Text = name is null ? "未选中人物" : $"姓名：{(name.Length == 0 ? "（未填写姓名）" : name)}";
        UpdateButtons();
    }
    private async Task SelectSpouseAsync(Guid spouse, Guid owner, Guid placement)
    {
        if (_profiles is null || _saving || HasPending || _profileDirty || _input is not null || _personId != owner || _placementId != placement) return;
        var version = ++_detailsVersion;
        try
        {
            var profile = await _profiles.ReadAsync(_genealogy, _lineage, spouse, placement);
            if (version != _detailsVersion || _personId != owner || _placementId != placement || _profileDirty || _saving || HasPending || _input is not null) return;
            _selectedSpouseId = spouse; _saveCurrentEditor = null; _archiveEditor = null; _annotationEditor = null; _familyDetails.Children.Clear();
            _details.Text = $"姓名：{profile.Name}（配偶）";
            var personPanel = AddPersonDetailsSection();
            AddProfileEditor(profile, "配偶姓名 / 性别", personPanel);
            var selectedUnion = _visibleSpouses.SingleOrDefault(x => x.PersonId == spouse);
            if (selectedUnion is not null) AddMarriageDescriptionButton(owner, placement, selectedUnion);
            UpdateButtons(); RenderCanvas();
        }
        catch (Exception error) { _status.Text = $"配偶资料读取失败：{error.Message}"; }
    }
    private void AddMarriageDescriptionButton(Guid owner, Guid placement, SpouseNode spouse, Panel? target = null)
    {
        if (_marriageDescriptions is null) return;
        target ??= _familyDetails;
        var edit=new Button { Content="编辑配偶关系描述", Margin=new Thickness(0,8,0,0) };
        edit.Click+=(_,_)=> { if (_saving || HasPending || _profileDirty || _input is not null) return; _marriageOpen=true; try { new V1MarriageDescriptionDialog(_marriageDescriptions,_genealogy,_lineage,owner,placement,spouse.PersonId,spouse.UnionId,spouse.Name,spouse.Position) { Owner=this }.ShowDialog(); } finally { _marriageOpen=false; } };
        target.Children.Add(edit);
    }
    private sealed record MotherChoice(Guid? Id, string Label, bool Unspecified = false) { public override string ToString() => Label; }
    private void UpdatePanelWidth() => _profileColumn.Width = new GridLength(_panelExpanded ? Math.Min(620, Math.Max(300, ActualWidth - 400)) : 300);
    private void SetPanelExpanded(bool expanded)
    {
        _panelExpanded = expanded; _panelToggle.Content = expanded ? "收起面板" : "展开面板";
        UpdatePanelWidth(); _archiveEditor?.SetExpanded(expanded);
        if (_personDetailsScroll is not null) _personDetailsScroll.MaxHeight = expanded ? 470 : 360;
    }
    private StackPanel AddPersonDetailsSection()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        _personDetailsScroll = new ScrollViewer { Content = panel, MaxHeight = _panelExpanded ? 470 : 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _familyDetails.Children.Add(new GroupBox { Header = "本人信息", Content = _personDetailsScroll, Margin = new Thickness(0, 6, 0, 0) });
        return panel;
    }
    private sealed class SexLabelConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is PersonSex.Male ? "男" : value is PersonSex.Female ? "女" : "未记录";
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
    }
    private void AddProfileEditor(PersonProfile profile, string heading, Panel? target = null)
    {
        target ??= _familyDetails;
        var name = new TextBox { Text = profile.Name, Margin = new Thickness(0, 8, 0, 0), ToolTip = "完整姓名，Enter 或离开输入框保存" };
        var sex = new ComboBox { Margin = new Thickness(0, 6, 0, 0), ItemsSource = new[] { PersonSex.Male, PersonSex.Female }, SelectedItem = profile.Sex };
        var sexText = new FrameworkElementFactory(typeof(TextBlock));
        sexText.SetBinding(TextBlock.TextProperty, new Binding { Converter = new SexLabelConverter() });
        sex.ItemTemplate = new DataTemplate { VisualTree = sexText };
        var expectedName = profile.Name;
        if (_archive is not null && _portraits is not null)
        {
            var sexChoices = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
            var male = new RadioButton { Content = "男", IsChecked = profile.Sex == PersonSex.Male, Margin = new Thickness(0, 0, 20, 0) };
            var female = new RadioButton { Content = "女", IsChecked = profile.Sex == PersonSex.Female };
            sexChoices.Children.Add(male); sexChoices.Children.Add(female);
            male.Checked += (_, _) => sex.SelectedItem = PersonSex.Male;
            female.Checked += (_, _) => sex.SelectedItem = PersonSex.Female;
            void NameChanged(string value, string genealogyName)
            {
                expectedName = value; name.Text = value;
                _rootNodes = _rootNodes.Select(x => x.PersonId == profile.PersonId ? x with { Name = value, GenealogyName = genealogyName } : x).ToArray();
                _childNodes = _childNodes.Select(x => x.PersonId == profile.PersonId ? x with { Name = value, GenealogyName = genealogyName } : x).ToArray();
                _visibleSpouses = _visibleSpouses.Select(x => x.PersonId == profile.PersonId ? x with { Name = value } : x).ToArray();
                _details.Text = "姓名：" + value + (_selectedSpouseId == profile.PersonId ? "（配偶）" : ""); RenderCanvas();
                if (_profileDirty && _saveCurrentEditor is not null) _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(async () => await _saveCurrentEditor()));
            }
            _archiveEditor = new V1PersonArchiveEditor(_archive, _portraits, _genealogy, _lineage, profile.PersonId, profile.PlacementId, profile.Name, _annotationEditor, sexChoices, NameChanged);
            _archiveEditor.SetExpanded(_panelExpanded);
            target.Children.Add(_archiveEditor);
        }
        else { target.Children.Add(new TextBlock { Text = heading, Margin = new Thickness(0, 8, 0, 0) }); target.Children.Add(name); target.Children.Add(sex); }
        void MarkDirty() { _profileDirty = name.Text != expectedName || sex.SelectedItem is PersonSex chosen && chosen != profile.Sex; UpdateButtons(); }
        async Task SaveProfile()
        {
            if (!_profileDirty || _saving || HasPending || sex.SelectedItem is not PersonSex chosen) return;
            _pendingProfile = new(Guid.NewGuid(), _genealogy, _lineage, profile.PersonId, profile.PlacementId, name.Text.Trim(), chosen, expectedName, profile.Sex);
            await SubmitFamilyAsync();
        }
        _saveCurrentEditor = SaveProfile;
        name.TextChanged += (_, _) => MarkDirty();
        name.PreviewKeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; await SaveProfile(); } };
        name.LostKeyboardFocus += async (_, _) => { await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background); await SaveProfile(); };
        sex.SelectionChanged += async (_, _) => { MarkDirty(); await SaveProfile(); };
    }
    private void AddRootParentEditor(Guid person, Guid placement, RootParentInfo parents)
    {
        var father = new TextBox { Text = parents.FatherName ?? "", Margin = new Thickness(0, 4, 0, 0), ToolTip = "输入新生父姓名；Enter 或离开输入框保存" };
        var mother = new TextBox { Text = parents.MotherName ?? "", Margin = new Thickness(0, 4, 0, 0), ToolTip = "输入新生母姓名；Enter 或离开输入框保存" };
        _rootFatherInput = father; _rootMotherInput = mother;
        _familyDetails.Children.Add(new TextBlock { Text = "生父", Margin = new Thickness(0, 6, 0, 0) }); _familyDetails.Children.Add(father);
        _familyDetails.Children.Add(new TextBlock { Text = "生母", Margin = new Thickness(0, 6, 0, 0) }); _familyDetails.Children.Add(mother);
        void MarkDirty() { _profileDirty = father.Text.Trim() != (parents.FatherName ?? "") || mother.Text.Trim() != (parents.MotherName ?? ""); UpdateButtons(); }
        async Task Save()
        {
            if (!_profileDirty || _saving || HasPending || _branches is null || _personId != person || _placementId != placement) return;
            _pendingRootParents = new(Guid.NewGuid(), _genealogy, _lineage, person, placement, father.Text.Trim(), mother.Text.Trim(), parents.Evidence);
            await SubmitBranchAsync();
        }
        _saveCurrentEditor = Save;
        async Task HandleParentKey(KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; await Save(); } else if (e.Key == Key.Escape && !_saving && !HasPending) { e.Handled = true; father.Text = parents.FatherName ?? ""; mother.Text = parents.MotherName ?? ""; MarkDirty(); } }
        father.TextChanged += (_, _) => MarkDirty(); mother.TextChanged += (_, _) => MarkDirty();
        father.PreviewKeyDown += async (_, e) => await HandleParentKey(e); mother.PreviewKeyDown += async (_, e) => await HandleParentKey(e);
        father.LostKeyboardFocus += async (_, _) => { await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background); if (!father.IsKeyboardFocusWithin && !mother.IsKeyboardFocusWithin) await Save(); };
        mother.LostKeyboardFocus += async (_, _) => { await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background); if (!father.IsKeyboardFocusWithin && !mother.IsKeyboardFocusWithin) await Save(); };
    }
    private async Task RefreshFamilyDetailsAsync()
    {
        _selectedSpouseId = null;
        _annotationEditor = null;
        _archiveEditor = null;
        _saveCurrentEditor = null;
        _detailsReadFailed = false;
        var version = ++_detailsVersion;
        var readingOwnOrder = false;
        _familyDetails.Children.Clear();
        _rootFatherInput = null; _rootMotherInput = null;
        _visibleSpouses = Array.Empty<SpouseNode>(); _spouseRevision = 0;
        if (_spouses is null || _personId is not Guid person || _placementId is not Guid placement) return;
        var personPanel = AddPersonDetailsSection(); var spousePanel = new StackPanel(); var childrenPanel = new StackPanel();
        _familyDetails.Children.Add(new GroupBox { Header = "配偶信息", Content = spousePanel, Margin = new Thickness(0, 6, 0, 0) });
        _familyDetails.Children.Add(new GroupBox { Header = "子女信息", Content = childrenPanel, Margin = new Thickness(0, 6, 0, 0) });
        try
        {
            _selectedSex = null;
            if (_profiles is not null)
            {
                var profile = await _profiles.ReadAsync(_genealogy, _lineage, person, placement);
                if (version != _detailsVersion || _personId != person || _placementId != placement) return;
                _selectedSex = profile.Sex; UpdateButtons();
                var selectedChild = _childNodes.FirstOrDefault(x => x.PersonId == person && x.PlacementId == placement);
                var defaultChildLabel = selectedChild?.PositionKind switch { ChildPositionKind.Succession => "嗣子", ChildPositionKind.Tiao => "祧子", _ => "生子" };
                if (_annotations is not null) _annotationEditor = new V1PlacementAnnotationsEditor(_annotations, _genealogy, _lineage, person, placement, selectedChild?.ParentPlacementId, selectedChild?.FatherRelationshipId, defaultChildLabel);
                AddProfileEditor(profile, "姓名 / 性别", personPanel);
                if ((_archive is null || _portraits is null) && _annotationEditor is not null) personPanel.Children.Add(_annotationEditor);
                if (_generations is not null && _rootNodes.Any(x => x.PersonId == person && x.PlacementId == placement && !x.IsBirthReference))
                {
                    var editGeneration = new Button { Content = "更正世代", Margin = new Thickness(0, 6, 0, 0) };
                    personPanel.Children.Add(editGeneration);
                    editGeneration.Click += async (_, _) =>
                    {
                        if (_saving || HasPending || _profileDirty || _input is not null) return;
                        try
                        {
                            var snapshot = await _generations.ReadAsync(_genealogy, _lineage, person, placement);
                            if (version != _detailsVersion || _personId != person || _placementId != placement) return;
                            var dialog = new V1GenerationEditDialog(_generations, _genealogy, _lineage, snapshot) { Owner = this };
                            if (dialog.ShowDialog() == true) await ReloadCoreAsync();
                        }
                        catch (Exception error) { _status.Text = $"世代读取或刷新失败：{error.Message}"; }
                    };
                }
                var currentRoot=_rootNodes.FirstOrDefault(x=>x.PersonId==person&&x.PlacementId==placement);
                if(currentRoot is { IsBirthReference: false }) { var editRoot=new Button {Content="修改首节点信息",Margin=new Thickness(0,6,0,0)}; personPanel.Children.Add(editRoot); editRoot.Click+=async(_,_)=>{if(_saving||HasPending||_profileDirty||_input is not null)return;var dialog=new V1RootEditDialog(_app,_genealogy,_lineage,currentRoot){Owner=this};if(dialog.ShowDialog()==true){try{await ReloadCoreAsync();}catch(Exception error){_status.Text=$"已保存，但重新读取失败：{error.Message}";}}}; }
                if (currentRoot is not null && _branches is not null)
                {
                    var parents = await _branches.ReadRootParentsAsync(_genealogy, _lineage, person, placement);
                    if (version != _detailsVersion || _personId != person || _placementId != placement) return;
                    if (parents.FatherName is not null || parents.MotherName is not null)
                        personPanel.Children.Add(new TextBlock { Text = $"生父：{parents.FatherName ?? "未记录"}\n生母：{parents.MotherName ?? "未记录"}", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
                    var editParents = new Button { Content = "修改生父母", IsEnabled = !currentRoot.IsBirthReference, Margin = new Thickness(0, 6, 0, 0) };
                    editParents.Click += (_, _) =>
                    {
                        if (_saving || HasPending || _profileDirty || _input is not null || _personId != person || _placementId != placement) return;
                        _familyDetails.Children.Clear();
                        _familyDetails.Children.Add(new TextBlock { Text = "输入新人物姓名，回车或离开输入框后保存；Esc 放弃修改。", TextWrapping = TextWrapping.Wrap });
                        AddRootParentEditor(person, placement, parents);
                        var back = new Button { Content = "返回人物资料", Margin = new Thickness(0, 8, 0, 0) };
                        back.Click += async (_, _) => { if (!_profileDirty && !_saving && !HasPending) await RefreshFamilyDetailsAsync(); };
                        _familyDetails.Children.Add(back);
                    };
                    personPanel.Children.Add(editParents);
                }
            }
            readingOwnOrder = true;
            var snapshot = _selectedSex is PersonSex.Female or PersonSex.Unknown
                ? new SpouseSnapshot(0, Array.Empty<SpouseNode>())
                : await _spouses.ReadSnapshotAsync(_genealogy, _lineage, person, placement);
            readingOwnOrder = false;
            var ownSpouses = snapshot.Nodes;
            if (version != _detailsVersion || _personId != person || _placementId != placement) return;
            _visibleSpouses = ownSpouses; _spouseRevision = snapshot.Revision;
            if (_profiles is not null)
            {
                foreach (var spouse in ownSpouses)
                {
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
                    var edit = new Button { Content = spouse.Name.Length == 0 ? "（未填写姓名）" : spouse.Name, Padding = new Thickness(5, 2, 5, 2), ToolTip = "查看和编辑配偶本人资料" };
                    edit.Click += async (_, _) => await SelectSpouseAsync(spouse.PersonId, person, placement);
                    row.Children.Add(edit);
                    AddMarriageDescriptionButton(person, placement, spouse, row);
                    spousePanel.Children.Add(row);
                }
            }
            if (ownSpouses.Count == 0) spousePanel.Children.Add(new TextBlock { Text = "暂无配偶" });
            foreach (var offspring in _childNodes.Where(x => x.ParentPlacementId == placement)) childrenPanel.Children.Add(new TextBlock { Text = offspring.Name, TextWrapping = TextWrapping.Wrap });
            var child = _childNodes.FirstOrDefault(x => x.PersonId == person && x.PlacementId == placement);
            if (child is null)
            {
                if (_succession is not null && _rootNodes.Any(x => x.PersonId == person && x.PlacementId == placement && x.IsHeirPosition))
                {
                    var info = await _succession.ReadAsync(_genealogy, _lineage, placement);
                    if (version != _detailsVersion || _personId != person || _placementId != placement) return;
                    if (info is not null) { var fatherName = _rootNodes.Where(x => x.PersonId == info.HeirFatherId).Select(x => x.Name).Concat(_childNodes.Where(x => x.PersonId == info.HeirFatherId).Select(x => x.Name)).FirstOrDefault(); personPanel.Children.Add(new TextBlock { Text = $"已拆支 · 保留嗣父：{fatherName ?? "未显示"}\n嗣母：{info.MotherName ?? "未记录"}", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) }); }
                }
                return;
            }
            if (_orderIssues.TryGetValue(child.ParentPlacementId,out var issue)) personPanel.Children.Add(new TextBlock { Text="排行暂不可调整："+issue, TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,8,0,0) });
            if (_orderSnapshots.TryGetValue(child.ParentPlacementId,out var rankGroup))
            {
                var group=rankGroup.Items.Where(x=>x.Sex==child.Sex).OrderBy(x=>x.Position).ToArray(); var rank=Array.FindIndex(group,x=>x.PlacementId==placement)+1;
                if(rank>0) personPanel.Children.Add(new TextBlock {Text="实际排行："+RankName(rank,child.Sex),Margin=new Thickness(0,8,0,0)});
            }
            if (child.PositionKind == ChildPositionKind.Tiao && _tiao is not null)
            {
                var info = await _tiao.ReadAsync(_genealogy, _lineage, placement) ?? throw new InvalidOperationException("祧继关系不存在。");
                if (version != _detailsVersion || _personId != person || _placementId != placement) return;
                personPanel.Children.Add(new TextBlock { Text = "生父：" + (info.BirthFatherName ?? "未记录"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
                var names = info.Candidates.Where(x => info.MotherIds.Contains(x.PersonId)).Select(x => x.Name).ToArray();
                personPanel.Children.Add(new TextBlock { Text = "祧母：" + (names.Length == 0 ? "未记录" : string.Join("、", names)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
                var edit = new Button { Content = "修改祧母", Margin = new Thickness(0, 8, 0, 0) };
                edit.Click += async (_, _) =>
                {
                    if (_saving || HasPending || _profileDirty || _input is not null) return;
                    var selectedMothers = SelectTiaoMothers("修改祧母", "选择祧父的配偶作为祧母：", info.Candidates, info.MotherIds);
                    if (selectedMothers is null) return;
                    _pendingTiaoMothers = new(Guid.NewGuid(), _genealogy, _lineage, info.RelationId, selectedMothers, info.Evidence); await SubmitTiaoAsync();
                };
                personPanel.Children.Add(edit); return;
            }
            if (child.PositionKind == ChildPositionKind.Succession && _succession is not null)
            {
                var info = await _succession.ReadAsync(_genealogy, _lineage, placement) ?? throw new InvalidOperationException("嗣继关系不存在。");
                if (version != _detailsVersion || _personId != person || _placementId != placement) return;
                personPanel.Children.Add(new TextBlock { Text = $"生父：{info.BirthFatherName ?? "未记录"}\n生母：{info.BirthMotherName ?? "未记录"}", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
                var heirMother = new ComboBox { Margin = new Thickness(0, 8, 0, 0), MinWidth = 160 };
                if (info.MotherId is null && !info.MotherCleared) heirMother.Items.Add(new MotherChoice(null, "嗣母：未记录", true));
                heirMother.Items.Add(new MotherChoice(null, "嗣母：主动清空"));
                foreach (var candidate in info.Candidates) heirMother.Items.Add(new MotherChoice(candidate.PersonId, candidate.Name.Length == 0 ? "（未填写姓名）" : candidate.Name));
                var chosen = heirMother.Items.Cast<MotherChoice>().FirstOrDefault(x => x.Id == info.MotherId && (info.MotherId is not null || x.Unspecified == !info.MotherCleared));
                if (chosen is null) personPanel.Children.Add(new TextBlock { Text = "已记录嗣母不在当前有效配偶候选中；原关系保留。", TextWrapping = TextWrapping.Wrap });
                heirMother.SelectedItem = chosen;
                heirMother.SelectionChanged += async (_, _) =>
                {
                    if (_saving || HasPending || _profileDirty || _input is not null) { heirMother.SelectedItem = chosen; return; }
                    if (heirMother.SelectedItem is not MotherChoice choice || choice.Unspecified || choice.Id == info.MotherId && (choice.Id is not null || info.MotherCleared)) return;
                    _pendingHeirMother = new(Guid.NewGuid(), _genealogy, _lineage, info.Id, choice.Id, info.MotherId, info.MotherCleared, info.Evidence);
                    await SubmitSuccessionAsync();
                };
                personPanel.Children.Add(new TextBlock { Text = "嗣母", Margin = new Thickness(0, 8, 0, 0) });
                personPanel.Children.Add(heirMother);
                return;
            }
            var parentPerson = _rootNodes.Where(x => x.PlacementId == child.ParentPlacementId).Select(x => (Guid?)x.PersonId)
                .Concat(_childNodes.Where(x => x.PlacementId == child.ParentPlacementId).Select(x => (Guid?)x.PersonId)).SingleOrDefault()
                ?? throw new InvalidOperationException("父位置缺失。");
            var choices = await _spouses.ReadMotherCandidatesAsync(_genealogy, _lineage, parentPerson, child.ParentPlacementId, child.PersonId);
            if (version != _detailsVersion || _personId != person || _placementId != placement) return;
            var box = new ComboBox { Margin = new Thickness(0, 8, 0, 0), MinWidth = 160 };
            if (child.MotherId is null && !child.MotherExplicitlyCleared) box.Items.Add(new MotherChoice(null, "生母：未记录", true));
            box.Items.Add(new MotherChoice(null, "生母：主动清空"));
            foreach (var choice in choices) box.Items.Add(new MotherChoice(choice.PersonId, choice.Name.Length == 0 ? "（未填写姓名）" : choice.Name));
            var selected = box.Items.Cast<MotherChoice>().FirstOrDefault(x => x.Id == child.MotherId && (child.MotherId is not null || x.Unspecified == !child.MotherExplicitlyCleared));
            if (selected is null)
                personPanel.Children.Add(new TextBlock { Text = "已记录生母不在当前父亲的有效配偶候选中；原关系保留，可选择配偶或主动清空。", TextWrapping = TextWrapping.Wrap });
            box.SelectedItem = selected;
            box.SelectionChanged += async (_, _) =>
            {
                if (_saving || HasPending || _profileDirty || _input is not null) { box.SelectedItem = selected; return; }
                if (box.SelectedItem is not MotherChoice choice) return;
                if (choice.Unspecified || choice.Id == child.MotherId && (choice.Id is not null || child.MotherExplicitlyCleared)) return;
                _pendingMother = new(Guid.NewGuid(), _genealogy, _lineage, parentPerson, child.ParentPlacementId, child.PersonId, choice.Id, child.MotherId, child.MotherExplicitlyCleared);
                await SubmitFamilyAsync();
            };
            personPanel.Children.Add(new TextBlock { Text = "生母", Margin = new Thickness(0, 8, 0, 0) });
            personPanel.Children.Add(box);
        }
        catch (Exception error)
        {
            if (version != _detailsVersion || _personId != person || _placementId != placement) return;
            _detailsReadFailed = true;
            _familyDetails.Children.Add(new TextBlock { Text = $"关系资料读取失败：{error.Message}", TextWrapping = TextWrapping.Wrap });
            if (readingOwnOrder && error.Message.Contains("配偶排序"))
            {
                var repair = new Button { Content = "修复配偶顺序", Margin = new Thickness(0, 8, 0, 0) };
                repair.Click += async (_, _) => await OpenRepairAsync(person, placement);
                _familyDetails.Children.Add(repair);
            }
        }
    }
    private async Task OpenRepairAsync(Guid person, Guid placement)
    {
        if (_spouses is null || _saving || HasPending || _profileDirty || _input is not null || _personId != person || _placementId != placement) return;
        try
        {
            var snapshot = await _spouses.ReadRepairAsync(_genealogy, _lineage, person, placement);
            if (_personId != person || _placementId != placement) return;
            var dialog = new V1SpouseOrderRepairWindow(_spouses, _genealogy, _lineage, person, placement, snapshot) { Owner = this };
            if (dialog.ShowDialog() == true) { await ReloadCoreAsync(); _status.Text = "配偶顺序已修复并重新读取；原始记录已保留。"; }
        }
        catch (Exception error) { _status.Text = $"无法打开修复：{error.Message}"; }
    }
    private void Select(RootNode node) { _personId = node.PersonId; _placementId = node.PlacementId; _details.Text = $"姓名：{(node.Name.Length == 0 ? "（未填写姓名）" : node.Name)}"; foreach (var card in _canvas.Children.OfType<Border>()) if (card.Tag is RootNode value) card.Background = value.PersonId == _personId && value.PlacementId == _placementId ? Brushes.DarkOrange : Brushes.WhiteSmoke; }
    private void ClearFocus() { _detailsVersion++; _selectedSpouseId = null; _personId = null; _placementId = null; _selectedSex = null; _annotationEditor = null; _archiveEditor = null; _visibleSpouses = Array.Empty<SpouseNode>(); _details.Text = "未选中人物"; _familyDetails.Children.Clear(); RenderCanvas(); UpdateButtons(); }
    private void CancelInput() { if (_input is null || _expansionBusy || _pendingExpansion is not null) return; if (_inputHost is not null) _canvas.Children.Remove(_inputHost); if (_generationInput is not null) _canvas.Children.Remove(_generationInput); if (_generationLabel is not null) _canvas.Children.Remove(_generationLabel); _generationInput = null; _generationLabel = null; _inputHost = null; _input = null; _siblingDraft = null; _rebindChild.Visibility = Visibility.Collapsed; RenderCanvas(); _status.Text = "已取消输入，未创建人物。"; }
    private void UpdateButtons() { _create.IsEnabled = _loadedOk && !_saving && !_hasRoot && !HasPending; _reload.IsEnabled = !_saving && !HasPending && !_profileDirty; var ready = _loadedOk && !_saving && !HasPending && !_profileDirty && _input is null && _selectedSpouseId is null && _personId is not null && _placementId is not null; var selected = _childNodes.FirstOrDefault(x => x.PersonId == _personId && x.PlacementId == _placementId); var canAdd = ready && (_profiles is null || _selectedSex == PersonSex.Male) && selected?.PositionKind != ChildPositionKind.BirthReference && !_rootNodes.Any(x => x.IsBirthReference && x.PersonId == _personId && x.PlacementId == _placementId); _addChild.IsEnabled = canAdd && _children is not null; _addSibling.IsEnabled = ready && _children is not null && selected is { PositionKind: ChildPositionKind.Ordinary }; _addSpouse.IsEnabled = canAdd && _spouses is not null && selected?.PositionKind != ChildPositionKind.Tiao; _retry.Visibility = _uncertain || _branchUnknown || _successionUnknown || _pendingChildOrder is not null || _pendingTiao is not null || _pendingTiaoMothers is not null ? Visibility.Visible : Visibility.Collapsed; _retry.IsEnabled = !_saving; _abandonOrder.Visibility = _pendingChildOrder is not null && !_childOrderUnknown || (_pendingTiao is not null || _pendingTiaoMothers is not null) && !_tiaoUnknown ? Visibility.Visible : Visibility.Collapsed; _abandonOrder.Content = _pendingTiao is not null || _pendingTiaoMothers is not null ? "放弃承祧操作" : "放弃排行调整"; _abandonOrder.IsEnabled=!_saving; }
    internal bool CanCloseForOwner() { if (!_saving && !HasPending && _input is null && !_profileDirty) return true; _status.Text = _uncertain || _childOrderUnknown || _branchUnknown || _successionUnknown || _tiaoUnknown ? "保存结果尚未确认，请重试以保留输入。" : "请先完成或取消当前输入。"; return false; }

    internal Task ReadyForTest => _ready.Task;
    internal Task SubmitTiaoForTest(CreateTiao command) { _pendingTiao = command; return SubmitTiaoAsync(); }
    internal Task RetryTiaoForTest() => SubmitTiaoAsync();
    internal Button AddChildButtonForTest => _addChild;
    internal Task RetryBranchForTest() => SubmitBranchAsync();
    internal Task SwitchLineageForTest(Guid id) => SwitchLineageAsync(id);
    internal ListBox LineageListForTest => _lineageList;
    internal async Task DetachForTest(Guid person, Guid placement)
    {
        var node = _childNodes.Single(x => x.PersonId == person && x.PlacementId == placement); var snapshot = _orderSnapshots[node.ParentPlacementId];
        _personId = person; _placementId = placement;
        _pendingDetach = new(Guid.NewGuid(), _genealogy, _lineage, person, placement, node.ParentPlacementId, snapshot.Revision, snapshot.Evidence, node.PositionKind == ChildPositionKind.BirthReference, node.PositionKind == ChildPositionKind.BirthReference ? node.SuccessionId : null);
        await SubmitBranchAsync();
    }
    internal async Task AttachForTest(Guid person, Guid placement, Guid target)
    {
        var preview = await _branches!.PreviewAttachAsync(_genealogy, _lineage, person, placement, target);
        _personId = person; _placementId = placement;
        _pendingAttach = new(Guid.NewGuid(), _genealogy, _lineage, person, placement, target, preview.Evidence);
        await SubmitBranchAsync();
    }
    internal async Task DeleteBranchForTest(Guid person, Guid placement)
    {
        var preview = await _branches!.PreviewDeleteAsync(_genealogy, _lineage, person, placement);
        _personId = person; _placementId = placement;
        _pendingDelete = new(Guid.NewGuid(), _genealogy, _lineage, person, placement, preview.Evidence);
        await SubmitBranchAsync();
    }
    internal Task EnterCanvasForTest(RootNode root) => EnterCanvasAsync(root);
    internal Guid LineageForTest => _lineage;
    internal bool HomeVisibleForTest => _home.Visibility == Visibility.Visible;
    internal string HomeTextForTest => string.Join("\n",_home.Children.OfType<TextBlock>().Select(x=>x.Text));
    internal void BeginForTest() => BeginNamed();
    internal void SetInputForTest(string value) { if (_input is not null) _input.Text = value; }
    internal void SetGenerationForTest(string value) { if (_generationInput is not null) _generationInput.Text = value; }
    internal string? GenerationInputForTest => _generationInput?.Text;
    internal Canvas GenerationHeaderForTest => _generationHeader;
    internal void SetViewportForTest(double scale, double horizontalOffset) { _scale.ScaleX = _scale.ScaleY = scale; _scroll.UpdateLayout(); _scroll.ScrollToHorizontalOffset(horizontalOffset); _scroll.UpdateLayout(); UpdateGenerationHeader(); }
    internal Task ConfirmForTest() => ConfirmNamedAsync();
    internal Task RetryForTest() => SubmitPendingAsync();
    internal Task RetryFamilyForTest() => SubmitFamilyAsync();
    internal Task MoveChildOrderForTest(Guid parent, Guid source, Guid target) => BeginChildOrderAsync(_orderSnapshots[parent],source,target);
    internal Task RetryChildOrderForTest() => SubmitChildOrderAsync();
    internal bool ChildOrderPendingForTest => _pendingChildOrder is not null;
    private static IEnumerable<UIElement> PanelChildren(Panel panel)
    {
        foreach (UIElement element in panel.Children)
        {
            yield return element;
            if (element is GroupBox { Content: Panel grouped }) foreach (var nested in PanelChildren(grouped)) yield return nested;
            if (element is GroupBox { Content: ScrollViewer { Content: Panel scrolled } }) foreach (var nested in PanelChildren(scrolled)) yield return nested;
        }
    }
    internal string FamilyTextForTest => string.Join("\n",PanelChildren(_familyDetails).OfType<TextBlock>().Select(x=>x.Text));
    internal Task ReloadForTest() => ReloadAsync();
    internal void CancelForTest() => CancelInput();
    internal (Guid? Person, Guid? Placement) FocusForTest => (_personId, _placementId);
    internal string StatusForTest => _status.Text;
    internal string? InputForTest => _input?.Text;
    internal bool InputReadOnlyForTest => _input?.IsReadOnly ?? false;
    internal TextBox? InputControlForTest => _input;
    internal StackPanel? InputHostForTest => _inputHost;
    internal Canvas CanvasForTest => _canvas;
    internal ScrollViewer ScrollForTest => _scroll;
    internal int NodeCountForTest => _canvas.Children.OfType<Border>().Count(x => x.Tag is RootNode);
    internal int ChildCountForTest => _canvas.Children.OfType<Border>().Count(x => x.Tag is ChildNode);
    internal void BeginChildForTest() => BeginFamilyInput(InputKind.Child);
    internal void BeginSiblingForTest() => BeginSiblingInput();
    internal Button? RepairButtonForTest => PanelChildren(_familyDetails).OfType<Button>().FirstOrDefault(x => Equals(x.Content, "修复配偶顺序"));
    internal Task RebindChildForTest() => RebindChildAsync();
    internal bool CanRebindChildForTest => _rebindChild.Visibility == Visibility.Visible;
    internal void BeginRootParentEditForTest() => PanelChildren(_familyDetails).OfType<Button>().Single(x => Equals(x.Content, "修改生父母")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    internal TextBox? RootFatherInputForTest => _rootFatherInput;
    internal void RedrawForTest() => RenderCanvas();
    internal bool DraftAttachedForTest => _inputHost is not null && _canvas.Children.Contains(_inputHost);
    internal bool DraftFocusedForTest => _input?.IsKeyboardFocused == true;
    internal TextBox? RootMotherInputForTest => _rootMotherInput;
    internal void ClearFocusForTest() => ClearFocus();
    internal void BeginSpouseForTest() => BeginFamilyInput(InputKind.Spouse);
    internal Task SelectSpouseForTest(Guid spouse, Guid owner, Guid placement) => SelectSpouseAsync(spouse, owner, placement);
    internal Guid? SelectedSpouseForTest => _selectedSpouseId;
    internal V1PersonArchiveEditor? ArchiveEditorForTest => _archiveEditor;
    internal void SetPanelExpandedForTest(bool expanded) => SetPanelExpanded(expanded);
    internal double PanelWidthForTest => _profileColumn.Width.Value;
    internal ScrollViewer? PersonDetailsScrollForTest => _personDetailsScroll;
    internal Button? MarriageDescriptionButtonForTest => PanelChildren(_familyDetails).OfType<Button>().FirstOrDefault(x => Equals(x.Content, "编辑配偶关系描述"));
    internal V1PlacementAnnotationsEditor? AnnotationEditorForTest => _annotationEditor;
    internal IReadOnlyList<string> SectionTitlesForTest => _familyDetails.Children.OfType<GroupBox>().Select(x=>x.Header?.ToString()??"").ToArray();
    internal bool CanAddChildForTest => _addChild.IsEnabled;
    internal async Task SelectForTest(Guid person, Guid placement) { _personId = person; _placementId = placement; UpdateSelection(); await RefreshFamilyDetailsAsync(); RenderCanvas(); }
    internal async Task ChooseMotherForTest(Guid? id)
    {
        var box = PanelChildren(_familyDetails).OfType<ComboBox>().Single();
        var choice = box.Items.Cast<MotherChoice>().Single(x => x.Id == id && !x.Unspecified);
        box.SelectedItem = choice;
        while (_saving) await Task.Delay(10);
    }
    internal IReadOnlyList<Guid> MotherCandidateIdsForTest => PanelChildren(_familyDetails).OfType<ComboBox>()
        .SelectMany(x => x.Items.OfType<MotherChoice>()).Where(x => x.Id is not null).Select(x => x.Id!.Value).ToArray();
    internal IReadOnlyList<string> MotherChoiceLabelsForTest => PanelChildren(_familyDetails).OfType<ComboBox>()
        .SelectMany(x => x.Items.OfType<MotherChoice>()).Select(x => x.Label).ToArray();
    internal async Task EditProfileForTest(string name, PersonSex sex)
    {
        var text = PanelChildren(_familyDetails).OfType<TextBox>().Single();
        var box = PanelChildren(_familyDetails).OfType<ComboBox>().Single(x => x.ItemsSource is PersonSex[]);
        text.Text = name;
        if (!Equals(box.SelectedItem, sex)) box.SelectedItem = sex;
        else
        {
            var source = PresentationSource.FromVisual(text) ?? throw new InvalidOperationException("输入控件未显示。");
            text.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        }
        while (_saving) await Task.Delay(10);
    }
}
