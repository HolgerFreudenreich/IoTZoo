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

using Domain.Interfaces.Crud;
using Domain.Pocos;
using Infrastructure;
using IotZoo.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Moq;
using System.Text.Json;

namespace UnitTests;

public class AiProviderSettingsServiceTests
{
    private const string Secret = "sk-test-secret";
    private static readonly string encryptionKey = Convert.ToBase64String(new byte[32]);

    private readonly Mock<ISettingsCrudService> settingsMock = new(MockBehavior.Strict);
    private Setting? stored;

    public AiProviderSettingsServiceTests()
    {
        settingsMock.Setup(x => x.GetSetting(AiProviderSettingsService.Category, AiProviderSettingsService.Key))
                    .ReturnsAsync(() => stored);
        settingsMock.Setup(x => x.Insert(It.IsAny<Setting>())).Callback<Setting>(setting =>
        {
            setting.SettingId = 7;
            stored = setting;
        }).ReturnsAsync(1);
        settingsMock.Setup(x => x.Update(It.IsAny<Setting>())).Callback<Setting>(setting => stored = setting).ReturnsAsync(1);
    }

    private AiProviderSettingsService CreateService(Dictionary<string, string?>? configuration = null, string? key = null) =>
        new(new ConfigurationBuilder().AddInMemoryCollection(configuration ?? []).Build(),
            settingsMock.Object,
            Options.Create(new AppSettings { MqttPasswordEncryptionKey = key ?? encryptionKey }));

    private static AiProviderSettings Valid() => new() { Endpoint = "https://ai.example.com/v1", Model = "model-a", ApiKey = Secret };

    private static Dictionary<string, string?> FullConfiguration() => new()
    {
        ["AiProjectPlanner:Endpoint"] = "https://env.example.com/v1",
        ["AiProjectPlanner:Model"] = "env-model",
        ["AiProjectPlanner:ApiKey"] = "env-key"
    };

    [Fact]
    public async Task SaveInsertsOneSettingWithEncryptedApiKey()
    {
        await CreateService().SaveAsync(Valid());

        settingsMock.Verify(x => x.Insert(It.IsAny<Setting>()), Times.Once);
        Assert.NotNull(stored);
        Assert.DoesNotContain(Secret, stored.SettingValue);
        using var json = JsonDocument.Parse(stored.SettingValue);
        Assert.Equal("https://ai.example.com/v1", json.RootElement.GetProperty("Endpoint").GetString());
        Assert.Equal("model-a", json.RootElement.GetProperty("Model").GetString());
        Assert.Equal(Secret, PasswordEncryptor.Decrypt(json.RootElement.GetProperty("ApiKey").GetString()!, encryptionKey));
    }

    [Fact]
    public async Task SaveUpdatesExistingSettingAndLoadPrefersItOverConfiguration()
    {
        var service = CreateService(FullConfiguration());
        await service.SaveAsync(Valid());
        var changed = Valid();
        changed.Model = "model-b";
        changed.ApiKey = "sk-new";

        await service.SaveAsync(changed);
        var loaded = await service.LoadAsync();

        settingsMock.Verify(x => x.Insert(It.IsAny<Setting>()), Times.Once);
        settingsMock.Verify(x => x.Update(It.Is<Setting>(setting => setting.SettingId == 7)), Times.Once);
        Assert.Equal(("https://ai.example.com/v1", "model-b", "sk-new"), (loaded.Endpoint, loaded.Model, loaded.ApiKey));
        Assert.Equal("sk-new", changed.ApiKey);
    }

    [Fact]
    public async Task TimeoutIsPersistedAndLegacySettingsUseDefault()
    {
        var service = CreateService();
        var settings = Valid();
        settings.TimeoutSeconds = 17;
        await service.SaveAsync(settings);
        Assert.Equal(17, (await service.LoadAsync()).TimeoutSeconds);
        stored = StoredSetting(JsonSerializer.Serialize(new { Endpoint = settings.Endpoint, Model = settings.Model, ApiKey = PasswordEncryptor.Encrypt(Secret, encryptionKey) }));
        Assert.Equal(240, (await service.LoadAsync()).TimeoutSeconds);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(86401)]
    public async Task RejectsOutOfRangeTimeout(int seconds)
    {
        var settings = Valid();
        settings.TimeoutSeconds = seconds;
        await Assert.ThrowsAsync<AiProviderSettingsException>(() => CreateService().SaveAsync(settings));
    }

    [Fact]
    public async Task LoadFallsBackToConfiguration()
    {
        var loaded = await CreateService(FullConfiguration()).LoadAsync();

        Assert.Equal(("https://env.example.com/v1", "env-model", "env-key"), (loaded.Endpoint, loaded.Model, loaded.ApiKey));
    }

