using System.ComponentModel;
using System.IO;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using PuJiang.V1.Persistence;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using PuJiang.V1.Application;

namespace ZupuPaiBan.Views;

// Modal isolation keeps person and position fixed while an archive field is being edited.
internal sealed class V1PersonArchiveEditor : UserControl
{
    private sealed class Editor(string key, TextBox input, string saved, long revision)
    {
        public string Key { get; } = key;
        public TextBox Input { get; } = input;
        public string Saved { get; set; } = saved;
        public long Revision { get; set; } = revision;
    }
    private readonly PersonArchiveApplication _app;
    private readonly IsolatedPortraitStore _portraits;
    private readonly Image _portrait = new() { Width = 60, Height = 60, Stretch = System.Windows.Media.Stretch.Uniform };
    private readonly Guid _g, _l, _person, _placement;
    private string _displayName;
    private readonly UIElement? _sexSelector;
    private readonly Action<string, string>? _nameChanged;
    private readonly StackPanel _fields = new() { Margin = new Thickness(0, 6, 0, 0) };
    private readonly StackPanel _extra = new() { Margin = new Thickness(14, 6, 0, 0), Visibility = Visibility.Collapsed };
    private readonly ColumnDefinition _extraColumn = new() { Width = new GridLength(0) };
    private readonly Dictionary<string, Grid> _fieldRows = new(StringComparer.Ordinal);
    private readonly Grid _nameRow = new();
    private UIElement? _photoRow;
    private Button? _photoChoose, _photoClear;
    private bool _expanded;
    private readonly TextBlock _status = new() { Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly Button _retry = new() { Content = "重试保存", Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(8, 2, 8, 2), Visibility = Visibility.Collapsed };
    private readonly UIElement? _placementFields;
    private readonly List<Editor> _editors = new();
    private readonly HashSet<Editor> _deferred = new();
    private readonly Dictionary<string,long> _legacyAliasRevisions = new(StringComparer.Ordinal);
    private bool _aliasesMerged;
    private bool _saving, _loaded, _unknown, _photoLoading, _loadStarted, _nameDeferred;
    internal bool HasUnsavedWork => _saving || _unknown || _photoLoading || _pending is not null || _pendingName is not null || _pendingAliases is not null || _editors.Any(x => x.Input.Text != x.Saved);
    private UpdatePersonArchiveField? _pending;
    private UpdatePersonName? _pendingName;
    private UpdatePersonAliases? _pendingAliases;
    private Editor? _pendingEditor;
    private static readonly (string Group, string Key, string Label, bool Long)[] Descriptors =
    [
        ("姓名与基本资料", "recorded_surname", "姓氏", false), ("姓名与基本资料", "genealogy_name", "谱名", false), ("姓名与基本资料", "common_name", "常用名", false),
        ("姓名与基本资料", "courtesy_name", "字", false), ("姓名与基本资料", "art_name", "号", false), ("姓名与基本资料", "taboo_name", "讳", false), ("姓名与基本资料", "posthumous_name", "谥号", false), ("姓名与基本资料", "childhood_name", "小名", false), ("姓名与基本资料", "other_aliases", "别名", true), ("姓名与基本资料", "generation_order", "行第", false),
        ("出生资料", "birth_time", "出生日期", false), ("出生资料", "birth_place", "出生地", false), ("出生资料", "birth_description", "出生描述", true),
        ("生平资料", "education", "文化程度", false), ("生平资料", "occupation", "职务、头衔", false), ("生平资料", "resume", "履历", true), ("生平资料", "biography", "生平记述", true),
        ("卒葬资料", "death_time", "去世时间", false), ("卒葬资料", "burial_place", "卒葬地", false), ("卒葬资料", "burial_description", "卒葬描述", true),
        ("其他资料", "biography_summary", "传记简介", true), ("其他资料", "lineage_note", "世系备注", true), ("其他资料", "end_note", "末尾备注", true)
    ];
    public V1PersonArchiveEditor(PersonArchiveApplication app, IsolatedPortraitStore portraits, Guid g, Guid l, Guid person, Guid placement, string? displayName = null, UIElement? placementFields = null, UIElement? sexSelector = null, Action<string, string>? nameChanged = null)
    {
        _app = app; _portraits = portraits; _g = g; _l = l; _person = person; _placement = placement; _displayName = displayName ?? ""; _placementFields = placementFields; _sexSelector = sexSelector; _nameChanged = nameChanged;
        var dock = new DockPanel(); DockPanel.SetDock(_status, Dock.Bottom); dock.Children.Add(_status);
        _retry.Click += async (_, _) => { if (_pendingName is not null) await SaveName(); else if (_pendingAliases is not null) await SaveAliases(); else if (_pendingEditor is not null) await Save(_pendingEditor); else foreach (var editor in _editors.Where(x => x.Input.Text != x.Saved).ToArray()) { await Save(editor); if (_saving || _unknown || editor.Input.Text != editor.Saved) break; } };
        DockPanel.SetDock(_retry, Dock.Bottom); dock.Children.Add(_retry);
        var columns = new Grid(); columns.ColumnDefinitions.Add(_primaryColumn); columns.ColumnDefinitions.Add(_extraColumn);
        columns.Children.Add(_fields); Grid.SetColumn(_extra, 1); columns.Children.Add(_extra); dock.Children.Add(columns); Content = dock;
        Loaded += async (_, _) => { if (!_loadStarted) { _loadStarted = true; await Load(); } };
    }
    private async Task Load()
    {
        try
        {
            var rows = (await _app.ReadAsync(_g, _l, _person, _placement)).ToDictionary(x => x.Key);
            var legacyName = !rows.ContainsKey("recorded_surname") && !rows.ContainsKey("genealogy_name") ? _displayName : null;
            rows.TryGetValue("other_aliases", out var aliasesRow);
            _aliasesMerged = aliasesRow?.LegacyAliasesMerged == true;
            var aliasParts = new List<string>();
            if (!string.IsNullOrEmpty(aliasesRow?.Value)) aliasParts.Add(aliasesRow.Value);
            if (aliasesRow?.LegacyAliasesMerged != true)
                foreach (var (key, label) in new[] { ("courtesy_name", "字"), ("art_name", "号"), ("taboo_name", "讳"), ("posthumous_name", "谥号"), ("childhood_name", "小名") })
                    if (rows.TryGetValue(key, out var legacy) && !string.IsNullOrEmpty(legacy.Value)) aliasParts.Add(label + "：" + legacy.Value);
            foreach (var key in new[] { "courtesy_name", "art_name", "taboo_name", "posthumous_name", "childhood_name" }) _legacyAliasRevisions[key] = rows.TryGetValue(key, out var legacy) ? legacy.Revision : 0;
            var combinedAliases = string.Join(Environment.NewLine, aliasParts);
            rows.TryGetValue("portrait", out var portraitRow);
            var photo = new Editor("portrait", new TextBox { Text = portraitRow?.Value ?? "" }, portraitRow?.Value ?? "", portraitRow?.Revision ?? 0);
            _editors.Add(photo);
            var photoRow = new Grid { Width = 80, Height = 80, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) };
            var picture = new Grid(); picture.Children.Add(_portrait);
            var placeholder = new TextBlock { Text = "点击选择头像", TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = System.Windows.Media.Brushes.Gray, IsHitTestVisible = false };
            picture.Children.Add(placeholder);
            var choose = new Button { Content = picture, Padding = new Thickness(0), ToolTip = "选择头像", Background = System.Windows.Media.Brushes.WhiteSmoke, BorderBrush = System.Windows.Media.Brushes.LightGray };
            var clear = new Button { Content = "×", Width = 20, Height = 20, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Background = System.Windows.Media.Brushes.Firebrick, Foreground = System.Windows.Media.Brushes.White, ToolTip = "删除头像", Visibility = Visibility.Collapsed };
            _photoChoose = choose; _photoClear = clear;
            photoRow.Children.Add(choose); photoRow.Children.Add(clear); _photoRow = photoRow;
            void RefreshPhotoControls() { placeholder.Visibility = _portrait.Source is null ? Visibility.Visible : Visibility.Collapsed; clear.Visibility = _portrait.Source is not null && (photoRow.IsMouseOver || photoRow.IsKeyboardFocusWithin) ? Visibility.Visible : Visibility.Collapsed; }
            photoRow.MouseEnter += (_, _) => RefreshPhotoControls(); photoRow.MouseLeave += (_, _) => RefreshPhotoControls(); photoRow.IsKeyboardFocusWithinChanged += (_, _) => RefreshPhotoControls();
            choose.Click += async (_, _) =>
            {
                if (!_loaded || _saving || _unknown || _photoLoading || _pending is not null || _editors.Any(x => x.Input.Text != x.Saved)) return;
                var dialog = new OpenFileDialog { Title = "选择人物头像", Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif|所有文件|*.*", CheckFileExists = true, Multiselect = false };
                if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
                _photoLoading = true;
                try
                {
                    var info = new FileInfo(dialog.FileName);
                    if (info.Length <= 0 || info.Length > 16 * 1024 * 1024) throw new InvalidOperationException("头像文件为空或超过 16 MB。");
                    var bytes = await File.ReadAllBytesAsync(dialog.FileName); DecodePhoto(bytes);
                    photo.Input.Text = await _portraits.CopyAsync(bytes); await Save(photo);
                    if (photo.Saved == photo.Input.Text) await ShowPhoto(photo.Saved);
                    RefreshPhotoControls();
                }
                catch (Exception error) { _status.Text = $"头像未保存：{error.Message}"; }
                finally { _photoLoading = false; }
            };
            clear.Click += async (_, _) => { if (_saving || _unknown || _photoLoading || _pending is not null || _editors.Any(x => x != photo && x.Input.Text != x.Saved)) return; photo.Input.Text = ""; await Save(photo); if (photo.Saved.Length == 0) _portrait.Source = null; RefreshPhotoControls(); };
            try { await ShowPhoto(photo.Saved); RefreshPhotoControls(); } catch (Exception error) { _status.Text = $"头像暂无法读取：{error.Message}"; }
            var common = new[] { "recorded_surname", "genealogy_name", "common_name", "other_aliases", "generation_order", "lineage_note", "birth_time", "education", "death_time", "burial_place", "biography_summary", "end_note" };
            var ordered = common.Select(key => Descriptors.Single(x => x.Key == key)).Concat(Descriptors.Where(x => !common.Contains(x.Key)));
            foreach (var (section, key, label, longText) in ordered)
            {
                rows.TryGetValue(key, out var row);
                const double unitHeight = 26;
                var input = new TextBox { Text = key == "other_aliases" ? combinedAliases : row?.Value ?? (key == "genealogy_name" ? legacyName : null) ?? "", AcceptsReturn = longText, TextWrapping = longText ? TextWrapping.Wrap : TextWrapping.NoWrap, Height = longText ? unitHeight * 2 : unitHeight, VerticalScrollBarVisibility = longText ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden, ToolTip = "离开字段时保存；长文本也可按 Ctrl+S 保存", IsReadOnly = key == "common_name" };
                var editor = new Editor(key, input, input.Text, row?.Revision ?? 0); _editors.Add(editor); _fieldRows.Add(key, FieldRow(label, input));
                input.LostKeyboardFocus += async (_, _) => { await Dispatcher.Yield(DispatcherPriority.Background); await Save(editor); };
                input.PreviewKeyDown += async (_, e) => { if (e.Key == Key.Enter && !longText || e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; await Save(editor); } };
            }
            var surname = _editors.Single(x => x.Key == "recorded_surname");
            var genealogyName = _editors.Single(x => x.Key == "genealogy_name");
            var commonName = _editors.Single(x => x.Key == "common_name");
            if (legacyName is null && surname.Input.Text + genealogyName.Input.Text != _displayName)
                _status.Text = "已保存的姓氏、谱名与画布姓名不同，请核实后修改；原资料均已保留。";
            void GenerateCommonName()
            {
                commonName.Input.Text = surname.Input.Text + genealogyName.Input.Text; commonName.Saved = commonName.Input.Text;
            }
            GenerateCommonName();
            surname.Input.TextChanged += (_, _) => GenerateCommonName();
            genealogyName.Input.TextChanged += (_, _) => GenerateCommonName();
            ArrangeFields();
            _loaded = true;
        }
        catch (Exception error) { _status.Text = $"档案读取失败：{error.Message}"; }
    }
    internal bool LoadedForTest => _loaded;
    private readonly ColumnDefinition _primaryColumn = new() { Width = new GridLength(1, GridUnitType.Star) };
    private void ArrangeFields()
    {
        if (_photoRow is null || _fieldRows.Count == 0) return;
        _nameRow.Children.Clear(); _fields.Children.Clear(); _extra.Children.Clear();
        _fields.Children.Add(_photoRow);
        if (_sexSelector is not null) _fields.Children.Add(_sexSelector);
        foreach (var key in new[] { "recorded_surname", "genealogy_name", "common_name" }) _fieldRows[key].ColumnDefinitions[0].Width = new GridLength(_expanded ? (key == "recorded_surname" ? 80 : key == "common_name" ? 48 : 36) : 80);
        if (!_expanded)
        {
            foreach (var key in new[] { "recorded_surname", "genealogy_name", "common_name", "other_aliases", "generation_order", "lineage_note", "birth_time", "education", "death_time", "burial_place", "biography_summary", "end_note" }) _fields.Children.Add(_fieldRows[key]);
            if (_placementFields is not null) _fields.Children.Add(_placementFields);
            return;
        }
        foreach (var key in new[] { "generation_order", "lineage_note" }) _fields.Children.Add(_fieldRows[key]);
        if (_placementFields is not null) _fields.Children.Add(_placementFields);
        if (_nameRow.ColumnDefinitions.Count == 0) for (var i = 0; i < 3; i++) _nameRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(i == 0 ? 1.35 : 1, GridUnitType.Star) });
        var names = new[] { "recorded_surname", "genealogy_name", "common_name" };
        for (var i = 0; i < names.Length; i++) { var row = _fieldRows[names[i]]; Grid.SetColumn(row, i); _nameRow.Children.Add(row); }
        _extra.Children.Add(_nameRow); _extra.Children.Add(_fieldRows["other_aliases"]);
        foreach (var key in new[] { "birth_time", "birth_place", "birth_description", "education", "occupation", "resume", "biography", "death_time", "burial_place", "burial_description", "biography_summary", "end_note" }) _extra.Children.Add(_fieldRows[key]);
    }
    internal void SetExpanded(bool expanded)
    {
        if (_expanded != expanded) { _expanded = expanded; ArrangeFields(); }
        _primaryColumn.Width = expanded ? new GridLength(185) : new GridLength(1, GridUnitType.Star);
        _extraColumn.Width = expanded ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        _extra.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
    }
    internal bool ExpandedForTest => _extra.Visibility == Visibility.Visible;
    internal UIElement? SexSelectorForTest => _sexSelector;
    internal Button? PhotoChooseForTest => _photoChoose;
    internal Button? PhotoClearForTest => _photoClear;
    internal string CurrentDisplayName => _displayName;
    internal static Grid FieldRow(string label, FrameworkElement input)
    {
        var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(input, 1); row.Children.Add(input); return row;
    }
    internal TextBox FieldForTest(string key) => _editors.Single(x => x.Key == key).Input;
    internal Task SaveForTest(string key) => Save(_editors.Single(x => x.Key == key));
    private static BitmapImage DecodePhoto(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.StreamSource = stream; image.EndInit(); image.Freeze(); return image;
    }
    private async Task ShowPhoto(string token)
    {
        _portrait.Source = string.IsNullOrEmpty(token) ? null : DecodePhoto(await _portraits.ReadAsync(token));
    }
    private async Task Save(Editor editor)
    {
        if (editor.Key is "recorded_surname" or "genealogy_name") { await SaveName(); return; }
        if (editor.Key == "other_aliases") { await SaveAliases(); return; }
        if (editor.Key == "common_name") return;
        if (!_loaded) return;
        if (_saving) { _deferred.Add(editor); return; }
        if (_pendingName is not null || _pendingAliases is not null || _pendingEditor is not null && _pendingEditor != editor) { _deferred.Add(editor); return; }
        _deferred.Remove(editor);
        if (_pending is null && editor.Input.Text == editor.Saved) return;
        _saving = true; editor.Input.IsReadOnly = true;
        var command = _pending ?? new UpdatePersonArchiveField(Guid.NewGuid(), _g, _l, _person, _placement, editor.Key, editor.Input.Text, editor.Revision);
        _pending = command; _pendingEditor = editor;
        var committed = false;
        try
        {
            try { await _app.UpdateAsync(command); }
            catch (Exception error)
            {
                try
                {
                    if (!await _app.HasReceiptAsync(command.OperationId)) { _pending = null; _pendingEditor = null; _unknown = false; _retry.Visibility = Visibility.Visible; _status.Text = $"未保存：{error.Message}。输入已保留，请修改或重试。"; return; }
                }
                catch { _unknown = true; _retry.Visibility = Visibility.Visible; _status.Text = "保存结果尚未确认，输入已保留；请重试保存。"; return; }
            }
            editor.Saved = command.Value; editor.Revision = checked(command.ExpectedRevision + 1); _pending = null; _pendingEditor = null; _unknown = false; _retry.Visibility = Visibility.Collapsed; _status.Text = ""; committed = true;
            if (editor.Key == "portrait") { try { await ShowPhoto(editor.Saved); } catch (Exception error) { _status.Text = $"头像已保存，但显示失败：{error.Message}"; } }
        }
        finally
        {
            editor.Input.IsReadOnly = false; _saving = false;
            if (committed && _nameDeferred) { _nameDeferred = false; _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(async () => await SaveName())); }
            else if (committed && _deferred.FirstOrDefault() is Editor next)
                _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(async () => await Save(next)));
        }
    }
    private async Task SaveName()
    {
        if (!_loaded) return;
        if (_saving || _pending is not null || _pendingAliases is not null) { _nameDeferred = true; return; }
        var surname = _editors.Single(x => x.Key == "recorded_surname"); var genealogy = _editors.Single(x => x.Key == "genealogy_name");
        if (_pendingName is null && surname.Input.Text == surname.Saved && genealogy.Input.Text == genealogy.Saved) return;
        if (string.IsNullOrWhiteSpace(surname.Input.Text + genealogy.Input.Text)) { _status.Text = "姓名不能为空，输入已保留。"; _retry.Visibility = Visibility.Visible; return; }
        _saving = true; surname.Input.IsReadOnly = genealogy.Input.IsReadOnly = true;
        var command = _pendingName ?? new UpdatePersonName(Guid.NewGuid(), _g, _l, _person, _placement, surname.Input.Text, genealogy.Input.Text, _displayName, surname.Revision, genealogy.Revision);
        _pendingName = command;
        var committed = false;
        try
        {
            try { await _app.UpdateNameAsync(command); }
            catch (Exception error)
            {
                try { if (!await _app.HasReceiptAsync(command.OperationId)) { _pendingName = null; _unknown = false; _status.Text = $"姓名未保存：{error.Message}，输入已保留。"; _retry.Visibility = Visibility.Visible; return; } }
                catch { _unknown = true; _status.Text = "姓名保存结果尚未确认，请重试。"; _retry.Visibility = Visibility.Visible; return; }
            }
            surname.Saved = command.Surname; surname.Revision = checked(command.SurnameRevision + 1);
            genealogy.Saved = command.GenealogyName; genealogy.Revision = checked(command.GenealogyNameRevision + 1);
            _displayName = command.Surname + command.GenealogyName; _pendingName = null; _unknown = false; _status.Text = ""; _retry.Visibility = Visibility.Collapsed; committed = true;
            try { _nameChanged?.Invoke(_displayName, command.GenealogyName); } catch (Exception error) { _status.Text = $"姓名已保存，但画布刷新失败：{error.Message}。请重新读取。"; }
        }
        finally { surname.Input.IsReadOnly = genealogy.Input.IsReadOnly = false; _saving = false; if (committed && _deferred.FirstOrDefault() is Editor next) _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(async () => await Save(next))); }
    }
    private async Task SaveAliases()
    {
        if (!_loaded) return;
        var editor = _editors.Single(x => x.Key == "other_aliases");
        if (_saving || _pending is not null || _pendingName is not null) { _deferred.Add(editor); return; }
        _deferred.Remove(editor);
        if (_pendingAliases is null && editor.Input.Text == editor.Saved) return;
        _saving = true; editor.Input.IsReadOnly = true;
        var command = _pendingAliases ?? new UpdatePersonAliases(Guid.NewGuid(), _g, _l, _person, _placement, editor.Input.Text, editor.Revision, _aliasesMerged, new Dictionary<string,long>(_legacyAliasRevisions));
        _pendingAliases = command; var committed = false;
        try
        {
            try { await _app.UpdateAliasesAsync(command); }
            catch (Exception error)
            {
                try { if (!await _app.HasReceiptAsync(command.OperationId)) { _pendingAliases = null; _unknown = false; _status.Text = $"别名未保存：{error.Message}，输入已保留。"; _retry.Visibility = Visibility.Visible; return; } }
                catch { _unknown = true; _status.Text = "别名保存结果尚未确认，请重试。"; _retry.Visibility = Visibility.Visible; return; }
            }
            editor.Saved = command.Value; editor.Revision = checked(command.ExpectedRevision + 1); _aliasesMerged = true; _pendingAliases = null; _unknown = false; _status.Text = ""; _retry.Visibility = Visibility.Collapsed; committed = true;
        }
        finally
        {
            editor.Input.IsReadOnly = false; _saving = false;
            if (committed && _nameDeferred) { _nameDeferred = false; _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(async () => await SaveName())); }
            else if (committed && _deferred.FirstOrDefault() is Editor next) _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(async () => await Save(next)));
        }
    }
}
