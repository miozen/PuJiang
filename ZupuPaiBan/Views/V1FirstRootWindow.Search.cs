using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PuJiang.V1.Application;

namespace ZupuPaiBan.Views;

public sealed partial class V1FirstRootWindow
{
    private readonly SearchLocationApplication? _searchApp;
    private readonly TextBox _searchName = new() { Margin = new Thickness(0, 6, 0, 0) };
    private readonly ListBox _searchResults = new() { MaxHeight = 180, Margin = new Thickness(0, 4, 0, 0) };
    private Func<Task>? _saveCurrentEditor;
    private int _searchVersion;
    private bool _searchLocating;
    private ListBoxItem? _pressedSearchItem;

    private void AddSearchControls(StackPanel left)
    {
        if (_searchApp is null) return;
        left.Children.Add(new TextBlock { Text = "搜索当前谱系", Margin = new Thickness(0, 12, 0, 0) });
        left.Children.Add(_searchName);
        var search = new Button { Content = "搜索", Margin = new Thickness(0, 4, 0, 0) };
        search.Click += async (_, _) => await SearchLocationsAsync(); left.Children.Add(search);
        var label = new FrameworkElementFactory(typeof(TextBlock));
        label.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Label"));
        label.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        label.SetValue(FrameworkElement.WidthProperty, 165d);
        _searchResults.ItemTemplate = new DataTemplate { VisualTree = label };
        ScrollViewer.SetHorizontalScrollBarVisibility(_searchResults, ScrollBarVisibility.Disabled);
        left.Children.Add(_searchResults);
        _searchResults.AddHandler(Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler((_, e) =>
        {
            _pressedSearchItem = e.ChangedButton == MouseButton.Left
                ? ItemsControl.ContainerFromElement(_searchResults, e.OriginalSource as DependencyObject) as ListBoxItem
                : null;
        }), true);
        _searchResults.AddHandler(Mouse.PreviewMouseUpEvent, new MouseButtonEventHandler(async (_, e) =>
        {
            var pressed = _pressedSearchItem; _pressedSearchItem = null;
            if (e.ChangedButton != MouseButton.Left || ItemsControl.ContainerFromElement(_searchResults, e.OriginalSource as DependencyObject) is not ListBoxItem item || item != pressed || item.DataContext is not SearchLocation target) return;
            _searchResults.SelectedItem = target;
            await LocateSearchResultAsync();
        }), true);
        _searchResults.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter || _searchResults.SelectedItem is not SearchLocation) return;
            e.Handled = true;
            await LocateSearchResultAsync();
        };
        _searchName.TextChanged += (_, _) => { _searchVersion++; _searchResults.ItemsSource = null; };
    }

    private void InvalidateSearch() { _searchVersion++; _pressedSearchItem = null; _searchResults.ItemsSource = null; }

    private async Task SearchLocationsAsync()
    {
        if (_searchApp is null || _navigation || _searchLocating || _expansionBusy || _pendingExpansion is not null) return;
        var version = ++_searchVersion; var lineage = _lineage; var query = _searchName.Text.Trim();
        _searchResults.ItemsSource = null;
        if (query.Length == 0) { _status.Text = "请输入姓名。"; return; }
        try
        {
            var results = await _searchApp.SearchAsync(_genealogy, lineage, query);
            if (version != _searchVersion || lineage != _lineage) return;
            _searchResults.ItemsSource = results;
            _status.Text = results.Count == 0 ? "没有匹配的人物。" : $"找到 {results.Count} 个位置或配偶关系，单击或按 Enter 定位。";
        }
        catch (Exception error) { if (version == _searchVersion && lineage == _lineage) _status.Text = $"搜索失败：{error.Message}"; }
    }

    internal async Task SearchForTest(string query) { _searchName.Text = query; await SearchLocationsAsync(); }
    internal ListBox SearchListForTest => _searchResults;
    internal IReadOnlyList<SearchLocation> SearchResultsForTest => (_searchResults.ItemsSource as IReadOnlyList<SearchLocation>) ?? Array.Empty<SearchLocation>();
    internal async Task LocateSearchForTest(SearchLocation result) { _searchResults.SelectedItem = result; await LocateSearchResultAsync(); }

    private async Task LocateSearchResultAsync()
    {
        if (_searchApp is null || _searchLocating || _navigation) return;
        if (_searchResults.SelectedItem is not SearchLocation selected || selected.LineageId != _lineage) { _status.Text = "搜索结果已失效，请重新搜索。"; return; }
        var version = _searchVersion; var query = _searchName.Text.Trim(); var lineage = _lineage;
        _searchLocating = true; var targetApplied = false;
        try
        {
            // Losing focus may have started the existing asynchronous save just before the click.
            // Wait for that same operation; never create a second operation while it is running.
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (_saving && DateTime.UtcNow < deadline && version == _searchVersion && lineage == _lineage)
                await Task.Delay(25);
            if (version != _searchVersion || lineage != _lineage) return;
            if (_saving || HasPending || _uncertain) { _status.Text = "请等待或重试当前保存。"; return; }
            if (_input is not null) await ConfirmNamedAsync();
            if (_profileDirty && _saveCurrentEditor is not null) await _saveCurrentEditor();
            if (_saving || HasPending || _uncertain || _input is not null || _profileDirty) { _status.Text = "当前输入未保存，请完成后再定位。"; return; }
            if (version != _searchVersion || lineage != _lineage) { _status.Text = "搜索结果已失效，请重新搜索。"; return; }
            var originalPerson = _personId; var originalPlace = _placementId;
            var fresh = await _searchApp.SearchAsync(_genealogy, lineage, query);
            if (version != _searchVersion || lineage != _lineage || _personId != originalPerson || _placementId != originalPlace) return;
            if (!fresh.Contains(selected))
            {
                await ReloadCoreAsync();
                if (version == _searchVersion && lineage == _lineage) _status.Text = "搜索结果已变化，请重新搜索。";
                return;
            }
            var oldPerson = _personId; var oldPlace = _placementId; var oldX = _scroll.HorizontalOffset; var oldY = _scroll.VerticalOffset; var wasHome = _home.Visibility == Visibility.Visible;
            try
            {
                await ReloadCoreAsync();
                if (version != _searchVersion || lineage != _lineage) return;
                if (_personId != oldPerson || _placementId != oldPlace) { if (_personId is null && _placementId is null) _status.Text = "原选中位置已失效，请重新搜索。"; return; }
                if (!_rootNodes.Any(x => x.PersonId == selected.PersonId && x.PlacementId == selected.PlacementId) && !_childNodes.Any(x => x.PersonId == selected.PersonId && x.PlacementId == selected.PlacementId)) throw new InvalidOperationException("目标位置已失效。");
                if (!await ExpandPathAsync(selected.PlacementId, false, LocateSearchResultAsync)) return;
                if (version != _searchVersion || lineage != _lineage || _personId != oldPerson || _placementId != oldPlace) return;
                await ReloadCoreAsync();
                if (version != _searchVersion || lineage != _lineage || _personId != oldPerson || _placementId != oldPlace || !PlacementTopology().Visible(_expansionSnapshot?.Collapsed ?? new HashSet<Guid>()).Contains(selected.PlacementId)) throw new InvalidOperationException("目标路径已变化。");
                var afterExpansion = await _searchApp.SearchAsync(_genealogy, lineage, query);
                if (version != _searchVersion || lineage != _lineage || !afterExpansion.Contains(selected)) throw new InvalidOperationException("目标已变化。");
                _home.Visibility = Visibility.Collapsed; if (_canvasPanel is not null) _canvasPanel.Visibility = Visibility.Visible;
                _personId = selected.PersonId; _placementId = selected.PlacementId; targetApplied = true; UpdateSelection();
                await RefreshFamilyDetailsAsync();
                if (_personId != selected.PersonId || _placementId != selected.PlacementId || version != _searchVersion || lineage != _lineage) return;
                if (_detailsReadFailed) throw new InvalidOperationException("目标资料读取失败。");
                RenderCanvas();
                var card = _canvas.Children.OfType<Border>().FirstOrDefault(x => x.Tag is RootNode root && root.PersonId == selected.PersonId && root.PlacementId == selected.PlacementId || x.Tag is ChildNode child && child.PersonId == selected.PersonId && child.PlacementId == selected.PlacementId);
                if (selected.SpouseId is Guid spouseId) card = _canvas.Children.OfType<Border>().FirstOrDefault(x => x.Tag is SpouseNode spouse && spouse.PersonId == spouseId && spouse.UnionId == selected.UnionId);
                if (card is null) throw new InvalidOperationException("目标无法显示。");
                _scroll.UpdateLayout();
                _scroll.ScrollToHorizontalOffset(Math.Max(0, Canvas.GetLeft(card) * _scale.ScaleX - (_scroll.ViewportWidth - card.Width * _scale.ScaleX) / 2));
                _scroll.ScrollToVerticalOffset(Math.Max(0, Canvas.GetTop(card) * _scale.ScaleY - (_scroll.ViewportHeight - card.Height * _scale.ScaleY) / 2));
                var finalCheck = await _searchApp.SearchAsync(_genealogy, lineage, query);
                if (version != _searchVersion || lineage != _lineage || _personId != selected.PersonId || _placementId != selected.PlacementId) return;
                if (!finalCheck.Contains(selected)) throw new InvalidOperationException("目标已变化。");
                _status.Text = "已定位所选位置。";
            }
            catch (Exception error)
            {
                if (version != _searchVersion || lineage != _lineage) return;
                if ((_personId != selected.PersonId || _placementId != selected.PlacementId) && (_personId != oldPerson || _placementId != oldPlace)) return;
                // A failed target read may coincide with deletion of the old focus. Re-read before restoring it.
                var roots = await _app.ReadAsync(_genealogy, lineage);
                var children = _children is null ? Array.Empty<ChildNode>() : await _children.ReadAsync(_genealogy, lineage);
                if (version != _searchVersion || lineage != _lineage) return;
                if ((_personId != selected.PersonId || _placementId != selected.PlacementId) && (_personId != oldPerson || _placementId != oldPlace)) return;
                _rootNodes = roots.Nodes; _childNodes = children;
                if (oldPerson is Guid p && oldPlace is Guid loc && (_rootNodes.Any(x => x.PersonId == p && x.PlacementId == loc) || _childNodes.Any(x => x.PersonId == p && x.PlacementId == loc)))
                {
                    _personId = p; _placementId = loc; UpdateSelection(); await RefreshFamilyDetailsAsync();
                    if (version != _searchVersion || lineage != _lineage || _personId != p || _placementId != loc) return;
                    RenderCanvas(); _scroll.ScrollToHorizontalOffset(oldX); _scroll.ScrollToVerticalOffset(oldY);
                }
                else ClearFocus();
                if (wasHome) { _home.Visibility = Visibility.Visible; if (_canvasPanel is not null) _canvasPanel.Visibility = Visibility.Collapsed; }
                _status.Text = $"定位失败：{error.Message} 请重新搜索。";
            }
        }
        catch (Exception error)
        {
            if (version == _searchVersion && lineage == _lineage)
            {
                if (targetApplied && _personId == selected.PersonId && _placementId == selected.PlacementId) ClearFocus();
                _status.Text = $"定位失败：{error.Message} 请重新搜索。";
            }
        }
        finally { _searchLocating = false; }
    }
}