    [Fact]
    public async Task LoadWithoutAnyConfigurationReturnsEmptyFields()
    {
        var loaded = await CreateService().LoadAsync();

        Assert.Equal(("", "", ""), (loaded.Endpoint, loaded.Model, loaded.ApiKey));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"Endpoint":"https://ai.example.com","Model":"m"}""")]
    [InlineData("""{"Endpoint":"https://ai.example.com","Model":"m","ApiKey":null}""")]
    [InlineData("""{"Endpoint":"https://ai.example.com","Model":"m","ApiKey":"sk-test-secret"}""")]
    public async Task LoadRejectsDefectiveEntryWithoutFallback(string value)
    {
        stored = StoredSetting(value);

        var exception = await Assert.ThrowsAsync<AiProviderSettingsException>(() => CreateService(FullConfiguration()).LoadAsync());

        Assert.DoesNotContain(Secret, exception.ToString());
    }

    [Theory]
    [InlineData("", "m")]
    [InlineData("https://ai.example.com", "")]
    [InlineData("http://ai.example.com", "m")]
    public async Task LoadRejectsPartialOrInvalidStoredValues(string endpoint, string model)
    {
        stored = StoredSetting(JsonSerializer.Serialize(new
        {
            Endpoint = endpoint,
            Model = model,
            ApiKey = PasswordEncryptor.Encrypt(Secret, encryptionKey)
        }));

        await Assert.ThrowsAsync<AiProviderSettingsException>(() => CreateService(FullConfiguration()).LoadAsync());
    }

    [Fact]
    public async Task LoadRejectsWrongEncryptionKey()
    {
        await CreateService().SaveAsync(Valid());
        var otherKey = Convert.ToBase64String(Enumerable.Repeat((byte)1, 32).ToArray());

        await Assert.ThrowsAsync<AiProviderSettingsException>(() => CreateService(key: otherKey).LoadAsync());
    }

    [Theory]
    [InlineData("", "m", "k")]
    [InlineData("https://ai.example.com", " ", "k")]
    [InlineData("https://ai.example.com", "Model\tgemma3:12b", "k")]
    [InlineData("https://ai.example.com", "gemma3:12b ", "k")]
    [InlineData("https://ai.example.com", "m", "")]
    [InlineData("https://ai.example.com", "m", "sk secret")]
    [InlineData("https://ai.example.com", "m", "sk\r\nsecret")]
    [InlineData("https://ai.example.com", "m", "schlüssel")]
    [InlineData("relative/path", "m", "k")]
    [InlineData("ftp://ai.example.com", "m", "k")]
    [InlineData("http://ai.example.com", "m", "k")]
    [InlineData("https://user:pw@ai.example.com", "m", "k")]
    public async Task SaveRejectsInvalidInputWithoutAccessingStorage(string endpoint, string model, string apiKey)
    {
        var settings = new AiProviderSettings { Endpoint = endpoint, Model = model, ApiKey = apiKey };

        await Assert.ThrowsAsync<AiProviderSettingsException>(() => CreateService().SaveAsync(settings));

        settingsMock.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("http://localhost:11434/v1")]
    [InlineData("http://127.0.0.1/v1")]
    [InlineData("http://[::1]/v1")]
    public async Task SaveAcceptsHttpLoopback(string endpoint)
    {
        var settings = Valid();
        settings.Endpoint = endpoint;

        await CreateService().SaveAsync(settings);

        Assert.NotNull(stored);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not base64")]
    [InlineData("c2hvcnQ=")]
    public async Task SaveRejectsInvalidEncryptionKey(string key)
    {
        await Assert.ThrowsAsync<AiProviderSettingsException>(() => CreateService(key: key).SaveAsync(Valid()));

        settingsMock.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveReportsUnsuccessfulWrite(bool exists)
    {
        stored = exists ? StoredSetting("defective") : null;
        settingsMock.Setup(x => x.Insert(It.IsAny<Setting>())).ReturnsAsync(0);
        settingsMock.Setup(x => x.Update(It.IsAny<Setting>())).ReturnsAsync(0);

        await Assert.ThrowsAsync<AiProviderSettingsException>(() => CreateService().SaveAsync(Valid()));
    }

    [Fact]
    public async Task StorageExceptionsAreReplacedWithoutDetails()
    {
        settingsMock.Setup(x => x.Insert(It.IsAny<Setting>())).ThrowsAsync(new InvalidOperationException(Secret));
        var saveException = await Assert.ThrowsAsync<AiProviderSettingsException>(() => CreateService().SaveAsync(Valid()));

        settingsMock.Setup(x => x.GetSetting(It.IsAny<string>(), It.IsAny<string>())).ThrowsAsync(new InvalidOperationException(Secret));
        var loadException = await Assert.ThrowsAsync<AiProviderSettingsException>(() => CreateService(FullConfiguration()).LoadAsync());

        Assert.DoesNotContain(Secret, saveException.ToString());
        Assert.DoesNotContain(Secret, loadException.ToString());
    }

    private static Setting StoredSetting(string value) => new()
    {
        SettingId = 7,
        Category = AiProviderSettingsService.Category,
        SettingKey = AiProviderSettingsService.Key,
        SettingValue = value
    };
}
