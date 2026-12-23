using System;
using System.Security.Cryptography;
using System.Text;

namespace CmdOps;

/// <summary>
/// Keeps secret commands (passwords, tokens) unreadable in commands.txt. Windows encrypts them with a key
/// tied to your user account (DPAPI), so the text in the file is useless to another user or on another PC,
/// and CmdOps never has a key of its own to lose or leak.
/// </summary>
public static class SecretBox
{
    /// <summary>What an encrypted value starts with in the file.</summary>
    public const string Prefix = "dpapi:";

    /// <summary>What is shown instead of a secret. Always the same length, so it gives nothing away.</summary>
    public const string Mask = "••••••••";

    // Mixed into the encryption so a value made for something else can't be passed off as one of ours.
    static readonly byte[] Purpose = Encoding.UTF8.GetBytes("CmdOps secret v1");

    public static bool IsProtected(string stored) => stored.StartsWith(Prefix, StringComparison.Ordinal);

    public static string Protect(string plain)
        => Prefix + Convert.ToBase64String(
            ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Purpose, DataProtectionScope.CurrentUser));

    /// <summary>
    /// The secret as it should be typed. False when Windows can't decrypt it: the file came from another
    /// PC or account, or the value was damaged. A value that was never encrypted (written by hand, not yet
    /// picked up by the app) is returned as it is.
    /// </summary>
    public static bool TryUnprotect(string stored, out string plain)
    {
        plain = stored;
        if (!IsProtected(stored)) return true;
        try
        {
            var bytes = ProtectedData.Unprotect(Convert.FromBase64String(stored.Substring(Prefix.Length)), Purpose,
                DataProtectionScope.CurrentUser);
            plain = Encoding.UTF8.GetString(bytes);
            return true;
        }
        catch (Exception e) when (e is CryptographicException || e is FormatException)
        {
            plain = "";
            return false;
        }
    }
}
