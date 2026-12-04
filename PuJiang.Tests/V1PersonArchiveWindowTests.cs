using Microsoft.EntityFrameworkCore;
using PuJiang.Domain;
using PuJiang.V1.Application;
using PuJiang.V1.Persistence;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Xunit;
using ZupuPaiBan.Views;

namespace PuJiang.Tests;

public sealed class V1PersonArchiveWindowTests
{
    [Fact, Trait("Category", "UI")]
    public async Task Archive_window_saves_text_without_visibility_controls()
    {
        using var db=IsolatedTestDatabase.CreateNew(); var g=Guid.NewGuid(); var l=Guid.NewGuid(); var person=Guid.NewGuid(); var place=Guid.NewGuid();
        await using(var c=db.OpenContext()) { await c.Database.EnsureCreatedAsync(); c.Genealogies.Add(new(g,"虚构","冯")); c.Lineages.Add(new(l,g,"虚构")); var p=new Person(person,l,"虚构人物",PersonSex.Male); p.SetGeneration(1); c.People.Add(p); c.Placements.Add(new Placement(place,l,person)); await c.SaveChangesAsync(); }
        var app=new PersonArchiveApplication(new IsolatedPersonArchiveStore(db));
        await RunSta(async () =>
        {
            var window=new V1PersonArchiveWindow(app,new IsolatedPortraitStore(db),g,l,person,place); window.Show();
            try
            {
                var dock=Assert.IsType<DockPanel>(window.Content); var scroll=Assert.IsType<ScrollViewer>(dock.Children.OfType<ScrollViewer>().Single()); var fields=Assert.IsType<StackPanel>(scroll.Content);
                for(var i=0;i<500 && !fields.Children.OfType<TextBlock>().Any(x=>x.Text=="出生时间原文");i++) await Task.Delay(10);
                var children=fields.Children.Cast<UIElement>().ToList(); var birthIndex=children.FindIndex(x=>x is TextBlock t && t.Text=="出生时间原文");
                Assert.True(birthIndex>=0); var birth=Assert.IsType<TextBox>(children[birthIndex+1]); Assert.Empty(children.OfType<CheckBox>());
                var deathIndex=children.FindIndex(x=>x is TextBlock t && t.Text=="去世时间原文"); var death=Assert.IsType<TextBox>(children[deathIndex+1]);
                birth.Focus(); birth.Text="农历某年"; death.Focus();
                for(var i=0;i<500 && !(await app.ReadAsync(g,l,person,place)).Any(x=>x.Key=="birth_time");i++) await Task.Delay(10);
                Assert.Equal("农历某年",Assert.Single(await app.ReadAsync(g,l,person,place),x=>x.Key=="birth_time").Value);

            }
            finally { window.Close(); }
        });
    }
    [Fact, Trait("Category", "UI")]
    public async Task Failed_save_keeps_input_and_blocks_close_until_retry()
    {
        using var db=IsolatedTestDatabase.CreateNew(); var g=Guid.NewGuid(); var l=Guid.NewGuid(); var person=Guid.NewGuid(); var place=Guid.NewGuid();
        await using(var c=db.OpenContext()) { await c.Database.EnsureCreatedAsync(); c.Genealogies.Add(new(g,"虚构","冯")); c.Lineages.Add(new(l,g,"虚构")); var p=new Person(person,l,"虚构人物",PersonSex.Male); p.SetGeneration(1); c.People.Add(p); c.Placements.Add(new Placement(place,l,person)); await c.SaveChangesAsync(); await c.Database.ExecuteSqlRawAsync("CREATE TRIGGER FailArchiveUI BEFORE INSERT ON PersonArchiveReceipts BEGIN SELECT RAISE(ABORT, 'injected'); END"); }
        var app=new PersonArchiveApplication(new IsolatedPersonArchiveStore(db));
        await RunSta(async()=>
        {
            var window=new V1PersonArchiveWindow(app,new IsolatedPortraitStore(db),g,l,person,place); window.Show();
            try
            {
                var dock=Assert.IsType<DockPanel>(window.Content); var fields=Assert.IsType<StackPanel>(Assert.IsType<ScrollViewer>(dock.Children.OfType<ScrollViewer>().Single()).Content);
                for(var i=0;i<500 && !fields.Children.OfType<TextBlock>().Any(x=>x.Text=="出生时间原文");i++) await Task.Delay(10);
                var children=fields.Children.Cast<UIElement>().ToList(); var birth=Assert.IsType<TextBox>(children[children.FindIndex(x=>x is TextBlock t && t.Text=="出生时间原文")+1]); var death=Assert.IsType<TextBox>(children[children.FindIndex(x=>x is TextBlock t && t.Text=="去世时间原文")+1]);
                birth.Focus(); birth.Text="待保留"; death.Focus();
                var status=dock.Children.OfType<TextBlock>().Single(); for(var i=0;i<500 && !status.Text.Contains("未保存");i++) await Task.Delay(10);
                Assert.Contains("未保存",status.Text); Assert.Equal("待保留",birth.Text); Assert.Empty(await app.ReadAsync(g,l,person,place));
                window.Close(); Assert.True(window.IsVisible);
                await using(var c=db.OpenContext()) await c.Database.ExecuteSqlRawAsync("DROP TRIGGER FailArchiveUI");
                dock.Children.OfType<Button>().Single(x=>Equals(x.Content,"重试保存")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                for(var i=0;i<500 && !(await app.ReadAsync(g,l,person,place)).Any(x=>x.Key=="birth_time");i++) await Task.Delay(10);
                Assert.Equal("待保留",Assert.Single(await app.ReadAsync(g,l,person,place),x=>x.Key=="birth_time").Value);
            }
            finally { window.Close(); }
        });
    }
    private static async Task RunSta(Func<Task> action)
    {
        var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread=new Thread(()=>{var dispatcher=Dispatcher.CurrentDispatcher; dispatcher.BeginInvoke(async()=>{try{await action();done.SetResult();}catch(Exception e){done.SetException(e);}finally{dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);}});Dispatcher.Run();});
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); await done.Task.WaitAsync(TimeSpan.FromSeconds(60)); Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
    }
}
