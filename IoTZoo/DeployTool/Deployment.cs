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

using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Renci.SshNet;
using Renci.SshNet.Common;
using Serilog;
using Serilog.Events;

namespace DeployTool;

public sealed class Deployment(string address, string user, string password, SourceFiles files, ILogger? logger = null)
{
    private readonly string validatedAddress = ValidateAddress(address);
    private readonly string validatedUser = ValidateUser(user);
    private string Target => $"/home/{validatedUser}/Public";
    private readonly string stageId = Guid.NewGuid().ToString("N");
    private string stage => $"{Target}/.deploytool-{stageId}";
    private readonly ILogger logger = logger ?? Log.Logger;

    public async Task RunAsync(bool transferFirmware)
    {
        var application = files.List("IoTZoo");
        var firmware = files.List("Esp32Client");
        ValidateInputs(application, firmware);

        var hostKeys = new HostKeyVerifier(validatedAddress);
        logger.Information("Connecting to Raspberry Pi {Address} as {User}", validatedAddress, validatedUser);
        using var ssh = new SshClient(validatedAddress, validatedUser, password);
        ssh.HostKeyReceived += hostKeys.Verify;
        ssh.Connect();
        using var sftp = new SftpClient(validatedAddress, validatedUser, password);
        sftp.HostKeyReceived += hostKeys.Verify;
        sftp.Connect();
        logger.Information("SSH and SFTP connections established");
        await RunWorkflowAsync(transferFirmware, application, firmware, new SshSession(this, ssh, sftp, files));
    }

    public static string ValidateAddress(string address)
    {
        if (string.IsNullOrWhiteSpace(address))
            throw new ArgumentException("Please enter a valid hostname or IP address.", nameof(address));

        address = address.Trim();
        if (IPAddress.TryParse(address, out var ipAddress))
            return ipAddress.ToString();

        if (Uri.CheckHostName(address) == UriHostNameType.Dns)
            return address;

        throw new ArgumentException("Please enter a valid hostname or IP address.", nameof(address));
    }

    private static string ValidateUser(string user)
    {
        if (string.IsNullOrWhiteSpace(user) || !Regex.IsMatch(user, @"^[A-Za-z_][A-Za-z0-9_-]*\$?$"))
            throw new ArgumentException("Please enter a valid SSH username.", nameof(user));

        return user;
    }

    public const string DockerPreflightScript = """
        set -eu
        if ! command -v docker >/dev/null 2>&1; then
            echo 'Docker not found; installing Docker using the official installation script.'
            command -v curl >/dev/null 2>&1 || exit 71
            installer="$(mktemp)" || exit 73
            trap 'rm -f -- "$installer"' EXIT
            curl -fsSL https://get.docker.com -o "$installer" || exit 73
            sh "$installer" || exit 73
            command -v docker >/dev/null 2>&1 || exit 74
        fi
        docker compose version >/dev/null || exit 72
        docker info >/dev/null || exit 75
        """;

