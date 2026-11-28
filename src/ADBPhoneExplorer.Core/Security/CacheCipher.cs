using System.Security.Cryptography;
using System.Text;
using ADBPhoneExplorer.Core.Settings;

namespace ADBPhoneExplorer.Core.Security;

/// <summary>
/// Simple encryption for the local photo cache: AES-GCM with a user-bound key.
/// On Windows the key is protected by DPAPI (<c>ProtectedData</c>, current user); on Linux
/// the key lives in a file with 0600 permissions inside the settings folder (there is no
/// Secret Service binding in the base .NET libraries).
/// </summary>
public static class CacheCipher
{
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("ADBPE1");

    private const int NonceSize = 12;
    private const int TagSize = 16;

    private static readonly object Sync = new();
    private static byte[]? _key;

    /// <summary>Path of the key file (next to settings.json, so deleting settings removes it too).</summary>
    public static string KeyFilePath => Path.Combine(SettingsStore.DefaultDirectory, "cache.key");

    /// <summary>Encrypts bytes for the cache.</summary>
    public static byte[] Encrypt(byte[] plain)
    {
        var key = GetKey();
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSize];

        using (var aes = new AesGcm(key, TagSize))
        {
            aes.Encrypt(nonce, plain, cipher, tag);
        }

        var result = new byte[Magic.Length + NonceSize + TagSize + cipher.Length];
        Magic.CopyTo(result, 0);
        nonce.CopyTo(result, Magic.Length);
        tag.CopyTo(result, Magic.Length + NonceSize);
        cipher.CopyTo(result, Magic.Length + NonceSize + TagSize);
        return result;
    }

    /// <summary>Decrypts cache bytes; plaintext (old cache written before encryption) is returned as is.</summary>
    public static byte[] Decrypt(byte[] data)
    {
        if (data.Length < Magic.Length + NonceSize + TagSize ||
            !data.AsSpan(0, Magic.Length).SequenceEqual(Magic))
        {
            return data;
        }

        var key = GetKey();
        var nonce = data.AsSpan(Magic.Length, NonceSize);
        var tag = data.AsSpan(Magic.Length + NonceSize, TagSize);
        var cipher = data.AsSpan(Magic.Length + NonceSize + TagSize);
        var plain = new byte[cipher.Length];

        using (var aes = new AesGcm(key, TagSize))
        {
            aes.Decrypt(nonce, cipher, tag, plain);
        }

        return plain;
    }

    private static byte[] GetKey()
    {
        lock (Sync)
        {
            return _key ??= LoadOrCreateKey();
        }
    }

    private static byte[] LoadOrCreateKey()
    {
        var path = KeyFilePath;

        try
        {
            if (File.Exists(path))
            {
                return Unprotect(File.ReadAllBytes(path));
            }

            var key = RandomNumberGenerator.GetBytes(32);
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllBytes(path, Protect(key));

            if (!OperatingSystem.IsWindows())
            {
                try
                {
                    // Only the owner may read the key file.
                    File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }
                catch (Exception)
                {
                    // Non-POSIX file systems: permissions are not supported.
                }
            }

            return key;
        }
        catch (Exception)
        {
            // No writable key file — use an ephemeral key (the cache will not survive a restart).
            return RandomNumberGenerator.GetBytes(32);
        }
    }

    private static byte[] Protect(byte[] key)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                return ProtectedData.Protect(key, null, DataProtectionScope.CurrentUser);
            }
            catch (Exception)
            {
                return key;
            }
        }

        return key;
    }

    private static byte[] Unprotect(byte[] data)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                return ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
            }
            catch (Exception)
            {
                return data;
            }
        }

        return data;
    }
}
