using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;
using Win11Cleaner.Models;

namespace Win11Cleaner.Core;

/// <summary>
/// التنظيف التلقائي المجدول عبر Windows Task Scheduler.
/// - ينشئ مهمة باسم \Win11Cleaner\ScheduledDeepClean تشغّل: Win11Cleaner.exe --scheduled-clean
/// - تعمل بصلاحيات المسؤول (HighestAvailable) بدون نافذة UAC، باسم المستخدم الحالي حتى تُنظَّف ملفاته المؤقتة الصحيحة.
/// - تُشغَّل لاحقاً عند فتح الجهاز إذا فاتها الموعد (StartWhenAvailable) وتتوقف تلقائياً بعد ساعتين كحد أقصى.
/// </summary>
public static class ScheduledCleanupService
{
    public const string TaskFolder = @"\Win11Cleaner\";
    public const string TaskName = "ScheduledDeepClean";
    public const string FullTaskName = TaskFolder + TaskName;
    public const string CliArgument = "--scheduled-clean";

    public static readonly string[] DayNamesEn = { "Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday" };
    public static readonly string[] DayNamesAr = { "الأحد", "الاثنين", "الثلاثاء", "الأربعاء", "الخميس", "الجمعة", "السبت" };
    public static string[] GetDayNames() => L.IsEn ? DayNamesEn : DayNamesAr;

    public static string DescribeSchedule(ScheduledCleanupSettings s)
    {
        int hour = Math.Clamp(s.Hour, 0, 23);
        int minute = Math.Clamp(s.Minute, 0, 59);
        string time = $"{hour:00}:{minute:00}";
        return s.Frequency switch
        {
            "Daily" => L.T($"يومياً الساعة {time}", $"Daily at {time}"),
            "Monthly" => L.T($"شهرياً يوم {Math.Clamp(s.DayOfMonth, 1, 28)} الساعة {time}", $"Monthly on day {Math.Clamp(s.DayOfMonth, 1, 28)} at {time}"),
            _ => L.T($"كل {DayNamesAr[Math.Clamp(s.DayOfWeek, 0, 6)]} الساعة {time}", $"Every {DayNamesEn[Math.Clamp(s.DayOfWeek, 0, 6)]} at {time}")
        };
    }

    private static string BuildTriggerXml(ScheduledCleanupSettings s)
    {
        int hour = Math.Clamp(s.Hour, 0, 23);
        int minute = Math.Clamp(s.Minute, 0, 59);
        DateTime startDt = DateTime.Today.AddHours(hour).AddMinutes(minute);
        if (startDt <= DateTime.Now.AddMinutes(1))
            startDt = startDt.AddDays(1);
        string start = startDt.ToString("yyyy-MM-ddTHH:mm:ss");
        string schedule = s.Frequency switch
        {
            "Daily" => "<ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay>",
            "Monthly" =>
                $"<ScheduleByMonth><DaysOfMonth><Day>{Math.Clamp(s.DayOfMonth, 1, 28)}</Day></DaysOfMonth>" +
                "<Months><January/><February/><March/><April/><May/><June/><July/><August/><September/><October/><November/><December/></Months></ScheduleByMonth>",
            _ => $"<ScheduleByWeek><DaysOfWeek><{DayNamesEn[Math.Clamp(s.DayOfWeek, 0, 6)]}/></DaysOfWeek><WeeksInterval>1</WeeksInterval></ScheduleByWeek>"
        };
        return $"<CalendarTrigger><StartBoundary>{start}</StartBoundary><Enabled>true</Enabled>{schedule}</CalendarTrigger>";
    }

