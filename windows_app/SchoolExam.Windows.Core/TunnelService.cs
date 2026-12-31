using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Panel.Core;

// v1.2.0: تونل ابری cloudflared — دسترسی دانش‌آموز از خارج از شبکهٔ مدرسه
// توکن از طریق متغیر محیطی TUNNEL_TOKEN پاس داده می‌شود تا در خط فرمان/Task Manager دیده نشود
//
// v1.3.2: اصلاح حلقهٔ «کد ۱ — پروسه به پایان رسید، دوباره شروع تونل را بزنید»:
//   ۱) توکن قبل از اجرا کامل اعتبارسنجی می‌شود (base64url + JSON کامل با a/t/s)؛
//      توکن مخدوش یا ناقص با پیام روشن فارسی رد می‌شود، نه با کد ۱ بی‌توضیح از cloudflared.
//   ۲) پروتکل http2 (TCP) و نسخهٔ IP4 با متغیر محیطی تنظیم می‌شود — QUIC/UDP در
//      شبکه‌های ایران معمولاً مسدود است و فرم‌های متنی فلگ‌ها بین نسخه‌های cloudflared
//      متفاوت‌اند؛ متغیر محیطی امن‌ترین راه است (TUNNEL_TRANSPORT_PROTOCOL/TUNNEL_EDGE_IP_VERSION).
//   ۳) به‌روزرسانی خودکار cloudflared خاموش می‌شود («tunnel --no-autoupdate run» — فرمان
//      رسمی تصویر Docker)؛ به‌روزرسانی خودکار پروسه را جایگزین و سپس «خارج‌شده» گزارش می‌کرد.
//   ۴) همهٔ خطوط خروجی cloudflared در فایل گزارش روزانه ثبت می‌شود (پوشهٔ گزارش در تنظیمات).
//   ۵) اگر پروسه به هر دلیلی خارج شد، خودکار با تأخیر تصاعدی (۳ → ۱۰ → ۳۰ → ۶۰ ثانیه)
//      شروع مجدد می‌شود؛ کاربر دیگر لازم نیست «شروع تونل» را دوباره بزند.
public class TunnelService : IDisposable
{
    private readonly Func<Task<string?>>? _rawTokenProvider;
    private Process? _proc;
    private CancellationTokenSource? _lifecycleCts;
    private volatile bool _wantRunning;
    private int _attempt;

    public TunnelService(Func<Task<string?>>? rawTokenProvider = null) => _rawTokenProvider = rawTokenProvider;

