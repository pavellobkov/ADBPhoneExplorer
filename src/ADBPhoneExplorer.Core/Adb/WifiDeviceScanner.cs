using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace ADBPhoneExplorer.Core.Adb;

/// <summary>
/// Finds Android phones that listen for ADB over Wi-Fi on the local network.
/// </summary>
/// <remarks>
/// adb itself does not look for phones: a device appears in <c>adb devices</c> only after
/// <c>adb connect host:port</c> has been executed, and it disappears as soon as the phone leaves
/// the network. So a phone that came back to Wi-Fi has to be connected again — this scanner finds
/// its address by trying the ADB port on the addresses of the local network.
/// </remarks>
public static class WifiDeviceScanner
{
    /// <summary>Default ADB port used by "adb tcpip".</summary>
    public const int DefaultPort = 5555;

    /// <summary>How many addresses are probed at the same time.</summary>
    private const int Parallelism = 64;

    /// <summary>Timeout of a single TCP probe.</summary>
    private const int ProbeTimeoutMs = 400;

    /// <summary>
    /// Addresses worth probing: the hosts of the IPv4 network(s) the computer is connected to.
    /// Network and broadcast addresses are skipped, at most 254 hosts per network.
    /// </summary>
    public static IReadOnlyList<string> CandidateAddresses()
    {
        var result = new List<string>();

        foreach (var network in LocalNetworks())
        {
            var bytes = network.Address.GetAddressBytes();
            var mask = network.Mask.GetAddressBytes();
            var networkBytes = new byte[4];
            for (var index = 0; index < 4; index++)
            {
                networkBytes[index] = (byte)(bytes[index] & mask[index]);
            }

            // Only the last octet is scanned: a /24 network is what home Wi-Fi uses, and a bigger
            // scan would be slow and pointless.
            for (var host = 1; host < 255; host++)
            {
                var candidate = new byte[4];
                Array.Copy(networkBytes, candidate, 3);
                candidate[3] = (byte)host;

                var address = new IPAddress(candidate).ToString();
                if (!result.Contains(address, StringComparer.Ordinal))
                {
                    result.Add(address);
                }
            }
        }

        return result;
    }

    /// <summary>The IPv4 networks of the active network interfaces.</summary>
    public static IReadOnlyList<(IPAddress Address, IPAddress Mask)> LocalNetworks()
    {
        var result = new List<(IPAddress, IPAddress)>();

        try
        {
            foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (!IsPhysicalLan(networkInterface))
                {
                    continue;
                }

                foreach (var unicast in networkInterface.GetIPProperties().UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork
                        || unicast.IPv4Mask is null
                        || unicast.IPv4Mask.ToString() == "0.0.0.0")
                    {
                        continue;
                    }

                    result.Add((unicast.Address, unicast.IPv4Mask));
                }
            }
        }
        catch (Exception)
        {
            // No network information available — the scan simply finds nothing.
        }

        return result;
    }

    /// <summary>
    /// Probes the local network for open ADB ports and returns the addresses that answered.
    /// </summary>
    /// <param name="port">ADB port (5555 by default).</param>
    /// <param name="progress">Reported as (done, total) while the scan runs.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public static async Task<IReadOnlyList<string>> ScanAsync(
        int port = DefaultPort,
        IProgress<(int Done, int Total)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var candidates = CandidateAddresses();
        if (candidates.Count == 0)
        {
            return Array.Empty<string>();
        }

        var found = new List<string>();
        var done = 0;
        using var gate = new SemaphoreSlim(Parallelism);

        var tasks = candidates.Select(async address =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (await IsPortOpenAsync(address, port, cancellationToken).ConfigureAwait(false))
                {
                    lock (found)
                    {
                        found.Add($"{address}:{port}");
                    }
                }
            }
            finally
            {
                gate.Release();
                var finished = Interlocked.Increment(ref done);
                progress?.Report((finished, candidates.Count));
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
        return found;
    }

    /// <summary>
    /// The interface must be a real local network: tunnels (VPN), docker/veth bridges and loopback
    /// answer on every address and would produce hundreds of fake "phones".
    /// </summary>
    internal static bool IsPhysicalLan(NetworkInterface networkInterface)
    {
        if (networkInterface.OperationalStatus != OperationalStatus.Up)
        {
            return false;
        }

        switch (networkInterface.NetworkInterfaceType)
        {
            case NetworkInterfaceType.Loopback:
            case NetworkInterfaceType.Tunnel:
                return false;
        }

        var name = networkInterface.Name;
        foreach (var prefix in new[] { "tun", "tap", "ppp", "wg", "docker", "veth", "br-", "virbr", "zt", "tailscale" })
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static async Task<bool> IsPortOpenAsync(string host, int port, CancellationToken cancellationToken)
    {
        using var client = new TcpClient();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ProbeTimeoutMs);

        try
        {
            await client.ConnectAsync(host, port, timeout.Token).ConfigureAwait(false);
            return client.Connected;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }
}
