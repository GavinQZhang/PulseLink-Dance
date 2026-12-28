using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using UnityEngine;
using ZXing;
using ZXing.QrCode;
using ZXing.QrCode.Internal;

namespace PulseLink.UnityRuntime
{
    internal static class PairingQr
    {
        public const int Port = 19740;
        const int QuietZone = 4;

        public static string Payload(IPAddress address, int port, string pin)
        {
            if (!IsUnicast(address) || port != Port || pin == null || pin.Length != 6 || pin.Any(c => c < '0' || c > '9')) return null;
            return "pulselink://pair?v=1&ip=" + address + "&port=" + port.ToString(CultureInfo.InvariantCulture) + "&pin=" + pin;
        }

        static bool IsUnicast(IPAddress address)
        {
            if (address == null || address.AddressFamily != AddressFamily.InterNetwork) return false;
            byte first = address.GetAddressBytes()[0];
            return first != 0 && first != 127 && first < 224;
        }

        public static Texture2D MakeTexture(string payload)
        {
            // Request the encoder's natural module size. The four-module quiet zone is part of the texture.
            var grid = new QRCodeWriter().encode(payload, BarcodeFormat.QR_CODE, 0, 0,
                new Dictionary<EncodeHintType, object> { [EncodeHintType.MARGIN] = QuietZone, [EncodeHintType.ERROR_CORRECTION] = ErrorCorrectionLevel.M });
            var pixels = new Color32[grid.Width * grid.Height];
            var black = new Color32(0, 0, 0, 255);
            var white = new Color32(255, 255, 255, 255);
            for (int y = 0; y < grid.Height; y++)
                for (int x = 0; x < grid.Width; x++)
                    pixels[(grid.Height - 1 - y) * grid.Width + x] = grid[x, y] ? black : white;
            var texture = new Texture2D(grid.Width, grid.Height, TextureFormat.RGBA32, false)
            { name = "PulseLink pairing QR", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            texture.SetPixels32(pixels);
            texture.Apply();
            return texture;
        }

        internal sealed class Endpoint
        {
            public readonly IPAddress Address;
            public readonly string Label;
            public readonly int Priority;
            public Endpoint(IPAddress address, string adapter, int priority)
            {
                Address = address;
                Label = address + " · " + adapter;
                Priority = priority;
            }
        }

        public static Endpoint[] LocalEndpoints()
        {
            var result = new List<Endpoint>();
            NetworkInterface[] adapters;
            try { adapters = NetworkInterface.GetAllNetworkInterfaces(); }
            catch (System.Exception) { return result.ToArray(); }
            foreach (var adapter in adapters)
            {
                try
                {
                    if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    string name = string.IsNullOrWhiteSpace(adapter.Name) ? "网卡" : adapter.Name;
                    string description = (name + " " + adapter.Description).ToLowerInvariant();
                    bool virtualLink = adapter.NetworkInterfaceType == NetworkInterfaceType.Tunnel || adapter.NetworkInterfaceType == NetworkInterfaceType.Ppp ||
                        new[] { "virtual", "vpn", "vethernet", "hyper-v", "vmware", "virtualbox", "wsl", "wireguard", "tailscale", "zerotier" }.Any(description.Contains);
                    var properties = adapter.GetIPProperties();
                    bool hasGateway = properties.GatewayAddresses.Any(gateway => IsUnicast(gateway.Address));
                    int priority = virtualLink ? 30 : hasGateway ? 0 : 10;
                    if (adapter.NetworkInterfaceType != NetworkInterfaceType.Wireless80211 && adapter.NetworkInterfaceType != NetworkInterfaceType.Ethernet) priority += 3;
                    foreach (var entry in properties.UnicastAddresses)
                    {
                        IPAddress address = entry.Address;
                        if (!IsUnicast(address)) continue;
                        byte[] bytes = address.GetAddressBytes();
                        bool linkLocal = bytes[0] == 169 && bytes[1] == 254;
                        result.Add(new Endpoint(address, name, priority + (linkLocal ? 50 : 0)));
                    }
                }
                catch (System.Exception) { /* A single broken adapter must not hide the other choices. */ }
            }
            return result.OrderBy(endpoint => endpoint.Priority).ThenBy(endpoint => endpoint.Label, System.StringComparer.Ordinal)
                .GroupBy(endpoint => endpoint.Address).Select(group => group.First()).ToArray();
        }
    }
}
