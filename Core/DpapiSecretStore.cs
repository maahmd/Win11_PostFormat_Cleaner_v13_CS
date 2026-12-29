using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Win11Cleaner.Core;

/// <summary>
/// Local Windows DPAPI credential vault bound strictly to the current Windows user and PC.
/// Secrets are encrypted before writing to Data\credentials.dpapi.json and are never included
/// in cloud backups, profiles, logs, or source code.
/// </summary>
public static class DpapiSecretStore
{
    public const string KeyGoogleClientId = "GoogleClientId";
    public const string KeyGoogleClientSecret = "GoogleClientSecret";
    public const string KeyGoogleRefreshToken = "GoogleRefreshToken";
    public const string KeyGitHubGistPat = "GitHubGistPat";

    private static readonly object SyncLock = new();
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Win11Cleaner.Vault.v14.MohamadSaad");
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static string GetSecret(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return "";
        lock (SyncLock)
        {
            try
            {
                var map = ReadMapUnsafe();
                if (!map.TryGetValue(key, out string? b64) || string.IsNullOrWhiteSpace(b64))
                    return "";

                byte[] encrypted = Convert.FromBase64String(b64);
                byte[] plain = ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(plain);
            }
            catch
            {
                // Foreign machine, corrupted blob, or new Windows profile after format — return empty gracefully.
                return "";
            }
        }
    }

    public static bool HasSecret(string key) => !string.IsNullOrWhiteSpace(GetSecret(key));

    public static void SetSecret(string key, string? plainValue)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        lock (SyncLock)
        {
            var map = ReadMapUnsafe();
            if (string.IsNullOrWhiteSpace(plainValue))
            {
                map.Remove(key);
            }
            else
            {
                byte[] plain = Encoding.UTF8.GetBytes(plainValue.Trim());
                byte[] encrypted = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
                map[key] = Convert.ToBase64String(encrypted);
            }
            WriteMapUnsafe(map);
        }
    }

    public static void DeleteSecret(string key) => SetSecret(key, null);

    public static void ClearGoogleCredentials()
    {
        DeleteSecret(KeyGoogleRefreshToken);
    }

    public static void ClearAllGoogleData()
    {
        DeleteSecret(KeyGoogleClientId);
        DeleteSecret(KeyGoogleClientSecret);
        DeleteSecret(KeyGoogleRefreshToken);
    }

    public static void ClearGitHubGistCredentials() => DeleteSecret(KeyGitHubGistPat);

    private static Dictionary<string, string> ReadMapUnsafe()
    {
        try
        {
            if (!File.Exists(RuntimePaths.CredentialsVaultPath))
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            string json = File.ReadAllText(RuntimePaths.CredentialsVaultPath, Encoding.UTF8);
            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            return parsed != null
                ? new Dictionary<string, string>(parsed, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static void WriteMapUnsafe(Dictionary<string, string> map)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(RuntimePaths.CredentialsVaultPath)!);
        string json = JsonSerializer.Serialize(map, JsonOpts);
        File.WriteAllText(RuntimePaths.CredentialsVaultPath, json, new UTF8Encoding(false));
    }
}
