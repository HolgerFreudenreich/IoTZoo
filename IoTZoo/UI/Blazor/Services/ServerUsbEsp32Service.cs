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
using System.IO.Ports;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace IotZoo.Services;

public enum ServerUsbStatus
{
    Success, Disabled, UnsupportedPlatform, InvalidDevice, DeviceUnavailable, InvalidConfiguration,
    FirmwareMissing, ToolUnavailable, FlashFailed, HandshakeTimeout, ProvisioningTimeout,
    ProvisioningRejected, IoError, TimedOut, Cancelled
}

public sealed record ServerUsbResult(ServerUsbStatus Status)
{
    public bool Succeeded => Status == ServerUsbStatus.Success;

    /// <summary>For InstallAsync, true only when the flash phase reported success.</summary>
    public bool FlashSucceeded { get; init; }
}

public sealed record ServerUsbDeviceList(ServerUsbStatus Status, IReadOnlyList<string> Devices);

// Deliberately not a record: its generated ToString would expose credentials.
public sealed class Esp32ProvisioningSettings
{
    public string WifiSsid { get; set; } = "";
    public string WifiPassword { get; set; } = "";
    public string MqttBrokerIp { get; set; } = "";
    public int MqttBrokerPort { get; set; } = 1883;
    public string MqttUserName { get; set; } = "";
    public string MqttPassword { get; set; } = "";
    public string NamespaceName { get; set; } = "";
    public string ProjectName { get; set; } = "";
}

/// <summary>
/// Server-attached USB operations. Callers must authorize access and obtain informed consent;
/// credentials leave the browser and are handled by this server and the attached device.
/// </summary>
public sealed class ServerUsbEsp32Service(IConfiguration configuration, IWebHostEnvironment environment)
{
    public const string SecurityWarning = "Server USB provisioning sends Wi-Fi and MQTT credentials to the server and stores them on the ESP32. Use a trusted server and encrypted connection; restrict access to authorized users.";
    private const string DeviceDirectory = "/dev/serial/by-id";
    private static readonly Regex DeviceName = new(@"\A[A-Za-z0-9_:.+\-]+\z", RegexOptions.CultureInvariant);
    private static readonly Regex TtyPath = new(@"\A/dev/tty(?:USB|ACM)[0-9]+\z", RegexOptions.CultureInvariant);
    private static readonly SemaphoreSlim OperationLock = new(1, 1);
    private static readonly string[] FirmwareFiles = ["bootloader.bin", "partitions.bin", "boot_app0.bin", "firmware.bin"];
    private static readonly string[] Offsets = ["0x1000", "0x8000", "0xe000", "0x10000"];

    private ServerUsbStatus Availability => !configuration.GetValue<bool>("AppSettings:EnableServerUsb")
        ? ServerUsbStatus.Disabled : !OperatingSystem.IsLinux() ? ServerUsbStatus.UnsupportedPlatform : ServerUsbStatus.Success;

    /// <summary>Returns only by-id entry names, never arbitrary paths. Disabled by default.</summary>
    public ServerUsbDeviceList ListDevices()
    {
        var availability = Availability;
        if (availability != ServerUsbStatus.Success) return new(availability, []);
        try
        {
            if (!Directory.Exists(DeviceDirectory)) return new(ServerUsbStatus.Success, []);
            var devices = Directory.EnumerateFileSystemEntries(DeviceDirectory)
                .Select(Path.GetFileName)
                .Where(name => name != null && ResolveDevice(name) != null)
                .Select(name => name!)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            return new(ServerUsbStatus.Success, devices);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(ServerUsbStatus.IoError, []);
        }
    }

    /// <summary>Flashes the fixed esp32dev firmware bundle. This is destructive and does not provision.</summary>
    public Task<ServerUsbResult> FlashAsync(string deviceId, CancellationToken cancellationToken = default) =>
        RunExclusiveAsync(deviceId, TimeSpan.FromMinutes(3), FlashCoreAsync, cancellationToken);

    /// <summary>Sends configuration over serial; secrets are never passed to esptool or logged by this service.</summary>
    public Task<ServerUsbResult> ProvisionAsync(string deviceId, Esp32ProvisioningSettings settings, CancellationToken cancellationToken = default)
    {
        if (Availability != ServerUsbStatus.Success) return Task.FromResult(new ServerUsbResult(Availability));
        if (!TryBuildPayload(settings, out var payload)) return Task.FromResult(new ServerUsbResult(ServerUsbStatus.InvalidConfiguration));
        return RunExclusiveAsync(deviceId, TimeSpan.FromSeconds(60),
            (path, token) => Task.Run(() => ProvisionCore(path, payload, token), CancellationToken.None), cancellationToken);
    }

