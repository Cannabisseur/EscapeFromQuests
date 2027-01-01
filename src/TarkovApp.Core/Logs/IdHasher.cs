using System.Security.Cryptography;
using System.Text;

namespace TarkovApp.Core;

/// <summary>
/// Replaces account, profile and server ids by salted hashes before anything leaves the reader,
/// and builds the event keys. A second account on this PC is another person's: its id is never kept.
/// </summary>
internal sealed class IdHasher(byte[] salt)
{
    public string Hash(string kind, string value)
    {
        var text = Encoding.UTF8.GetBytes(kind + "|" + value);
        var input = new byte[salt.Length + text.Length];
        salt.CopyTo(input, 0);
        text.CopyTo(input, salt.Length);
        return Convert.ToHexStringLower(SHA256.HashData(input).AsSpan(0, 16));
    }
}
