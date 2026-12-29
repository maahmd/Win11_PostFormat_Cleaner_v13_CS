using System.Diagnostics;
using System.IO;
using System.ServiceProcess;
using Microsoft.Win32;
using Win11Cleaner.Models;

namespace Win11Cleaner.Core;

public static class EdgeAndPoliciesService
{
    public static bool TestWindowsInsiderEnrolled()
    {
        try
        {
            const string path = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\WindowsSelfHost\Applicability";
            string? ring = RegistryHelper.GetString(path, "BranchName");
            int? enabled = RegistryHelper.GetInt(path, "EnablePreviewBuilds");
            return !string.IsNullOrWhiteSpace(ring) || (enabled.HasValue && enabled.Value > 0);
        }
        catch { return false; }
    }

    public static bool TestWebView2Intact()
    {
        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        bool folderExists = Directory.Exists(Path.Combine(pf86, @"Microsoft\EdgeWebView\Application")) ||
                            Directory.Exists(Path.Combine(pf, @"Microsoft\EdgeWebView\Application"));
        bool regExists = RegistryHelper.KeyExists(Registry.LocalMachine,
            @"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}");
        return folderExists || regExists;
    }

    public static bool TestEdgeInstalled()
    {
        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return File.Exists(Path.Combine(pf86, @"Microsoft\Edge\Application\msedge.exe")) ||
               File.Exists(Path.Combine(pf, @"Microsoft\Edge\Application\msedge.exe"));
    }

    public static List<DriftItem> GetPolicyDriftStatus()
    {
        var results = new List<DriftItem>();

        bool edgeHere = TestEdgeInstalled();
        results.Add(new DriftItem
        {
            Id = "RemoveEdge",
            Item = L.T("متصفح Microsoft Edge", "Microsoft Edge Browser"),
            Expected = L.T("محذوف بالكامل", "Completely Removed"),
            Actual = edgeHere ? L.T("موجود (عاد بعد التحديث أو لم يُحذف)", "Present (restored or not removed)") : L.T("محذوف ونظيف", "Removed & clean"),
            Status = edgeHere ? L.T("مكسور", "Broken") : L.T("سليم", "OK"),
            StatusCode = edgeHere ? "DRIFT" : "OK"
        });

        bool wvOk = TestWebView2Intact();
        results.Add(new DriftItem
        {
            Id = "WebView2",
            Item = L.T("محرك WebView2 Runtime", "WebView2 Runtime Engine"),
            Expected = L.T("مثبّت وسليم", "Installed & Intact"),
            Actual = wvOk ? L.T("مثبّت وسليم", "Installed & intact") : L.T("غير موجود (يُنصح بتثبيته)", "Missing (recommended to install)"),
            Status = wvOk ? L.T("سليم", "OK") : L.T("تحذير", "Warning"),
            StatusCode = wvOk ? "OK" : "WARN"
        });

        bool wuOk = RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\EdgeUpdate", "DoNotUpdateToEdgeWithChromium") == 1;
        results.Add(new DriftItem
        {
            Id = "BlockEdge",
            Item = L.T("قفل إعادة تثبيت Edge عبر Windows Update", "Block Edge reinstall via Windows Update"),
            Expected = L.T("مفعّل (1)", "Enabled (1)"),
            Actual = wuOk ? L.T("مفعّل (1)", "Enabled (1)") : L.T("غير مفعّل", "Not enabled"),
            Status = wuOk ? L.T("سليم", "OK") : L.T("مكسور", "Broken"),
            StatusCode = wuOk ? "OK" : "DRIFT"
        });

        bool polOk =
            RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\EdgeUpdate", "Install{56EB18F8-B008-4CBD-B6D2-8C97FE7E9062}") == 0 &&
            RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\EdgeUpdate", "Update{56EB18F8-B008-4CBD-B6D2-8C97FE7E9062}") == 0;
        results.Add(new DriftItem
        {
            Id = "BlockEdge",
            Item = L.T("قفل سياسة EdgeUpdate (لمعرّف المتصفح فقط)", "EdgeUpdate policy lock (browser GUID only)"),
            Expected = L.T("مفعّل (0)", "Enabled (0)"),
            Actual = polOk ? L.T("مفعّل (0)", "Enabled (0)") : L.T("غير مفعّل", "Not enabled"),
            Status = polOk ? L.T("سليم", "OK") : L.T("مكسور", "Broken"),
            StatusCode = polOk ? "OK" : "DRIFT"
        });

        bool wOk =
            RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa") == 0 ||
            RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests") == 0;
        results.Add(new DriftItem
        {
            Id = "WidgetsLock",
            Item = L.T("قفل وإخفاء Widgets (الأخبار والاهتمامات)", "Widgets lock & hide (News & Interests)"),
            Expected = L.T("معطّل (0)", "Disabled (0)"),
            Actual = wOk ? L.T("معطّل ومخفي", "Disabled & hidden") : L.T("غير مقفل", "Unlocked"),
            Status = wOk ? L.T("سليم", "OK") : L.T("مكسور", "Broken"),
            StatusCode = wOk ? "OK" : "DRIFT"
        });

        bool copOk =
            RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot") == 1 ||
            RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot") == 1 ||
            RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "RemoveMicrosoftCopilotApp") == 1 ||
            RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Policies\Microsoft\Windows\WindowsAI", "RemoveMicrosoftCopilotApp") == 1;
        results.Add(new DriftItem
        {
            Id = "CopilotLock",
            Item = L.T("قفل منع Copilot وCopilotRuntime", "Copilot & CopilotRuntime block lock"),
            Expected = L.T("مقفل (1)", "Locked (1)"),
            Actual = copOk ? L.T("مقفل ومعطّل", "Locked & disabled") : L.T("غير مقفل", "Unlocked"),
            Status = copOk ? L.T("سليم", "OK") : L.T("مكسور", "Broken"),
            StatusCode = copOk ? "OK" : "DRIFT"
        });

