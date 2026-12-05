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

namespace IotZoo.Services;

public sealed class VirtualEsp32Manager : IAsyncDisposable
{
    private readonly IDataTransferService dataTransferService;
    private readonly ILogger<VirtualEsp32SimulatorService> logger;
    private readonly VirtualEsp32Store store;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly object sync = new();
    private readonly Dictionary<string, VirtualEsp32SimulatorService> instances = new(StringComparer.OrdinalIgnoreCase);

    public VirtualEsp32Manager(IDataTransferService dataTransferService, ILogger<VirtualEsp32SimulatorService> logger, VirtualEsp32Store store)
    {
        this.dataTransferService = dataTransferService;
        this.logger = logger;
        this.store = store;
    }

    public event Action? StateChanged;

    public IReadOnlyList<VirtualEsp32SimulatorService> Instances
    {
        get { lock (sync) return instances.Values.ToArray(); }
    }

    public bool IsStarted(string macAddress)
    {
        lock (sync) return instances.ContainsKey(macAddress);
    }

    public async Task<VirtualEsp32SimulatorService> StartAsync(string projectName, string? macAddress = null)
    {
        await gate.WaitAsync();
        try
        {
            if (macAddress is not null && IsStarted(macAddress))
                throw new InvalidOperationException($"Virtual ESP32 {macAddress} is already started.");

            var instance = new VirtualEsp32SimulatorService(dataTransferService, logger, store);
            try
            {
                await instance.StartAsync(projectName, macAddress);
            }
            catch
            {
                await instance.DisposeAsync();
                throw;
            }
            instance.StateChanged += InstanceStateChanged;
            lock (sync) instances.Add(instance.MacAddress, instance);
            StateChanged?.Invoke();
            return instance;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task StartSavedAsync()
    {
        var errors = new List<Exception>();
        foreach (VirtualEsp32Definition definition in await store.GetAllAsync())
        {
            if (IsStarted(definition.MacAddress))
                continue;

            try
            {
                await StartAsync(definition.ProjectName, definition.MacAddress);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Could not automatically start virtual ESP32 {MacAddress} for project {ProjectName}.", definition.MacAddress, definition.ProjectName);
                errors.Add(exception);
            }
        }

        if (errors.Count > 0)
            throw new AggregateException("One or more saved virtual ESP32 controllers could not be started.", errors);
    }

    public async Task StopIfMatchesAsync(string macAddress)
    {
        await gate.WaitAsync();
        try
        {
            await StopCoreAsync(macAddress);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task StopProjectAsync(string projectName)
    {
        await gate.WaitAsync();
        try
        {
            await StopManyAsync(Instances.Where(item => item.ProjectName == projectName).Select(item => item.MacAddress).ToArray());
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task StopCoreAsync(string macAddress)
    {
        VirtualEsp32SimulatorService? instance;
        lock (sync) instances.TryGetValue(macAddress, out instance);
        if (instance is null) return;

        try
        {
            await instance.DisposeAsync();
        }
        finally
        {
            if (!instance.IsStarted)
            {
                instance.StateChanged -= InstanceStateChanged;
                lock (sync) instances.Remove(macAddress);
                StateChanged?.Invoke();
            }
        }
    }

    private async Task StopManyAsync(IEnumerable<string> macAddresses)
    {
        var errors = new List<Exception>();
        foreach (string macAddress in macAddresses)
        {
            try
            {
                await StopCoreAsync(macAddress);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Could not stop virtual ESP32 {MacAddress}.", macAddress);
                errors.Add(exception);
            }
        }
        if (errors.Count > 0) throw new AggregateException("Could not stop all virtual ESP32 controllers.", errors);
    }

    private void InstanceStateChanged() => StateChanged?.Invoke();

    public async ValueTask DisposeAsync()
    {
        await gate.WaitAsync();
        try
        {
            await StopManyAsync(Instances.Select(item => item.MacAddress).ToArray());
        }
        finally
        {
            gate.Release();
        }
    }
}
