using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SchoolExam.Core.Dtos;
using SchoolExam.Core.Interfaces;
using SchoolExam.Infrastructure.Persistence;
using SchoolExam.Infrastructure.Services;
using Xunit;

// ===== v1.2.0: تنظیمات تونل ابری =====
// v1.3.2: توکن‌های آزمون ساختار واقعی توکن cloudflared دارند (سرور توکن مخدوش را رد می‌کند)
public class TunnelSettingsTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly SettingsService _settings;

    public TunnelSettingsTests()
    {
        var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options);
        _db.Database.EnsureCreated();
        _settings = new SettingsService(_db,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SettingsService>.Instance,
            new JwtSecret(Convert.ToBase64String(new byte[64])));
    }

    public void Dispose() => _db.Dispose();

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
    public async Task DefaultState_NoToken_NoHost()
    {
        var t = await _settings.GetTunnelSettingsAsync();
        Assert.False(t.HasToken);
        Assert.Equal("", t.TokenMasked);
        Assert.Equal("", t.PublicHost);
        Assert.False(t.AutoStart);
    }

    [Fact]
    public async Task Upsert_TokenAndHost_ArePersisted()
    {
        var token = FakeToken();
        await _settings.UpdateTunnelSettingsAsync(new UpdateTunnelSettingsRequest(
            Token: token,
            PublicHost: "exam.myschool.ir", AutoStart: true));

        var t = await _settings.GetTunnelSettingsAsync();
        Assert.True(t.HasToken);
        Assert.Equal("exam.myschool.ir", t.PublicHost);
        Assert.True(t.AutoStart);

        // ماسک: ابتدا و انتهای توکن، نه کل آن
        Assert.StartsWith(token[..5], t.TokenMasked);
        Assert.EndsWith(token[^4..], t.TokenMasked);
        Assert.Contains("…", t.TokenMasked);
        Assert.True(t.TokenMasked.Length < 20);
        Assert.DoesNotContain(token[5..^4], t.TokenMasked); // وسط توکن هرگز نمایش داده نمی‌شود

        // توکن خام فقط برای خود سرور
        var raw = await _settings.GetRawTunnelTokenAsync();
        Assert.NotNull(raw);
        Assert.Equal(token, raw);
    }

    [Fact]
    public async Task Update_NullFields_KeepOldValues()
    {
        var token = FakeToken();
        await _settings.UpdateTunnelSettingsAsync(new UpdateTunnelSettingsRequest(Token: token, PublicHost: "a.b.ir", AutoStart: null));
        await _settings.UpdateTunnelSettingsAsync(new UpdateTunnelSettingsRequest(Token: null, PublicHost: "c.d.ir", AutoStart: false));

        var t = await _settings.GetTunnelSettingsAsync();
        Assert.Equal("c.d.ir", t.PublicHost);
        Assert.False(t.AutoStart);
        var raw = await _settings.GetRawTunnelTokenAsync();
        Assert.Equal(token, raw); // توکن دست‌نخورده ماند
    }

    [Fact]
    public async Task ClearToken_HasTokenBecomesFalse()
    {
        await _settings.UpdateTunnelSettingsAsync(new UpdateTunnelSettingsRequest(Token: FakeToken(), PublicHost: null, AutoStart: null));
        await _settings.UpdateTunnelSettingsAsync(new UpdateTunnelSettingsRequest(Token: "", PublicHost: null, AutoStart: null));
        Assert.False((await _settings.GetTunnelSettingsAsync()).HasToken);
        Assert.Null(await _settings.GetRawTunnelTokenAsync());
    }

    [Fact]
    public async Task Update_InvalidToken_IsRejected_AndKeepsOldToken()
    {
        var token = FakeToken();
        await _settings.UpdateTunnelSettingsAsync(new UpdateTunnelSettingsRequest(Token: token, PublicHost: null, AutoStart: null));

        // توکن مخدوش (JSON ناقص — مثل کپی قطع‌شده کاربر) رد می‌شود
        var ex1 = await Assert.ThrowsAsync<ValidationException>(() =>
            _settings.UpdateTunnelSettingsAsync(new UpdateTunnelSettingsRequest(Token: CorruptToken(), PublicHost: null, AutoStart: null)));
        Assert.Contains("توکن", ex1.Message);

        // رشتهٔ دلخواه هم رد می‌شود
        var ex2 = await Assert.ThrowsAsync<ValidationException>(() =>
            _settings.UpdateTunnelSettingsAsync(new UpdateTunnelSettingsRequest(Token: "tok_value_123456", PublicHost: null, AutoStart: null)));
        Assert.Contains("توکن", ex2.Message);

        // توکن قبلی دست‌نخورده ماند
        Assert.Equal(token, await _settings.GetRawTunnelTokenAsync());
    }
}
