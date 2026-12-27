using System.IO;
using System.Text.Json;

namespace Panel.Core;

// v1.3.1: بستهٔ تنظیمات از پیش آمادهٔ مدرسه — فایل SchoolExam.Settings.json کنار EXE
// محتوای نمونه:
//   { "TunnelHost": "exam.myschool.ir", "TunnelToken": "eyJ…", "TunnelAutoStart": true }
// اگر این فایل موجود باشد، در راه‌اندازی پنل فقط کادرهای «خالی» از آن پر می‌شود
// (تنظیم دستی معلم همیشه مقدم است) و بعد از آن برای تونل هیچ تایپی لازم نیست.
// در نصاب نسخهٔ مدرسه، این فایل از پیش داخل Setup گذاشته می‌شود.
public sealed record StartupTunnelSettings(string? TunnelHost, string? TunnelToken, bool? TunnelAutoStart);

public static class StartupSettings
{
    public const string FileName = "SchoolExam.Settings.json";

    public static StartupTunnelSettings? TryLoad(string baseDirectory)
    {
        try
        {
            var path = Path.Combine(baseDirectory, FileName);
            if (!File.Exists(path)) return null;

            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;

            string? host = root.TryGetProperty("TunnelHost", out var h) && h.ValueKind == JsonValueKind.String
                ? h.GetString() : null;
            string? token = root.TryGetProperty("TunnelToken", out var tk) && tk.ValueKind == JsonValueKind.String
                ? tk.GetString() : null;
            bool? auto = root.TryGetProperty("TunnelAutoStart", out var a)
                && (a.ValueKind == JsonValueKind.True || a.ValueKind == JsonValueKind.False)
                ? a.GetBoolean() : null;

            if (string.IsNullOrWhiteSpace(host) && string.IsNullOrWhiteSpace(token) && auto is null)
                return null;
            return new StartupTunnelSettings(host, token, auto);
        }
        catch (IOException) { return null; }
        catch (JsonException) { return null; } // فایل خراب — تنظیمات دستی به‌هم نمی‌ریزد
    }
}
