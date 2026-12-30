using Panel.Core;
using Xunit;

// ===== v1.3.1: جدا کردن خودکار توکن از فرمان کانکتور =====
// ===== v1.3.2: اعتبارسنجی واقعی توکن — توکن مخدوش/ناقص رد می‌شود با دلیل فارسی =====
public class TunnelInputParserTests
{
    // توکن جعلی با ساختار واقعی (base64url از JSON با کلیدهای a/t/s) — هرگز توکن واقعی در تست نیست
    private static string FakeToken()
    {
        var payload = """{"a":"be49055285c23a8c11114c9e3f24afee4","t":"2bd7d37b-f2d4-4f75-80cf-47acba05a699","s":"c2VjcmV0LXNlY3JldC1zZWNyZXQtc2VjcmV0LXNlY3JldA"}""";
        return Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(payload))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    // توکن جعلیِ مخدوش — مثل کپی ناقص کاربر: JSON انتهایش قطع شده ولی decode می‌شود
    private static string CorruptToken()
    {
        var payload = """{"a":"acc-account-id-0000000","t":"tun-tunnel-id-11111","s":"secrets-secrets"=""";
        return Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(payload))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    [Fact]
    public void ExtractToken_FromFullInstallCommand()
    {
        var token = FakeToken();
        var raw = $"cloudflared.exe service install {token}";
        Assert.Equal(token, TunnelInputParser.ExtractToken(raw));
    }

    [Fact]
    public void ExtractToken_FromTokenFlag()
    {
        var token = FakeToken();
        Assert.Equal(token, TunnelInputParser.ExtractToken($"cloudflared tunnel run --token {token}"));
    }

    [Fact]
    public void ExtractToken_BareToken()
    {
        var token = FakeToken();
        Assert.Equal(token, TunnelInputParser.ExtractToken(token));
        Assert.Equal(token, TunnelInputParser.ExtractToken("  " + token + "\n"));
    }

    [Fact]
    public void ExtractToken_QuotedToken()
    {
        var token = FakeToken();
        Assert.Equal(token, TunnelInputParser.ExtractToken($"cloudflared service install \"{token}\""));
    }

    [Fact]
    public void ExtractToken_RejectsGarbage()
    {
        Assert.Null(TunnelInputParser.ExtractToken(null));
        Assert.Null(TunnelInputParser.ExtractToken(""));
        Assert.Null(TunnelInputParser.ExtractToken("   "));
        Assert.Null(TunnelInputParser.ExtractToken("hello world"));
        Assert.Null(TunnelInputParser.ExtractToken("eyJshort"));           // خیلی کوتاه
        Assert.Null(TunnelInputParser.ExtractToken("eyJ" + new string('x', 60))); // base64 نامعتبر
    }

    [Fact]
    public void ExtractToken_RejectsCorruptJsonToken()
    {
        // v1.3.2: توکنی که decode می‌شود ولی JSON کامل نیست (کپی قطع‌شده) توکن حساب نمی‌شود —
        // همین توکن‌ها بودند که cloudflared با «کد ۱» از روی آن‌ها خارج می‌شد
        var token = CorruptToken();
        Assert.Null(TunnelInputParser.ExtractToken(token));
        Assert.Null(TunnelInputParser.ExtractToken($"cloudflared.exe service install {token}"));
    }

    [Fact]
    public void LooksLikeTunnelToken_ValidatesJsonKeys()
    {
        Assert.True(TunnelInputParser.LooksLikeTunnelToken(FakeToken()));
        Assert.False(TunnelInputParser.LooksLikeTunnelToken(CorruptToken()));
        // بدون کلید s — توکن نیست
        var noSecret = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("""{"a":"x","t":"y"}"""))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.False(TunnelInputParser.LooksLikeTunnelToken(noSecret));
    }

    [Fact]
    public void ValidateTokenReason_ValidToken_ReturnsNull()
    {
        Assert.Null(TunnelInputParser.ValidateTokenReason(FakeToken()));
    }

    [Fact]
    public void ValidateTokenReason_InvalidTokens_ReturnPersianReason()
    {
        Assert.Contains("ناقص", TunnelInputParser.ValidateTokenReason(CorruptToken()));      // JSON قطع‌شده
        Assert.Contains("خالی", TunnelInputParser.ValidateTokenReason(""));                   // خالی
        Assert.Contains("خالی", TunnelInputParser.ValidateTokenReason(null));                 // خالی
        Assert.Contains("eyJ", TunnelInputParser.ValidateTokenReason("tok_value_123456"));   // ساختار نادرست
        // طول %4 == 1 — قطع قطعی انتهای کپی
        var truncated = FakeToken()[..(FakeToken().Length - 2)];
        Assert.Contains("ناقص", TunnelInputParser.ValidateTokenReason(truncated));
        Assert.Null(TunnelInputParser.ValidateTokenReason("  " + FakeToken() + "  ")); // فاصلهٔ دور و بر مجاز
    }
}
