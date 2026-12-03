using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PuJiang.V1.Application;

namespace ZupuPaiBan.Views;

public sealed partial class V1FirstRootWindow
{
    private sealed record AttachChoice<T>(AttachTarget Target, T Preview) where T : class;
    private AttachChoice<T>? ChooseAttachTarget<T>(string title, string operation, Guid person, Guid placement,
        Func<Guid, CancellationToken, Task<T>> preview) where T : class
    {
        if (_searchApp is null) { _status.Text = "挂接目标查询不可用，请重新打开工作台。"; return null; }
        var lineage = _lineage;
        var picker = new Window { Title = title, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 650, Height = 500, MinWidth = 480, MinHeight = 320 };
        var panel = new DockPanel { Margin = new Thickness(14) };
        var top = new StackPanel(); DockPanel.SetDock(top, Dock.Top); panel.Children.Add(top);
        top.Children.Add(new TextBlock { Text = operation is "succession" or "tiao"
            ? "默认显示上一世；输入姓名可搜索其他世代："
            : "按姓名筛选同一谱系中的目标位置：" });
        var query = new TextBox { Margin = new Thickness(0, 6, 0, 6) }; top.Children.Add(query);
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap }; top.Children.Add(message);
        var bottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(bottom, Dock.Bottom); panel.Children.Add(bottom);
        var retry = new Button { Content = "重新核实", Padding = new Thickness(10, 4, 10, 4) }; bottom.Children.Add(retry);
        var confirm = new Button { Tag = "AttachPreview", IsDefault = true, IsEnabled = false, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(10, 4, 10, 4) };
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1)); border.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetValue(ContentPresenter.MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
        border.AppendChild(presenter); confirm.Template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        void UpdateConfirmAppearance()
        {
            confirm.Content = confirm.IsEnabled ? "查看挂接影响" : "查看挂接影响（请先选择）";
            confirm.Background = confirm.IsEnabled ? Brushes.SteelBlue : Brushes.Gainsboro;
            confirm.Foreground = confirm.IsEnabled ? Brushes.White : Brushes.DimGray;
            confirm.BorderBrush = confirm.IsEnabled ? Brushes.SteelBlue : Brushes.DarkGray;
        }
        confirm.IsEnabledChanged += (_, _) => UpdateConfirmAppearance(); UpdateConfirmAppearance(); bottom.Children.Add(confirm);
        var cancel = new Button { Content = "取消", IsCancel = true, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(10, 4, 10, 4) }; bottom.Children.Add(cancel);
        var list = new ListBox { Margin = new Thickness(0, 8, 0, 0) }; panel.Children.Add(list); picker.Content = panel;
        var gate = new AttachCandidateRequestGate(); CancellationTokenSource? pending = null;
        AttachTarget? selected = null; AttachChoice<T>? choice = null; Guid? previous = null; var closed = false; var checking = false;
        bool ContextIsCurrent() => !closed && _lineage == lineage && _personId == person && _placementId == placement && !HasPending && !_profileDirty && _input is null;
        list.SelectionChanged += (_, _) => { selected = (list.SelectedItem as ListBoxItem)?.Tag as AttachTarget; confirm.IsEnabled = selected is not null && !checking; };
        confirm.Click += async (_, _) =>
        {
            if (checking || selected is not AttachTarget candidate || !ContextIsCurrent()) return;
            checking = true; confirm.IsEnabled = false; var oldQuery = query.Text;
            try
            {
                var current = await _searchApp.SearchPlacementsAsync(_genealogy, lineage, "");
                if (!ContextIsCurrent() || selected != candidate || query.Text != oldQuery) return;
                if (current.Any(x => x.PersonId == candidate.PersonId && x.PlacementId == candidate.PlacementId && x.Evidence == candidate.Evidence))
                {
                    var result = await preview(candidate.PlacementId, CancellationToken.None);
                    if (!ContextIsCurrent() || selected != candidate || query.Text != oldQuery) return;
                    current = await _searchApp.SearchPlacementsAsync(_genealogy, lineage, "");
                    if (!ContextIsCurrent() || selected != candidate || query.Text != oldQuery) return;
                    if (current.Any(x => x.PersonId == candidate.PersonId && x.PlacementId == candidate.PlacementId && x.Evidence == candidate.Evidence))
                    { choice = new(candidate, result); picker.DialogResult = true; return; }
                }
                foreach (var item in list.Items.OfType<ListBoxItem>()) item.IsEnabled = false;
                selected = null; message.Text = "目标位置或资料已变化，请重新核实后查看影响。";
            }
            catch (Exception)
            {
                if (!ContextIsCurrent() || selected != candidate || query.Text != oldQuery) return;
                foreach (var item in list.Items.OfType<ListBoxItem>()) item.IsEnabled = false;
                selected = null; message.Text = "目标或预览暂无法核实，请重新核实。";
            }
            finally { checking = false; confirm.IsEnabled = selected is not null && ContextIsCurrent(); }
        };
        async Task RefreshAsync()
        {
            previous = selected?.PlacementId ?? previous;
            selected = null; confirm.IsEnabled = false;
            foreach (var item in list.Items.OfType<ListBoxItem>()) item.IsEnabled = false;
            pending?.Cancel(); var cts = new CancellationTokenSource(); pending = cts;
            var request = gate.Begin(new(_genealogy, lineage, person, placement, operation, query.Text.Trim()));
            message.Text = "正在读取并核实目标位置…";
            try
            {
                var rows = await _searchApp.SearchAttachCandidatesAsync(_genealogy, lineage, person, operation, request.Context.Query, cts.Token);
                if (!gate.IsCurrent(request) || !ContextIsCurrent()) return;
                var evaluated = await AttachCandidateEvaluator.EvaluateAsync(rows, async (id, ct) => { await preview(id, ct); }, cts.Token);
                if (!gate.IsCurrent(request) || !ContextIsCurrent()) return;
                list.Items.Clear();
                foreach (var row in evaluated)
                {
                    var target = new AttachTarget(row.Location.PersonId, row.Location.PlacementId, row.Location.Label, row.Location.Evidence);
                    var label = row.Location.Label + (row.Reason is null ? "" : $"\n{row.Reason}");
                    var item = new ListBoxItem { Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap }, Tag = target,
                        IsEnabled = row.Status == AttachCandidateStatus.Available, ToolTip = row.Reason };
                    list.Items.Add(item);
                    if (item.IsEnabled && target.PlacementId == previous) list.SelectedItem = item;
                }
                if (!evaluated.Any(x => x.Location.PlacementId == previous)) previous = null;
                message.Text = evaluated.Count == 0 ? "没有匹配的位置。" : evaluated.Any(x => x.Status == AttachCandidateStatus.Unverified)
                    ? "部分目标暂无法核实，可重新核实。" : "请选择可用位置，再查看影响。";
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
            catch (Exception)
            {
                if (gate.IsCurrent(request) && ContextIsCurrent()) message.Text = "目标列表读取失败，已有结果暂不可用，请重新核实。";
            }
            finally { if (ReferenceEquals(pending, cts)) pending = null; cts.Dispose(); }
        }
        query.TextChanged += async (_, _) => { list.SelectedItem = null; selected = null; previous = null; await RefreshAsync(); };
        retry.Click += async (_, _) => await RefreshAsync();
        picker.Loaded += async (_, _) => await RefreshAsync();
        picker.Closed += (_, _) => { closed = true; gate.Invalidate(); pending?.Cancel(); };
        return picker.ShowDialog() == true ? choice : null;
    }
}