    public static string ExePath
    {
        get
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SchoolExamSystem");
            return Path.Combine(dir, "cloudflared.exe");
        }
    }

    public const string DownloadUrl =
        "https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-windows-amd64.exe";
    private const long MinExeSize = 10_000_000; // بایت — فایل ناقص دانلود را رد می‌کند

    public bool IsRunning => _proc is { HasExited: false };
    public string StatusText { get; private set; } = "خاموش";
    public event Action? StatusChanged;

    // v1.3.2: پوشهٔ گزارش‌های تونل — برای عیب‌یابی و پشتیبانی
    public static string LogDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SchoolExamSystem", "logs");

    public static void Log(string line)
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            File.AppendAllText(
                Path.Combine(LogDirectory, $"tunnel-{DateTime.Now:yyyy-MM-dd}.log"),
                $"{DateTime.Now:HH:mm:ss.fff}  {line}{Environment.NewLine}");
            PruneOldLogs();
        }
        catch { /* گزارش هرگز نباید اجرای تونل را بشکند */ }
    }

    private static void PruneOldLogs()
    {
        try
        {
            var cutoff = DateTime.Now.AddDays(-7);
            foreach (var f in Directory.GetFiles(LogDirectory, "tunnel-*.log"))
                if (File.GetLastWriteTime(f) < cutoff) File.Delete(f);
        }
        catch { /* حذف لاگ‌های قدیمی اختیاری است */ }
    }

    // نمایش امن توکن در UI — فقط ابتدا و انتها
    public static string MaskToken(string t)
        => string.IsNullOrWhiteSpace(t) ? "" : t.Length <= 10 ? "…" : $"{t[..5]}…{t[^4..]}";

    // ---- بخش خالص: طبقه‌بندی خطوط خروجی cloudflared ----
    public static TunnelLineKind ClassifyLine(string line)
    {
        if (string.IsNullOrEmpty(line)) return TunnelLineKind.Info;
        if (line.Contains("Registered tunnel connection", StringComparison.OrdinalIgnoreCase)) return TunnelLineKind.Connected;
        if (line.Contains("error", StringComparison.OrdinalIgnoreCase)
            || line.Contains("failed", StringComparison.OrdinalIgnoreCase)
            || line.Contains("ERR_", StringComparison.OrdinalIgnoreCase)) return TunnelLineKind.Error;
        // v1.3.2-hotfix: خطاهای مهلک cloudflared که بدون پیشوند «error/failed» می‌آیند
        // (مثلاً «Provided Tunnel token is not valid») — وگرنه HandleLine پیام فارسی
        // راهنما را نشان نمی‌داد و UI روی «خاموش» می‌ماند؛ تست CI هم همین را شکست.
        if (line.Contains("not valid", StringComparison.OrdinalIgnoreCase)
            || line.Contains("invalid", StringComparison.OrdinalIgnoreCase)
            || line.Contains("cannot parse", StringComparison.OrdinalIgnoreCase)
            || line.Contains("unmarshal", StringComparison.OrdinalIgnoreCase)
            || line.Contains("timed out", StringComparison.OrdinalIgnoreCase)
            || line.Contains("timeout", StringComparison.OrdinalIgnoreCase)) return TunnelLineKind.Error;
        return TunnelLineKind.Info;
    }

    public async Task EnsureDownloadedAsync()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return; // غیرویندوز — تست‌ها
        if (File.Exists(ExePath) && new FileInfo(ExePath).Length > MinExeSize) return;
        Directory.CreateDirectory(Path.GetDirectoryName(ExePath)!);
        StatusText = "در حال دانلود cloudflared (~30MB)…";
        StatusChanged?.Invoke();
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        var bytes = await http.GetByteArrayAsync(DownloadUrl);
        if (bytes.Length < MinExeSize) throw new InvalidOperationException("دانلود cloudflared ناقص بود؛ اتصال اینترنت را بررسی کنید.");
        await File.WriteAllBytesAsync(ExePath, bytes);
        StatusText = "cloudflared دانلود شد";
        StatusChanged?.Invoke();
    }

    // شروع با توکن ذخیره‌شده در تنظیمات سرور — توکن خام از provider خوانده می‌شود
    public async Task StartSavedAsync()
    {
        if (IsRunning) return;
        var raw = _rawTokenProvider == null ? null : await _rawTokenProvider();
        if (string.IsNullOrWhiteSpace(raw)) throw new InvalidOperationException("توکن تونل ذخیره نشده است؛ اول در تنظیمات توکن را ذخیره کنید.");
        Start(raw);
    }

    public void Start(string token)
    {
        if (IsRunning) return;
        if (string.IsNullOrWhiteSpace(token)) throw new InvalidOperationException("توکن تونل خالی است.");
        // چرخهٔ تازه — هر مانیتور/تأخیر حلقهٔ قبلی لغو می‌شود
        _lifecycleCts?.Cancel();
        _lifecycleCts = new CancellationTokenSource();
        _wantRunning = true;
        _attempt = 0;
        Launch(token.Trim());
    }

    private void Launch(string token)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            _wantRunning = false;
            StatusText = "اجرای تونل فقط روی ویندوز پشتیبانی می‌شود";
            StatusChanged?.Invoke();
            return;
        }

        // v1.3.2: پیش‌بررسی توکن — توکن مخدوش/ناقص این‌جا با پیام روشن رد می‌شود
        // (خرابی قطعی است؛ تلاش مجدد بی‌فایده است و حلقه را نمی‌چرخانیم)
        var reason = TunnelInputParser.ValidateTokenReason(token);
        if (reason is not null)
        {
            _wantRunning = false;
            StatusText = reason + " — متن کامل فرمان کانکتور را از داشبورد Cloudflare کپی کنید و در تنظیمات ذخیره کنید.";
            Log("پیش‌بررسی توکن رد شد: " + reason);
            StatusChanged?.Invoke();
            return;
        }

        var psi = new ProcessStartInfo
        {
            FileName = ExePath,
            // --no-autoupdate بعد از tunnel و قبل از run — دقیقاً مثل فرمان رسمی تصویر Docker
            Arguments = "tunnel --no-autoupdate run",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(ExePath)!
        };
        // توکن فقط در محیط پروسه — نه در آرگومان‌ها که در Task Manager دیده می‌شوند
        psi.EnvironmentVariables["TUNNEL_TOKEN"] = token;
        // v1.3.2: http2 (TCP) به‌جای QUIC (UDP) و نسخهٔ IP4 — با متغیر محیطی که بین نسخه‌ها ثابت است
        psi.EnvironmentVariables["TUNNEL_TRANSPORT_PROTOCOL"] = "http2";
        psi.EnvironmentVariables["TUNNEL_EDGE_IP_VERSION"] = "4";

        Log("=== شروع تونل (http2 / ip4 / no-autoupdate) ===");
        try { _proc = Process.Start(psi); }
        catch (Exception ex)
        {
            // فایل cloudflared در دسترس نیست یا اجرا مسدود شد — خطا به وضعیت، نه پرتاب
            StatusText = "اجرای cloudflared ناموفق بود: " + ex.Message;
            Log("اجرای cloudflared ناموفق: " + ex.Message);
            StatusChanged?.Invoke();
            return;
        }

        StatusText = "در حال اتصال…";
        StatusChanged?.Invoke();
        var proc = _proc!;
        var cts = _lifecycleCts!;
        var ct = cts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                var so = PumpStreamAsync(proc.StandardOutput, ct);
                var se = PumpStreamAsync(proc.StandardError, ct);
                await Task.WhenAll(so, se);
            }
            catch { /* پروسه پایان یافته */ }
            if (ct.IsCancellationRequested) return;
            var code = -1;
            try { if (proc.HasExited) code = proc.ExitCode; } catch { }
            Log($"پروسهٔ تونل خارج شد (کد {code})");
            await MonitorAndRestartAsync(code, cts);
        }, ct);
    }

    // v1.3.2: شروع مجدد خودکار با تأخیر تصاعدی — جای پیام «دوباره شروع تونل را بزنید»
    private async Task MonitorAndRestartAsync(int exitCode, CancellationTokenSource cts)
    {
        if (!_wantRunning) return;
        _attempt++;
        var seconds = _attempt <= 1 ? 3 : _attempt == 2 ? 10 : _attempt == 3 ? 30 : 60;
        StatusText = $"پروسهٔ تونل خارج شد (کد {exitCode}) — شروع مجدد خودکار تا {seconds} ثانیه دیگر (تلاش {_attempt})…";
        StatusChanged?.Invoke();
        try { await Task.Delay(TimeSpan.FromSeconds(seconds), cts.Token); }
        catch (OperationCanceledException) { return; }
        if (!_wantRunning || cts.IsCancellationRequested) return;

        string? raw = null;
        try { raw = _rawTokenProvider == null ? null : await _rawTokenProvider(); } catch { /* خواندن توکن دوباره تلاش می‌شود */ }
        if (string.IsNullOrWhiteSpace(raw))
        {
            _wantRunning = false;
            StatusText = "تونل متوقف شد — توکن از تنظیمات خوانده نشد؛ دوباره «شروع تونل» را بزنید.";
            StatusChanged?.Invoke();
            return;
        }
        Launch(raw.Trim());
    }

    private async Task PumpStreamAsync(StreamReader reader, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(ct);
            if (line == null) break;
            HandleLine(line);
        }
    }

    // خط خروجی cloudflared → وضعیت UI (v1.3.2: ثبت در گزارش + پیام عملی فارسی)
    public void HandleLine(string line)
    {
        Log(line);
        var kind = ClassifyLine(line);
        if (kind == TunnelLineKind.Connected)
        {
            StatusText = "متصل شد ✓ — دانش‌آموزان از آدرس عمومی وصل می‌شوند";
            _attempt = 0; // اتصال موفق — شمارندهٔ تلاش‌های مجدد صفر می‌شود
        }
        else if (kind == TunnelLineKind.Error)
        {
            StatusText = DescribeError(line);
        }
        StatusChanged?.Invoke();
    }

    // v1.3.2: خطای شناخته‌شدهٔ cloudflared → پیام عملی فارسی
    public static string DescribeError(string line)
    {
        var l = line.ToLowerInvariant();
        if (l.Contains("token") && (l.Contains("not valid") || l.Contains("invalid") || l.Contains("cannot parse") || l.Contains("unmarshal")))
            return "توکن تونل نامعتبر است — توکن درست را از داشبورد Cloudflare کپی و در تنظیمات ذخیره کنید.";
        if (l.Contains("failed to connect to edge") || l.Contains("dial tcp") || l.Contains("dial udp")
            || l.Contains("no such host") || l.Contains("network unreachable"))
            return "اتصال به سرورهای Cloudflare برقرار نشد — اینترنت را بررسی کنید (پروتکل http2 فعال است)؛ تلاش خودکار ادامه دارد…";
        if (l.Contains("timed out") || l.Contains("timeout"))
            return "اتصال به سرورهای Cloudflare با تأخیر مواجه شد — تلاش خودکار ادامه دارد…";
        var shortLine = line.Length > 220 ? line[..220] + "…" : line;
        return "خطای تونل: " + shortLine;
    }

    public void Stop()
    {
        _wantRunning = false;
        _lifecycleCts?.Cancel();
        _lifecycleCts = null;
        if (_proc != null && !_proc.HasExited)
        {
            try { _proc.Kill(entireProcessTree: true); } catch { /* قبلاً خارج شده */ }
        }
        try { _proc?.Dispose(); } catch { }
        _proc = null;
        StatusText = "خاموش";
        StatusChanged?.Invoke();
    }

    public void Dispose() => Stop();
}

public enum TunnelLineKind { Connected, Error, Info }
