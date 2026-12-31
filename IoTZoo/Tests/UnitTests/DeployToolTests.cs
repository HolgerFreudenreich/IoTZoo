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

using DeployTool;
using Microsoft.Extensions.Configuration;
using Serilog;

namespace UnitTests;

public class DeployToolTests
{
    [Theory]
    [InlineData("IoTZoo/bin/output.dll", true)]
    [InlineData("IoTZoo/UI/obj/generated.cs", true)]
    [InlineData("Esp32Client/Microcontroller/.pio/build/firmware.bin", true)]
    [InlineData("Esp32Client/Microcontroller/include/ConnectionSettings.hpp", true)]
    [InlineData("Esp32Client/Microcontroller/include/ConnectionSettings.example.hpp", true)]
    [InlineData("IoTZoo/UI/Blazor/Database/Data/iotzoo.db", true)]
    [InlineData("IoTZoo/UI/Blazor/Dockerfile", false)]
    [InlineData("Esp32Client/Microcontroller/platformio.ini", false)]
    public void DockerIgnoreMatchesRepositoryRules(string path, bool expected)
    {
        var root = SourceFiles.FindRepository(AppContext.BaseDirectory);
        var ignore = new DockerIgnore(File.ReadAllLines(Path.Combine(root, ".dockerignore")));
        Assert.Equal(expected, ignore.IsIgnored(path));
    }

    [Fact]
    public void DockerIgnoreAppliesOrderedExceptionsAndRejectsUnsupportedSyntax()
    {
        var ignore = new DockerIgnore(["**/bin", "!IoTZoo/bin/keep.txt", "**/*.tmp"]);
        Assert.True(ignore.IsIgnored("IoTZoo/bin/discard.txt"));
        Assert.False(ignore.IsIgnored("IoTZoo/bin/keep.txt"));
        Assert.True(ignore.IsIgnored("IoTZoo/other/data.tmp"));
        Assert.Throws<InvalidOperationException>(() => new DockerIgnore(["[ab]*"]));
    }

    [Fact]
    public void SourceListContainsChangesButExcludesSensitiveAndGeneratedFiles()
    {
        using var temp = new TemporaryDirectory();
        temp.Write(".dockerignore", "**/bin\n**/.pio\nEsp32Client/Microcontroller/include/ConnectionSettings.hpp");
        temp.Write("IoTZoo/docker-compose.yml", "compose");
        temp.Write("IoTZoo/.env", "private");
        temp.Write("IoTZoo/new-file.cs", "not committed");
        temp.Write("IoTZoo/bin/output.dll", "compiled");
        temp.Write("IoTZoo/TestResults/test.txt", "test result");
        temp.Write("IoTZoo/UI/Blazor/Database/Logs.db", "private logs");
        temp.Write("IoTZoo/settings.db-wal", "private database data");
        temp.Write("IoTZoo/settings.user", "user settings");
        temp.Write("Esp32Client/Microcontroller/platformio.ini", "config");
        temp.Write("Esp32Client/Microcontroller/include/ConnectionSettings.hpp", "private");
        var files = new SourceFiles(temp.Path);
        Assert.Equal(["IoTZoo/docker-compose.yml", "IoTZoo/new-file.cs"],
            files.List("IoTZoo").Order(StringComparer.Ordinal));
        Assert.Equal(["Esp32Client/Microcontroller/platformio.ini"], files.List("Esp32Client"));
        Assert.Equal(temp.Path, SourceFiles.FindRepository(System.IO.Path.Combine(temp.Path, "IoTZoo")));
    }

