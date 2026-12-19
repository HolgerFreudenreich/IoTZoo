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

using Domain.Interfaces;
using Domain.Pocos;
using Infrastructure;
using IotZoo.Dialogs;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Moq;
using MudBlazor;
using MudBlazor.Services;

namespace UnitTests;

public class PixelMatrixEditorTests
{
    [Theory]
    [InlineData("0")]
    [InlineData("90")]
    [InlineData("180")]
    [InlineData("270")]
    public async Task LegacyMatrixSavesSelectedRotation(string rotation)
    {
        var matrix = ConnectedDevices.FromNeoPixelMatrix();
        matrix.PropertyValues!.RemoveAll(p => p.Name == "rotateClockwise");
        var dialog = new Mock<IMudDialogInstance>();
        var editor = new TestPinEditor(matrix, dialog.Object);
        await editor.InitializeAsync();
        Assert.DoesNotContain(matrix.PropertyValues, p => p.Name == "rotateClockwise");
        Assert.Equal("0", editor.Rotation);
        editor.Rotation = rotation;
        await editor.SaveAsync();
        Assert.Equal(rotation, Assert.Single(matrix.PropertyValues, p => p.Name == "rotateClockwise").Value);
        dialog.Verify(d => d.Close(It.IsAny<DialogResult>()), Times.Once);
    }

    [Fact]
    public async Task RejectsInvalidRotationWithoutClosingOrOverwriting()
    {
        var matrix = ConnectedDevices.FromNeoPixelMatrix();
        var dialog = new Mock<IMudDialogInstance>();
        var editor = new TestPinEditor(matrix, dialog.Object);
        await editor.InitializeAsync();
        editor.Rotation = "45";
        await editor.SaveAsync();
        Assert.Equal("0", Assert.Single(matrix.PropertyValues!, p => p.Name == "rotateClockwise").Value);
        dialog.Verify(d => d.Close(It.IsAny<DialogResult>()), Times.Never);
    }

    [Fact]
    public async Task EditorShowsRotationSelectForExistingMatrixButNotOtherDevices()
    {
        var matrix = ConnectedDevices.FromNeoPixelMatrix();
        matrix.PropertyValues!.RemoveAll(p => p.Name == "rotateClockwise");
        string matrixHtml = await RenderEditorAsync(matrix);
        Assert.Contains("rotateClockwise", matrixHtml);
        Assert.Contains("mud-select", matrixHtml);
        Assert.DoesNotContain(matrix.PropertyValues, p => p.Name == "rotateClockwise");
        string neoHtml = await RenderEditorAsync(ConnectedDevices.FromNeoPixel());
        Assert.DoesNotContain("rotateClockwise", neoHtml);
    }

    private static async Task<string> RenderEditorAsync(ConnectedDevice device)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMudServices();
        services.AddSingleton(Mock.Of<IJSRuntime>());
        services.AddSingleton(Mock.Of<IHashingService>());
        services.AddSingleton(Mock.Of<IDataTransferService>());
        services.AddSingleton<NavigationManager, TestNavigationManager>();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<MudDialogProvider>();
            await provider.GetRequiredService<IDialogService>().ShowAsync<PinEditor>("Edit", new DialogParameters { [nameof(PinEditorBase.ConnectedDevice)] = device });
            return output.ToHtmlString();
        });
    }

    private sealed class TestPinEditor : PinEditorBase
    {
        public TestPinEditor(ConnectedDevice device, IMudDialogInstance dialog)
        {
            ConnectedDevice = device;
            MudDialog = dialog;
            Snackbar = Mock.Of<ISnackbar>();
            Logger = NullLogger<EditorBase>.Instance;
            HashingService = Mock.Of<IHashingService>();
        }

        public string Rotation { get => RotationValue; set => RotationValue = value; }
        public Task InitializeAsync() => OnInitializedAsync();
        public Task SaveAsync() => Save();
    }

    private sealed class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager() => Initialize("http://localhost/", "http://localhost/");
    }
}
