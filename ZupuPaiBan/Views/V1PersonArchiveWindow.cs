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
internal sealed class V1PersonArchiveWindow : Window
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
    private readonly Image _portrait = new() { Width = 100, Height = 100, Stretch = System.Windows.Media.Stretch.Uniform };
    private readonly Guid _g, _l, _person, _placement;
    private readonly string _displayName;
    private readonly StackPanel _fields = new() { Margin = new Thickness(12) };
    private readonly TextBlock _status = new() { Margin = new Thickness(12), TextWrapping = TextWrapping.Wrap };
    private readonly List<Editor> _editors = new();
    private readonly HashSet<Editor> _deferred = new();
    private bool _saving, _loaded, _unknown, _photoLoading;
    private UpdatePersonArchiveField? _pending;
    private Editor? _pendingEditor;
    private static readonly (string Group, string Key, string Label, bool Long)[] Descriptors =
    [
        ("姓名与基本资料", "recorded_surname", "谱载姓氏", false), ("姓名与基本资料", "genealogy_name", "谱名", false), ("姓名与基本资料", "common_name", "常用名", false),
        ("姓名与基本资料", "courtesy_name", "字", false), ("姓名与基本资料", "art_name", "号", false), ("姓名与基本资料", "taboo_name", "讳", false), ("姓名与基本资料", "posthumous_name", "谥号", false), ("姓名与基本资料", "childhood_name", "小名", false), ("姓名与基本资料", "other_aliases", "其他别名", true),
        ("出生资料", "birth_time", "出生时间原文", false), ("出生资料", "birth_place", "出生地", false), ("出生资料", "birth_description", "出生描述", true),
        ("生平资料", "education", "文化程度", false), ("生平资料", "occupation", "职务、头衔", false), ("生平资料", "resume", "履历", true), ("生平资料", "biography", "生平记述", true),
        ("卒葬资料", "death_time", "去世时间原文", false), ("卒葬资料", "burial_place", "卒葬地", false), ("卒葬资料", "burial_description", "卒葬描述", true),
        ("其他资料", "biography_summary", "传记简介", true), ("其他资料", "lineage_note", "世系备注", true), ("其他资料", "end_note", "末尾备注", true)
    ];
    public V1PersonArchiveWindow(PersonArchiveApplication app, IsolatedPortraitStore portraits, Guid g, Guid l, Guid person, Guid placement, string? displayName = null)
    {
        _app = app; _portraits = portraits; _g = g; _l = l; _person = person; _placement = placement; _displayName = displayName ?? "";
        Title = "人物档案"; Width = 650; Height = 720; MinWidth = 460; MinHeight = 360; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var dock = new DockPanel(); DockPanel.SetDock(_status, Dock.Bottom); dock.Children.Add(_status);
        var retry = new Button { Content = "重试保存", Margin = new Thickness(12), HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(10, 4, 10, 4) };
        retry.Click += async (_, _) => { if (_pendingEditor is not null) await Save(_pendingEditor); else foreach (var editor in _editors.Where(x => x.Input.Text != x.Saved).ToArray()) { await Save(editor); if (_saving || _unknown || editor.Input.Text != editor.Saved) break; } };
        DockPanel.SetDock(retry, Dock.Bottom); dock.Children.Add(retry); dock.Children.Add(new ScrollViewer { Content = _fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }); Content = dock;
        Loaded += async (_, _) => await Load(); Closing += OnClosing;
    }
    private async Task Load()
    {
        try
        {
            var rows = (await _app.ReadAsync(_g, _l, _person, _placement)).ToDictionary(x => x.Key);
            if (!string.IsNullOrEmpty(_displayName)) _fields.Children.Add(new TextBlock { Text = "人物：" + _displayName, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) });
            string? group = null;
            rows.TryGetValue("portrait", out var portraitRow);
            var photo = new Editor("portrait", new TextBox { Text = portraitRow?.Value ?? "" }, portraitRow?.Value ?? "", portraitRow?.Revision ?? 0);
            _editors.Add(photo); _fields.Children.Add(new TextBlock { Text = "头像", FontWeight = FontWeights.Bold }); _fields.Children.Add(_portrait);
            var photoButtons = new StackPanel { Orientation = Orientation.Horizontal };
            var choose = new Button { Content = "选择头像", Margin = new Thickness(0, 4, 6, 4), Padding = new Thickness(8, 4, 8, 4) };
            var clear = new Button { Content = "清空头像", Margin = new Thickness(0, 4, 0, 4), Padding = new Thickness(8, 4, 8, 4) };
            photoButtons.Children.Add(choose); photoButtons.Children.Add(clear); _fields.Children.Add(photoButtons);
            choose.Click += async (_, _) =>
            {
                if (!_loaded || _saving || _unknown || _photoLoading || _pending is not null || _editors.Any(x => x.Input.Text != x.Saved)) return;
                var dialog = new OpenFileDialog { Title = "选择人物头像", Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif|所有文件|*.*", CheckFileExists = true, Multiselect = false };
                if (dialog.ShowDialog(this) != true) return;
                _photoLoading = true;
                try
                {
                    var info = new FileInfo(dialog.FileName);
                    if (info.Length <= 0 || info.Length > 16 * 1024 * 1024) throw new InvalidOperationException("头像文件为空或超过 16 MB。");
                    var bytes = await File.ReadAllBytesAsync(dialog.FileName); DecodePhoto(bytes);
                    photo.Input.Text = await _portraits.CopyAsync(bytes); await Save(photo);
                    if (photo.Saved == photo.Input.Text) await ShowPhoto(photo.Saved);
                }
                catch (Exception error) { _status.Text = $"头像未保存：{error.Message}"; }
                finally { _photoLoading = false; }
            };
            clear.Click += async (_, _) => { if (_saving || _unknown || _photoLoading || _pending is not null || _editors.Any(x => x != photo && x.Input.Text != x.Saved)) return; photo.Input.Text = ""; await Save(photo); if (photo.Saved.Length == 0) _portrait.Source = null; };
            try { await ShowPhoto(photo.Saved); } catch (Exception error) { _status.Text = $"头像暂无法读取：{error.Message}"; }
            _fields.Children.Add(new TextBlock { Text = "短文本回车或离开时保存；长文本离开或 Ctrl+S 保存。时间按原文记录。", TextWrapping = TextWrapping.Wrap });
            foreach (var (section, key, label, longText) in Descriptors)
            {
                if (section != group) { group = section; _fields.Children.Add(new TextBlock { Text = section, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 14, 0, 0) }); }
                _fields.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 8, 0, 0) });
                rows.TryGetValue(key, out var row);
                var input = new TextBox { Text = row?.Value ?? "", AcceptsReturn = longText, TextWrapping = longText ? TextWrapping.Wrap : TextWrapping.NoWrap, MinHeight = longText ? 70 : 24, VerticalScrollBarVisibility = longText ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden };
                var editor = new Editor(key, input, input.Text, row?.Revision ?? 0); _editors.Add(editor); _fields.Children.Add(input);
                input.LostKeyboardFocus += async (_, _) => { await Dispatcher.Yield(DispatcherPriority.Background); await Save(editor); };
                input.PreviewKeyDown += async (_, e) => { if (e.Key == Key.Enter && !longText || e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; await Save(editor); } };
            }
            _loaded = true; if (string.IsNullOrEmpty(_status.Text)) _status.Text = "资料随各字段提交自动保存。";
        }
        catch (Exception error) { _status.Text = $"档案读取失败：{error.Message}"; }
    }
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
        if (!_loaded) return;
        if (_saving) { _deferred.Add(editor); return; }
        if (_pendingEditor is not null && _pendingEditor != editor) { _deferred.Add(editor); return; }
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
                    if (!await _app.HasReceiptAsync(command.OperationId)) { _pending = null; _pendingEditor = null; _unknown = false; _status.Text = $"未保存：{error.Message}。输入已保留，请修改或重试。"; return; }
                }
                catch { _unknown = true; _status.Text = "保存结果尚未确认，输入已保留；请重试保存。"; return; }
            }
            editor.Saved = command.Value; editor.Revision = checked(command.ExpectedRevision + 1); _pending = null; _pendingEditor = null; _unknown = false; _status.Text = "已保存。"; committed = true;
            if (editor.Key == "portrait") { try { await ShowPhoto(editor.Saved); } catch (Exception error) { _status.Text = $"头像已保存，但显示失败：{error.Message}"; } }
        }
        finally
        {
            editor.Input.IsReadOnly = false; _saving = false;
            if (committed && _deferred.FirstOrDefault() is Editor next)
                _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(async () => await Save(next)));
        }
    }
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_saving || _unknown || _photoLoading || _pending is not null || _editors.Any(x => x.Input.Text != x.Saved)) { e.Cancel = true; _status.Text = "请先完成或重试未保存的资料。"; }
    }
}