    /// <summary>
    /// Validates settings before flashing, then keeps the shared operation lock through provisioning.
    /// FlashSucceeded is true only after esptool reports success, including if provisioning later fails.
    /// A failed or cancelled flash may still have partially modified the device.
    /// </summary>
    public async Task<ServerUsbResult> InstallAsync(string deviceId, Esp32ProvisioningSettings settings, CancellationToken cancellationToken = default)
    {
        var availability = Availability;
        if (availability != ServerUsbStatus.Success) return new(availability);
        if (!TryBuildPayload(settings, out var payload)) return new(ServerUsbStatus.InvalidConfiguration);

        bool flashSucceeded = false;
        var result = await RunExclusiveAsync(deviceId, TimeSpan.FromMinutes(4), async (path, token) =>
        {
            using (var flashDeadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                flashDeadline.CancelAfter(TimeSpan.FromMinutes(3));
                var flashStatus = await FlashCoreAsync(path, flashDeadline.Token);
                if (flashStatus != ServerUsbStatus.Success) return flashStatus;
            }
            flashSucceeded = true;
            token.ThrowIfCancellationRequested();
            if (Availability != ServerUsbStatus.Success) return Availability;
            if (!string.Equals(ResolveDevice(deviceId), path, StringComparison.Ordinal)) return ServerUsbStatus.DeviceUnavailable;
            using var provisionDeadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            provisionDeadline.CancelAfter(TimeSpan.FromSeconds(60));
            return await Task.Run(() => ProvisionCore(path, payload, provisionDeadline.Token), CancellationToken.None);
        }, cancellationToken);
        return result with { FlashSucceeded = flashSucceeded };
    }

    private async Task<ServerUsbResult> RunExclusiveAsync(string deviceId, TimeSpan timeout,
        Func<string, CancellationToken, Task<ServerUsbStatus>> operation, CancellationToken cancellationToken)
    {
        var availability = Availability;
        if (availability != ServerUsbStatus.Success) return new(availability);
        if (!IsValidName(deviceId)) return new(ServerUsbStatus.InvalidDevice);
        using var deadline = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        bool acquired = false;
        try
        {
            await OperationLock.WaitAsync(linked.Token);
            acquired = true;
            if (Availability != ServerUsbStatus.Success) return new(Availability);
            var path = ResolveDevice(deviceId);
            if (path == null) return new(ServerUsbStatus.DeviceUnavailable);
            return new(await operation(path, linked.Token));
        }
        catch (OperationCanceledException)
        {
            return new(cancellationToken.IsCancellationRequested ? ServerUsbStatus.Cancelled : ServerUsbStatus.TimedOut);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception)
        {
            return new(ServerUsbStatus.IoError);
        }
        finally
        {
            if (acquired) OperationLock.Release();
        }
    }

    private static bool IsValidName(string? name) => !string.IsNullOrEmpty(name) && name != "." && name != ".." && DeviceName.IsMatch(name);

