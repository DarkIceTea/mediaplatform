using MassTransit;
using MassTransit.Testing;
using MediaPlatform.Media.Api.Consumers;
using MediaPlatform.Media.Api.Data;
using MediaPlatform.Media.Api.Entities;
using MediaPlatform.Media.Api.Messages;
using MediaPlatform.Media.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MediaPlatform.Media.Api.Tests;

/// <summary>
/// Runs the consumer on MassTransit's in-memory test harness with the same retry policy shape as
/// Program.cs (RetryLimit retries), so GetRetryAttempt() behaves as in production.
/// The FFmpeg step is not reached here: these tests cover the paths around it (lookup, idempotency, failure).
/// </summary>
public class ProcessVideoConsumerTests : IAsyncDisposable
{
    private readonly SqliteMediaDb _db = new();
    private readonly IFileStorageService _storage = Substitute.For<IFileStorageService>();
    private readonly ServiceProvider _provider;
    private readonly ITestHarness _harness;

    public ProcessVideoConsumerTests()
    {
        _provider = new ServiceCollection()
            .AddLogging()
            .AddDbContext<MediaDbContext>(o => o.UseSqlite(_db.Connection))
            .AddSingleton(_storage)
            .AddMassTransitTestHarness(x =>
                // Immediate instead of RetryInterval so the test doesn't wait 3 × 5 s.
                x.AddConsumer<ProcessVideoConsumer>(c => c.UseMessageRetry(r => r.Immediate(ProcessVideoConsumer.RetryLimit))))
            .BuildServiceProvider(true);

        _harness = _provider.GetRequiredService<ITestHarness>();
    }

    public async ValueTask DisposeAsync()
    {
        await _harness.Stop();
        await _provider.DisposeAsync();
        _db.Dispose();
    }

    private Video Seed(VideoStatus status)
    {
        var video = new Video { Title = "v", Status = status };
        using var db = _db.CreateContext();
        db.Videos.Add(video);
        db.SaveChanges();
        return video;
    }

    private async Task ConsumeAsync(VideoUploadedEvent message)
    {
        await _harness.Start();
        await _harness.Bus.Publish(message, TestContext.Current.CancellationToken);
        Assert.True(await _harness.GetConsumerHarness<ProcessVideoConsumer>().Consumed.Any<VideoUploadedEvent>(TestContext.Current.CancellationToken));
        await _harness.InactivityTask;
    }

    private VideoStatus StatusOf(Guid id)
    {
        using var db = _db.CreateContext();
        return db.Videos.Single(v => v.Id == id).Status;
    }

    [Fact]
    public async Task Unknown_video_discards_the_raw_upload()
    {
        await ConsumeAsync(new VideoUploadedEvent(Guid.NewGuid(), "orphan.mp4", "a.mp4", "video/mp4"));

        await _storage.Received(1).DeleteRawAsync("orphan.mp4", Arg.Any<CancellationToken>());
        await _storage.DidNotReceiveWithAnyArgs().DownloadRawToFileAsync(default!, default!, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(VideoStatus.Ready)]
    [InlineData(VideoStatus.Failed)]
    public async Task Redelivered_message_for_finished_video_is_a_no_op(VideoStatus status)
    {
        var video = Seed(status);

        await ConsumeAsync(new VideoUploadedEvent(video.Id, "k.mp4", "a.mp4", "video/mp4"));

        Assert.Equal(status, StatusOf(video.Id));
        Assert.Empty(_storage.ReceivedCalls());
    }

    [Fact]
    public async Task Failure_is_retried_then_video_is_marked_failed_and_raw_is_deleted_without_faulting()
    {
        var video = Seed(VideoStatus.Processing);
        _storage.DownloadRawToFileAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new IOException("storage unavailable"));

        await ConsumeAsync(new VideoUploadedEvent(video.Id, "raw.mp4", "a.mp4", "video/mp4"));

        // First attempt + RetryLimit retries, each one with a fresh download.
        await _storage.Received(ProcessVideoConsumer.RetryLimit + 1)
            .DownloadRawToFileAsync("raw.mp4", Arg.Any<string>(), Arg.Any<CancellationToken>());
        Assert.Equal(VideoStatus.Failed, StatusOf(video.Id));
        await _storage.Received(1).DeleteRawAsync("raw.mp4", Arg.Any<CancellationToken>());
        // The last attempt swallows the exception, so no Fault is published (nothing lands in the error queue).
        Assert.False(await _harness.Published.Any<Fault<VideoUploadedEvent>>(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Working_directory_is_removed_after_failure()
    {
        var video = Seed(VideoStatus.Processing);
        string? downloadPath = null;
        _storage.DownloadRawToFileAsync(Arg.Any<string>(), Arg.Do<string>(p => downloadPath = p), Arg.Any<CancellationToken>())
            .ThrowsAsync(new IOException("boom"));

        await ConsumeAsync(new VideoUploadedEvent(video.Id, "raw.mp4", "a.mp4", "video/mp4"));

        Assert.NotNull(downloadPath);
        Assert.False(Directory.Exists(Path.GetDirectoryName(downloadPath)));
    }
}
