using MassTransit;
using MassTransit.Testing;
using MediaPlatform.Contracts.Search;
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
/// Storage is a substitute; the FFmpeg tests run the real binaries (see <see cref="TestFfmpeg"/>).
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

    private Video Seed(VideoStatus status, int likes = 0)
    {
        var video = new Video
        {
            Title = "Holiday", Description = "Beach", Status = status,
            AuthorId = Guid.NewGuid(), AuthorName = "john", AuthorDisplayName = "John Doe",
        };
        video.Likes.AddRange(Enumerable.Range(0, likes).Select(_ => new VideoLike { UserId = Guid.NewGuid() }));
        using var db = _db.CreateContext();
        db.Videos.Add(video);
        db.SaveChanges();
        return video;
    }

    private Video Load(Guid id)
    {
        using var db = _db.CreateContext();
        return db.Videos.Single(v => v.Id == id);
    }

    private IEnumerable<ISentMessage<VideoIndexed>> SentIndexed => _harness.Sent.Select<VideoIndexed>();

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
        Assert.Empty(SentIndexed);
    }

    [Theory]
    [InlineData(VideoStatus.Ready)]
    [InlineData(VideoStatus.Failed)]
    public async Task Redelivered_message_for_finished_video_does_no_processing_work(VideoStatus status)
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
        // Failed videos are never searchable.
        Assert.Empty(SentIndexed);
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

    [Fact]
    public async Task Redelivery_for_a_ready_video_resends_VideoIndexed()
    {
        // Covers a crash between saving Ready and sending: the unacked message comes back.
        var video = Seed(VideoStatus.Ready, likes: 2);

        await ConsumeAsync(new VideoUploadedEvent(video.Id, "k.mp4", "a.mp4", "video/mp4"));

        var sent = Assert.Single(SentIndexed).Context;
        Assert.Equal(SearchQueues.Indexing, sent.DestinationAddress!.AbsolutePath.Trim('/'));
        Assert.Equal(video.Id, sent.Message.Id);
        Assert.Equal(2, sent.Message.LikesCount);
    }

    [Fact]
    public async Task Redelivery_for_a_failed_video_does_not_index_it()
    {
        var video = Seed(VideoStatus.Failed);

        await ConsumeAsync(new VideoUploadedEvent(video.Id, "k.mp4", "a.mp4", "video/mp4"));

        Assert.Empty(SentIndexed);
    }

    [Fact]
    public async Task Real_video_is_probed_thumbnailed_published_marked_ready_and_indexed()
    {
        TestFfmpeg.Require();
        var sample = await TestFfmpeg.CreateSampleVideoAsync(seconds: 2);
        try
        {
            var video = Seed(VideoStatus.Processing, likes: 1);
            _storage.DownloadRawToFileAsync("raw.mp4", Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(ci => { File.Copy(sample, ci.ArgAt<string>(1)); return Task.CompletedTask; });
            long thumbnailBytes = 0, videoBytes = 0;
            _storage.UploadFileAsync(Arg.Any<Stream>(), $"{video.Id}.jpg", "image/jpeg")
                .Returns(ci => { thumbnailBytes = ci.ArgAt<Stream>(0).Length; return "http://cdn/thumb.jpg"; });
            _storage.UploadFileAsync(Arg.Any<Stream>(), "holiday.mp4", "video/mp4")
                .Returns(ci => { videoBytes = ci.ArgAt<Stream>(0).Length; return "http://cdn/holiday.mp4"; });

            await ConsumeAsync(new VideoUploadedEvent(video.Id, "raw.mp4", "holiday.mp4", "video/mp4"));

            var saved = Load(video.Id);
            Assert.Equal(VideoStatus.Ready, saved.Status);
            Assert.InRange(saved.DurationSeconds, 1.8, 2.2);
            Assert.Equal("http://cdn/thumb.jpg", saved.ThumbnailUrl);
            Assert.Equal("http://cdn/holiday.mp4", saved.VideoUrl);
            Assert.True(thumbnailBytes > 0, "thumbnail was empty");
            Assert.Equal(new FileInfo(sample).Length, videoBytes);
            await _storage.Received(1).DeleteRawAsync("raw.mp4", Arg.Any<CancellationToken>());

            var indexed = Assert.Single(SentIndexed).Context.Message;
            Assert.Equal(video.Id, indexed.Id);
            Assert.Equal("Holiday", indexed.Title);
            Assert.Equal("http://cdn/thumb.jpg", indexed.ThumbnailUrl);
            Assert.Equal(saved.DurationSeconds, indexed.DurationSeconds);
            Assert.Equal(1, indexed.LikesCount);
            Assert.Equal("John Doe", indexed.AuthorDisplayName);
            Assert.False(await _harness.Published.Any<Fault<VideoUploadedEvent>>(TestContext.Current.CancellationToken));
        }
        finally
        {
            File.Delete(sample);
        }
    }

    [Fact]
    public async Task File_ffmpeg_cannot_read_ends_as_failed_without_indexing()
    {
        TestFfmpeg.Require();
        var video = Seed(VideoStatus.Processing);
        _storage.DownloadRawToFileAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ci => File.WriteAllBytesAsync(ci.ArgAt<string>(1), new byte[4096]));

        await ConsumeAsync(new VideoUploadedEvent(video.Id, "raw.mp4", "broken.mp4", "video/mp4"));

        Assert.Equal(VideoStatus.Failed, StatusOf(video.Id));
        await _storage.DidNotReceiveWithAnyArgs().UploadFileAsync(default!, default!, default!);
        await _storage.Received(1).DeleteRawAsync("raw.mp4", Arg.Any<CancellationToken>());
        Assert.Empty(SentIndexed);
    }
}