    private static string BuildTaskXml(ScheduledCleanupSettings s, string exePath)
    {
        string userSid = WindowsIdentity.GetCurrent().User?.Value ?? throw new InvalidOperationException("تعذّر تحديد هوية المستخدم الحالي.");
        string exeEsc = SecurityElement.Escape(exePath) ?? exePath;
        string dirEsc = SecurityElement.Escape(Path.GetDirectoryName(exePath) ?? "") ?? "";
        string desc = SecurityElement.Escape(
            $"التنظيف التلقائي المجدول من Win11 Post-Format Cleaner ({DescribeSchedule(s)}). تطوير {App.AuthorName} ({App.AuthorEmail}).") ?? "";
        string onBattery = s.AllowOnBattery ? "false" : "true";
        string runMissed = s.RunMissed ? "true" : "false";

        return $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.4"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo>
    <Author>{SecurityElement.Escape(App.AuthorName)} (Win11Cleaner)</Author>
    <Description>{desc}</Description>
    <URI>{FullTaskName}</URI>
  </RegistrationInfo>
  <Triggers>
    {BuildTriggerXml(s)}
  </Triggers>
  <Principals>
    <Principal id=""Author"">
      <UserId>{userSid}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>{onBattery}</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>{runMissed}</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <IdleSettings>
      <StopOnIdleEnd>false</StopOnIdleEnd>
      <RestartOnIdle>false</RestartOnIdle>
    </IdleSettings>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <RunOnlyIfIdle>false</RunOnlyIfIdle>
    <WakeToRun>false</WakeToRun>
    <ExecutionTimeLimit>PT2H</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>{exeEsc}</Command>
      <Arguments>{CliArgument}</Arguments>
      <WorkingDirectory>{dirEsc}</WorkingDirectory>
    </Exec>
  </Actions>
</Task>";
    }

