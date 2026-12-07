using System.Windows;
using System.Windows.Controls;
using PuJiang.V1.Persistence;
using ZupuPaiBan.Services;

namespace ZupuPaiBan.Views;

public sealed partial class V1FirstRootWindow
{
    private const string ExpansionView = "horizontal";
    private readonly IsolatedExpansionStore? _expansion;
    private ExpansionSnapshot? _expansionSnapshot;
    private ExpansionCommand? _pendingExpansion;
    private Func<Task>? _pendingExpansionAction;
    private bool _expansionBusy;
    private bool _expansionRestoreDraftFocus;
    private readonly Button _retryExpansion = new() { Content = "核实展开状态", Visibility = Visibility.Collapsed, Padding = new Thickness(6) };

    private V1PlacementProjection PlacementTopology() => new(
        _rootNodes.Select(x => (x.PlacementId, (Guid?)null))
            .Concat(_childNodes.Select(x => (x.PlacementId, (Guid?)x.ParentPlacementId))));

    private async Task LoadExpansionAsync()
    {
        var snapshot = _expansion is not null && await _expansion.IsSupportedAsync()
            ? await _expansion.ReadAsync(_genealogy, _lineage, ExpansionView)
            : null;
        _expansionSnapshot = snapshot;
    }

    private async Task<bool> PersistExpansionAsync(IReadOnlyList<ExpansionChange> changes, Func<Task> continuation, Func<Task>? retryAction = null)
    {
        if (_expansion is null || _expansionSnapshot is null || _expansionBusy || _pendingExpansion is not null) return false;
        if (changes.Count == 0) { await continuation(); return true; }
        var command = new ExpansionCommand(Guid.NewGuid(), _genealogy, _lineage, ExpansionView, changes, _expansionSnapshot.Revision);
        _expansionBusy = true;
        var readyToDisplay = false;
        try
        {
            try { await _expansion.SaveAsync(command); }
            catch (Exception error)
            {
                _status.Text = "展开状态保存结果待核实。";
                try
                {
                    if (!await _expansion.HasReceiptAsync(command)) { _status.Text = $"展开状态未保存：{error.Message}"; return false; }
                }
                catch
                {
                    MarkExpansionPending(command, retryAction ?? continuation);
                    return false;
                }
            }
            if (_lineage != command.LineageId) return false;
            var snapshot = await _expansion.ReadAsync(_genealogy, _lineage, ExpansionView);
            if (snapshot.Revision != command.ExpectedRevision + 1) { _status.Text = "展开状态已被其他操作更改，请重新读取。"; return false; }
            _expansionSnapshot = snapshot;
            readyToDisplay = true;
            await continuation();
            return true;
        }
        catch (Exception error) { if (readyToDisplay) _status.Text = $"展开状态已保存，但画面更新失败：{error.Message}，请重新读取。"; else MarkExpansionPending(command, retryAction ?? continuation); return false; }
        finally { _expansionBusy = false; }
    }

    private void MarkExpansionPending(ExpansionCommand command, Func<Task> action)
    {
        _pendingExpansion = command; _pendingExpansionAction = action;
        _expansionRestoreDraftFocus = _input?.IsKeyboardFocusWithin == true;
        _retryExpansion.Visibility = Visibility.Visible;
        _lineageList.IsEnabled = false; _searchName.IsEnabled = false; _searchResults.IsEnabled = false;
        _status.Text = "展开状态尚未确认，请点击核实展开状态；当前输入已保留。";
    }

    private async Task RetryExpansionAsync()
    {
        if (_expansion is null || _pendingExpansion is not { } command || _expansionBusy) return;
        _expansionBusy = true;
        var receiptResolved = false;
        try
        {
            if (!await _expansion.HasReceiptAsync(command)) { _status.Text = "展开状态未保存，请重新操作。"; _pendingExpansion = null; _pendingExpansionAction = null; return; }
            var snapshot = await _expansion.ReadAsync(command.GenealogyId, command.LineageId, command.ViewMode);
            var action = _pendingExpansionAction;
            _pendingExpansion = null; _pendingExpansionAction = null;
            if (_lineage != command.LineageId || snapshot.Revision != command.ExpectedRevision + 1) { _status.Text = "展开状态或谱系已变化，请重新操作。"; return; }
            _expansionSnapshot = snapshot;
            _expansionBusy = false;
            receiptResolved = true;
            _retryExpansion.Visibility = Visibility.Collapsed; _canvas.IsEnabled = true; _lineageList.IsEnabled = true; _searchName.IsEnabled = true; _searchResults.IsEnabled = true;
            if (_expansionRestoreDraftFocus) _input?.Focus();
            if (action is not null) await action();
        }
        catch (Exception error) { _status.Text = receiptResolved ? $"展开状态已保存，但后续操作失败：{error.Message}" : $"展开状态仍未确认：{error.Message}"; }
        finally
        {
            _expansionBusy = false;
            if (_pendingExpansion is null) { _retryExpansion.Visibility = Visibility.Collapsed; _canvas.IsEnabled = true; _lineageList.IsEnabled = true; _searchName.IsEnabled = true; _searchResults.IsEnabled = true; }
        }
    }

    private async Task<bool> ExpandPathAsync(Guid place, bool includeTarget, Func<Task> retryAction)
    {
        if (_expansionSnapshot is null) return true;
        var changes = PlacementTopology().AncestorsToExpand(place, includeTarget)
            .Where(x => _expansionSnapshot.Collapsed.Contains(x)).Select(x => new ExpansionChange(x, false)).ToArray();
        return await PersistExpansionAsync(changes, () => Task.CompletedTask, retryAction);
    }

