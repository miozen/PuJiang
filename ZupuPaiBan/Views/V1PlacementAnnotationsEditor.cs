using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using PuJiang.V1.Persistence;
namespace ZupuPaiBan.Views;
internal sealed class V1PlacementAnnotationsEditor : UserControl
{
    private sealed class Field(string key,TextBox input,string saved,long revision) { public string Key=key;public TextBox Input=input;public string Saved=saved;public long Revision=revision; }
    private readonly IsolatedPlacementAnnotationStore _store; private readonly Guid _g,_l,_person,_placement; private readonly Guid? _parentPlacement,_relation;
    private readonly string _defaultChildLabel;
    private readonly StackPanel _panel=new();private readonly TextBlock _status=new() {TextWrapping=TextWrapping.Wrap}; private readonly Button _retry=new() {Content="重试谱载资料保存",Margin=new Thickness(0,7,0,0),Visibility=Visibility.Collapsed}; private readonly List<Field> _fields=new(); private readonly HashSet<Field> _deferred=new();
    private bool _loaded,_started,_saving,_unknown; private UpdatePlacementAnnotation? _pending;private Field? _pendingField;
    internal bool HasUnsavedWork=>_saving||_unknown||_pending is not null||_fields.Any(x=>x.Input.Text!=x.Saved);
    public V1PlacementAnnotationsEditor(IsolatedPlacementAnnotationStore store,Guid g,Guid l,Guid person,Guid placement,Guid? parentPlacement,Guid? relation,string defaultChildLabel = "生子")
    {
        _store=store;_g=g;_l=l;_person=person;_placement=placement;_parentPlacement=parentPlacement;_relation=relation;_defaultChildLabel=defaultChildLabel;Content=_panel;
        Loaded+=async(_,_)=>{if(!_started){_started=true;await Load();}};
    }
    private async Task Load()
    {
        try
        {
            var rows=(await _store.ReadAsync(_g,_l,_person,_placement)).ToDictionary(x=>x.Key);
            foreach(var (key,label) in new[]{("branch_text","分房"),("heading_text","题行")})
            {
                rows.TryGetValue(key,out var row);var input=new TextBox { Text=row?.Value??"",Height=26 };var field=new Field(key,input,input.Text,row?.Revision??0);_fields.Add(field);
                input.ToolTip="记录谱载文字，不改变世系位置";_panel.Children.Add(V1PersonArchiveEditor.FieldRow(label,input));
                input.LostKeyboardFocus+=async(_,_)=>{await Dispatcher.Yield(DispatcherPriority.Background);await Save(field);};
                input.PreviewKeyDown+=async(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;await Save(field);}};
            }
            if(_parentPlacement is not null)
            {
                rows.TryGetValue("child_label",out var row);var hidden=new TextBox {Text=row?.Value??""};var field=new Field("child_label",hidden,hidden.Text,row?.Revision??0);_fields.Add(field);
                var choices=new[]{"生子", "嗣子", "祧子", "继子", "养子", "义子", "抚子", "螟蛉子", "随母子", "赘子", "契子", "假子", "外子", "异性子", "抱子", "拾子", "寄子"};
                var select=new ComboBox {ItemsSource=choices,SelectedItem=string.IsNullOrEmpty(hidden.Text)?_defaultChildLabel:hidden.Text,Height=26,ToolTip="父子关系的谱载称谓，不改变原有关系"};_panel.Children.Add(V1PersonArchiveEditor.FieldRow("亲子称谓",select));
                select.SelectionChanged+=async(_,_)=>{if(!_loaded)return;if(_saving||_pending is not null||_unknown){select.SelectedItem=string.IsNullOrEmpty(hidden.Text)?_defaultChildLabel:hidden.Text;return;}hidden.Text=select.SelectedItem as string??"";await Save(field);};
            }
            _retry.Click+=async(_,_)=>{if(_pendingField is not null)await Save(_pendingField);else foreach(var field in _fields.Where(x=>x.Input.Text!=x.Saved).ToArray()){await Save(field);if(field.Input.Text!=field.Saved)break;}};_panel.Children.Add(_retry);_panel.Children.Add(_status);_loaded=true;
        }
        catch(Exception e){_status.Text=$"谱载资料读取失败：{e.Message}";_panel.Children.Add(_status);}
    }
    internal bool LoadedForTest => _loaded;
    internal string? DisplayedChildLabelForTest => _panel.Children.OfType<Grid>().SelectMany(x=>x.Children.OfType<ComboBox>()).Select(x=>x.SelectedItem as string).FirstOrDefault();
    internal TextBox FieldForTest(string key) => _fields.Single(x => x.Key==key).Input;
    internal Task SaveForTest(string key) => Save(_fields.Single(x => x.Key==key));
    private async Task Save(Field field)
    {
        if(!_loaded)return;if(_saving||_pendingField is not null&&_pendingField!=field){_deferred.Add(field);return;}_deferred.Remove(field);
        if(_pending is null&&field.Input.Text==field.Saved)return;_saving=true;field.Input.IsReadOnly=true;
        var command=_pending??new UpdatePlacementAnnotation(Guid.NewGuid(),_g,_l,_person,_placement,field.Key,field.Input.Text,field.Revision,field.Key=="child_label"?_parentPlacement:null,field.Key=="child_label"?_relation:null);_pending=command;_pendingField=field;var committed=false;
        try
        {
            try{await _store.SaveAsync(command);}catch(Exception error){try{if(!await _store.HasReceiptAsync(command.OperationId)){_pending=null;_pendingField=null;_unknown=false;_retry.Visibility=Visibility.Visible;_status.Text=$"未保存：{error.Message}，输入已保留。";return;}}catch{_unknown=true;_retry.Visibility=Visibility.Visible;_status.Text="保存结果尚未确认，请重试。";return;}}
            field.Saved=command.Value;field.Revision=checked(command.ExpectedRevision+1);_pending=null;_pendingField=null;_unknown=false;_retry.Visibility=Visibility.Collapsed;_status.Text="";committed=true;
        }
        finally{field.Input.IsReadOnly=false;_saving=false;if(committed&&_deferred.FirstOrDefault() is Field next)_=Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(async()=>await Save(next)));}
    }
}
