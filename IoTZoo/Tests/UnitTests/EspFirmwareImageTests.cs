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
using IotZoo.Services;

namespace UnitTests;

public class EspFirmwareImageTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Validate_AcceptsEsp32ApplicationWithValidChecksumAndOptionalHash(bool withHash)
    {
        var image = CreateEsp32Image(withHash);
        EspFirmwareImage.Validate(image, "esp32");
    }

    [Fact]
    public void Validate_RejectsInvalidMagicAndTruncatedImage()
    {
        var image = CreateEsp32Image(true);
        image[0] = 0;
        Assert.Throws<InvalidDataException>(() => EspFirmwareImage.Validate(image, "esp32"));
        image = CreateEsp32Image(true);
        var truncated = image[..^33];
        Assert.Throws<InvalidDataException>(() => EspFirmwareImage.Validate(truncated, "esp32"));
    }

    [Fact]
    public void Validate_RejectsCorruptChecksumAndHash()
    {
        var image = CreateEsp32Image(true);
        image[100] ^= 1;
        Assert.Throws<InvalidDataException>(() => EspFirmwareImage.Validate(image, "esp32"));
        image = CreateEsp32Image(true);
        image[^1] ^= 1;
        Assert.Throws<InvalidDataException>(() => EspFirmwareImage.Validate(image, "esp32"));
    }

    [Fact]
    public void Validate_RejectsBootloaderAndWrongChip()
    {
        var image = CreateEsp32Image(false);
        image[32] = 0;
        Assert.Throws<InvalidDataException>(() => EspFirmwareImage.Validate(image, "esp32"));
        image = CreateEsp32Image(false);
        image[12] = 9;
        Assert.Throws<InvalidDataException>(() => EspFirmwareImage.Validate(image, "esp32"));
    }

    [Fact]
    public void Validate_AcceptsEsp8266ImageAndRejectsUnsupportedBoard()
    {
        var image = new byte[32];
        image[0] = 0xe9;
        image[1] = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(12), 4);
        image[16] = 1;
        image[17] = 2;
        image[18] = 3;
        image[19] = 4;
        image[31] = (byte)(0xef ^ 1 ^ 2 ^ 3 ^ 4);
        EspFirmwareImage.Validate(image, "esp8266");
        Assert.Throws<InvalidDataException>(() => EspFirmwareImage.Validate(image, "unknown"));
    }

    internal static byte[] CreateEsp32Image(bool withHash)
    {
        const int segmentSize = 256;
        const int endOfSegments = 24 + 8 + segmentSize;
        int checksumOffset = endOfSegments | 15;
        var image = new byte[checksumOffset + 1 + (withHash ? 32 : 0)];
        image[0] = 0xe9;
        image[1] = 1;
        image[23] = withHash ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(28), segmentSize);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(32), 0xabcd5432);
        byte checksum = 0xef;
        foreach (var value in image.AsSpan(32, segmentSize)) checksum ^= value;
        image[checksumOffset] = checksum;
        if (withHash)
            SHA256.HashData(image.AsSpan(0, checksumOffset + 1)).CopyTo(image.AsSpan(checksumOffset + 1));
        return image;
    }
}
