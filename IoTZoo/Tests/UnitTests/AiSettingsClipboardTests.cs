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

using System.Text.Json;
using Domain.Interfaces.Crud;
using Domain.Pocos;
using IotZoo.Pages;
using IotZoo.Services;
using Microsoft.JSInterop;
using Moq;
using MudBlazor;

namespace UnitTests;

public class AiSettingsClipboardTests
{
    [Fact]
    public async Task ExportExcludesAiSettings()
    {
        var settings = new Mock<ISettingsCrudService>();
        settings.Setup(x => x.GetAllSettings()).ReturnsAsync(new List<Setting>
        {
            AiSetting(), new() { Category = "General", SettingKey = "other", SettingValue = "value" }
        });
        var js = new Clipboard();
        await new TestPage(settings.Object, js).ExportAsync();
        var exported = JsonSerializer.Deserialize<List<Setting>>(js.Text!)!;
        Assert.Single(exported);
        Assert.Equal("other", exported[0].SettingKey);
        Assert.DoesNotContain("sensitive", js.Text);
    }

    [Fact]
    public async Task ImportDoesNotOverwriteAiSettings()
    {
        var settings = new Mock<ISettingsCrudService>();
        settings.Setup(x => x.Update(It.IsAny<Setting>())).ReturnsAsync(1);
        var js = new Clipboard { Text = JsonSerializer.Serialize(new[] { AiSetting(), new Setting { Category = "General", SettingKey = "other", SettingValue = "value" } }) };
        await new TestPage(settings.Object, js).ImportAsync();
        settings.Verify(x => x.Update(It.Is<Setting>(s => s.SettingKey == AiProviderSettingsService.Key)), Times.Never);
        settings.Verify(x => x.Insert(It.Is<Setting>(s => s.SettingKey == AiProviderSettingsService.Key)), Times.Never);
        settings.Verify(x => x.Update(It.Is<Setting>(s => s.SettingKey == "other")), Times.Once);
    }

    private static Setting AiSetting() => new() { Category = AiProviderSettingsService.Category, SettingKey = AiProviderSettingsService.Key, SettingValue = "sensitive" };

    private sealed class TestPage : SettingsPageBase
    {
        public TestPage(ISettingsCrudService settings, IJSRuntime js)
        {
            SettingsService = settings;
            JSRuntime = js;
            Snackbar = Mock.Of<ISnackbar>();
        }
        public Task ExportAsync() => ExportSettingsToClipboard();
        public Task ImportAsync() => ImportSettingsFromClipboard();
    }

    private sealed class Clipboard : IJSRuntime
    {
        public string? Text { get; set; }
#pragma warning disable BL0016 // This is an in-memory test double, not a JS interop call.
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => Handle<TValue>(identifier, args);
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => Handle<TValue>(identifier, args);
#pragma warning restore BL0016
        private ValueTask<TValue> Handle<TValue>(string identifier, object?[]? args)
        {
            if (identifier == "copyToClipboard") Text = (string)args![0]!;
            return ValueTask.FromResult(identifier == "readClipboardText" ? (TValue)(object)Text! : default!);
        }
    }
}
