using System.Security.Cryptography;
using System.Text;

namespace Skua.Core.Utils;

/// <summary>
/// Protects local secrets with Windows DPAPI for the current user. The legacy AES format is read only so existing
/// account settings can be migrated the next time settings are saved.
/// </summary>
public static class CryptoUtils
{
    private const string ProtectedPrefix = "dpapi:";
    private const string LegacyPrefix = "enc:";
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("VibeSkua.Settings.v2");
    private static readonly byte[] LegacySalt = { 0x49, 0x76, 0x61, 0x6e, 0x20, 0x4d, 0x65, 0x64, 0x76, 0x65, 0x64, 0x65, 0x76 };

    public static string Encrypt(string plainText)
    {
        if (string.IsNullOrEmpty(plainText))
            return plainText;
        if (plainText.StartsWith(ProtectedPrefix, StringComparison.Ordinal))
            return plainText;
        if (plainText.StartsWith(LegacyPrefix, StringComparison.Ordinal))
            plainText = DecryptLegacy(plainText);

        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("VibeSkua secret protection requires Windows DPAPI.");
        try
        {
            byte[] protectedBytes = ProtectedData.Protect(
                Encoding.UTF8.GetBytes(plainText), Entropy, DataProtectionScope.CurrentUser);
            return ProtectedPrefix + Convert.ToBase64String(protectedBytes);
        }
        catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException)
        {
            throw new CryptographicException("Could not protect the VibeSkua secret with Windows DPAPI.", ex);
        }
    }

    public static string Decrypt(string cipherText)
    {
        if (string.IsNullOrEmpty(cipherText))
            return cipherText;
        if (cipherText.StartsWith(LegacyPrefix, StringComparison.Ordinal))
            return DecryptLegacy(cipherText);
        if (!cipherText.StartsWith(ProtectedPrefix, StringComparison.Ordinal))
            return cipherText;

        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("VibeSkua secret protection requires Windows DPAPI.");
        try
        {
            byte[] protectedBytes = Convert.FromBase64String(cipherText[ProtectedPrefix.Length..]);
            byte[] plainBytes = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plainBytes);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or PlatformNotSupportedException)
        {
            throw new CryptographicException("Could not unprotect the VibeSkua secret for the current Windows user.", ex);
        }
    }

    private static string DecryptLegacy(string cipherText)
    {
        try
        {
            string machineName = Environment.MachineName ?? "UnknownMachine";
            string userName = Environment.UserName ?? "UnknownUser";
            byte[] key = Rfc2898DeriveBytes.Pbkdf2(
                $"{machineName}-{userName}-SkuaSecureKey", LegacySalt, 10000, HashAlgorithmName.SHA256, 32);
            byte[] iv = Rfc2898DeriveBytes.Pbkdf2(
                "SkuaStaticIV-DoNotChange", LegacySalt, 10000, HashAlgorithmName.SHA256, 16);
            byte[] cipherBytes = Convert.FromBase64String(cipherText[LegacyPrefix.Length..]);

            using Aes aes = Aes.Create();
            aes.Key = key;
            aes.IV = iv;
            using ICryptoTransform decryptor = aes.CreateDecryptor();
            using MemoryStream input = new(cipherBytes);
            using CryptoStream crypto = new(input, decryptor, CryptoStreamMode.Read);
            using StreamReader reader = new(crypto, Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            throw new CryptographicException("Could not migrate a legacy VibeSkua secret.", ex);
        }
    }
}
