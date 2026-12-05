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

using System.Reflection;
using Domain.Pocos;
using IotZoo.Dialogs;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace UnitTests;

public class EspOtaUpdateDialogTests
{
    [Fact]
    public async Task FirmwareSelected_InvalidImageShowsFilenameAndErrorAndDisablesUpload()
    {
        var dialog = new TestDialog();
        SetDependency(dialog, "Logger", NullLogger<EspOtaUpdateDialogBase>.Instance);
        var file = new TestBrowserFile("firmware.bin", [1, 2, 3]);

        await dialog.SelectAsync(file);

        Assert.Equal("firmware.bin", dialog.FileName);
        Assert.Contains("not a valid ESP firmware image", dialog.Error);
        Assert.False(dialog.UploadEnabled);
    }

    [Fact]
    public async Task FirmwareSelected_ValidImageShowsFilenameAndEnablesUpload()
    {
        var dialog = new TestDialog();
        SetDependency(dialog, "Logger", NullLogger<EspOtaUpdateDialogBase>.Instance);

        await dialog.SelectAsync(new TestBrowserFile("custom.bin", EspFirmwareImageTests.CreateEsp32Image(true)));

        Assert.Equal("custom.bin", dialog.FileName);
        Assert.Null(dialog.Error);
        Assert.True(dialog.UploadEnabled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Initialize_ServerFirmwareIsSelectedOnlyWhenValid(bool valid)
    {
        var root = Path.Combine(Path.GetTempPath(), "iotzoo-ota-test-" + Guid.NewGuid().ToString("N"));
        var directory = Path.Combine(root, "firmware", "esp32dev");
        Directory.CreateDirectory(directory);
        try
        {
            var image = valid ? EspFirmwareImageTests.CreateEsp32Image(true) : new byte[] { 1, 2, 3 };
            await File.WriteAllBytesAsync(Path.Combine(directory, "firmware.bin"), image, TestContext.Current.CancellationToken);
            var environment = new Mock<IWebHostEnvironment>();
            environment.SetupGet(e => e.WebRootPath).Returns(root);
            environment.SetupGet(e => e.ContentRootPath).Returns(root);
            environment.SetupGet(e => e.EnvironmentName).Returns("Production");
            var dialog = new TestDialog();
            SetDependency(dialog, "Environment", environment.Object);
            SetDependency(dialog, "Logger", NullLogger<EspOtaUpdateDialogBase>.Instance);

            await dialog.InitializeAsync();

            Assert.Equal("firmware.bin", dialog.FileName);
            Assert.Equal(valid, dialog.UploadEnabled);
            if (valid) Assert.Null(dialog.Error);
            else Assert.Contains("not a valid ESP firmware image", dialog.Error);
        }
        finally
        {
            File.Delete(Path.Combine(directory, "firmware.bin"));
            Directory.Delete(directory);
            Directory.Delete(Path.Combine(root, "firmware"));
            Directory.Delete(root);
        }
    }

    private static void SetDependency(TestDialog dialog, string property, object value) =>
        typeof(EspOtaUpdateDialogBase).GetProperty(property, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(dialog, value);

    private sealed class TestDialog : EspOtaUpdateDialogBase
    {
        public TestDialog() => Microcontroller = new KnownMicrocontroller { BoardType = "esp32" };
        public string? FileName => SelectedFirmwareName;
        public string? Error => FirmwareError;
        public bool UploadEnabled => CanUpload;
        public Task SelectAsync(IBrowserFile file) => FirmwareSelected(new InputFileChangeEventArgs([file]));
        public Task InitializeAsync() => OnInitializedAsync();
    }

    private sealed class TestBrowserFile(string name, byte[] contents) : IBrowserFile
    {
        public string Name => name;
        public DateTimeOffset LastModified => DateTimeOffset.UnixEpoch;
        public long Size => contents.Length;
        public string ContentType => "application/octet-stream";
        public Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default) => new MemoryStream(contents, writable: false);
    }
}
