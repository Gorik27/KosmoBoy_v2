using System.Security.Cryptography;
using System.Text;

namespace KosmoBoy.Sim;

/// <summary>
/// Короткий хеш канонической формы: SHA-256, старшие 64 бита, 16 hex-цифр.
/// Хеш не зависит от культуры, машины и порядка перечисления: он считается по тексту.
/// </summary>
internal static class Hashing
{
    public static string Short(string canonicalText)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(canonicalText));
        return Convert.ToHexStringLower(digest.AsSpan(0, 8));
    }
}
