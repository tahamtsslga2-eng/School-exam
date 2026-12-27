using System.Text.RegularExpressions;

namespace Panel.Core;

// v1.3.1: از ورودی آزادِ کاربر فقط توکن تونل را بیرون می‌کشد تا لازم نباشد کاربر
// متن فرمان کانکتور را خودش جدا کند. این‌ها همه پذیرفته می‌شوند:
//   cloudflared.exe service install eyJ…
//   cloudflared service install --token eyJ…
//   eyJ… (خود توکن خام)
// توکن معتبر cloudflared یک قطعه base64url است که با eyJ شروع می‌شود و
// پس از decode متن JSON آن کلیدهای a (account) و t (tunnel) و s (secret) دارد.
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

    // بررسی ساختاری توکن — بدون تماس با شبکه؛ فقط decode و کلیدهای JSON
    public static bool LooksLikeTunnelToken(string candidate)
    {
        try
        {
            var padded = candidate.Replace('-', '+').Replace('_', '/');
            switch (padded.Length % 4)
            {
                case 2: padded += "=="; break;
                case 3: padded += "="; break;
            }
            var json = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(padded));
            return json.Contains("\"a\"") && json.Contains("\"t\"") && json.Contains("\"s\"");
        }
        catch (FormatException) { return false; }
        catch (ArgumentException) { return false; }
    }
}
