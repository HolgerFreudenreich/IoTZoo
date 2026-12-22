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