    public async Task RunWorkflowAsync(bool transferFirmware, IReadOnlyList<string> application,
        IReadOnlyList<string> firmware, IDeploymentSession session)
    {
        var prepared = false;
        var deploymentStarted = false;
        var phase = "Docker check";
        try
        {
            logger.Information("Checking Docker and Docker Compose; Docker will be installed if missing");
            try
            {
                await session.SudoAsync(DockerPreflightScript);
            }
            catch (RemoteCommandException ex) when (ex.ExitSignal is null && ex.ExitStatus is 71 or 72 or 73 or 74 or 75)
            {
                var detail = ex.ExitStatus switch
                {
                    71 => "Docker is missing and curl is required to download its installer.",
                    72 => "Docker Compose is not installed or cannot be run by sudo.",
                    73 => "Docker installation failed. Check the preceding remote output for details; the system may have been partially changed.",
                    74 => "Docker installation finished but docker is still unavailable in sudo's PATH.",
                    75 => "Docker is installed but its daemon is not accessible to sudo. Check that the Docker service is running.",
                    _ => throw new InvalidOperationException("Unexpected Docker preflight status.")
                };
                throw new InvalidOperationException($"{detail} See https://docs.docker.com/engine/install/ and retry after correcting the problem.", ex);
            }

            if (ShouldTransferFirmware(transferFirmware, firmware, file => session.Exists($"{Target}/{file}")) && !transferFirmware)
            {
                transferFirmware = true;
                Console.WriteLine("Firmware on the Pi is missing or incomplete; Esp32Client will be transferred.");
            }

            phase = "Preparation";
            logger.Information("Deployment started; transfer firmware: {TransferFirmware}; staging directory: {Stage}", transferFirmware, stage);
            logger.Information("Preparing target directory");
            await session.SudoAsync($"set -eu; mkdir -p '{Target}'; mkdir '{stage}'; chown '{validatedUser}' '{stage}'; chmod 700 '{stage}'");
            prepared = true;
            phase = "Transfer";
            logger.Information("Transferring IoTZoo ({FileCount} files)", application.Count);
            session.Upload(application);
            if (transferFirmware)
            {
                logger.Information("Transferring Esp32Client ({FileCount} files)", firmware.Count);
                session.Upload(firmware);
            }
            session.UploadIgnore();

            phase = "Configuration backup";
            logger.Information("Backing up existing configuration");
            await session.SudoAsync($"""
                set -eu
                test ! -L '{Target}/IoTZoo'
                test ! -L '{Target}/Esp32Client'
                test ! -L '{Target}/IoTZoo/.env'
                if [ -e '{Target}/IoTZoo/.env' ]; then
                    cp -p '{Target}/IoTZoo/.env' '{stage}/IoTZoo/.env'
                fi
                """);

            deploymentStarted = true;
            phase = "Stopping and replacing";
            logger.Information("Stopping existing deployment and replacing files");
            await session.SudoAsync(BuildInstallScript(Target, stage, transferFirmware));
            phase = "Docker build and startup";
            logger.Information("Building and starting Docker Compose");
            await session.SudoAsync($"set -eu; cd '{Target}/IoTZoo'; docker compose --progress plain up -d --build");
            phase = "Cleanup";
            logger.Information("Removing backed-up old files");
            await session.SudoAsync($"rm -rf -- '{stage}'");
            prepared = false;
            logger.Information("Deployment workflow completed successfully");
        }
        catch (Exception ex)
        {
            logger.Error("Deployment failed during {Phase}: {ErrorType}: {ErrorMessage}", phase, ex.GetType().Name, LogSanitizer.RemovePassword(ex.Message, password));
            if (deploymentStarted)
            {
                Console.Error.WriteLine($"Deployment has started; the service and files may be partially changed. Backup and staged files: {stage}");
                Console.Error.WriteLine($"Check the state on the Pi and, if necessary, run 'sudo docker compose up -d --build' in {Target}/IoTZoo.");
            }
            else if (prepared)
            {
                try
                {
                    await session.SudoAsync($"rm -rf -- '{stage}'");
                }
                catch (Exception cleanupError)
                {
                    var message = LogSanitizer.RemovePassword(cleanupError.Message, password);
                    logger.Error("Could not remove staging directory {Stage}: {ErrorType}: {ErrorMessage}", stage, cleanupError.GetType().Name, message);
                    Console.Error.WriteLine($"Could not remove staging directory {stage}: {message}");
                }
            }
            throw;
        }
    }

    public static bool ShouldTransferFirmware(bool selected, IEnumerable<string> firmware, Func<string, bool> exists) =>
        selected || firmware.Any(file => !exists(file));

