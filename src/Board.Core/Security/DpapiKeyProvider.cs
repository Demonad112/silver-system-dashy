using System.Security.Cryptography;

namespace Board.Core.Security;

/// <summary>
/// 256-bit random key wrapped with DPAPI (current-user scope) and stored in a file,
/// by default under %LOCALAPPDATA%\Board. Windows only.
/// </summary>
public sealed class DpapiKeyProvider : IKeyProvider
{
    private static readonly byte[] Entropy = "board.store.key.v1"u8.ToArray();
    private readonly string _path;

    public DpapiKeyProvider(string? path = null)
    {
        _path = path ?? DefaultPath();
    }

    public static string DefaultPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Board",
        "store.key");

    public byte[] GetOrCreateKey()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("DpapiKeyProvider requires Windows; use another IKeyProvider.");
        }

        if (File.Exists(_path))
        {
            var wrapped = File.ReadAllBytes(_path);
            var key = ProtectedData.Unprotect(wrapped, Entropy, DataProtectionScope.CurrentUser);
            if (key.Length != IKeyProvider.KeyLength)
            {
                throw new CryptographicException("Stored key has unexpected length.");
            }

            return key;
        }

        var fresh = RandomNumberGenerator.GetBytes(IKeyProvider.KeyLength);
        var protectedBytes = ProtectedData.Protect(fresh, Entropy, DataProtectionScope.CurrentUser);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var tmp = _path + ".tmp";
        File.WriteAllBytes(tmp, protectedBytes);
        File.Move(tmp, _path, overwrite: false);
        return fresh;
    }
}
