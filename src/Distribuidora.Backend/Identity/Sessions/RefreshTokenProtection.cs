using System.Security.Cryptography;
using System.Text;

namespace Distribuidora.Backend.Identity.Sessions;

public interface IRefreshTokenGenerator
{
    string Generate();
}

public sealed class CryptographicRefreshTokenGenerator : IRefreshTokenGenerator
{
    public string Generate()
    {
        return Base64Url.Encode(RandomNumberGenerator.GetBytes(32));
    }
}

public interface IRefreshTokenHasher
{
    byte[] Hash(string refreshToken);
}

public sealed class Sha256RefreshTokenHasher : IRefreshTokenHasher
{
    public byte[] Hash(string refreshToken)
    {
        return SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken));
    }
}

internal static class Base64Url
{
    public static string Encode(byte[] bytes)
    {
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }
}