    public static void ValidateInputs(IReadOnlyCollection<string> application, IReadOnlyCollection<string> firmware)
    {
        string[] required =
        [
            "IoTZoo/docker-compose.yml",
            "IoTZoo/Caddyfile",
            "IoTZoo/UI/Blazor/Dockerfile",
            "IoTZoo/UI/Blazor/IotZoo.csproj",
            "IoTZoo/Domain/Domain.csproj",
            "IoTZoo/Infrastructure/Infrastructure.csproj",
            "IoTZoo/SunriseCalculator/SunriseAndSunset.csproj"
        ];
        foreach (var path in required)
            if (!application.Contains(path, StringComparer.Ordinal))
                throw new InvalidOperationException($"Build file is missing or excluded: {path}");
        if (!firmware.Contains("Esp32Client/Microcontroller/platformio.ini", StringComparer.Ordinal) ||
            !firmware.Any(path => path.StartsWith("Esp32Client/Microcontroller/src/", StringComparison.Ordinal)))
            throw new InvalidOperationException("Firmware sources are missing or excluded.");
    }

    public static string BuildInstallScript(string target, string stage, bool transferFirmware)
    {
        // The target and stage are generated internally; never interpolate arbitrary shell input.
        if (!Regex.IsMatch(target, @"^/home/[A-Za-z_][A-Za-z0-9_-]*\$?/Public$"))
            throw new ArgumentException("Invalid target directory.", nameof(target));
        if (!stage.StartsWith(target + "/.deploytool-", StringComparison.Ordinal) ||
            stage.Length != (target + "/.deploytool-").Length + 32 ||
            !stage[^32..].All(Uri.IsHexDigit))
            throw new ArgumentException("Invalid staging directory.", nameof(stage));

        var firmware = transferFirmware
            ? $"""
                if [ -e '{target}/Esp32Client' ]; then mv '{target}/Esp32Client' '{stage}/old-Esp32Client'; fi
                mv '{stage}/Esp32Client' '{target}/Esp32Client'
                """
            : "";
        return $"""
            set -eu
            if [ -f '{target}/IoTZoo/docker-compose.yml' ]; then
                cd '{target}/IoTZoo'
                app_container="$(docker compose ps --all --quiet iotzoo)"
                if [ -n "$app_container" ]; then
                    docker compose start iotzoo
                    docker compose exec -T iotzoo sh -c 'if [ -f /app/Database/MqttPasswordEncryptionKey.txt ] && [ ! -f /app/Database/Data/MqttPasswordEncryptionKey.txt ]; then cp /app/Database/MqttPasswordEncryptionKey.txt /app/Database/Data/MqttPasswordEncryptionKey.txt; fi'
                fi
                docker compose down --rmi local
            fi
            if [ -e '{target}/IoTZoo' ]; then mv '{target}/IoTZoo' '{stage}/old-IoTZoo'; fi
            mv '{stage}/IoTZoo' '{target}/IoTZoo'
            {firmware}
            if [ -e '{target}/.dockerignore' ]; then mv '{target}/.dockerignore' '{stage}/old-dockerignore'; fi
            mv '{stage}/.dockerignore' '{target}/.dockerignore'
            """;
    }

    private void Upload(SftpClient sftp, IReadOnlyList<string> paths)
    {
        var created = new HashSet<string>(StringComparer.Ordinal) { stage };
        foreach (var path in paths)
        {
            var destination = $"{stage}/{path}";
            var directory = destination[..destination.LastIndexOf('/')];
            EnsureDirectory(sftp, directory, created);
            using var stream = File.OpenRead(files.FullPath(path));
            sftp.UploadFile(stream, destination);
        }
    }

    private static void EnsureDirectory(SftpClient sftp, string directory, HashSet<string> created)
    {
        if (created.Contains(directory))
            return;
        EnsureDirectory(sftp, directory[..directory.LastIndexOf('/')], created);
        sftp.CreateDirectory(directory);
        created.Add(directory);
    }

    public static string BuildRemoteCommand(string script)
    {
        var unixScript = script.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var quoted = "'" + unixScript.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
        return $"IFS= read -r deploytool_password || exit 1; printf '%s\\n' \"$deploytool_password\" | sudo -S -p '' sh -c {quoted}";
    }

