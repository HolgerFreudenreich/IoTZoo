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

using System.Diagnostics;
using Domain.Pocos;
using IotZoo.Dialogs;
using IotZoo.Pages;
using Moq;
using MudBlazor;

namespace UnitTests;

public class KnownMicrocontrollersOtaRefreshTests
{
    [Fact]
    public async Task SuccessfulOtaRefreshesDataAfterFiveSeconds()
    {
        using var page = CreatePage(DialogResult.Ok(true));
        var stopwatch = Stopwatch.StartNew();
        var update = page.OpenOtaUpdateDialogAsync(OnlineMicrocontroller());

        Assert.False(update.IsCompleted);
        Assert.Equal(0, page.LoadCount);
        await update.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);

        Assert.True(stopwatch.Elapsed >= TimeSpan.FromSeconds(5));
        Assert.Equal(1, page.LoadCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnsuccessfulOrCanceledDialogDoesNotRefresh(bool canceled)
    {
        using var page = CreatePage(canceled ? DialogResult.Cancel() : DialogResult.Ok(false));

        await page.OpenOtaUpdateDialogAsync(OnlineMicrocontroller());

        Assert.Equal(0, page.LoadCount);
    }

    [Fact]
    public async Task DisposingPageCancelsPendingRefresh()
    {
        var page = CreatePage(DialogResult.Ok(true));
        var update = page.OpenOtaUpdateDialogAsync(OnlineMicrocontroller());
        Assert.False(update.IsCompleted);

        page.Dispose();
        await update.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

        Assert.Equal(0, page.LoadCount);
    }

    [Fact]
    public async Task SuccessfulDialogAfterPageDisposalDoesNotRefresh()
    {
        var result = new TaskCompletionSource<DialogResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var page = CreatePage(result.Task);
        var update = page.OpenOtaUpdateDialogAsync(OnlineMicrocontroller());

        page.Dispose();
        result.SetResult(DialogResult.Ok(true));
        await update.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

        Assert.Equal(0, page.LoadCount);
    }

    private static KnownMicrocontroller OnlineMicrocontroller() => new()
    {
        Online = true,
        IpAddress = "127.0.0.1",
        FirmwareVersion = "1.0"
    };

    private static TestPage CreatePage(DialogResult result) => CreatePage(Task.FromResult<DialogResult?>(result));

    private static TestPage CreatePage(Task<DialogResult?> result)
    {
        var reference = new Mock<IDialogReference>();
        reference.SetupGet(x => x.Result).Returns(result);
        var dialogs = new Mock<IDialogService>();
        dialogs.Setup(x => x.ShowAsync<EspOtaUpdateDialog>("OTA Firmware Update", It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(reference.Object);
        return new TestPage(dialogs.Object);
    }

    private sealed class TestPage : KnownMicrocontrollersPageBase
    {
        public TestPage(IDialogService dialogs) => DialogService = dialogs;

        public int LoadCount { get; private set; }

        protected override Task LoadData()
        {
            LoadCount++;
            return Task.CompletedTask;
        }
    }
}
