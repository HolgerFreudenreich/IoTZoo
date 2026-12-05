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

using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using IotZoo.Services;

namespace UnitTests;

public class EspOtaUploaderTests
{
    [Theory]
    [InlineData(32)]
    [InlineData(64)]
    public async Task UploadAsync_AuthenticatesAndTransfersFirmware_ForBothOtaProtocols(int nonceLength)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var device = new UdpClient(new IPEndPoint(IPAddress.Loopback, EspOtaUploader.OtaPort));
        var firmware = Enumerable.Range(0, 3000).Select(i => (byte)(i % 251)).ToArray();
        var simulatedDevice = SimulateDeviceAsync(device, firmware, nonceLength, timeout.Token);

        await new EspOtaUploader().UploadAsync(IPAddress.Loopback.ToString(), firmware, timeout.Token);
        await simulatedDevice;
    }

    [Fact]
    public async Task UploadAsync_RejectsUnsupportedChallenge()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var device = new UdpClient(new IPEndPoint(IPAddress.Loopback, EspOtaUploader.OtaPort));
        var response = RespondWithInvalidChallengeAsync(device, timeout.Token);

        var exception = await Assert.ThrowsAsync<IOException>(() =>
            new EspOtaUploader().UploadAsync(IPAddress.Loopback.ToString(), new byte[] { 1 }, timeout.Token));
        Assert.Contains("unsupported OTA authentication challenge", exception.Message);
        await response;
    }

    private static async Task RespondWithInvalidChallengeAsync(UdpClient device, CancellationToken cancellationToken)
    {
        var invitation = await device.ReceiveAsync(cancellationToken);
        await device.SendAsync(Encoding.ASCII.GetBytes("AUTH invalid"), invitation.RemoteEndPoint, cancellationToken);
    }

    private static async Task SimulateDeviceAsync(UdpClient device, byte[] firmware, int nonceLength, CancellationToken cancellationToken)
    {
        var invitation = await device.ReceiveAsync(cancellationToken);
        var parts = Encoding.ASCII.GetString(invitation.Buffer).Trim().Split(' ');
        Assert.Equal("0", parts[0]);
        Assert.Equal(EspOtaUploader.OtaCallbackPort.ToString(), parts[1]);
        Assert.Equal(firmware.Length.ToString(), parts[2]);
        Assert.Equal(Hex(MD5.HashData(firmware)), parts[3]);

        var nonce = new string('a', nonceLength);
        await device.SendAsync(Encoding.ASCII.GetBytes($"AUTH {nonce}"), invitation.RemoteEndPoint, cancellationToken);
        var auth = await device.ReceiveAsync(cancellationToken);
        var authParts = Encoding.ASCII.GetString(auth.Buffer).Trim().Split(' ');
        Assert.Equal("200", authParts[0]);
        Assert.Equal(nonceLength, authParts[1].Length);
        var passwordBytes = Encoding.UTF8.GetBytes("IotZoo");
        string expected;
        if (nonceLength == 32)
        {
            var passwordHash = Hex(MD5.HashData(passwordBytes));
            expected = Hex(MD5.HashData(Encoding.ASCII.GetBytes($"{passwordHash}:{nonce}:{authParts[1]}")));
        }
        else
        {
            var passwordHash = Hex(SHA256.HashData(passwordBytes));
            var salt = Encoding.ASCII.GetBytes($"{nonce}:{authParts[1]}");
            var key = Rfc2898DeriveBytes.Pbkdf2(Encoding.ASCII.GetBytes(passwordHash), salt, 10_000, HashAlgorithmName.SHA256, 32);
            expected = Hex(SHA256.HashData(Encoding.ASCII.GetBytes($"{Hex(key)}:{nonce}:{authParts[1]}")));
        }
        Assert.Equal(expected, authParts[2]);
        await device.SendAsync(Encoding.ASCII.GetBytes("OK"), auth.RemoteEndPoint, cancellationToken);

        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, EspOtaUploader.OtaCallbackPort, cancellationToken);
        var stream = tcp.GetStream();
        var received = new byte[firmware.Length];
        var offset = 0;
        while (offset < received.Length)
        {
            var count = Math.Min(1460, received.Length - offset);
            await stream.ReadExactlyAsync(received.AsMemory(offset, count), cancellationToken);
            offset += count;
            // ArduinoOTA may acknowledge a partial TCP read rather than a whole sent chunk.
            await stream.WriteAsync(Encoding.ASCII.GetBytes(count == 1460 ? "730" : count.ToString()), cancellationToken);
        }
        await stream.WriteAsync(Encoding.ASCII.GetBytes("OK"), cancellationToken);
        Assert.Equal(firmware, received);
    }

    private static string Hex(byte[] value) => Convert.ToHexString(value).ToLowerInvariant();
}
