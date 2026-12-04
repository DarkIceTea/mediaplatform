using Xabe.FFmpeg;

namespace MediaPlatform.Media.Api.Tests;

/// <summary>
/// Finds real FFmpeg binaries for the tests that run the full processing pipeline. Lookup order:
/// <c>FFMPEG_PATH</c> (a directory), <c>PATH</c>, then the folder Media.Api downloads into on Windows
/// (<c>MediaPlatform.Media.Api/bin/*/net10.0/ffmpeg</c>). Not found: the test is skipped locally,
/// but fails in CI (<c>CI=true</c>) so the pipeline never silently loses this coverage.
/// </summary>
internal static class TestFfmpeg
{
    private static readonly string Exe = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
    private static readonly string ProbeExe = OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe";
    private static readonly Lazy<string?> Directory = new(Locate);

    /// <summary>Points Xabe.FFmpeg at the binaries, or skips/fails the current test.</summary>
    public static void Require()
    {
        var directory = Directory.Value;
        if (directory is null)
        {
            const string hint = "FFmpeg not found: set FFMPEG_PATH, put ffmpeg/ffprobe on PATH, or run Media.Api once on Windows (it downloads them).";
            if (string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
                Assert.Fail(hint);
            Assert.Skip(hint);
        }

        FFmpeg.SetExecutablesPath(directory);
    }

    /// <summary>Generates a small real H.264 MP4 (test pattern) of the given length.</summary>
    public static async Task<string> CreateSampleVideoAsync(int seconds)
    {
        var path = Path.Combine(Path.GetTempPath(), $"sample-{Guid.NewGuid():N}.mp4");
        await FFmpeg.Conversions.New().Start(
            $"-f lavfi -i testsrc=duration={seconds}:size=160x120:rate=10 -pix_fmt yuv420p -y \"{path}\"");
        return path;
    }

    private static string? Locate()
    {
        var candidates = new List<string?> { Environment.GetEnvironmentVariable("FFMPEG_PATH") };
        candidates.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator));
        candidates.AddRange(MediaApiDownloadFolders());

        return candidates.FirstOrDefault(d => !string.IsNullOrWhiteSpace(d)
            && File.Exists(Path.Combine(d, Exe)) && File.Exists(Path.Combine(d, ProbeExe)));
    }

    private static IEnumerable<string> MediaApiDownloadFolders()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var bin = Path.Combine(dir.FullName, "MediaPlatform.Media.Api", "bin");
            if (System.IO.Directory.Exists(bin))
                return System.IO.Directory.GetDirectories(bin, "ffmpeg", SearchOption.AllDirectories);
        }
        return [];
    }
}
