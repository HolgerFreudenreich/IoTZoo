// --------------------------------------------------------------------------------------------------------------------
//      ____    ______   _____
//     /  _/___/_  __/  /__  / ____  ____
//     / // __ \/ /       / / / __ \/ __ /
//   _/ // /_/ / /       / /_/ /_/ / /_/ /
//  /___/\____/_/       /____|____/\____/   P L A Y G R O U N D
// --------------------------------------------------------------------------------------------------------------------
// Connect «Things» with microcontrollers in a simple way.
// --------------------------------------------------------------------------------------------------------------------
// (c) 2025 - 2027 Holger Freudenreich under the MIT license
// --------------------------------------------------------------------------------------------------------------------

using System.Reflection;
using Domain.Interfaces.Crud;
using Domain.Pocos;
using IotZoo.Components;
using IotZoo.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using Moq;
using MudBlazor;
using MudBlazor.Services;

namespace UnitTests;

public class AiProviderSettingsEditorTests
{
    [Fact]
    public async Task KeyIsNotRenderedAndCanBeRetainedWhenEditing()
    {
        Setting? stored = null;
        var database = new Mock<ISettingsCrudService>();
        database.Setup(x => x.GetSetting(AiProviderSettingsService.Category, AiProviderSettingsService.Key)).ReturnsAsync(() => stored);
        database.Setup(x => x.Insert(It.IsAny<Setting>())).Callback<Setting>(setting => stored = setting).ReturnsAsync(1);
        database.Setup(x => x.Update(It.IsAny<Setting>())).Callback<Setting>(setting => stored = setting).ReturnsAsync(1);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AiProjectPlanner:Endpoint"] = "https://example.test/v1/chat/completions",
            ["AiProjectPlanner:Model"] = "old-model",
            ["AiProjectPlanner:ApiKey"] = "private-test-key"
        }).Build();
        var settings = new AiProviderSettingsService(configuration, database.Object, Options.Create(new AppSettings { MqttPasswordEncryptionKey = Convert.ToBase64String(new byte[32]) }));
        var services = new ServiceCollection().AddLogging().AddMudServices();
        services.AddSingleton(settings);
        services.AddSingleton(Mock.Of<ISnackbar>());
        services.AddSingleton(Mock.Of<IJSRuntime>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            AiProviderSettingsEditor? page = null;
            var root = await renderer.RenderComponentAsync<Host>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(Host.Capture)] = (Action<AiProviderSettingsEditor>)(component => page = component)
            }));
            Assert.NotNull(page);
            Assert.DoesNotContain("private-test-key", root.ToHtmlString());
            Assert.Contains("AI request timeout", root.ToHtmlString());
            Assert.Equal(240, typeof(AiProviderSettingsEditor).GetField("timeoutSeconds", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(page));
            typeof(AiProviderSettingsEditor).GetField("timeoutSeconds", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(page, 600);
            typeof(AiProviderSettingsEditor).GetField("model", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(page, "new-model");
            await (Task)typeof(AiProviderSettingsEditor).GetMethod("SaveAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(page, null)!;
            var result = await settings.LoadAsync();
            Assert.Equal("new-model", result.Model);
            Assert.Equal(600, result.TimeoutSeconds);
            Assert.Equal("private-test-key", result.ApiKey);
            Assert.DoesNotContain("private-test-key", stored!.SettingValue);
            Assert.DoesNotContain("private-test-key", root.ToHtmlString());
        });
    }

    public sealed class Host : ComponentBase
    {
        [Parameter] public Action<AiProviderSettingsEditor>? Capture { get; set; }
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<AiProviderSettingsEditor>(0);
            builder.AddComponentReferenceCapture(1, value => Capture?.Invoke((AiProviderSettingsEditor)value));
            builder.CloseComponent();
        }
    }
}
