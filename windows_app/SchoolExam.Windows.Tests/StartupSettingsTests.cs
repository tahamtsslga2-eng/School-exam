using System.IO;
using Panel.Core;
using Xunit;

// ===== v1.3.1: خواندن بستهٔ تنظیمات مدرسه از کنار EXE =====
public class StartupSettingsTests : IDisposable
{
    private readonly string _dir;

    public StartupSettingsTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "sest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* temp */ }
    }

    private void WriteFile(string content)
        => File.WriteAllText(Path.Combine(_dir, StartupSettings.FileName), content);

    [Fact]
    public void TryLoad_FullPreset()
    {
        WriteFile("""{"TunnelHost":"exam.myschool.ir","TunnelToken":"eyJabc.def","TunnelAutoStart":true}""");
        var s = StartupSettings.TryLoad(_dir);
        Assert.NotNull(s);
        Assert.Equal("exam.myschool.ir", s!.TunnelHost);
        Assert.Equal("eyJabc.def", s.TunnelToken);
        Assert.True(s.TunnelAutoStart);
    }

    [Fact]
    public void TryLoad_PartialPreset()
    {
        WriteFile("""{"TunnelHost":"exam.myschool.ir"}""");
        var s = StartupSettings.TryLoad(_dir);
        Assert.NotNull(s);
        Assert.Equal("exam.myschool.ir", s!.TunnelHost);
        Assert.Null(s.TunnelToken);
        Assert.Null(s.TunnelAutoStart);
    }

    [Fact]
    public void TryLoad_MissingFile_ReturnsNull()
        => Assert.Null(StartupSettings.TryLoad(_dir));

    [Fact]
    public void TryLoad_MalformedJson_ReturnsNull()
    {
        WriteFile("این یک JSON نیست {{{");
        Assert.Null(StartupSettings.TryLoad(_dir));
    }

    [Fact]
    public void TryLoad_EmptyValues_ReturnsNull()
    {
        WriteFile("""{"TunnelHost":"","TunnelToken":""}""");
        Assert.Null(StartupSettings.TryLoad(_dir));
    }
}
