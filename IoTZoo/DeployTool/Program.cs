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
using System.Net;
using System.Reflection;
using System.Text;
using DeployTool;
using Microsoft.Extensions.Configuration;
using Serilog;
using Serilog.Debugging;

string? password = null;
try
{
    SelfLog.Enable(message => Console.Error.WriteLine($"Serilog: {message}"));
    if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LOCALAPPDATA")))
        Environment.SetEnvironmentVariable("LOCALAPPDATA", Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    var configuration = new ConfigurationBuilder()
        .SetBasePath(AppContext.BaseDirectory)
        .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
        .Build();
    Log.Logger = new LoggerConfiguration()
        .ReadFrom.Configuration(configuration)
        .CreateLogger();
    var version = typeof(Deployment).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(Deployment).Assembly.GetName().Version?.ToString() ?? "unknown";
    Log.Information("DeployTool {Version} started", version);
    Console.WriteLine($" I");
    Console.WriteLine($"Zoo Deploy Tool {version}");
    Console.WriteLine($" T{Environment.NewLine}");
    Console.WriteLine($"Deploys IoTZoo on a Raspberry Pi into a Docker container.{Environment.NewLine}{Environment.NewLine}");

    var logDirectories = LogDirectories.FromConfiguration(configuration);
    if (logDirectories.Count == 0)
        Console.WriteLine("Log directory: no file sink configured");
    else
        foreach (var directory in logDirectories)
            Console.WriteLine($"Log directory: {directory}");

    var root = SourceFiles.FindRepository(Environment.CurrentDirectory, AppContext.BaseDirectory);
    Console.WriteLine($"Source directory: {root}{Environment.NewLine}");
    Console.Write("Raspberry Pi hostname or IP address: ");
    var address = Deployment.ValidateAddress(Console.ReadLine() ?? string.Empty);

    Console.Write("SSH username: ");
    var user = Console.ReadLine()?.Trim();
    if (string.IsNullOrWhiteSpace(user))
        throw new InvalidOperationException("The SSH username cannot be empty.");

    Console.Write("Password for SSH and sudo: ");
    password = ReadPassword();
    Console.WriteLine();
    if (password.Length == 0)
        throw new InvalidOperationException("The password cannot be empty.");

    Console.Write("Transfer Esp32Client again? [y/N]: ");
    if (!Confirmation.TryParse(Console.ReadLine(), out var transferFirmware))
        throw new InvalidOperationException("Please enter y or n.");

    var files = new SourceFiles(root);
    var deployment = new Deployment(address.ToString(), user, password, files);
    var stopwatch = Stopwatch.StartNew();
    await deployment.RunAsync(transferFirmware);
    stopwatch.Stop();
    var duration = stopwatch.Elapsed;
    Log.Information("Deployment completed successfully");
    Console.WriteLine("Deployment completed. Docker Compose started successfully.");
    Console.WriteLine($"Deployment duration: {(long)duration.TotalHours:00}:{duration.Minutes:00}:{duration.Seconds:00} (hours:minutes:seconds)");
    var urlAddress = IPAddress.TryParse(address, out var parsedAddress) && parsedAddress.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6
        ? $"[{address}]"
        : address;
    var previousColor = Console.ForegroundColor;
    try
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"Application URL: http://{urlAddress}:8085");
    }
    finally
    {
        Console.ForegroundColor = previousColor;
    }
    Console.WriteLine("If IOTZOO_HOST is set to a different hostname in the Pi's .env file, use that hostname instead of the IP address.");
    return 0;
}
catch (Exception ex)
{
    var message = LogSanitizer.RemovePassword(ex.Message, password);
    Log.Error("Deployment failed: {ErrorType}: {ErrorMessage}", ex.GetType().Name, message);
    Console.Error.WriteLine($"Deployment failed: {message}");
    return 1;
}
finally
{
    Log.CloseAndFlush();
    SelfLog.Disable();
}

static string ReadPassword()
{
    if (Console.IsInputRedirected)
        throw new InvalidOperationException("Password entry requires an interactive console.");

    var password = new StringBuilder();
    while (true)
    {
        var key = Console.ReadKey(intercept: true);
        if (key.Key == ConsoleKey.Enter)
            return password.ToString();
        if (key.Key == ConsoleKey.Backspace)
        {
            if (password.Length > 0)
                password.Length--;
        }
        else if (!char.IsControl(key.KeyChar))
        {
            password.Append(key.KeyChar);
        }
    }
}