    public static async Task<bool> RegisterAsync(ScheduledCleanupSettings s, Action<string>? log)
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(exe))
        {
            log?.Invoke("[تنبيه] الجدولة متاحة فقط عند التشغيل من ملف Win11Cleaner.exe.");
            return false;
        }

        if (exe.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase))
            log?.Invoke("[تنبيه] البرنامج يعمل من مجلد مؤقت (Temp) — يُفضّل نقله لمجلد ثابت قبل الجدولة حتى لا يُحذف.");

        string xmlPath = Path.Combine(Path.GetTempPath(), $"Win11Cleaner_Task_{Guid.NewGuid():N}.xml");
        try
        {
            // schtasks يتطلب ملف XML بترميز UTF-16 مع BOM
            await File.WriteAllTextAsync(xmlPath, BuildTaskXml(s, exe), new UnicodeEncoding(bigEndian: false, byteOrderMark: true));
            var r = await ProcessHelper.RunAsync("schtasks.exe", $"/Create /TN \"{FullTaskName}\" /XML \"{xmlPath}\" /F", 30_000);
            if (r.ExitCode != 0)
            {
                log?.Invoke($"[خطأ] تعذّر إنشاء مهمة التنظيف المجدول (رمز {r.ExitCode}): {r.StdErr.Trim()}");
                return false;
            }
            log?.Invoke($"[تم] تم تفعيل التنظيف التلقائي المجدول: {DescribeSchedule(s)} (Task Scheduler: {FullTaskName}).");
            return true;
        }
        catch (Exception ex)
        {
            log?.Invoke($"[خطأ] تعذّر إنشاء الجدولة: {ex.Message}");
            return false;
        }
        finally
        {
            try { File.Delete(xmlPath); } catch { }
        }
    }

    public static async Task<bool> UnregisterAsync(Action<string>? log)
    {
        var r = await ProcessHelper.RunAsync("schtasks.exe", $"/Delete /TN \"{FullTaskName}\" /F", 20_000);
        if (r.ExitCode == 0)
        {
            log?.Invoke("[تم] تم إيقاف وحذف التنظيف التلقائي المجدول.");
            return true;
        }
        log?.Invoke("[معلومة] لا توجد مهمة تنظيف مجدولة لحذفها.");
        return false;
    }

    public static async Task<bool> RunNowAsync(Action<string>? log)
    {
        var r = await ProcessHelper.RunAsync("schtasks.exe", $"/Run /TN \"{FullTaskName}\"", 20_000);
        if (r.ExitCode == 0)
        {
            log?.Invoke("[تم] بدأ تشغيل مهمة التنظيف المجدول في الخلفية الآن — سيُحفظ تقرير في مجلد Logs عند الانتهاء.");
            return true;
        }
        log?.Invoke("[تنبيه] تعذّر تشغيل المهمة — فعّل الجدولة أولاً.");
        return false;
    }

    public static async Task<ScheduledTaskStatus> GetStatusAsync()
    {
        var status = new ScheduledTaskStatus();
        const string ps = @"
$t = Get-ScheduledTask -TaskPath '\Win11Cleaner\' -TaskName 'ScheduledDeepClean' -ErrorAction SilentlyContinue
if (-not $t) { 'EXISTS=0'; exit 0 }
$i = $t | Get-ScheduledTaskInfo
'EXISTS=1'
'STATE=' + $t.State
if ($t.Actions -and $t.Actions.Count -gt 0) { 'EXEC=' + $t.Actions[0].Execute } else { 'EXEC=' }
if ($i.NextRunTime) { 'NEXT=' + $i.NextRunTime.ToString('yyyy-MM-dd HH:mm') } else { 'NEXT=' }
if ($i.LastRunTime -and $i.LastRunTime.Year -gt 2000) { 'LAST=' + $i.LastRunTime.ToString('yyyy-MM-dd HH:mm') } else { 'LAST=' }
'RESULT=' + $i.LastTaskResult
";
        var r = await ProcessHelper.RunPowerShellAsync(ps, 30_000);
        foreach (var raw in r.StdOut.Split('\n'))
        {
            string line = raw.Trim();
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string key = line[..eq];
            string val = line[(eq + 1)..].Trim();
            switch (key)
            {
                case "EXISTS": status.Exists = val == "1"; break;
                case "STATE": status.State = val; break;
                case "EXEC": status.ExecutablePath = val.Trim('"'); break;
                case "NEXT": status.NextRun = val; break;
                case "LAST": status.LastRun = val; break;
                case "RESULT": status.LastResult = val; break;
            }
        }
        return status;
    }

    public static string DescribeState(string state) => state.ToLowerInvariant() switch
    {
        "ready" => L.T("مفعّلة وجاهزة ✓", "Enabled & Ready ✓"),
        "running" => L.T("قيد التشغيل الآن", "Running now"),
        "queued" => L.T("في قائمة الانتظار", "Queued"),
        "disabled" => L.T("معطّلة", "Disabled"),
        "" => L.T("غير معروفة", "Unknown"),
        _ => state
    };

    public static string DescribeLastResult(string code) => code switch
    {
        "" => "",
        "0" => L.T("نجح ✓", "Succeeded ✓"),
        "267009" => L.T("قيد التشغيل الآن", "Running now"),
        "267011" => L.T("لم يُشغَّل بعد", "Never run yet"),
        "267014" => L.T("أُوقف يدوياً", "Stopped manually"),
        _ => L.T($"انتهى برمز {code}", $"Exit code {code}")
    };

    /// <summary>ينفّذ التنظيف المجدول عند استدعاء البرنامج من Task Scheduler (بدون واجهة).</summary>
    public static async Task RunScheduledCleanupAsync(ScheduledCleanupSettings s, Action<string> log)
    {
        log($"بدء التنظيف التلقائي المجدول ({DescribeSchedule(s)}) — Win11Cleaner v{App.AppVersion}.");
        var before = SystemTweaksService.GetSystemHealthSnapshot();
        double freed = await SystemTweaksService.InvokeDeepCleanupAsync(
            s.CleanTempWu, s.CleanShaders, s.CleanDelivWer, s.FlushDns, s.RunDism, log, s.RunSfc);
        var after = SystemTweaksService.GetSystemHealthSnapshot();
        string? rep = SystemTweaksService.SaveHealthComparisonReport(RuntimePaths.LogsDir, before, after, $"التنظيف التلقائي المجدول — تم تحرير {freed} MB");
        if (rep != null) log($"[تقرير] {rep}");

        try
        {
            string historyPath = Path.Combine(RuntimePaths.LogsDir, "ScheduledCleanup_History.txt");
            await File.AppendAllTextAsync(historyPath,
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} | تم تحرير {freed} MB | الحر على C: {before.CFreeGB} → {after.CFreeGB} GB{Environment.NewLine}",
                Encoding.UTF8);
        }
        catch { }
        log("اكتمل التنظيف التلقائي المجدول بنجاح.");
    }
}