    private async Task SudoAsync(SshClient ssh, string script)
    {
        using var command = ssh.CreateCommand(BuildRemoteCommand(script));
        var execution = command.ExecuteAsync();
        using (var input = command.CreateInputStream())
        using (var writer = new StreamWriter(input, new UTF8Encoding(false)) { NewLine = "\n" })
            await writer.WriteLineAsync(password);

        var stdout = PumpAsync(command.OutputStream, LogEventLevel.Information);
        var stderr = PumpAsync(command.ExtendedOutputStream, LogEventLevel.Warning);
        await Task.WhenAll(execution, stdout, stderr);
        if (command.ExitStatus != 0)
            throw new RemoteCommandException(command.ExitStatus, command.ExitSignal);
    }

    private async Task PumpAsync(Stream stream, LogEventLevel level)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (await reader.ReadLineAsync() is { } line)
        {
            var text = LogSanitizer.RemovePassword(line, password);
            logger.Write(level, "Remote: {Output}", text);
        }
    }

    private sealed class SshSession(Deployment deployment, SshClient ssh, SftpClient sftp, SourceFiles files) : IDeploymentSession
    {
        public bool Exists(string path) => sftp.Exists(path);
        public void Upload(IReadOnlyList<string> paths) => deployment.Upload(sftp, paths);
        public void UploadIgnore()
        {
            using var stream = File.OpenRead(files.FullPath(".dockerignore"));
            sftp.UploadFile(stream, $"{deployment.stage}/.dockerignore");
        }
        public Task SudoAsync(string script) => deployment.SudoAsync(ssh, script);
    }
}

public interface IDeploymentSession
{
    bool Exists(string path);
    void Upload(IReadOnlyList<string> paths);
    void UploadIgnore();
    Task SudoAsync(string script);
}

public sealed class RemoteCommandException(int? exitStatus, string? exitSignal)
    : InvalidOperationException($"Remote command failed (status {exitStatus?.ToString() ?? "unknown"}, signal {exitSignal ?? "none"}).")
{
    public int? ExitStatus { get; } = exitStatus;
    public string? ExitSignal { get; } = exitSignal;
}

public sealed class HostKeyVerifier
{
    private readonly string address;
    private readonly string file;
    private readonly Func<string, string, bool> confirm;
    private string? accepted;

    public HostKeyVerifier(string address)
        : this(address, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "IoTZoo", "DeployTool", "known-hosts.json"), Confirm)
    {
    }

    public HostKeyVerifier(string address, string file, Func<string, string, bool> confirm)
    {
        this.address = address;
        this.file = file;
        this.confirm = confirm;
    }

    public void Verify(object? sender, HostKeyEventArgs e)
    {
        var fingerprint = $"SHA256:{e.FingerPrintSHA256}";
        if (accepted is null)
            Console.WriteLine($"SSH host key type: {e.HostKeyName}");
        e.CanTrust = Check(fingerprint);
    }

    public bool Check(string fingerprint)
    {
        if (accepted is not null)
            return accepted == fingerprint;

        var known = File.Exists(file)
            ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))
                ?? throw new InvalidOperationException("Stored SSH host keys are invalid.")
            : new Dictionary<string, string>(StringComparer.Ordinal);
        if (known.TryGetValue(address, out var saved))
        {
            if (saved != fingerprint)
                throw new InvalidOperationException($"The SSH host key for {address} has changed. Connection aborted.");
        }
        else
        {
            if (!confirm(address, fingerprint))
                return false;
            known.Add(address, fingerprint);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(known, new JsonSerializerOptions { WriteIndented = true }));
        }

        accepted = fingerprint;
        return true;
    }

    private static bool Confirm(string address, string fingerprint)
    {
        Console.WriteLine($"SSH host key for {address}: {fingerprint}");
        Console.Write("Independently verify the fingerprint and allow the connection? [y/N]: ");
        return Confirmation.TryParse(Console.ReadLine(), out var confirmed) && confirmed;
    }
}
