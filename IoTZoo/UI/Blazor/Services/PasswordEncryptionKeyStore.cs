using System.Security.Cryptography;

namespace IotZoo.Services;

public static class PasswordEncryptionKeyStore
{
    private const string KeyFileName = "MqttPasswordEncryptionKey.txt";

    public static string GetOrCreate(string persistentDirectory, string legacyKeyPath)
    {
        Directory.CreateDirectory(persistentDirectory);
        var persistentKeyPath = Path.Combine(persistentDirectory, KeyFileName);
        if (File.Exists(persistentKeyPath))
            return File.ReadAllText(persistentKeyPath).Trim();

        if (File.Exists(legacyKeyPath))
        {
            File.Copy(legacyKeyPath, persistentKeyPath);
            return File.ReadAllText(persistentKeyPath).Trim();
        }

        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        File.WriteAllText(persistentKeyPath, key);
        return key;
    }
}
