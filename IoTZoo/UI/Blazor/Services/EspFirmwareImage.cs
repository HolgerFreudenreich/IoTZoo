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

using System.Buffers.Binary;
using System.Security.Cryptography;

namespace IotZoo.Services;

public static class EspFirmwareImage
{
    public static void Validate(ReadOnlySpan<byte> image, string boardType)
    {
        bool esp32 = boardType.Equals("esp32", StringComparison.OrdinalIgnoreCase);
        bool esp8266 = boardType.Equals("esp8266", StringComparison.OrdinalIgnoreCase);
        if (!esp32 && !esp8266)
            throw new InvalidDataException($"Firmware validation is not available for board type '{boardType}'.");

        int headerSize = esp32 ? 24 : 8;
        if (image.Length < headerSize || image.Length > EspOtaUploader.MaximumFirmwareSizeBytes || image[0] != 0xe9)
            throw new InvalidDataException("The file is not a valid ESP firmware image or its size is invalid.");
        int segmentCount = image[1];
        if (segmentCount is < 1 or > 16)
            throw new InvalidDataException("The firmware image has an invalid segment count.");
        if (esp32 && BinaryPrimitives.ReadUInt16LittleEndian(image.Slice(12, 2)) != 0)
            throw new InvalidDataException("The firmware image is not intended for an ESP32 DevKit.");
        if (esp32 && image[23] > 1)
            throw new InvalidDataException("The firmware image has an invalid hash marker.");

        int offset = headerSize;
        byte checksum = 0xef;
        for (int segment = 0; segment < segmentCount; segment++)
        {
            if (image.Length - offset < 8)
                throw new InvalidDataException("The firmware image has an incomplete segment header.");
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(image.Slice(offset + 4, 4));
            offset += 8;
            if (length == 0 || length > (uint)(image.Length - offset))
                throw new InvalidDataException("The firmware image has an incomplete or empty segment.");
            if (esp32 && segment == 0 && (length < 256 || BinaryPrimitives.ReadUInt32LittleEndian(image.Slice(offset, 4)) != 0xabcd5432))
                throw new InvalidDataException("The ESP32 image has no valid application descriptor; bootloaders are not suitable for OTA updates.");
            foreach (byte value in image.Slice(offset, (int)length)) checksum ^= value;
            offset += (int)length;
        }

        int checksumOffset = offset | 15;
        if (checksumOffset >= image.Length || image[checksumOffset] != checksum)
            throw new InvalidDataException("The firmware checksum is invalid or the file is incomplete.");
        int imageEnd = checksumOffset + 1;
        if (esp32 && image[23] == 1)
        {
            if (image.Length - imageEnd < 32 || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(image[..imageEnd]), image.Slice(imageEnd, 32)))
                throw new InvalidDataException("The firmware image SHA-256 hash is invalid or missing.");
        }
    }
}
