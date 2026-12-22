// --------------------------------------------------------------------------------------------------------------------
//      ____    ______   _____
//     /  _/___/_  __/  /__  / ____  ____
//     / // __ \/ /       / / / __ \/ __ \
//   _/ // /_/ / /       / /_/ /_/ / /_/ /
//  /___/\____/_/       /____|____/\____/   P L A Y G R O U N D
// --------------------------------------------------------------------------------------------------------------------
// Connect «Things» with microcontrollers in a simple way.
// --------------------------------------------------------------------------------------------------------------------
// (c) 2025 - 2026 Holger Freudenreich under the MIT license
// --------------------------------------------------------------------------------------------------------------------

using System.Collections;
using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Pocos;
using Domain.Services;
using Infrastructure;
using IotZoo.Dialogs;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Moq;
using MudBlazor;
using MudBlazor.Services;

namespace UnitTests;

public class KnownTopicEditorInteractionTests
{
    [Fact]
    public async Task AddedDashboardEntryCanBeConfiguredIndependentlyAndSaved()
    {
        var first = new DashboardItem { DashboardItemId = 11, DashboardId = 1, KnownTopicId = 7, DisplayType = TopicDisplayType.ReedContact, FontSize = 31 };
        first.GaugeSettings = new GaugeSettings { Height = 350 };
        var dashboards = new Mock<IDashboardCrudService>();
        dashboards.Setup(service => service.GetDashboards()).ReturnsAsync([new Dashboard { DashboardId = 1, DashboardName = "Fitness" }]);
        var items = new Mock<IDashboardItemsCrudService>();
        items.Setup(service => service.GetDashboardItemsByKnownTopicId(7)).ReturnsAsync([first]);
        IReadOnlyCollection<DashboardItem>? saved = null;
        items.Setup(service => service.SaveDashboardsForKnownTopic(7, It.IsAny<IReadOnlyCollection<DashboardItem>>()))
            .Callback<int, IReadOnlyCollection<DashboardItem>>((_, entries) => saved = entries.ToList())
            .Returns(Task.CompletedTask);
        var topics = new Mock<IKnownTopicsCrudService>();
        topics.Setup(service => service.Save(It.IsAny<KnownTopic>(), It.IsAny<bool>())).ReturnsAsync(SaveResult.Updated);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMudServices();
        services.AddSingleton(Mock.Of<IJSRuntime>());
        services.AddSingleton(Mock.Of<IHashingService>());
        services.AddSingleton(Mock.Of<IDataTransferService>());
        services.AddSingleton(topics.Object);
        services.AddSingleton(dashboards.Object);
        services.AddSingleton(items.Object);
        services.AddSingleton<NavigationManager, TestNavigationManager>();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new InteractiveRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            int root = await renderer.RenderAsync<MudDialogProvider>();
            var parameters = new DialogParameters { [nameof(KnownTopicEditorBase.KnownTopic)] = new KnownTopic { KnownTopicId = 7, NamespaceName = "iotzoo", ProjectName = "picea", Topic = "sensor" } };
            await provider.GetRequiredService<IDialogService>().ShowAsync<KnownTopicEditor>("Edit Known Topic", parameters);

            var autocomplete = renderer.Components(root).Single(component => component.GetType().IsGenericType && component.GetType().GetGenericTypeDefinition() == typeof(MudAutocomplete<>));
            var search = (Delegate)autocomplete.GetType().GetProperty("SearchFunc")!.GetValue(autocomplete)!;
            var searchTask = (Task)search.DynamicInvoke("Fitness", CancellationToken.None)!;
            await searchTask;
            var result = (IEnumerable)searchTask.GetType().GetProperty("Result")!.GetValue(searchTask)!;
            var option = result.Cast<object>().Single();
            await (Task)autocomplete.GetType().GetMethod("SelectOptionAsync")!.Invoke(autocomplete, [option])!;

            var displayTypes = renderer.Components(root).OfType<MudSelect<TopicDisplayType>>().Where(select => select.Label == "Display type").ToList();
            Assert.Equal(2, displayTypes.Count);
            await displayTypes[1].ValueChanged.InvokeAsync(TopicDisplayType.Gauge);
            var heights = renderer.Components(root).OfType<MudNumericField<int>>().Where(field => field.Label == "Height (px)").ToList();
            Assert.Equal(2, heights.Count);
            await heights[1].ValueChanged.InvokeAsync(275);
            var fontSizes = renderer.Components(root).OfType<MudNumericField<int>>().Where(field => field.Label == "Font size (px)").ToList();
            Assert.Equal(2, fontSizes.Count);
            await fontSizes[1].ValueChanged.InvokeAsync(24);
            var label = renderer.Components(root).OfType<MudTextField<string>>().Single(field => field.Label == "Label");
            await label.ValueChanged.InvokeAsync("Second display");

            var editor = renderer.Components(root).OfType<KnownTopicEditor>().Single();
            var save = typeof(KnownTopicEditorBase).GetMethod("Save", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            await (Task)save.Invoke(editor, null)!;
            Assert.NotNull(saved);
            Assert.Equal(2, saved.Count);
            var original = Assert.Single(saved, item => item.DashboardItemId == 11);
            var added = Assert.Single(saved, item => item.DashboardItemId == 0);
            Assert.Equal(TopicDisplayType.ReedContact, original.DisplayType);
            Assert.Equal(31, original.FontSize);
            Assert.Equal(350, original.GaugeSettings.Height);
            Assert.Equal(1, added.DashboardId);
            Assert.Equal(TopicDisplayType.Gauge, added.DisplayType);
            Assert.Equal(24, added.FontSize);
            Assert.Equal(275, added.GaugeSettings.Height);
            Assert.Equal("Second display", added.GaugeSettings.Label);
        });
    }

#pragma warning disable BL0006
    private sealed class InteractiveRenderer(IServiceProvider services, ILoggerFactory loggerFactory) : Renderer(services, loggerFactory)
    {
        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();
        public async Task<int> RenderAsync<T>() where T : IComponent
        {
            int id = AssignRootComponentId(InstantiateComponent(typeof(T)));
            await RenderRootComponentAsync(id);
            return id;
        }

        public IEnumerable<IComponent> Components(int root)
        {
            var frames = GetCurrentRenderTreeFrames(root);
            for (int i = 0; i < frames.Count; i++)
            {
                var frame = frames.Array[i];
                if (frame.FrameType != RenderTreeFrameType.Component)
                    continue;
                yield return frame.Component;
                foreach (var child in Components(frame.ComponentId))
                    yield return child;
            }
        }

        protected override Task UpdateDisplayAsync(in RenderBatch renderBatch) => Task.FromCanceled(new CancellationToken(true));
        protected override void HandleException(Exception exception) => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception).Throw();
    }
#pragma warning restore BL0006

    private sealed class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager() => Initialize("http://localhost/", "http://localhost/");
    }
}
