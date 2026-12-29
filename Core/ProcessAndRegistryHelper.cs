using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using Microsoft.Win32;

namespace Win11Cleaner.Core;

public static class RuntimePaths
{
    public static string InstallDir => AppContext.BaseDirectory;
    public static bool IsInstalledMode { get; } = DetectInstalledMode();

    private static bool DetectInstalledMode()
    {
        try
        {
            if (File.Exists(Path.Combine(InstallDir, "installed.flag")))
                return true;

            string full = Path.GetFullPath(InstallDir);
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pfx86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

            if (!string.IsNullOrEmpty(pf) && full.StartsWith(pf, StringComparison.OrdinalIgnoreCase))
                return true;
            if (!string.IsNullOrEmpty(pfx86) && full.StartsWith(pfx86, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        catch { }
        return false;
    }

    public static string BaseDir => IsInstalledMode
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Win11Cleaner")
        : InstallDir;

    public static string DataDir => Path.Combine(BaseDir, "Data");
    public static string BackupsDir => Path.Combine(BaseDir, "Backups");
    public static string DriverBackupsDir => Path.Combine(BackupsDir, "Drivers");
    public static string SnapshotsDir => Path.Combine(BackupsDir, "Snapshots");
    public static string UninstallUndoDir => Path.Combine(BackupsDir, "Uninstall_Undo");
    public static string ToolsDir => Path.Combine(BaseDir, "Tools");
    public static string LogsDir => Path.Combine(BaseDir, "Logs");
    public static string ProfilesDir => Path.Combine(BaseDir, "Profiles");
    public static string SettingsPath => Path.Combine(DataDir, "settings.json");
    public static string AppsDbPath => Path.Combine(DataDir, "apps_db.json");
    public static string DefaultProfilePath => Path.Combine(ProfilesDir, "default_profile.json");
    public static string LatestUbundlePath => Path.Combine(ProfilesDir, "latest_apps.ubundle");
    public static string IgnoredPackagesPath => Path.Combine(DataDir, "ignored_packages.json");
    public static string CredentialsVaultPath => Path.Combine(DataDir, "credentials.dpapi.json");
    public static string UndoRegPath => Path.Combine(BaseDir, "Undo_All_Policies.reg");

    public static void EnsureInitialized()
    {
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(BackupsDir);
        Directory.CreateDirectory(DriverBackupsDir);
        Directory.CreateDirectory(SnapshotsDir);
        Directory.CreateDirectory(UninstallUndoDir);
        Directory.CreateDirectory(ToolsDir);
        Directory.CreateDirectory(LogsDir);
        Directory.CreateDirectory(ProfilesDir);

        ExtractResourceIfMissing("apps_db.json", AppsDbPath);
        ExtractResourceIfMissing("settings.json", SettingsPath);
        ExtractResourceIfMissing("default_profile.json", DefaultProfilePath);
        ExtractResourceIfMissing("Undo_All_Policies.reg", UndoRegPath);
    }

    public static Stream? OpenEmbeddedResource(string fileName)
    {
        var asm = Assembly.GetExecutingAssembly();
        string? resName = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.Equals(fileName, StringComparison.OrdinalIgnoreCase)
                              || n.EndsWith("." + fileName, StringComparison.OrdinalIgnoreCase));
        return resName != null ? asm.GetManifestResourceStream(resName) : null;
    }

    private static void ExtractResourceIfMissing(string logicalName, string targetPath)
    {
        try
        {
            if (File.Exists(targetPath) && new FileInfo(targetPath).Length > 0) return;
            using var stream = OpenEmbeddedResource(logicalName);
            if (stream == null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            using var fs = File.Create(targetPath);
            stream.CopyTo(fs);
        }
        catch { }
    }
}

public static class ProcessHelper
{
    public sealed record ProcessRunResult(int ExitCode, string StdOut, string StdErr);

    public static async Task<ProcessRunResult> RunAsync(string fileName, string arguments, int timeoutMs = 180_000)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            using var proc = new Process { StartInfo = psi };
            proc.Start();

            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();

            using var cts = new CancellationTokenSource(timeoutMs);
            try
            {
                await proc.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return new ProcessRunResult(-1, "", "انتهت مهلة تنفيذ العملية.");
            }

            return new ProcessRunResult(proc.ExitCode, await stdoutTask, await stderrTask);
        }
        catch (Exception ex)
        {
            return new ProcessRunResult(-1, "", ex.Message);
        }
    }

    public static Task<ProcessRunResult> RunPowerShellAsync(string script, int timeoutMs = 240_000)
    {
        string wrapped = "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; $OutputEncoding = [System.Text.Encoding]::UTF8; " + script;
        string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(wrapped));
        return RunAsync("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}", timeoutMs);
    }

    public static void LaunchDetached(string fileName, string arguments = "")
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = true
            });
        }
        catch { }
    }
}

public static class RegistryHelper
{
    public static bool SetDword(string fullPath, string name, int value, Action<string>? log = null)
    {
        try
        {
            Registry.SetValue(fullPath, name, value, RegistryValueKind.DWord);
            return true;
        }
        catch (Exception ex)
        {
            log?.Invoke($"[تنبيه] تعذّرت الكتابة في الريجستري ({name}): {ex.Message}");
            return false;
        }
    }

    public static bool SetString(string fullPath, string name, string value, Action<string>? log = null)
    {
        try
        {
            Registry.SetValue(fullPath, name, value, RegistryValueKind.String);
            return true;
        }
        catch (Exception ex)
        {
            log?.Invoke($"[تنبيه] تعذّرت الكتابة في الريجستري ({name}): {ex.Message}");
            return false;
        }
    }

    public static int? GetInt(string fullPath, string name)
    {
        try
        {
            object? val = Registry.GetValue(fullPath, name, null);
            return val is int i ? i : (val != null && int.TryParse(val.ToString(), out int parsed) ? parsed : null);
        }
        catch { return null; }
    }

    public static string? GetString(string fullPath, string name)
    {
        try
        {
            return Registry.GetValue(fullPath, name, null)?.ToString();
        }
        catch { return null; }
    }

    public static bool KeyExists(RegistryKey root, string subKey)
    {
        try
        {
            using var k = root.OpenSubKey(subKey, writable: false);
            return k != null;
        }
        catch { return false; }
    }

    public static void DeleteValue(RegistryKey root, string subKey, string name)
    {
        try
        {
            using var k = root.OpenSubKey(subKey, writable: true);
            k?.DeleteValue(name, throwOnMissingValue: false);
        }
        catch { }
    }

    public static void DeleteSubKeyTree(RegistryKey root, string subKey)
    {
        try
        {
            root.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false);
        }
        catch { }
    }
}
