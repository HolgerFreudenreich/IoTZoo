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

using System.Text.Json;
using System.Text.RegularExpressions;
using Domain.Pocos;
using Domain.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace IotZoo.Services;

public sealed class VirtualEsp32Definition
{
    public string MacAddress { get; set; } = string.Empty;
    public string ProjectName { get; set; } = string.Empty;
    public List<ConnectedDevice> Devices { get; set; } = new();
}

public sealed class VirtualEsp32Store
{
    private readonly string directory;
    private readonly SemaphoreSlim gate = new(1, 1);

    public VirtualEsp32Store(IWebHostEnvironment environment, IOptions<AppSettings> options)
    {
        var settings = options.Value;
        if (!string.IsNullOrWhiteSpace(settings.VirtualEsp32DataDirectory))
        {
            directory = Path.GetFullPath(settings.VirtualEsp32DataDirectory, environment.ContentRootPath);
        }
        else if (settings.ConfigurationDatabaseType == DatabaseType.Sqlite &&
                 !string.IsNullOrWhiteSpace(settings.ConnectionStringSqliteDatabaseSettings))
        {
            string connectionString = SqliteDatabaseInitializer.ToAbsoluteConnectionString(settings.ConnectionStringSqliteDatabaseSettings);
            string databasePath = new SqliteConnectionStringBuilder(connectionString).DataSource;
            directory = Path.Combine(Path.GetDirectoryName(databasePath)!, "VirtualEsp32");
        }
        else
        {
            directory = Path.Combine(environment.ContentRootPath, "Database", "Data", "VirtualEsp32");
        }
    }

    public async Task<VirtualEsp32Definition?> GetAsync(string macAddress)
    {
        string path = GetPath(macAddress);
        await gate.WaitAsync();
        try
        {
            if (!File.Exists(path)) return null;
            return await ReadAsync(path);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<List<VirtualEsp32Definition>> GetAllAsync()
    {
        await gate.WaitAsync();
        try
        {
            var result = new List<VirtualEsp32Definition>();
            if (!Directory.Exists(directory)) return result;
            foreach (string path in Directory.EnumerateFiles(directory, "*.json"))
            {
                result.Add(await ReadAsync(path));
            }
            return result;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task SaveAsync(VirtualEsp32Definition definition)
    {
        string path = GetPath(definition.MacAddress);
        if (string.IsNullOrWhiteSpace(definition.ProjectName) || definition.Devices is null)
            throw new InvalidDataException("Invalid virtual ESP32 definition.");
        await gate.WaitAsync();
        string temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(temporaryPath, JsonSerializer.Serialize(definition));
            File.Move(temporaryPath, path, true);
        }
        finally
        {
            try
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
            finally
            {
                gate.Release();
            }
        }
    }

    public async Task DeleteAsync(string macAddress)
    {
        string path = GetPath(macAddress);
        await gate.WaitAsync();
        try
        {
            File.Delete(path);
        }
        finally
        {
            gate.Release();
        }
    }

    private string GetPath(string macAddress)
    {
        if (!Regex.IsMatch(macAddress, @"\A(?:[0-9A-Fa-f]{2}:){5}[0-9A-Fa-f]{2}\z"))
            throw new ArgumentException("Invalid MAC address.", nameof(macAddress));
        return Path.Combine(directory, macAddress.Replace(":", "").ToUpperInvariant() + ".json");
    }

    private async Task<VirtualEsp32Definition> ReadAsync(string path)
    {
        var definition = JsonSerializer.Deserialize<VirtualEsp32Definition>(await File.ReadAllTextAsync(path))
            ?? throw new InvalidDataException($"Invalid virtual ESP32 definition: {path}");
        if (string.IsNullOrWhiteSpace(definition.ProjectName) || definition.Devices is null ||
            !string.Equals(GetPath(definition.MacAddress), path, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Invalid virtual ESP32 definition: {path}");
        return definition;
    }
}