    private async Task SelectCanvasPositionAsync(Guid person, Guid place)
    {
        if (_input is not null || HasPending || _saving || _profileDirty || _navigation) return;
        if (_personId == person && _placementId == place && _selectedSpouseId is null && _expansionSnapshot?.Collapsed.Contains(place) != true) return;
        var lineage = _lineage; var oldPerson = _personId; var oldPlace = _placementId;
        if (!await ExpandPathAsync(place, true, () => SelectCanvasPositionAsync(person, place))) return;
        if (_lineage != lineage || _personId != oldPerson || _placementId != oldPlace ||
            !_rootNodes.Any(x => x.PersonId == person && x.PlacementId == place) && !_childNodes.Any(x => x.PersonId == person && x.PlacementId == place)) return;
        _selectedSpouseId = null; _personId = person; _placementId = place; UpdateSelection();
        await RefreshFamilyDetailsAsync(); RenderCanvas();
    }

    internal Task SelectCanvasPositionForTest(Guid person, Guid place) => SelectCanvasPositionAsync(person, place);

    private async Task BeginChildInputAsync()
    {
        if (_selectedSpouseId is not null || _saving || HasPending || _input is not null || _profileDirty || _pendingExpansion is not null || _personId is not Guid person || _placementId is not Guid place) return;
        var lineage = _lineage;
        var selected = _childNodes.FirstOrDefault(x => x.PersonId == person && x.PlacementId == place && x.PositionKind == PuJiang.V1.Application.ChildPositionKind.Tiao);
        if (selected is { TiaoSourcePlacementId: Guid source })
        {
            if (!await ExpandPathAsync(source, true, BeginChildInputAsync)) return;
            if (_lineage != lineage || _personId != person || _placementId != place || _children is null) return;
            var fresh = await _children.ReadAsync(_genealogy, lineage);
            if (!fresh.Any(x => x.PersonId == person && x.PlacementId == place && x.TiaoSourcePlacementId == source && x.PositionKind == PuJiang.V1.Application.ChildPositionKind.Tiao)) { _status.Text = "祧位或原承接位置已变化，请重新选择。"; return; }
            await ReloadCoreAsync();
            if (_lineage != lineage || _personId != person || _placementId != place || !_childNodes.Any(x => x.PersonId == person && x.PlacementId == place && x.TiaoSourcePlacementId == source && x.PositionKind == PuJiang.V1.Application.ChildPositionKind.Tiao) || !PlacementTopology().Visible(_expansionSnapshot?.Collapsed ?? new HashSet<Guid>()).Contains(source) || _expansionSnapshot?.Collapsed.Contains(source) == true)
            { _status.Text = "原承接路径已变化，请重新选择。"; return; }
        }
        BeginFamilyInput(InputKind.Child);
    }

    private async Task ToggleExpansionAsync(Guid place)
    {
        if (_expansionSnapshot is null || _expansionBusy || _pendingExpansion is not null || _saving || HasPending || _navigation) return;
        var lineage = _lineage; var originalPerson = _personId; var originalPlace = _placementId;
        var collapse = !_expansionSnapshot.Collapsed.Contains(place);
        var topology = PlacementTopology();
        var selectedHidden = collapse && originalPlace is Guid selected && selected != place && topology.PathToRoot(selected).Contains(place);
        var draftParent = _inputKind == InputKind.Sibling ? _siblingDraft?.ParentPlacementId : _childNodes.FirstOrDefault(x => x.PlacementId == originalPlace && x.PositionKind == PuJiang.V1.Application.ChildPositionKind.Tiao)?.TiaoSourcePlacementId ?? originalPlace;
        var draftHidden = collapse && _input is not null && draftParent is Guid parent && topology.PathToRoot(parent).Contains(place)
            && (_inputKind is InputKind.Child or InputKind.Sibling || parent != place);
        if (draftHidden || selectedHidden && _profileDirty)
        {
            if (_input is not null) await ConfirmNamedAsync();
            if (_profileDirty && _saveCurrentEditor is not null) await _saveCurrentEditor();
            if (_input is not null || _profileDirty || _saving || HasPending || _uncertain) { _input?.Focus(); _status.Text = "请先完成当前输入，折叠未执行。"; return; }
        }
        if (_lineage != lineage || !_rootNodes.Any(x => x.PlacementId == place) && !_childNodes.Any(x => x.PlacementId == place)) { _status.Text = "位置已变化，请重新操作。"; return; }
        await PersistExpansionAsync(new[] { new ExpansionChange(place, collapse) }, async () =>
        {
            if (_lineage != lineage) return;
            var current = PlacementTopology();
            if (collapse && _placementId is Guid focus && focus != place && current.PathToRoot(focus).Contains(place))
            {
                var root = _rootNodes.FirstOrDefault(x => x.PlacementId == place);
                var child = _childNodes.FirstOrDefault(x => x.PlacementId == place);
                _personId = root?.PersonId ?? child?.PersonId; _placementId = place; UpdateSelection(); await RefreshFamilyDetailsAsync();
            }
            RenderCanvas();
        });
    }

    internal Task ToggleExpansionForTest(Guid place) => ToggleExpansionAsync(place);
    internal Task BeginChildInputForTest() => BeginChildInputAsync();
    internal bool CollapsedForTest(Guid place) => _expansionSnapshot?.Collapsed.Contains(place) == true;
    internal bool ExpansionPendingForTest => _pendingExpansion is not null;
    internal Task RetryExpansionForTest() => RetryExpansionAsync();
}
