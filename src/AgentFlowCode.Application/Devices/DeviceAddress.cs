namespace AgentFlowCode.Application.Devices;

using System.Globalization;

/// <summary>Where a device answers: a URL, or a host with a port.</summary>
public static class DeviceAddress
{
    /// <summary>Host and port to knock at; null when the text is neither.</summary>
    public static (string Host, int Port)? Read(string address)
    {
        if (address.Contains("://", StringComparison.Ordinal))
        {
            return Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.UserInfo.Length == 0 && uri.Host.Length > 0 ? (uri.Host, uri.Port) : null;
        }

        var end = address.LastIndexOf(':');
        return end > 0 && int.TryParse(address[(end + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is > 0 and <= 65535
            && Uri.CheckHostName(address[..end].Trim('[', ']')) != UriHostNameType.Unknown ? (address[..end].Trim('[', ']'), port) : null;
    }

    /// <summary>The address of something on a device: a path counts from the device.</summary>
    public static string? On(string? device, string? address) =>
        device is null || (!string.IsNullOrEmpty(address) && !address.StartsWith('/')) ? address : device.TrimEnd('/') + address;

    /// <summary>The other way round: what is left when the device moves.</summary>
    public static string? Without(string? device, string? address) =>
        device is not null && address is not null && (address.Equals(device.TrimEnd('/'), StringComparison.OrdinalIgnoreCase) || address.StartsWith(device.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase))
            ? address[device.TrimEnd('/').Length..] : address;
}