        bool odOk = RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\OneDrive", "DisableFileSyncNGSC") == 1;
        results.Add(new DriftItem
        {
            Id = "OneDriveLock",
            Item = L.T("قفل مزامنة OneDrive", "OneDrive sync lock"),
            Expected = L.T("معطّل (1)", "Disabled (1)"),
            Actual = odOk ? L.T("معطّل ومقفل", "Disabled & locked") : L.T("غير مقفل", "Unlocked"),
            Status = odOk ? L.T("سليم", "OK") : L.T("مكسور", "Broken"),
            StatusCode = odOk ? "OK" : "DRIFT"
        });

        bool recOk =
            RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "AllowRecallEnablement") == 0 ||
            RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis") == 1;
        results.Add(new DriftItem
        {
            Id = "RecallLock",
            Item = L.T("قفل Windows Recall (منع لقطات الشاشة)", "Windows Recall lock (block snapshots)"),
            Expected = L.T("مقفل (0 / 1)", "Locked (0 / 1)"),
            Actual = recOk ? L.T("مقفل ومعطّل", "Locked & disabled") : L.T("غير مقفل", "Unlocked"),
            Status = recOk ? L.T("سليم", "OK") : L.T("مكسور", "Broken"),
            StatusCode = recOk ? "OK" : "DRIFT"
        });

        string aiActual = L.T("غير موجودة على هذا الإصدار", "Not present on this build");
        bool aiOk = true;
        try
        {
            int? startType = RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\WSAIFabricSvc", "Start");
            if (startType.HasValue)
            {
                aiOk = startType.Value >= 3; // Manual (3) or Disabled (4)
                aiActual = startType.Value switch
                {
                    2 => L.T("Automatic (يعمل بالخلفية)", "Automatic (running in background)"),
                    3 => L.T("Manual (يدوي — مثالي)", "Manual (optimal)"),
                    4 => "Disabled",
                    _ => $"Start={startType.Value}"
                };
            }
        }
        catch { }
        results.Add(new DriftItem
        {
            Id = "AISvcLock",
            Item = L.T("خدمة الذكاء الاصطناعي WSAIFabricSvc", "WSAIFabricSvc AI service"),
            Expected = L.T("يدوي (Manual)", "Manual"),
            Actual = aiActual,
            Status = aiOk ? L.T("سليم", "OK") : L.T("مكسور", "Broken"),
            StatusCode = aiOk ? "OK" : "DRIFT"
        });

        bool ctdOk =
            RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableClickToDo") == 1 ||
            RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Policies\Microsoft\Windows\WindowsAI", "DisableClickToDo") == 1;
        results.Add(new DriftItem
        {
            Id = "ClickToDoLock",
            Item = L.T("قفل وتعطيل Click to Do (التحليل التفاعلي للشاشة)", "Click to Do lock (screen AI overlay)"),
            Expected = L.T("مقفل ومعطّل (1)", "Locked & disabled (1)"),
            Actual = ctdOk ? L.T("مقفل ومعطّل", "Locked & disabled") : L.T("غير مقفل", "Unlocked"),
            Status = ctdOk ? L.T("سليم", "OK") : L.T("مكسور", "Broken"),
            StatusCode = ctdOk ? "OK" : "DRIFT"
        });

        bool sdOk =
            RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "WaitForIdleState") == 0 &&
            RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec") == 0;
        results.Add(new DriftItem
        {
            Id = "StartupDelay",
            Item = L.T("إلغاء تأخير بدء التشغيل (WaitForIdleState + StartupDelay)", "Remove startup delay (WaitForIdleState + StartupDelay)"),
            Expected = L.T("مفعّل (0 / 0)", "Enabled (0 / 0)"),
            Actual = sdOk ? L.T("مفعّل (0 / 0)", "Enabled (0 / 0)") : L.T("افتراضي أو أُعيد ضبطه بعد التحديث", "Default or reset after update"),
            Status = sdOk ? L.T("سليم", "OK") : L.T("مكسور", "Broken"),
            StatusCode = sdOk ? "OK" : "DRIFT"
        });

        bool ifeoHere = RegistryHelper.KeyExists(Registry.LocalMachine,
            @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\msedge.exe");
        results.Add(new DriftItem
        {
            Id = "CleanOldIfeo",
            Item = L.T("نظافة IFEO (عدم وجود خطافات Edge قديمة)", "IFEO cleanliness (no old Edge hooks)"),
            Expected = L.T("نظيف", "Clean"),
            Actual = ifeoHere ? L.T("توجد بقايا IFEO قديمة", "Old IFEO leftovers found") : L.T("نظيف تماماً", "Completely clean"),
            Status = ifeoHere ? L.T("مكسور", "Broken") : L.T("سليم", "OK"),
            StatusCode = ifeoHere ? "DRIFT" : "OK"
        });

        return results;
    }

    public static void CleanOldIfeoHooks(Action<string>? log)
    {
        log?.Invoke("جارٍ تنظيف بقايا IFEO وتحويل كروم القديمة...");
        RegistryHelper.DeleteSubKeyTree(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\msedge.exe");
        RegistryHelper.DeleteSubKeyTree(Registry.LocalMachine, @"SOFTWARE\Classes\EdgeToChromeURL");
        RegistryHelper.DeleteSubKeyTree(Registry.LocalMachine, @"SOFTWARE\Classes\Applications\EdgeToChrome.exe");
        RegistryHelper.DeleteSubKeyTree(Registry.LocalMachine, @"SOFTWARE\EdgeToChrome");
        RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\RegisteredApplications", "EdgeToChrome");
        try
        {
            if (Directory.Exists(@"C:\ProgramData\OpenWebSearch"))
                Directory.Delete(@"C:\ProgramData\OpenWebSearch", recursive: true);
        }
        catch { }
        log?.Invoke("[تم] تم تنظيف بقايا IFEO القديمة.");
    }

    private static async Task UnlockNonEeaEdgeUninstallPolicyAsync(Action<string>? log)
    {
        // Enables Edge uninstall policy {1bca278a-5d11-4acf-ad2f-f9ab6d7f93a6} in IntegratedServicesRegionPolicySet.json
        // globally on Win11 24H2/25H2/26H2, with backup + TrustedInstaller ACL restoration.
        const string psUnlock = @"
            $ErrorActionPreference = 'Stop'
            $jsonPath = Join-Path $env:SystemRoot 'System32\IntegratedServicesRegionPolicySet.json'
            if (-not (Test-Path -LiteralPath $jsonPath)) { Write-Output 'NO_FILE'; exit 0 }
            $bakPath = ""$jsonPath.win11cleaner.bak""
            try {
                takeown.exe /f ""$jsonPath"" | Out-Null
                icacls.exe ""$jsonPath"" /grant ""*S-1-5-32-544:F"" | Out-Null
                if (-not (Test-Path -LiteralPath $bakPath)) {
                    Copy-Item -LiteralPath $jsonPath -Destination $bakPath -Force
                }
                $raw = Get-Content -LiteralPath $jsonPath -Raw -Encoding UTF8
                $obj = $raw | ConvertFrom-Json
                $changed = $false
                foreach ($pol in $obj.policies) {
                    if ($pol.'$comment' -like '*Edge is uninstallable*' -or $pol.guid -eq '{1bca278a-5d11-4acf-ad2f-f9ab6d7f93a6}') {
                        $pol.defaultState = 'enabled'
                        if ($pol.PSObject.Properties['conditions'] -and $pol.conditions.PSObject.Properties['region']) {
                            $pol.conditions.region.enabled = @()
                            $pol.conditions.region.disabled = @()
                        }
                        $changed = $true
                    }
                }
                if ($changed) {
                    $newJson = $obj | ConvertTo-Json -Depth 12
                    [System.IO.File]::WriteAllText($jsonPath, $newJson, (New-Object System.Text.UTF8Encoding($false)))
                }
                Write-Output 'UNLOCKED'
            } catch {
                Write-Output ""ERR:$($_.Exception.Message)""
            } finally {
                icacls.exe ""$jsonPath"" /setowner ""NT SERVICE\TrustedInstaller"" 2>$null | Out-Null
                icacls.exe ""$jsonPath"" /reset 2>$null | Out-Null
            }
        ";
        var res = await ProcessHelper.RunPowerShellAsync(psUnlock, 30_000);
        if (res.StdOut.Contains("UNLOCKED", StringComparison.OrdinalIgnoreCase))
            log?.Invoke("[تم] تم فتح قفل المنطقة الجغرافية لإزالة Edge بأمان (مع حفظ نسخة احتياطية وإرجاع ملكية TrustedInstaller).");
    }

    public static async Task UninstallEdgeCompletelyAsync(Action<string>? log)
    {
        log?.Invoke("جارٍ إزالة Microsoft Edge بالكامل (مع فك قفل المنطقة وحماية WebView2 100%)...");
        RegistryHelper.DeleteSubKeyTree(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\msedge.exe");

        foreach (var p in Process.GetProcessesByName("msedge"))
        {
            try { p.Kill(); } catch { }
        }

        await UnlockNonEeaEdgeUninstallPolicyAsync(log);

        RegistryHelper.SetString(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdateDev", "AllowUninstall", "1", log);
        RegistryHelper.SetString(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\EdgeUpdateDev", "AllowUninstall", "1", log);
        if (RegistryHelper.KeyExists(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Microsoft Edge"))
        {
            RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Microsoft Edge", "NoRemove", 0, log);
        }

        var setups = new List<string>();
        foreach (string baseDir in new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft\Edge\Application")
        })
        {
            if (!Directory.Exists(baseDir)) continue;
            foreach (string sub in Directory.GetDirectories(baseDir))
            {
                string setup = Path.Combine(sub, @"Installer\setup.exe");
                if (File.Exists(setup)) setups.Add(setup);
            }
        }

        if (setups.Count > 0)
        {
            foreach (string s in setups)
            {
                log?.Invoke($"تشغيل مزيل Edge الرسمي: {s}");
                var r = await ProcessHelper.RunAsync(s, "--uninstall --msedge --system-level --verbose-logging --force-uninstall", 120_000);
                log?.Invoke($"[معلومة] رمز انتهاء setup.exe: {r.ExitCode}");
                if (TestEdgeInstalled())
                {
                    await ProcessHelper.RunAsync(s, "--uninstall --system-level --verbose-logging --force-uninstall", 120_000);
                }
            }
            await Task.Delay(1500);
        }
        else
        {
            log?.Invoke("[معلومة] لم يُعثر على setup.exe (قد يكون Edge محذوفاً بالفعل).");
        }

        await ProcessHelper.RunPowerShellAsync(@"
            foreach ($pkg in @('Microsoft.MicrosoftEdge.Stable', 'Microsoft.Edge.GameAssist')) {
                Get-AppxPackage -AllUsers -Name $pkg -ErrorAction SilentlyContinue | Remove-AppxPackage -AllUsers -ErrorAction SilentlyContinue
                Get-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -eq $pkg } | Remove-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | Out-Null
            }
        ");

        if (!TestEdgeInstalled())
        {
            // Clean orphan Settings -> Installed Apps ghost entry once msedge.exe is confirmed gone
            RegistryHelper.DeleteSubKeyTree(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Microsoft Edge");
        }

        foreach (string shortcut in new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "Microsoft Edge.lnk"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Microsoft Edge.lnk")
        })
        {
            try { if (File.Exists(shortcut)) File.Delete(shortcut); } catch { }
        }

        log?.Invoke(TestEdgeInstalled()
            ? "[تنبيه] ما تزال بقايا Edge موجودة — يُنصح بإعادة التشغيل أو إعادة المحاولة."
            : "[تم] أُزيل Microsoft Edge (وطبقة Game Assist) بنجاح وبقي WebView2 سليماً 100%.");
    }

    public static void ApplyEdgeReinstallLock(Action<string>? log)
    {
        log?.Invoke("جارٍ تطبيق أقفال منع عودة Edge (تحديثات WebView2 تبقى مفعّلة)...");
        bool ok1 = RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\EdgeUpdate", "DoNotUpdateToEdgeWithChromium", 1, log);
        bool ok2 = RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\EdgeUpdate", "Install{56EB18F8-B008-4CBD-B6D2-8C97FE7E9062}", 0, log);
        bool ok3 = RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\EdgeUpdate", "Update{56EB18F8-B008-4CBD-B6D2-8C97FE7E9062}", 0, log);
        if (ok1 && ok2 && ok3) log?.Invoke("[تم] تم تفعيل أقفال منع عودة Edge بنجاح.");
    }

    public static async Task ApplyWidgetsRemovalAndLockAsync(Action<string>? log)
    {
        log?.Invoke("جارٍ إزالة Widgets وتطبيق الأقفال...");
        await ProcessHelper.RunPowerShellAsync(@"
            Get-AppxPackage -AllUsers -Name 'MicrosoftWindows.Client.WebExperience' -ErrorAction SilentlyContinue | Remove-AppxPackage -AllUsers -ErrorAction SilentlyContinue
            Get-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -eq 'MicrosoftWindows.Client.WebExperience' } | Remove-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | Out-Null
        ");
        bool okU = RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa", 0, log);
        bool okS = RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0, log);
        if (okS) log?.Invoke("[تم] تم قفل Widgets بالكامل (TaskbarDa=0 وAllowNewsAndInterests=0).");
        else if (okU) log?.Invoke("[تم] تم إخفاء Widgets للمستخدم (TaskbarDa=0).");
    }

    public static async Task ApplyCopilotRemovalAndLockAsync(Action<string>? log)
    {
        log?.Invoke("جارٍ إزالة Copilot وتطبيق أقفال 2026 وCopilotRuntime...");
        await ProcessHelper.RunPowerShellAsync(@"
            foreach ($n in @('Microsoft.Copilot', 'Microsoft.Windows.Copilot', 'Microsoft.Windows.Ai.Copilot.Provider')) {
                Get-AppxPackage -AllUsers -Name $n -ErrorAction SilentlyContinue | Remove-AppxPackage -AllUsers -ErrorAction SilentlyContinue
                Get-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -eq $n } | Remove-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | Out-Null
            }
        ");
        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1, log);
        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1, log);
        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "RemoveMicrosoftCopilotApp", 1, log);
        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Policies\Microsoft\Windows\WindowsAI", "RemoveMicrosoftCopilotApp", 1, log);
        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableSettingsAgent", 1, log);
        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "AllowCopilotRuntime", 0, log);
        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Policies\Microsoft\Windows\WindowsAI", "AllowCopilotRuntime", 0, log);
        RegistryHelper.SetString(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked", "{CB3B0003-8088-4EDE-8769-8B354AB2FF8C}", "Blocked Ask Copilot", log);
        log?.Invoke("[تم] تم تطبيق أقفال منع Copilot (على مستوى الجهاز والمستخدم + CopilotRuntime ووكيل الإعدادات).");
    }

    public static async Task ApplyOneDriveRemovalAndLockAsync(Action<string>? log)
    {
        log?.Invoke("جارٍ إزالة OneDrive وقفل المزامنة (ملفاتك المحلية محفوظة)...");
        foreach (var p in Process.GetProcessesByName("OneDrive"))
        {
            try { p.Kill(); } catch { }
        }

        string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach (string setup in new[] { Path.Combine(winDir, @"SysWOW64\OneDriveSetup.exe"), Path.Combine(winDir, @"System32\OneDriveSetup.exe") })
        {
            if (File.Exists(setup))
                await ProcessHelper.RunAsync(setup, "/uninstall", 120_000);
        }
        await ProcessHelper.RunAsync("winget.exe", "uninstall --id Microsoft.OneDrive --silent --accept-source-agreements --disable-interactivity", 120_000);
        if (RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\OneDrive", "DisableFileSyncNGSC", 1, log))
            log?.Invoke("[تم] أُزيل OneDrive وتم تفعيل قفل المزامنة.");
    }

    public static async Task ApplyRecallLockAsync(Action<string>? log)
    {
        log?.Invoke("جارٍ تعطيل وقفل Windows Recall (منع حفظ لقطات الشاشة)...");
        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "AllowRecallEnablement", 0, log);
        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1, log);
        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1, log);

        await ProcessHelper.RunPowerShellAsync(@"
            $f = Get-WindowsOptionalFeature -Online -FeatureName 'Recall' -ErrorAction SilentlyContinue
            if ($f -and $f.State -eq 'Enabled') {
                Disable-WindowsOptionalFeature -Online -FeatureName 'Recall' -NoRestart -ErrorAction SilentlyContinue | Out-Null
            }
        ");
        log?.Invoke("[تم] تم تطبيق أقفال منع Windows Recall بنجاح (بدون -Remove لإبقاء التراجع فورياً).");
    }

    public static void ApplyClickToDoLock(Action<string>? log)
    {
        log?.Invoke("جارٍ تعطيل وقفل ميزة Click to Do...");
        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableClickToDo", 1, log);
        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Policies\Microsoft\Windows\WindowsAI", "DisableClickToDo", 1, log);
        log?.Invoke("[تم] تم تعطيل وقفل Click to Do بنجاح.");
    }

    public static async Task ApplyAiSvcManualLockAsync(Action<string>? log)
    {
        try
        {
            using var sc = new ServiceController("WSAIFabricSvc");
            _ = sc.Status;
            await ProcessHelper.RunAsync("sc.exe", "config WSAIFabricSvc start= demand", 30_000);
            if (sc.Status == ServiceControllerStatus.Running)
            {
                sc.Stop();
                try { sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(10)); } catch { }
            }
            foreach (var proc in Process.GetProcessesByName("WorkloadsSessionHost"))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
            }
            log?.Invoke("[تم] تم تحويل خدمة WSAIFabricSvc إلى اليدوي (Manual) وإنهاء عمليات WorkloadsSessionHost لتحرير الرام.");
        }
        catch (InvalidOperationException)
        {
            log?.Invoke("[معلومة] خدمة WSAIFabricSvc غير موجودة على هذا الإصدار من ويندوز.");
        }
        catch (Exception ex)
        {
            log?.Invoke($"[تنبيه] تعذّر تعديل خدمة WSAIFabricSvc: {ex.Message}");
        }
    }

    public static async Task<bool> RepairSingleDriftItemAsync(string id, Action<string>? log)
    {
        switch (id)
        {
            case "CleanOldIfeo": CleanOldIfeoHooks(log); return true;
            case "RemoveEdge": await UninstallEdgeCompletelyAsync(log); return true;
            case "BlockEdge": ApplyEdgeReinstallLock(log); return true;
            case "WidgetsLock": await ApplyWidgetsRemovalAndLockAsync(log); return true;
            case "CopilotLock": await ApplyCopilotRemovalAndLockAsync(log); return true;
            case "OneDriveLock": await ApplyOneDriveRemovalAndLockAsync(log); return true;
            case "RecallLock": await ApplyRecallLockAsync(log); return true;
            case "AISvcLock": await ApplyAiSvcManualLockAsync(log); return true;
            case "ClickToDoLock": ApplyClickToDoLock(log); return true;
            case "StartupDelay":
                RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "WaitForIdleState", 0, log);
                RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0, log);
                log?.Invoke("[تم] أُعيد تثبيت قيم إلغاء تأخير بدء التشغيل (Serialize).");
                return true;
            default:
                return false;
        }
    }

    public static async Task<int> RepairDriftedPoliciesAsync(Action<string>? log)
    {
        var driftedIds = GetPolicyDriftStatus()
            .Where(x => x.StatusCode == "DRIFT")
            .Select(x => x.Id)
            .Distinct()
            .ToList();

        if (driftedIds.Count == 0)
        {
            log?.Invoke("[تم] جميع الأقفال سليمة ولا يوجد أي تراجع بعد التحديث!");
            return 0;
        }

        int fixedCount = 0;
        foreach (string id in driftedIds)
        {
            if (await RepairSingleDriftItemAsync(id, log))
                fixedCount++;
        }
        return fixedCount;
    }
}
