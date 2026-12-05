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

namespace IotZoo.Dialogs;

using Domain.Pocos;
using IotZoo.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using MudBlazor;

public class EspOtaUpdateDialogBase : ComponentBase
{
    [CascadingParameter]
    private IMudDialogInstance MudDialog { get; set; } = null!;

    [Parameter]
    public KnownMicrocontroller Microcontroller { get; set; } = null!;

    [Inject]
    private EspOtaUploader OtaUploader { get; set; } = null!;

    [Inject]
    private ISnackbar Snackbar { get; set; } = null!;

    [Inject]
    private ILogger<EspOtaUpdateDialogBase> Logger { get; set; } = null!;

    [Inject]
    private IWebHostEnvironment Environment { get; set; } = null!;

    private byte[]? firmware;
    protected string? SelectedFirmwareName { get; private set; }
    protected string? FirmwareSource { get; private set; }
    protected string? FirmwareError { get; private set; }
    protected int FirmwareSize => firmware?.Length ?? 0;
    protected bool IsChecking { get; private set; } = true;
    protected bool IsUploading { get; private set; }
    protected bool CanUpload => !IsChecking && !IsUploading && firmware != null;

    protected override async Task OnInitializedAsync()
    {
        try
        {
            if (!Microcontroller.BoardType.Equals("esp32", StringComparison.OrdinalIgnoreCase))
                return;

            var webRoot = Environment.WebRootPath ?? Path.Combine(Environment.ContentRootPath, "wwwroot");
            var bundledPath = Path.Combine(webRoot, "firmware", "esp32dev", "firmware.bin");
            var buildPath = Path.GetFullPath(Path.Combine(Environment.ContentRootPath, "..", "..", "..", "Esp32Client", "Microcontroller", ".pio", "build", "esp32dev", "firmware.bin"));
            string? path = File.Exists(bundledPath) ? bundledPath : Environment.IsDevelopment() && File.Exists(buildPath) ? buildPath : null;
            if (path == null)
                return;

            SelectedFirmwareName = Path.GetFileName(path);
            FirmwareSource = path == bundledPath ? "IoTZoo firmware bundle on the server" : "PlatformIO build on the server";
            await using var stream = File.OpenRead(path);
            await LoadFirmwareAsync(stream);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Logger.LogWarning(exception, "Unable to load the suggested OTA firmware.");
            FirmwareError = exception.Message;
        }
        finally
        {
            IsChecking = false;
        }
    }

    protected async Task FirmwareSelected(InputFileChangeEventArgs args)
    {
        IsChecking = true;
        firmware = null;
        SelectedFirmwareName = args.File.Name;
        FirmwareSource = "Selected on this device";
        FirmwareError = null;
        try
        {
            if (!Path.GetExtension(args.File.Name).Equals(".bin", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Select a firmware file with a .bin extension.");
            await using var stream = args.File.OpenReadStream(EspOtaUploader.MaximumFirmwareSizeBytes);
            await LoadFirmwareAsync(stream);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or InvalidOperationException)
        {
            Logger.LogWarning(exception, "Unable to read or validate the selected OTA firmware.");
            FirmwareError = exception.Message;
        }
        finally
        {
            IsChecking = false;
        }
    }

    private async Task LoadFirmwareAsync(Stream stream)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk)) > 0)
        {
            if (buffer.Length + read > EspOtaUploader.MaximumFirmwareSizeBytes)
                throw new InvalidDataException($"The firmware file must be no larger than {EspOtaUploader.MaximumFirmwareSizeBytes / 1024 / 1024} MB.");
            await buffer.WriteAsync(chunk.AsMemory(0, read));
        }
        var image = buffer.ToArray();
        EspFirmwareImage.Validate(image, Microcontroller.BoardType);
        firmware = image;
    }

    protected async Task UploadFirmware()
    {
        if (!CanUpload || string.IsNullOrWhiteSpace(Microcontroller.IpAddress))
        {
            Snackbar.Add("The microcontroller IP address or a validated firmware file is missing.", Severity.Error);
            return;
        }

        IsUploading = true;
        try
        {
            await OtaUploader.UploadAsync(Microcontroller.IpAddress, firmware!);
            Snackbar.Add($"OTA update completed for microcontroller {Microcontroller.MacAddress}.", Severity.Success);
            MudDialog.Close(DialogResult.Ok(true));
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "OTA update failed for microcontroller {MacAddress}.", Microcontroller.MacAddress);
            Snackbar.Add(exception.Message, Severity.Error);
        }
        finally
        {
            IsUploading = false;
        }
    }

    protected void Cancel() => MudDialog.Cancel();
}