    [Fact]
    public void RepositoryInventoryIncludesDockerBuildInputsAndExcludesRuntimeData()
    {
        var root = SourceFiles.FindRepository(AppContext.BaseDirectory);
        var files = new SourceFiles(root);
        var application = files.List("IoTZoo");
        var firmware = files.List("Esp32Client");
        Deployment.ValidateInputs(application, firmware);
        Assert.Contains("IoTZoo/docker-compose.yml", application);
        Assert.Contains("IoTZoo/Caddyfile", application);
        Assert.Contains("IoTZoo/UI/Blazor/Dockerfile", application);
        Assert.Contains("IoTZoo/UI/Blazor/IotZoo.csproj", application);
        Assert.Contains("Esp32Client/Microcontroller/platformio.ini", firmware);
        Assert.Contains(firmware, path => path.StartsWith("Esp32Client/Microcontroller/src/", StringComparison.Ordinal));
        Assert.DoesNotContain("Esp32Client/Microcontroller/include/ConnectionSettings.hpp", firmware);
        Assert.DoesNotContain("Esp32Client/Microcontroller/include/ConnectionSettings.example.hpp", firmware);
        Assert.DoesNotContain(application, path => path.StartsWith("IoTZoo/UI/Blazor/Database/", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(application.Concat(firmware), path => path.Contains("/bin/", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("/obj/", StringComparison.OrdinalIgnoreCase) || path.Contains("/.pio/", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DockerBuildGeneratesCredentialFreeFirmwareSettingsBeforeCompiling()
    {
        var root = SourceFiles.FindRepository(AppContext.BaseDirectory);
        var dockerfile = File.ReadAllText(Path.Combine(root, "IoTZoo", "UI", "Blazor", "Dockerfile"));
        string[] settings =
        [
            "const char* ssid = \"\";",
            "const char* password = \"\";",
            "const String MqttBrokerIpFallback = \"\";",
            "unsigned short MqttBrokerPortFallback = 1883;",
            "const String MqttUserName = \"\";",
            "const String MqttPassword = \"\";",
            "const String ProjectNameFallback = \"\";"
        ];
        foreach (var setting in settings)
            Assert.Contains($"'{setting}'", dockerfile);

        var header = dockerfile.IndexOf("> /src/Esp32Client/Microcontroller/include/ConnectionSettings.hpp", StringComparison.Ordinal);
        var compile = dockerfile.IndexOf("RUN /opt/platformio/bin/pio run", StringComparison.Ordinal);
        Assert.True(header >= 0 && compile > header);
    }

    [Fact]
    public void MissingBuildInputsAreRejectedBeforeDeployment()
    {
        Assert.Throws<InvalidOperationException>(() => Deployment.ValidateInputs([], []));
    }

    [Fact]
    public void FirmwareIsTransferredWhenRequestedOrWhenAnyRemoteFileIsMissing()
    {
        string[] paths = ["one", "two"];
        Assert.True(Deployment.ShouldTransferFirmware(true, paths, _ => throw new Exception("Must not check")));
        Assert.False(Deployment.ShouldTransferFirmware(false, paths, _ => true));
        Assert.True(Deployment.ShouldTransferFirmware(false, paths, file => file != "two"));
    }

    [Fact]
    public void InstallStopsComposeBeforeReplacingAndOnlyReplacesSelectedFirmware()
    {
        const string target = "/home/holger/Public";
        const string stage = "/home/holger/Public/.deploytool-0123456789abcdef0123456789abcdef";
        var withoutFirmware = Deployment.BuildInstallScript(target, stage, false);
        Assert.Contains("docker compose down --rmi local", withoutFirmware);
        Assert.Contains("docker compose exec -T iotzoo", withoutFirmware);
        Assert.Contains("docker compose start iotzoo", withoutFirmware);
        Assert.True(withoutFirmware.IndexOf("MqttPasswordEncryptionKey.txt", StringComparison.Ordinal) <
                    withoutFirmware.IndexOf("docker compose down", StringComparison.Ordinal));
        Assert.DoesNotContain("down -v", withoutFirmware);
        Assert.DoesNotContain("old-Esp32Client", withoutFirmware);
        Assert.True(withoutFirmware.IndexOf("docker compose down", StringComparison.Ordinal) <
                    withoutFirmware.IndexOf("old-IoTZoo", StringComparison.Ordinal));
        Assert.Contains("old-Esp32Client", Deployment.BuildInstallScript(target, stage, true));
        Assert.Throws<ArgumentException>(() => Deployment.BuildInstallScript(target, stage + "'; rm -rf /", true));
        Assert.Throws<ArgumentException>(() => Deployment.BuildInstallScript("/home/alice'; id/Public", stage, true));
    }

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\n")]
    [InlineData("\r")]
    public void RemoteCommandUsesUnixNewlinesAndQuotesShellScript(string newline)
    {
        var command = Deployment.BuildRemoteCommand($"set -eu{newline}printf '%s' 'hello world'");

        Assert.Equal("IFS= read -r deploytool_password || exit 1; printf '%s\\n' \"$deploytool_password\" | sudo -S -p '' sh -c 'set -eu\nprintf '\\''%s'\\'' '\\''hello world'\\'''", command);
        Assert.DoesNotContain("\r", command);
    }

    [Theory]
    [InlineData("y", true, true)]
    [InlineData(" YES ", true, true)]
    [InlineData("j", true, true)]
    [InlineData("ja", true, true)]
    [InlineData("n", true, false)]
    [InlineData("NO", true, false)]
    [InlineData("nein", true, false)]
    [InlineData("", true, false)]
    [InlineData(null, false, false)]
    [InlineData("invalid", false, false)]
    public void ConfirmationAcceptsEnglishAndExistingGermanAnswers(string? input, bool valid, bool confirmed)
    {
        Assert.Equal(valid, Confirmation.TryParse(input, out var result));
        Assert.Equal(confirmed, result);
    }

    [Fact]
    public void HostKeyRequiresConfirmationAndRejectsChanges()
    {
        using var temp = new TemporaryDirectory();
        var file = System.IO.Path.Combine(temp.Path, "known-hosts.json");
        var rejected = new HostKeyVerifier("192.0.2.1", file, (_, _) => false);
        Assert.False(rejected.Check("SHA256:one"));
        Assert.False(File.Exists(file));

        var accepted = new HostKeyVerifier("192.0.2.1", file, (_, fingerprint) => fingerprint == "SHA256:one");
        Assert.True(accepted.Check("SHA256:one"));
        Assert.False(accepted.Check("SHA256:other"));
        var subsequent = new HostKeyVerifier("192.0.2.1", file, (_, _) => throw new Exception("Must not prompt"));
        Assert.True(subsequent.Check("SHA256:one"));
        var changed = new HostKeyVerifier("192.0.2.1", file, (_, _) => true);
        Assert.Throws<InvalidOperationException>(() => changed.Check("SHA256:other"));
    }

    [Theory]
    [InlineData("192.0.2.1", "192.0.2.1")]
    [InlineData("PI5", "PI5")]
    [InlineData("raspberrypi.local", "raspberrypi.local")]
    [InlineData("2001:db8::1", "2001:db8::1")]
    public void DeploymentAcceptsHostnamesAndIpAddresses(string address, string expected)
    {
        Assert.Equal(expected, Deployment.ValidateAddress(address));
    }

    [Theory]
    [InlineData("")]
    [InlineData("invalid hostname")]
    [InlineData("pi; rm -rf /")]
    [InlineData("https://pi5")]
    public void DeploymentRejectsInvalidHostnames(string address)
    {
        Assert.Throws<ArgumentException>(() => Deployment.ValidateAddress(address));
    }

    [Theory]
    [InlineData("")]
    [InlineData("../alice")]
    [InlineData("alice' && id")]
    public void DeploymentRejectsEmptyOrUnsafeSshUsernames(string user)
    {
        using var temp = new TemporaryDirectory();
        temp.Write(".dockerignore", "");
        Assert.Throws<ArgumentException>(() => new Deployment("192.0.2.1", user, "test", new SourceFiles(temp.Path)));
    }

    [Theory]
    [InlineData(71, "curl is required")]
    [InlineData(72, "Docker Compose is not installed")]
    [InlineData(73, "Docker installation failed")]
    [InlineData(74, "docker is still unavailable")]
    [InlineData(75, "daemon is not accessible")]
    public async Task DockerPreflightFailuresStopBeforeDeploymentChanges(int exitStatus, string expectedMessage)
    {
        using var temp = new TemporaryDirectory();
        temp.Write(".dockerignore", "");
        var deployment = new Deployment("192.0.2.1", "alice", "test", new SourceFiles(temp.Path));
        var session = new FakeSession { DockerCheckFailure = new RemoteCommandException(exitStatus, null) };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            deployment.RunWorkflowAsync(true, ["IoTZoo/docker-compose.yml"], ["Esp32Client/a"], session));

        Assert.Contains(expectedMessage, error.Message);
        Assert.Contains("https://docs.docker.com/engine/install/", error.Message);
        Assert.Single(session.Calls);
        Assert.Equal(Deployment.DockerPreflightScript, session.Calls[0]);
    }

    [Fact]
    public async Task DockerCheckDoesNotMisreportOtherRemoteFailures()
    {
        using var temp = new TemporaryDirectory();
        temp.Write(".dockerignore", "");
        var deployment = new Deployment("192.0.2.1", "alice", "test", new SourceFiles(temp.Path));
        var failure = new RemoteCommandException(1, null);
        var session = new FakeSession { DockerCheckFailure = failure };

        var error = await Assert.ThrowsAsync<RemoteCommandException>(() =>
            deployment.RunWorkflowAsync(true, ["IoTZoo/docker-compose.yml"], ["Esp32Client/a"], session));

        Assert.Same(failure, error);
        Assert.Single(session.Calls);
    }

    [Fact]
    public async Task WorkflowUploadsMissingFirmwareAndPreservesConfigurationBeforeStopping()
    {
        using var temp = new TemporaryDirectory();
        temp.Write(".dockerignore", "");
        var deployment = new Deployment("192.0.2.1", "alice", "test", new SourceFiles(temp.Path));
        var session = new FakeSession { ExistsResult = false };
        await deployment.RunWorkflowAsync(false, ["IoTZoo/docker-compose.yml"],
            ["Esp32Client/Microcontroller/platformio.ini"], session);

        var calls = session.Calls;
        Assert.Contains(calls, call => call.Contains("/home/alice/Public", StringComparison.Ordinal));
        int app = calls.FindIndex(call => call == "upload:IoTZoo/docker-compose.yml");
        int firmware = calls.FindIndex(call => call == "upload:Esp32Client/Microcontroller/platformio.ini");
        int save = calls.FindIndex(call => call.Contains("cp -p", StringComparison.Ordinal));
        int down = calls.FindIndex(call => call.Contains("docker compose down --rmi local", StringComparison.Ordinal));
        int up = calls.FindIndex(call => call.Contains("up -d --build", StringComparison.Ordinal));
        int cleanup = calls.FindIndex(call => call.StartsWith("rm -rf --", StringComparison.Ordinal));
        Assert.True(app >= 0 && app < firmware && firmware < save && save < down && down < up && up < cleanup);
        Assert.Contains(calls, call => call == "upload:.dockerignore");
        Assert.DoesNotContain(calls, call => call.Contains("down -v", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UploadFailureCleansStageWithoutStoppingCompose()
    {
        using var temp = new TemporaryDirectory();
        temp.Write(".dockerignore", "");
        var deployment = new Deployment("192.0.2.1", "holger", "test", new SourceFiles(temp.Path));
        var session = new FakeSession { FailUpload = true };
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            deployment.RunWorkflowAsync(true, ["IoTZoo/docker-compose.yml"], ["Esp32Client/a"], session));
        Assert.Contains(session.Calls, call => call.StartsWith("rm -rf --", StringComparison.Ordinal));
        Assert.DoesNotContain(session.Calls, call => call.Contains("docker compose down", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FailedInstallKeepsBackupAndDoesNotStartCompose()
    {
        using var temp = new TemporaryDirectory();
        temp.Write(".dockerignore", "");
        var deployment = new Deployment("192.0.2.1", "holger", "test", new SourceFiles(temp.Path));
        var session = new FakeSession { FailInstall = true };
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            deployment.RunWorkflowAsync(false, ["IoTZoo/docker-compose.yml"], ["Esp32Client/a"], session));
        Assert.Contains(session.Calls, call => call.Contains("docker compose down", StringComparison.Ordinal));
        Assert.DoesNotContain(session.Calls, call => call.Contains("up -d --build", StringComparison.Ordinal));
        Assert.DoesNotContain(session.Calls, call => call.StartsWith("rm -rf --", StringComparison.Ordinal));
    }

    [Fact]
    public void ShortPasswordsAreNotRedactedToAvoidGarblingMessages()
    {
        Assert.Equal("Remote command failed", LogSanitizer.RemovePassword("Remote command failed", "e"));
        Assert.Equal("token [REDACTED]", LogSanitizer.RemovePassword("token abcd", "abcd"));
    }

    [Fact]
    public void AppSettingsConfiguresConsoleAndRollingFileLogging()
    {
        using var temp = new TemporaryDirectory();
        var root = SourceFiles.FindRepository(AppContext.BaseDirectory);
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(System.IO.Path.Combine(root, "IoTZoo", "DeployTool", "appsettings.json"))
            .Build();
        Assert.Equal("Console", configuration["Serilog:WriteTo:0:Name"]);
        Assert.Equal("File", configuration["Serilog:WriteTo:1:Name"]);
        Assert.Equal("Day", configuration["Serilog:WriteTo:1:Args:rollingInterval"]);
        Assert.Equal("10485760", configuration["Serilog:WriteTo:1:Args:fileSizeLimitBytes"]);
        Assert.Equal("31", configuration["Serilog:WriteTo:1:Args:retainedFileCountLimit"]);
        configuration["Serilog:WriteTo:1:Args:path"] = System.IO.Path.Combine(temp.Path, "deploy-.log");
        Assert.Equal(temp.Path, Assert.Single(LogDirectories.FromConfiguration(configuration)));

        using (var logger = new LoggerConfiguration().ReadFrom.Configuration(configuration).CreateLogger())
            logger.Information("Configured logging test");

        configuration["Serilog:MinimumLevel"] = "Warning";
        using (var logger = new LoggerConfiguration().ReadFrom.Configuration(configuration).CreateLogger())
        {
            logger.Information("Filtered logging test");
            logger.Warning("Configured warning test");
        }

        var logFile = Assert.Single(Directory.GetFiles(temp.Path, "deploy-*.log"));
        var contents = File.ReadAllText(logFile);
        Assert.Contains("Configured logging test", contents);
        Assert.Contains("Configured warning test", contents);
        Assert.DoesNotContain("Filtered logging test", contents);
    }

    [Fact]
    public void LogDirectoriesUseConfiguredPathsAndHandleMissingFileSinks()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Serilog:WriteTo:0:Name"] = "Console",
            ["Serilog:WriteTo:1:Name"] = "File",
            ["Serilog:WriteTo:1:Args:path"] = "%TEMP%/iotzoo-test/deploy-.log",
            ["Serilog:WriteTo:2:Name"] = "File",
            ["Serilog:WriteTo:2:Args:path"] = "relative/log.txt"
        }).Build();

        var directories = LogDirectories.FromConfiguration(configuration);
        Assert.Contains(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Environment.ExpandEnvironmentVariables("%TEMP%/iotzoo-test/deploy-.log")))!, directories);
        Assert.Contains(System.IO.Path.GetFullPath("relative"), directories);
        configuration["Serilog:WriteTo:1:Name"] = "Console";
        configuration["Serilog:WriteTo:2:Name"] = "Console";
        Assert.Empty(LogDirectories.FromConfiguration(configuration));
        configuration["Serilog:WriteTo:2:Name"] = "File";
        configuration["Serilog:WriteTo:2:Args:path"] = "";
        Assert.Throws<InvalidOperationException>(() => LogDirectories.FromConfiguration(configuration));
    }

    [Fact]
    public async Task DeploymentWritesSuccessPhasesToFile()
    {
        using var temp = new TemporaryDirectory();
        temp.Write(".dockerignore", "");
        var logPath = System.IO.Path.Combine(temp.Path, "deploy.log");
        using (var logger = new LoggerConfiguration().WriteTo.File(logPath).CreateLogger())
        {
            var deployment = new Deployment("192.0.2.1", "holger", "secret-password", new SourceFiles(temp.Path), logger);
            await deployment.RunWorkflowAsync(true, ["IoTZoo/docker-compose.yml"], ["Esp32Client/a"], new FakeSession());
        }

        var contents = File.ReadAllText(logPath);
        Assert.Contains("Transferring IoTZoo", contents);
        Assert.Contains("Transferring Esp32Client", contents);
        Assert.Contains("Building and starting Docker Compose", contents);
        Assert.Contains("Deployment workflow completed successfully", contents);
        Assert.DoesNotContain("secret-password", contents);
    }

    [Fact]
    public async Task DeploymentLogsFailurePhaseAndRedactsPassword()
    {
        using var temp = new TemporaryDirectory();
        temp.Write(".dockerignore", "");
        var logPath = System.IO.Path.Combine(temp.Path, "deploy.log");
        using (var logger = new LoggerConfiguration().WriteTo.File(logPath).CreateLogger())
        {
            var deployment = new Deployment("192.0.2.1", "holger", "secret-password", new SourceFiles(temp.Path), logger);
            var session = new FakeSession { FailUpload = true, FailureMessage = "Upload failed: secret-password" };
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                deployment.RunWorkflowAsync(true, ["IoTZoo/docker-compose.yml"], ["Esp32Client/a"], session));
        }

        var contents = File.ReadAllText(logPath);
        Assert.Contains("Transfer", contents);
        Assert.Contains("Upload failed: [REDACTED]", contents);
        Assert.DoesNotContain("secret-password", contents);
        Assert.DoesNotContain("Deployment workflow completed successfully", contents);
    }

    private sealed class FakeSession : IDeploymentSession
    {
        public List<string> Calls { get; } = [];
        public bool ExistsResult { get; init; } = true;
        public bool FailUpload { get; init; }
        public string FailureMessage { get; init; } = "Upload failed";
        public bool FailInstall { get; init; }
        public RemoteCommandException? DockerCheckFailure { get; init; }
        public bool Exists(string path) => ExistsResult;
        public void Upload(IReadOnlyList<string> paths)
        {
            Calls.Add("upload:" + paths[0]);
            if (FailUpload)
                throw new InvalidOperationException(FailureMessage);
        }
        public void UploadIgnore() => Calls.Add("upload:.dockerignore");
        public Task SudoAsync(string script)
        {
            Calls.Add(script);
            if (DockerCheckFailure is not null && script.Contains("command -v docker", StringComparison.Ordinal))
                return Task.FromException(DockerCheckFailure);
            return FailInstall && script.Contains("docker compose down", StringComparison.Ordinal)
                ? Task.FromException(new InvalidOperationException("Install failed"))
                : Task.CompletedTask;
        }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "DeployToolTests-" + Guid.NewGuid().ToString("N"));

        public TemporaryDirectory() => Directory.CreateDirectory(Path);

        public void Write(string relative, string contents)
        {
            var file = System.IO.Path.Combine(Path, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            File.WriteAllText(file, contents);
        }

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
