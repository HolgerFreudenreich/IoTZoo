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

using IotZoo.Services;

namespace UnitTests;

public class PasswordEncryptionKeyStoreTests
{
    [Fact]
    public void GeneratedKeyIsSavedInPersistentDirectoryAndReused()
    {
        using var temp = new TemporaryDirectory();
        var dataDirectory = Path.Combine(temp.Path, "Data");
        var legacyPath = Path.Combine(temp.Path, "MqttPasswordEncryptionKey.txt");

        var firstKey = PasswordEncryptionKeyStore.GetOrCreate(dataDirectory, legacyPath);
        var secondKey = PasswordEncryptionKeyStore.GetOrCreate(dataDirectory, legacyPath);

        Assert.Equal(firstKey, secondKey);
        Assert.Equal(firstKey, File.ReadAllText(Path.Combine(dataDirectory, "MqttPasswordEncryptionKey.txt")));
        Assert.Equal(32, Convert.FromBase64String(firstKey).Length);
    }

    [Fact]
    public void ExistingLegacyKeyIsCopiedToPersistentDirectory()
    {
        using var temp = new TemporaryDirectory();
        var dataDirectory = Path.Combine(temp.Path, "Data");
        var legacyPath = Path.Combine(temp.Path, "MqttPasswordEncryptionKey.txt");
        var legacyKey = Convert.ToBase64String(Enumerable.Range(1, 32).Select(value => (byte)value).ToArray());
        var encryptedPassword = Infrastructure.PasswordEncryptor.Encrypt("saved-password", legacyKey);
        File.WriteAllText(legacyPath, legacyKey);

        var key = PasswordEncryptionKeyStore.GetOrCreate(dataDirectory, legacyPath);

        Assert.Equal(legacyKey, key);
        Assert.Equal("saved-password", Infrastructure.PasswordEncryptor.Decrypt(encryptedPassword, key));
        Assert.Equal(legacyKey, File.ReadAllText(Path.Combine(dataDirectory, "MqttPasswordEncryptionKey.txt")));
    }

    [Fact]
    public void ExistingPersistentKeyIsNotReplacedByLegacyKey()
    {
        using var temp = new TemporaryDirectory();
        var dataDirectory = Path.Combine(temp.Path, "Data");
        Directory.CreateDirectory(dataDirectory);
        var persistentPath = Path.Combine(dataDirectory, "MqttPasswordEncryptionKey.txt");
        var legacyPath = Path.Combine(temp.Path, "MqttPasswordEncryptionKey.txt");
        var persistentKey = Convert.ToBase64String(Enumerable.Range(1, 32).Select(value => (byte)value).ToArray());
        var legacyKey = Convert.ToBase64String(Enumerable.Range(2, 32).Select(value => (byte)value).ToArray());
        File.WriteAllText(persistentPath, persistentKey);
        File.WriteAllText(legacyPath, legacyKey);

        var key = PasswordEncryptionKeyStore.GetOrCreate(dataDirectory, legacyPath);

        Assert.Equal(persistentKey, key);
        Assert.Equal(persistentKey, File.ReadAllText(persistentPath));
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "PasswordKeyTests-" + Guid.NewGuid().ToString("N"));

        public TemporaryDirectory() => Directory.CreateDirectory(Path);

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
