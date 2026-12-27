using System.Security.Cryptography;

namespace Fluxelier.Network;

/// <summary>Explicit pairing: address, certificate pin and random access key. Never log or persist this URI.</summary>
public sealed record NodeInvitation(string Host,int Port,string Key,string Fingerprint)
{
    public string PairingCode => $"{Key}/{Fingerprint}";
    public static NodeInvitation Pair(string host, int port, string code)
    {
        host = host.Trim(); code = code.Trim();
        if (Uri.CheckHostName(host) is not (UriHostNameType.IPv4 or UriHostNameType.Dns) ||
            host.Length > 253 || port is < 1 or > 65535)
            throw new FormatException("A pairing code needs the address of the computer. Type it, choose it from the list, or paste the whole invitation.");
        if (code.Length != 129 || code[64] != '/' || !code.Where((_, i) => i != 64).All(Uri.IsHexDigit))
            throw new FormatException("This is neither an invitation nor a pairing code. Copy it again on the node, under “This computer”.");
        return Parse($"vmix://{host}:{port}/{code}");
    }
    public override string ToString() => $"vmix://{Host}:{Port}/{Key}/{Fingerprint}";
    public static NodeInvitation Parse(string text)
    {
        if (text.Length > 1024 || !Uri.TryCreate(text.Trim(),UriKind.Absolute,out var uri) || uri.Scheme != "vmix" ||
            uri.Port is < 1 or > 65535 || uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0 ||
            uri.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4)) throw new FormatException("This invitation is not complete. Copy it again on the node.");
        var parts = uri.AbsolutePath.Split('/',StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || parts[0].Length != 64 || parts[1].Length != 64 || !parts.All(p => p.All(Uri.IsHexDigit)))
            throw new FormatException("This invitation is not complete. Copy it again on the node.");
        return new(uri.Host,uri.Port,parts[0].ToUpperInvariant(),parts[1].ToUpperInvariant());
    }
    internal static bool Matches(string? candidate,string expected)
    {
        if (candidate is null || candidate.Length != expected.Length) return false;
        return CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(candidate),System.Text.Encoding.UTF8.GetBytes(expected));
    }
}
