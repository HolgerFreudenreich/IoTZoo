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
using Microsoft.Extensions.Options;
using System.Security.Cryptography;
using System.Text.Json;

namespace IotZoo.Services;

public sealed class AiProviderSettings
{
    public const int DefaultTimeoutSeconds = 240;

    public string Endpoint { get; set; } = string.Empty;

    public string Model { get; set; } = string.Empty;

    public string ApiKey { get; set; } = string.Empty;

    public int TimeoutSeconds { get; set; } = DefaultTimeoutSeconds;
}

/// <summary>
/// The message never contains the API key, the endpoint or the stored value.
/// </summary>
public sealed class AiProviderSettingsException(string message) : Exception(message);

/// <summary>
/// Persists the AI provider configuration as one setting; the API key is encrypted.
/// A stored setting takes precedence over <see cref="IConfiguration"/> as a whole.
/// <para>
/// <see cref="ISettingsCrudService.GetAllSettings"/> includes this setting. Callers which export or import settings
/// must protect it themselves (see <see cref="Category"/> and <see cref="Key"/>).
/// </para>
/// </summary>
public class AiProviderSettingsService(IConfiguration configuration,
                                       ISettingsCrudService settingsService,
                                       IOptions<AppSettings> appSettings)
{
    public const string Category = "AiProvider";
    public const string Key = "AiProviderSettings";

    /// <summary>
    /// Returns the stored settings, otherwise the unvalidated configuration values (empty if not configured).
    /// </summary>
    /// <exception cref="AiProviderSettingsException">The settings could not be read or the stored entry is defective.</exception>
    public async Task<AiProviderSettings> LoadAsync()
    {
        var setting = await GetStoredSettingAsync();
        if (setting == null)
        {
            string? configuredTimeout = configuration["AiProjectPlanner:TimeoutSeconds"];
            if (configuredTimeout is not null && (!int.TryParse(configuredTimeout, out int parsedTimeout) || parsedTimeout is < 1 or > 86400))
                throw new AiProviderSettingsException("AI timeout must be between 1 and 86400 seconds.");
            return new AiProviderSettings
            {
                Endpoint = configuration["AiProjectPlanner:Endpoint"] ?? string.Empty,
                Model = configuration["AiProjectPlanner:Model"] ?? string.Empty,
                ApiKey = configuration["AiProjectPlanner:ApiKey"] ?? string.Empty,
                TimeoutSeconds = configuredTimeout is null ? AiProviderSettings.DefaultTimeoutSeconds : int.Parse(configuredTimeout)
            };
        }

        AiProviderSettings settings;
        try
        {
            settings = JsonSerializer.Deserialize<AiProviderSettings>(setting.SettingValue) ?? throw DefectiveEntry();
            if (string.IsNullOrEmpty(settings.ApiKey))
            {
                throw DefectiveEntry();
            }

            settings.ApiKey = PasswordEncryptor.Decrypt(settings.ApiKey, appSettings.Value.MqttPasswordEncryptionKey);
        }
        catch (Exception exception) when (exception is JsonException or FormatException or CryptographicException or ArgumentException)
        {
            throw DefectiveEntry();
        }

        if (GetValidationError(settings) != null)
        {
            throw DefectiveEntry();
        }

        return settings;
    }

    /// <summary>
    /// Validates and stores the settings. A defective stored entry is overwritten.
    /// </summary>
    /// <exception cref="AiProviderSettingsException">The settings are invalid or could not be saved.</exception>
    public async Task SaveAsync(AiProviderSettings settings)
    {
        Validate(settings);

        string encryptedApiKey;
        try
        {
            encryptedApiKey = PasswordEncryptor.Encrypt(settings.ApiKey, appSettings.Value.MqttPasswordEncryptionKey);
        }
        catch (Exception exception) when (exception is FormatException or CryptographicException or ArgumentException)
        {
            throw new AiProviderSettingsException("The AI provider API key could not be encrypted. Check the configured encryption key.");
        }

        var existing = await GetStoredSettingAsync();
        var setting = new Setting
        {
            SettingId = existing?.SettingId ?? 0,
            Category = Category,
            SettingKey = Key,
            SettingValue = JsonSerializer.Serialize(new AiProviderSettings
            {
                Endpoint = settings.Endpoint,
                Model = settings.Model,
                ApiKey = encryptedApiKey,
                TimeoutSeconds = settings.TimeoutSeconds
            })
        };

        int rows;
        try
        {
            rows = existing == null ? await settingsService.Insert(setting) : await settingsService.Update(setting);
        }
        catch (Exception)
        {
            throw SaveFailed();
        }

        if (rows != 1)
        {
            throw SaveFailed();
        }
    }

    private async Task<Setting?> GetStoredSettingAsync()
    {
        try
        {
            return await settingsService.GetSetting(Category, Key);
        }
        catch (Exception)
        {
            throw new AiProviderSettingsException("The AI provider settings could not be read.");
        }
    }

    public static void Validate(AiProviderSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (GetValidationError(settings) is { } error)
            throw new AiProviderSettingsException(error);
    }

    private static string? GetValidationError(AiProviderSettings settings)
    {
        if (settings.TimeoutSeconds is < 1 or > 86400)
            return "AI timeout must be between 1 and 86400 seconds.";
        if (string.IsNullOrWhiteSpace(settings.Endpoint) || string.IsNullOrWhiteSpace(settings.Model) || string.IsNullOrWhiteSpace(settings.ApiKey))
        {
            return "Endpoint, Model and ApiKey are required.";
        }

        // Plain http would expose the API key, so it is only accepted for a local provider.
        if (!Uri.TryCreate(settings.Endpoint, UriKind.Absolute, out var endpoint)
            || !(endpoint.Scheme == Uri.UriSchemeHttps || (endpoint.Scheme == Uri.UriSchemeHttp && endpoint.IsLoopback))
            || endpoint.UserInfo.Length > 0)
        {
            return "Endpoint must be an absolute https URL (http only for localhost) without user information.";
        }

        if (settings.Model.Any(character => char.IsWhiteSpace(character) || char.IsControl(character)))
        {
            return "Model must be the model name only, without spaces, tabs or line breaks.";
        }

        if (settings.ApiKey.Any(character => character is < '!' or > '~'))
        {
            return "ApiKey contains invalid characters.";
        }

        return null;
    }

    private static AiProviderSettingsException DefectiveEntry() =>
        new("The stored AI provider settings are defective or cannot be decrypted. Save them again.");

    private static AiProviderSettingsException SaveFailed() => new("The AI provider settings could not be saved.");
}
