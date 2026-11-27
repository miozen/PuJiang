using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PuJiang.V1.Persistence;
using ZupuPaiBan.Services;

namespace ZupuPaiBan.Views;

public sealed partial class V1FirstRootWindow
{
    private readonly IsolatedViewportStore? _viewportStore;
    private V1ViewportSaveCoordinator? _viewportCoordinator;
    private readonly DispatcherTimer _viewportTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private bool _viewportRestoring, _viewportClosing, _viewportCloseApproved, _viewportCorrupt;
    private readonly Button _retryViewport = new() { Content = "重试保存视口", Visibility = Visibility.Collapsed, Padding = new Thickness(6) };
    private bool _focusLostOnReload;
    internal Func<string, bool>? ViewportRetryForTest { get; set; }

    private Border? ViewportCard(Guid person, Guid place) => _canvas.Children.OfType<Border>().FirstOrDefault(card => card.Tag switch
    {
        PuJiang.V1.Application.RootNode root => root.PersonId == person && root.PlacementId == place,
        PuJiang.V1.Application.ChildNode child => child.PersonId == person && child.PlacementId == place,
        _ => false
    });

    private (Guid Person, Guid Place, Point Point)? CaptureViewportAnchor()
    {
        if (_personId is not Guid person || _placementId is not Guid place || ViewportCard(person, place) is not { } card || !card.IsVisible) return null;
        try { return (person, place, card.TranslatePoint(new Point(0, 0), _scroll)); } catch (InvalidOperationException) { return null; }
    }

    private void RestoreViewportAnchor((Guid Person, Guid Place, Point Point)? anchor)
    {
        if (anchor is not { } previous || _personId != previous.Person || _placementId != previous.Place || ViewportCard(previous.Person, previous.Place) is not { } card) return;
        _scroll.UpdateLayout();
        var point = card.TranslatePoint(new Point(0, 0), _scroll);
        var width = card.ActualWidth * _scale.ScaleX; var height = card.ActualHeight * _scale.ScaleY;
        var desiredX = _scroll.ViewportWidth < width ? (_scroll.ViewportWidth - width) / 2 : Math.Clamp(previous.Point.X, 0, _scroll.ViewportWidth - width);
        var desiredY = _scroll.ViewportHeight < height ? (_scroll.ViewportHeight - height) / 2 : Math.Clamp(previous.Point.Y, 0, _scroll.ViewportHeight - height);
        _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset + point.X - desiredX);
        _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset + point.Y - desiredY);
        QueueViewportSave();
    }

    private async Task InitializeViewportAsync()
    {
        _viewportTimer.Stop(); _viewportCoordinator = null; _viewportCorrupt = false;
        if (_viewportStore is null) return;
        try
        {
            if (!await _viewportStore.IsSupportedAsync()) return;
            var snapshot = await _viewportStore.ReadAsync(_genealogy, _lineage, ExpansionView);
            _viewportCoordinator = new(_viewportStore, _genealogy, _lineage, ExpansionView, snapshot?.Revision ?? 0);
            _viewportRestoring = true;
            try
            {
                _scale.ScaleX = _scale.ScaleY = snapshot?.Scale ?? 1;
                _scroll.UpdateLayout(); FillCanvasViewport(); _scroll.UpdateLayout();
                _scroll.ScrollToHorizontalOffset(snapshot?.Horizontal ?? 0); _scroll.ScrollToVerticalOffset(snapshot?.Vertical ?? 0);
                UpdateGenerationHeader();
            }
            finally { _viewportRestoring = false; }
        }
        catch (InvalidDataException error)
        {
            _viewportCorrupt = true; _viewportRestoring = true;
            try { _scale.ScaleX = _scale.ScaleY = 1; _scroll.UpdateLayout(); _scroll.ScrollToHorizontalOffset(0); _scroll.ScrollToVerticalOffset(0); }
            finally { _viewportRestoring = false; }
            _status.Text = $"视口配置无法恢复，已使用默认画面：{error.Message}";
        }
    }

    private void QueueViewportSave()
    {
        if (_viewportRestoring || _viewportCorrupt || _viewportCoordinator is null) return;
        _viewportCoordinator.Capture(_scale.ScaleX, _scroll.HorizontalOffset, _scroll.VerticalOffset);
        _viewportTimer.Stop(); _viewportTimer.Start();
    }

    private async Task<ViewportSaveResult> FlushViewportAsync(bool retryConflict = false)
    {
        _viewportTimer.Stop();
        if (_viewportCoordinator is null) return ViewportSaveResult.Saved;
        var result = await _viewportCoordinator.FlushAsync(retryConflict);
        _retryViewport.Visibility = result == ViewportSaveResult.Saved ? Visibility.Collapsed : Visibility.Visible;
        if (result == ViewportSaveResult.Unknown) { _status.Text = "视口保存尚未确认，正在核实；可继续浏览。"; _viewportTimer.Start(); }
        else if (result == ViewportSaveResult.Conflict) _status.Text = "视口已在其他窗口更改；当前画面未保存，重试将保存当前画面。";
        else if (result == ViewportSaveResult.Failed) _status.Text = "视口未保存，可继续浏览或重试；重开可能无法恢复。";
        return result;
    }

    internal Task<ViewportSaveResult> FlushViewportForTest() => FlushViewportAsync();
    internal void CaptureViewportForTest() => QueueViewportSave();
    internal double ViewportScaleForTest => _scale.ScaleX;

    internal async Task<bool> PrepareViewportForOwnerExitAsync()
    {
        if (!CanCloseForOwner() || _viewportClosing) return false;
        _viewportClosing = true;
        try { return await ConfirmViewportDepartureAsync(); }
        finally { _viewportClosing = false; }
    }

    private async Task<bool> ConfirmViewportDepartureAsync()
    {
        var retryConflict = false;
        while (true)
        {
            var result = await FlushViewportAsync(retryConflict);
            if (result == ViewportSaveResult.Saved) return true;
            var message = result == ViewportSaveResult.Conflict ? "视口已在其他窗口更改。选择“是”重新读取版本并保存当前画面；选择“否”取消离开。" : "视口尚未保存或确认。选择“是”重试，选择“否”取消离开。";
            var retry = ViewportRetryForTest?.Invoke(message) ?? (MessageBox.Show(this, message, "视口保存", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes);
            if (!retry) return false;
            retryConflict = true;
        }
    }

    private async void OnViewportClosing(object? sender, CancelEventArgs e)
    {
        if (_viewportCloseApproved) return;
        if (_viewportCoordinator is null) { e.Cancel = !CanCloseForOwner(); return; }
        e.Cancel = true;
        if (_viewportClosing) return;
        IsEnabled = false;
        if (await PrepareViewportForOwnerExitAsync())
        {
            _viewportCloseApproved = true;
            _ = Dispatcher.BeginInvoke(new Action(Close), DispatcherPriority.Background);
        }
        else IsEnabled = true;
    }
}