    private static string? ResolveDevice(string name)
    {
        if (!IsValidName(name)) return null;
        try
        {
            var entry = new FileInfo(Path.Combine(DeviceDirectory, name));
            var target = entry.ResolveLinkTarget(true);
            if (target == null || !TtyPath.IsMatch(target.FullName) || !File.Exists(target.FullName)) return null;
            // Do not accept a tty path that is itself a symlink.
            if (new FileInfo(target.FullName).LinkTarget != null) return null;
            return target.FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private async Task<ServerUsbStatus> FlashCoreAsync(string device, CancellationToken token)
    {
        string directory = Path.Combine(environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot"), "firmware", "esp32dev");
        string[] paths = FirmwareFiles.Select(file => Path.Combine(directory, file)).ToArray();
        if (paths.Any(path => !File.Exists(path))) return ServerUsbStatus.FirmwareMissing;
        var start = new ProcessStartInfo("esptool.py") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var argument in new[] { "--chip", "esp32", "--port", device, "--baud", "460800", "write_flash", "-z" }) start.ArgumentList.Add(argument);
        for (int i = 0; i < paths.Length; i++) { start.ArgumentList.Add(Offsets[i]); start.ArgumentList.Add(paths[i]); }
        using var process = new Process { StartInfo = start };
        token.ThrowIfCancellationRequested();
        try
        {
            if (!process.Start()) return ServerUsbStatus.ToolUnavailable;
        }
        catch (System.ComponentModel.Win32Exception) { return ServerUsbStatus.ToolUnavailable; }
        // Drain without retaining or logging output, including any device-originated text.
        Task stdout = DrainAsync(process.StandardOutput, token);
        Task stderr = DrainAsync(process.StandardError, token);
        try
        {
            await process.WaitForExitAsync(token);
            await Task.WhenAll(stdout, stderr).WaitAsync(token);
            return process.ExitCode == 0 ? ServerUsbStatus.Success : ServerUsbStatus.FlashFailed;
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            await process.WaitForExitAsync(CancellationToken.None);
            try { await Task.WhenAll(stdout, stderr); }
            catch (OperationCanceledException) { }
            throw;
        }
    }

    private static async Task DrainAsync(StreamReader reader, CancellationToken token)
    {
        char[] buffer = new char[1024];
        while (await reader.ReadAsync(buffer.AsMemory(), token) != 0) { }
    }

    private static bool TryBuildPayload(Esp32ProvisioningSettings? settings, out byte[] payload)
    {
        payload = [];
        if (settings == null || !Valid(settings.WifiSsid, 1, 32) || !Valid(settings.WifiPassword, 0, 63) ||
            !Valid(settings.MqttBrokerIp, 1, 253) || settings.MqttBrokerPort is < 1 or > 65535 ||
            !Valid(settings.MqttUserName, 0, 128) || !Valid(settings.MqttPassword, 0, 128) ||
            !Valid(settings.NamespaceName, 1, 64) || !Valid(settings.ProjectName, 1, 64)) return false;
        var line = "IOTZOO_CONFIG:" + JsonSerializer.Serialize(settings);
        if (Encoding.UTF8.GetByteCount(line) > 1024) return false;
        payload = Encoding.UTF8.GetBytes(line + "\n");
        return true;
    }

    private static bool Valid(string? value, int min, int max) => value != null && Encoding.UTF8.GetByteCount(value) >= min && Encoding.UTF8.GetByteCount(value) <= max;

    private static ServerUsbStatus ProvisionCore(string device, byte[] payload, CancellationToken token)
    {
        using var port = new SerialPort(device, 115200) { ReadTimeout = 200, WriteTimeout = 1000, DtrEnable = false, RtsEnable = false };
        port.Open();
        var line = new StringBuilder();
        var clock = Stopwatch.StartNew();
        long nextHello = 0;
        bool ready = false;
        while (clock.Elapsed < TimeSpan.FromSeconds(30))
        {
            token.ThrowIfCancellationRequested();
            if (clock.ElapsedMilliseconds >= nextHello)
            {
                port.Write("\nIOTZOO_HELLO\n");
                nextHello = clock.ElapsedMilliseconds + 1000;
            }
            if (ReadLine(port, line)?.EndsWith("IOTZOO_SERIAL_READY", StringComparison.Ordinal) == true) { ready = true; break; }
        }
        if (!ready) return ServerUsbStatus.HandshakeTimeout;
        for (int offset = 0; offset < payload.Length; offset += 32)
        {
            token.ThrowIfCancellationRequested();
            port.Write(payload, offset, Math.Min(32, payload.Length - offset));
            if (offset + 32 < payload.Length && token.WaitHandle.WaitOne(50)) token.ThrowIfCancellationRequested();
        }
        line.Clear();
        clock.Restart();
        while (clock.Elapsed < TimeSpan.FromSeconds(15))
        {
            token.ThrowIfCancellationRequested();
            string? response = ReadLine(port, line);
            if (response?.EndsWith("IOTZOO_CONFIG_OK", StringComparison.Ordinal) == true) return ServerUsbStatus.Success;
            if (response?.EndsWith("IOTZOO_CONFIG_ERROR", StringComparison.Ordinal) == true) return ServerUsbStatus.ProvisioningRejected;
        }
        return ServerUsbStatus.ProvisioningTimeout;
    }

    private static string? ReadLine(SerialPort port, StringBuilder line)
    {
        try
        {
            int character = port.ReadByte();
            if (character == '\n') { string result = line.ToString().Trim(); line.Clear(); return result; }
            if (character != '\r')
            {
                if (line.Length >= 2048) line.Remove(0, 1536);
                line.Append((char)character);
            }
        }
        catch (TimeoutException) { }
        return null;
    }
}
