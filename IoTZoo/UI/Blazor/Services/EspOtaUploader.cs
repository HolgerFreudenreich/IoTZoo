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

namespace IotZoo.Services;

public sealed class EspOtaUploader
{
    public const int OtaPort = 8266;
    public const int OtaCallbackPort = 8267;
    public const int MaximumFirmwareSizeBytes = 8 * 1024 * 1024;
    private const string Password = "IotZoo";
    private static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(10);

    public async Task UploadAsync(string ipAddress, byte[] firmware, CancellationToken cancellationToken = default)
    {
        if (!IPAddress.TryParse(ipAddress, out var deviceAddress) || deviceAddress.AddressFamily != AddressFamily.InterNetwork)
        {
            throw new ArgumentException("The microcontroller must have a valid IPv4 address.", nameof(ipAddress));
        }
        if (firmware.Length == 0 || firmware.Length > MaximumFirmwareSizeBytes)
        {
            throw new ArgumentException($"Firmware must be between 1 byte and {MaximumFirmwareSizeBytes / 1024 / 1024} MB.", nameof(firmware));
        }

        var firmwareMd5 = Md5Hex(firmware);
        var timeoutStage = "the device's UDP response on port 8266";
        using var listener = new TcpListener(IPAddress.Any, OtaCallbackPort);
        listener.Start();
        try
        {
            using var udpClient = new UdpClient(AddressFamily.InterNetwork);
            using var udpTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            udpTimeout.CancelAfter(ResponseTimeout);

            var invitation = Encoding.ASCII.GetBytes($"0 {OtaCallbackPort} {firmware.Length} {firmwareMd5}\n");
            await udpClient.SendAsync(invitation, new IPEndPoint(deviceAddress, OtaPort), cancellationToken);
            var challengeResponse = await udpClient.ReceiveAsync(udpTimeout.Token);
            if (!challengeResponse.RemoteEndPoint.Address.Equals(deviceAddress) || challengeResponse.RemoteEndPoint.Port != OtaPort)
            {
                throw new IOException("Received an OTA response from an unexpected endpoint.");
            }

            var challenge = Encoding.ASCII.GetString(challengeResponse.Buffer).Trim();
            if (!challenge.StartsWith("AUTH ", StringComparison.Ordinal))
            {
                throw new IOException($"The microcontroller did not request OTA authentication: {challenge}");
            }

            var nonce = challenge[5..].Trim();
            if ((nonce.Length != 32 && nonce.Length != 64) || !nonce.All(Uri.IsHexDigit))
            {
                throw new IOException("The microcontroller sent an unsupported OTA authentication challenge.");
            }

            var clientNonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(nonce.Length / 2)).ToLowerInvariant();
            string authResponse;
            if (nonce.Length == 32)
            {
                var passwordHash = Md5Hex(Encoding.UTF8.GetBytes(Password));
                authResponse = Md5Hex(Encoding.ASCII.GetBytes($"{passwordHash}:{nonce}:{clientNonce}"));
            }
            else
            {
                var passwordHash = Sha256Hex(Encoding.UTF8.GetBytes(Password));
                var salt = Encoding.ASCII.GetBytes($"{nonce}:{clientNonce}");
                var derivedKey = Rfc2898DeriveBytes.Pbkdf2(Encoding.ASCII.GetBytes(passwordHash), salt, 10_000, HashAlgorithmName.SHA256, 32);
                var derivedKeyHex = Convert.ToHexString(derivedKey).ToLowerInvariant();
                authResponse = Sha256Hex(Encoding.ASCII.GetBytes($"{derivedKeyHex}:{nonce}:{clientNonce}"));
            }

            var authentication = Encoding.ASCII.GetBytes($"200 {clientNonce} {authResponse}\n");
            await udpClient.SendAsync(authentication, new IPEndPoint(deviceAddress, OtaPort), cancellationToken);

            timeoutStage = "the OTA authentication response";
            using var authTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            authTimeout.CancelAfter(ResponseTimeout);
            var authReply = await udpClient.ReceiveAsync(authTimeout.Token);
            var authResult = Encoding.ASCII.GetString(authReply.Buffer).Trim();
            if (!authReply.RemoteEndPoint.Address.Equals(deviceAddress) || authResult != "OK")
            {
                throw new IOException($"OTA authentication failed: {authResult}");
            }

            timeoutStage = "the device's TCP callback on port 8267";
            using var acceptTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            acceptTimeout.CancelAfter(TimeSpan.FromSeconds(20));
            using var deviceClient = await listener.AcceptTcpClientAsync(acceptTimeout.Token);
            if (deviceClient.Client.RemoteEndPoint is not IPEndPoint remoteEndpoint || !remoteEndpoint.Address.Equals(deviceAddress))
            {
                throw new IOException("The OTA data connection came from an unexpected endpoint.");
            }

            timeoutStage = "the firmware transfer or completion response";
            await TransferFirmwareAsync(deviceClient.GetStream(), firmware, cancellationToken);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            var guidance = timeoutStage switch
            {
                "the device's UDP response on port 8266" => "Check the device IP, that OTA is enabled in the running firmware, and that UDP port 8266 is reachable.",
                "the OTA authentication response" => "Check the device logs and that its OTA authentication protocol is supported.",
                "the device's TCP callback on port 8267" => "Allow inbound TCP port 8267 through the server firewall and publish/forward that port if IoTZoo runs in a container.",
                _ => "Check network stability and that the device has enough space for the firmware image."
            };
            throw new TimeoutException($"Timed out waiting for {timeoutStage}. {guidance}", exception);
        }
        finally
        {
            listener.Stop();
        }
    }

    private static async Task TransferFirmwareAsync(NetworkStream stream, byte[] firmware, CancellationToken cancellationToken)
    {
        const int chunkSize = 1460;
        var acknowledgement = new byte[64];
        var result = new StringBuilder();

        for (var offset = 0; offset < firmware.Length; offset += chunkSize)
        {
            var count = Math.Min(chunkSize, firmware.Length - offset);
            await stream.WriteAsync(firmware.AsMemory(offset, count), cancellationToken);

            using var ackTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            ackTimeout.CancelAfter(ResponseTimeout);
            var bytesRead = await stream.ReadAsync(acknowledgement.AsMemory(), ackTimeout.Token);
            if (bytesRead == 0)
            {
                throw new IOException("The microcontroller closed the OTA connection during transfer.");
            }

            if (ProcessAcknowledgement(result, acknowledgement, bytesRead))
            {
                if (offset + count != firmware.Length)
                {
                    throw new IOException("The microcontroller confirmed the OTA update before all firmware was sent.");
                }
                return;
            }
        }

        using var resultTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        resultTimeout.CancelAfter(TimeSpan.FromSeconds(60));
        while (true)
        {
            var bytesRead = await stream.ReadAsync(acknowledgement.AsMemory(), resultTimeout.Token);
            if (bytesRead == 0)
            {
                throw new IOException("The microcontroller did not confirm the OTA update.");
            }

            if (ProcessAcknowledgement(result, acknowledgement, bytesRead))
            {
                return;
            }
        }
    }

    private static bool ProcessAcknowledgement(StringBuilder result, byte[] buffer, int count)
    {
        result.Append(Encoding.ASCII.GetString(buffer, 0, count));
        var response = result.ToString();
        if (response.Contains('E'))
        {
            throw new IOException($"The microcontroller reported an OTA error: {response}");
        }
        if (response.Contains("OK", StringComparison.Ordinal))
        {
            return true;
        }
        if (response.Any(character => !char.IsAsciiDigit(character) && character != 'O'))
        {
            throw new IOException($"The microcontroller returned an invalid OTA acknowledgement: {response}");
        }
        if (result.Length > 64)
        {
            result.Remove(0, result.Length - 64);
        }
        return false;
    }

    private static string Md5Hex(byte[] value) => Convert.ToHexString(MD5.HashData(value)).ToLowerInvariant();
    private static string Sha256Hex(byte[] value) => Convert.ToHexString(SHA256.HashData(value)).ToLowerInvariant();
}
