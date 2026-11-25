using Microsoft.EntityFrameworkCore;
using PuJiang.Domain;
using PuJiang.V1.Application;
using PuJiang.V1.Persistence;
using Xunit;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ZupuPaiBan.Views;

namespace PuJiang.Tests;

public sealed class V1SearchFixtureTests
{
    [Fact, Trait("Category", "UI")]
    public async Task Existing_placed_person_can_be_read_as_spouse_in_isolated_fixture()
    {
        using var db = IsolatedTestDatabase.CreateNew();
        var g = Guid.NewGuid(); var l = Guid.NewGuid(); var owner = Guid.NewGuid(); var ownerPlace = Guid.NewGuid();
        var spouse = Guid.NewGuid(); var spousePlace = Guid.NewGuid(); var union = Guid.NewGuid();
        await using (var c = db.OpenContext())
        {
            await c.Database.EnsureCreatedAsync();
            c.Genealogies.Add(new(g, "虚构", "冯")); c.Lineages.Add(new(l, g, "虚构"));
            var a = new Person(owner, l, "冯甲", PersonSex.Male); a.SetGeneration(1);
            var b = new Person(spouse, l, "冯乙", PersonSex.Female); b.SetGeneration(1);
            c.People.AddRange(a, b); c.Placements.AddRange(new Placement(ownerPlace, l, owner), new Placement(spousePlace, l, spouse));
            c.SpouseUnions.Add(new SpouseUnion(union, l, owner, spouse));
            c.SpouseOrderGroups.Add(new() { LineageId = l, FatherId = owner, Revision = 1 });
            c.SpouseOrderEntries.Add(new() { LineageId = l, FatherId = owner, UnionId = union, Position = 1 });
            await c.SaveChangesAsync();
        }
        var testStore = new FailingSearchStore(new IsolatedSearchLocationStore(db));
        var search = new SearchLocationApplication(testStore);
        var matches = await search.SearchAsync(g, l, "  冯乙  ");
        Assert.Equal(2, matches.Count);
        Assert.Contains(matches, x => x.PersonId == spouse && x.PlacementId == spousePlace && x.SpouseId is null);
        Assert.Contains(matches, x => x.PersonId == owner && x.PlacementId == ownerPlace && x.SpouseId == spouse && x.UnionId == union);
        Assert.Empty(await search.SearchAsync(g, l, "  "));
        var roots = await new FirstRootApplication(new IsolatedFirstRootStore(db)).ReadAsync(g, l);
        var partners = await new SpouseApplication(new IsolatedSpouseStore(db)).ReadAsync(g, l, owner, ownerPlace);
        Assert.Contains(roots.Nodes, x => x.PersonId == spouse && x.PlacementId == spousePlace);
        Assert.Contains(partners, x => x.PersonId == spouse && x.UnionId == union);
        await RunSta(async () =>
        {
            var window = new V1FirstRootWindow(new FirstRootApplication(new IsolatedFirstRootStore(db)), g, l, "冯", children: new ChildApplication(new IsolatedChildStore(db)), spouses: new SpouseApplication(new IsolatedSpouseStore(db)), profiles: new PersonProfileApplication(new IsolatedPersonProfileStore(db)), search: search);
            window.Show();
            try
            {
                await window.ReadyForTest;
                testStore.DelayNext = true;
                var oldQuery = window.SearchForTest("冯乙");
                await testStore.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await window.SearchForTest("冯甲");
                testStore.Release.TrySetResult(); await oldQuery;
                Assert.All(window.SearchResultsForTest, x => Assert.Contains("冯甲", x.Label));
                Assert.NotEmpty(window.SearchResultsForTest);
                Assert.Contains(window.CanvasForTest.Children.OfType<Border>(), x => x.Tag is RootNode n && n.PersonId == spouse && n.PlacementId == spousePlace);
                await window.SelectForTest(owner, ownerPlace);
                await window.SearchForTest("冯乙");
                var list = window.SearchListForTest;
                var keyboardTarget = Assert.Single(window.SearchResultsForTest, x => x.PersonId == spouse && x.SpouseId is null);
                list.SelectedItem = keyboardTarget;
                Assert.Equal((owner, ownerPlace), (window.FocusForTest.Person, window.FocusForTest.Placement));
                var presentation = PresentationSource.FromVisual(list) ?? throw new InvalidOperationException("搜索列表未显示。");
                list.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, presentation, Environment.TickCount, Key.Down) { RoutedEvent = UIElement.PreviewKeyDownEvent });
                Assert.Equal((owner, ownerPlace), (window.FocusForTest.Person, window.FocusForTest.Placement));
                list.SelectedItem = keyboardTarget;
                list.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, presentation, Environment.TickCount, Key.Enter) { RoutedEvent = UIElement.PreviewKeyDownEvent });
                for (var i = 0; i < 500 && (window.FocusForTest.Placement != spousePlace || !window.StatusForTest.Contains("已定位")); i++) await Task.Delay(10);
                Assert.Equal((spouse, spousePlace), (window.FocusForTest.Person, window.FocusForTest.Placement));
                Assert.Contains("已定位", window.StatusForTest);
                await window.SearchForTest("冯乙");
                var mouseTarget = Assert.Single(window.SearchResultsForTest, x => x.SpouseId == spouse);
                list.ScrollIntoView(mouseTarget); list.UpdateLayout();
                var mouseItem = Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromItem(mouseTarget));
                var otherTarget = Assert.Single(window.SearchResultsForTest, x => x.SpouseId is null);
                list.ScrollIntoView(otherTarget); list.UpdateLayout();
                var otherItem = Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromItem(otherTarget));
                otherItem.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent });
                mouseItem.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseUpEvent });
                Assert.Equal((spouse, spousePlace), (window.FocusForTest.Person, window.FocusForTest.Placement));
                mouseItem.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent });
                mouseItem.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseUpEvent });
                for (var i = 0; i < 500 && (window.FocusForTest.Placement != ownerPlace || !window.StatusForTest.Contains("已定位")); i++) await Task.Delay(10);
                Assert.Equal((owner, ownerPlace), (window.FocusForTest.Person, window.FocusForTest.Placement));
                await window.SearchForTest("冯乙");
                var spouseResult = Assert.Single(window.SearchResultsForTest, x => x.SpouseId == spouse);
                await window.LocateSearchForTest(spouseResult);
                Assert.Equal((owner, ownerPlace), (window.FocusForTest.Person, window.FocusForTest.Placement));
                Assert.Contains("已定位", window.StatusForTest);
                await window.SearchForTest("冯乙");
                var ownResult = Assert.Single(window.SearchResultsForTest, x => x.PersonId == spouse && x.SpouseId is null);
                await window.LocateSearchForTest(ownResult);
                Assert.Equal((spouse, spousePlace), (window.FocusForTest.Person, window.FocusForTest.Placement));
                await window.SelectForTest(owner, ownerPlace);
                await window.SearchForTest("冯乙");
                var failureTarget = Assert.Single(window.SearchResultsForTest, x => x.PersonId == spouse && x.SpouseId is null);
                testStore.FailAfter = 1;
                await window.LocateSearchForTest(failureTarget);
                Assert.Equal((owner, ownerPlace), (window.FocusForTest.Person, window.FocusForTest.Placement));
                Assert.Contains("定位失败", window.StatusForTest);
                await window.SearchForTest("冯乙");
                var draftTarget = Assert.Single(window.SearchResultsForTest, x => x.PersonId == spouse && x.SpouseId is null);
                window.BeginChildForTest();
                list.ScrollIntoView(draftTarget); list.UpdateLayout();
                var draftItem = Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromItem(draftTarget));
                void ClickDraftResult()
                {
                    draftItem.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent });
                    draftItem.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseUpEvent });
                }
                ClickDraftResult();
                for (var i = 0; i < 500 && !window.StatusForTest.Contains("未保存"); i++) await Task.Delay(10);
                Assert.NotNull(window.InputForTest);
                Assert.Equal((owner, ownerPlace), (window.FocusForTest.Person, window.FocusForTest.Placement));
                window.SetInputForTest("测试子");
                ClickDraftResult();
                for (var i = 0; i < 500 && (window.FocusForTest.Placement != spousePlace || !window.StatusForTest.Contains("已定位")); i++) await Task.Delay(10);
                Assert.Null(window.InputForTest);
                Assert.Equal((spouse, spousePlace), (window.FocusForTest.Person, window.FocusForTest.Placement));
                Assert.Contains("已定位", window.StatusForTest);
                await window.SelectForTest(owner, ownerPlace);
                await window.SearchForTest("冯乙");
                var stale = Assert.Single(window.SearchResultsForTest, x => x.SpouseId == spouse);
                await using (var c = db.OpenContext())
                {
                    var person = await c.People.SingleAsync(x => x.Id == spouse);
                    person.UpdateProfile("冯更名", PersonSex.Female); await c.SaveChangesAsync();
                }
                await window.LocateSearchForTest(stale);
                Assert.Equal((owner, ownerPlace), (window.FocusForTest.Person, window.FocusForTest.Placement));
                Assert.Contains("重新搜索", window.StatusForTest);
                Assert.Contains(window.CanvasForTest.Children.OfType<Border>(), x => x.Tag is SpouseNode n && n.PersonId == spouse && n.UnionId == union);
                await window.SelectForTest(spouse, spousePlace);
                await window.SearchForTest("冯甲");
                var ownerResult = Assert.Single(window.SearchResultsForTest, x => x.PersonId == owner && x.SpouseId is null);
                await using (var c = db.OpenContext())
                {
                    c.Placements.Remove(await c.Placements.SingleAsync(x => x.Id == spousePlace));
                    await c.SaveChangesAsync();
                }
                await window.LocateSearchForTest(ownerResult);
                Assert.Null(window.FocusForTest.Person);
                Assert.Contains("重新搜索", window.StatusForTest);
            }
            finally { window.Close(); }
        });
    }
    private sealed class FailingSearchStore(ISearchLocationStore inner) : ISearchLocationStore
    {
        public int FailAfter { get; set; } = -1;
        public bool DelayNext { get; set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<IReadOnlyList<SearchLocation>> SearchAsync(Guid genealogyId, Guid lineageId, string query, CancellationToken cancellationToken)
        {
            if (DelayNext) { DelayNext = false; Started.TrySetResult(); await Release.Task; }
            if (FailAfter == 0) { FailAfter = -1; throw new InvalidOperationException("模拟最终校验失败"); }
            if (FailAfter > 0) FailAfter--;
            return await inner.SearchAsync(genealogyId, lineageId, query, cancellationToken);
        }
    }
    private static async Task RunSta(Func<Task> action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.BeginInvoke(async () =>
            {
                try { await action(); done.SetResult(); }
                catch (Exception error) { done.SetException(error); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
    }
}