using System.Text.Json;
using System.Text.RegularExpressions;

namespace Panel.Core;

// v1.3.1: از ورودی آزادِ کاربر فقط توکن تونل را بیرون می‌کشد تا لازم نباشد کاربر
// متن فرمان کانکتور را خودش جدا کند. این‌ها همه پذیرفته می‌شوند:
//   cloudflared.exe service install eyJ…
//   cloudflared service install --token eyJ…
//   eyJ… (خود توکن خام)
// v1.3.2: اعتبارسنجی واقعی توکن — decode کامل و JSON معتبر با کلیدهای غیرخالی a/t/s.
// توکن ناقص/مخدوش (قطع‌شدن انتهای کپی) دیگر عبور نمی‌کند؛ همین توکن‌ها بودند که
// cloudflared با «کد ۱» از روی آن‌ها خارج می‌شد و کاربر بی‌توضیح می‌ماند.
public static partial class TunnelInputParser
{
    [GeneratedRegex(@"eyJ[A-Za-z0-9_\-]{40,}")]
    private static partial Regex TokenPattern();

    public static string? ExtractToken(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;

        var m = TokenPattern().Match(raw);
        while (m.Success)
        {
            var candidate = m.Value;
            if (LooksLikeTunnelToken(candidate)) return candidate;
            m = m.NextMatch();
        }
        return null;
    }

    // بررسی ساختاری توکن — بدون تماس با شبکه؛ فقط decode و JSON و کلیدهای a/t/s
    public static bool LooksLikeTunnelToken(string candidate) => ValidateTokenReason(candidate) is null;

    // v1.3.2: null یعنی توکن معتبر؛ در غیر این صورت دلیل فارسیِ نامعتبر بودن
    public static string? ValidateTokenReason(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate)) return "توکن تونل خالی است.";
        candidate = candidate.Trim();
        if (!candidate.StartsWith("eyJ", StringComparison.Ordinal))
            return "توکن تونل باید با «eyJ» شروع شود — بخش توکن فرمان کانکتور داشبورد Cloudflare.";
        if (candidate.Length % 4 == 1)
            return "توکن تونل ناقص است (کپی ناقص شده) — کل فرمان کانکتور را کامل کپی کنید.";
        try
        {
            var padded = candidate.Replace('-', '+').Replace('_', '/');
            switch (padded.Length % 4)
            {
                case 2: padded += "=="; break;
                case 3: padded += "="; break;
            }
            var json = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(padded));
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return "توکن تونل معتبر نیست — کل فرمان کانکتور را از داشبورد Cloudflare کپی کنید.";
            foreach (var key in new[] { "a", "t", "s" })
            {
                if (!doc.RootElement.TryGetProperty(key, out var v)
                    || v.ValueKind != JsonValueKind.String
                    || string.IsNullOrWhiteSpace(v.GetString()))
                    return $"توکن تونل ناقص است (بخش «{key}» ندارد) — کل فرمان کانکتور را کامل کپی کنید.";
            }
            return null;
        }
        catch (FormatException) { return "توکن تونل مخدوش است — کل فرمان کانکتور را کامل کپی کنید."; }
        catch (JsonException) { return "توکن تونل ناقص یا مخدوش است (انتهای کپی قطع شده) — کل فرمان کانکتور را کامل کپی کنید."; }
        catch (ArgumentException) { return "توکن تونل مخدوش است — کل فرمان کانکتور را کامل کپی کنید."; }
    }
}
