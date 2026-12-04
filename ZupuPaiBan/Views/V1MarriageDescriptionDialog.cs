using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using PuJiang.V1.Persistence;
namespace ZupuPaiBan.Views;
internal sealed class V1MarriageDescriptionDialog : Window
{
    private readonly IsolatedMarriageDescriptionStore _store;
    private readonly Guid _g,_l,_owner,_place,_spouse,_union;
    private readonly TextBox _title=new(), _prefix=new(), _note=new();
    private readonly TextBlock _preview=new() { TextWrapping=TextWrapping.Wrap }, _status=new() { TextWrapping=TextWrapping.Wrap };
    private readonly string _name; private readonly int _position; private long _revision; private Guid? _pending; private MarriageDescription? _pendingValue; private bool _saving;
    public V1MarriageDescriptionDialog(IsolatedMarriageDescriptionStore store,Guid g,Guid l,Guid owner,Guid place,Guid spouse,Guid union,string name,int position)
    {
        _store=store;_g=g;_l=l;_owner=owner;_place=place;_spouse=spouse;_union=union;_name=name;_position=position;
        Title="编辑配偶关系描述";Width=500;Height=440;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var panel=new StackPanel { Margin=new Thickness(14) }; panel.Children.Add(_preview);
        panel.Children.Add(new TextBlock { Text=$"配偶排行：{position}" });
        foreach(var (label,input) in new[]{("关系称谓",_title),("关系前缀",_prefix),("关系备注",_note)}) { panel.Children.Add(new TextBlock { Text=label,Margin=new Thickness(0,8,0,0) });panel.Children.Add(input);input.TextChanged+=(_,_)=>UpdatePreview(); }
        var save=new Button { Content="保存",Margin=new Thickness(0,12,0,0), IsEnabled=false }; _title.IsEnabled=_prefix.IsEnabled=_note.IsEnabled=false;panel.Children.Add(save);panel.Children.Add(_status);Content=panel;
        Loaded+=async(_,_)=>{try{var value=await _store.ReadAsync(_g,_l,_owner,_place,_spouse,_union);_revision=value.Revision;_title.Text=value.Title;_prefix.Text=value.Prefix;_note.Text=value.Note;UpdatePreview();_title.IsEnabled=_prefix.IsEnabled=_note.IsEnabled=true;save.IsEnabled=true;}catch(Exception e){_status.Text=$"读取失败：{e.Message}";save.IsEnabled=false;}};
        save.Click+=async(_,_)=>await SaveAsync(); Closing+=OnClosing;
    }
    internal TextBox TitleForTest => _title;
    internal string StatusForTest => _status.Text;
    internal Task SaveForTest() => SaveAsync();
    private void UpdatePreview() => _preview.Text=$"显示预览：{(string.IsNullOrWhiteSpace(_title.Text)?"配":_title.Text)} {_prefix.Text} {_name} {_note.Text}";
    private async Task SaveAsync()
    {
        if(_saving)return; _saving=true; _title.IsReadOnly=_prefix.IsReadOnly=_note.IsReadOnly=true;
        _pending ??= Guid.NewGuid(); _pendingValue ??=new(_title.Text,_prefix.Text,_note.Text,_revision);
        try
        {
            try { await _store.SaveAsync(_pending.Value,_g,_l,_owner,_place,_spouse,_union,_pendingValue); }
            catch(Exception error)
            {
                try { if(!await _store.HasReceiptAsync(_pending.Value)) { _pending=null;_pendingValue=null;_title.IsReadOnly=_prefix.IsReadOnly=_note.IsReadOnly=false;_status.Text=$"未保存：{error.Message}，输入已保留。";return; } }
                catch { _title.IsReadOnly=_prefix.IsReadOnly=_note.IsReadOnly=true;_status.Text="保存结果尚未确认，请重试。";return; }
            }
            _pending=null;_pendingValue=null;_saving=false;DialogResult=true;
        }
        finally{_saving=false;}
    }
    private void OnClosing(object? sender,CancelEventArgs e) { if(_saving || _pending is not null) { e.Cancel=true;_status.Text="保存结果尚未确认，请重试。"; } }
}
