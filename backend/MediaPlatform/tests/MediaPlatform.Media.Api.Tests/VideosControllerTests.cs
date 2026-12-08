using System.Data.Common;
using System.Security.Claims;
using MassTransit;
using MediaPlatform.Media.Api.Data;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MediaPlatform.Contracts.Search;
using MediaPlatform.Media.Api.Controllers;
using MediaPlatform.Media.Api.Entities;
using MediaPlatform.Media.Api.Messages;
using MediaPlatform.Media.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MediaPlatform.Media.Api.Tests;

public class VideosControllerTests : IDisposable
{
    private readonly SqliteMediaDb _db = new();
    private readonly IFileStorageService _storage = Substitute.For<IFileStorageService>();
    private readonly ISendEndpointProvider _sendProvider = Substitute.For<ISendEndpointProvider>();
    private readonly ISendEndpoint _sendEndpoint = Substitute.For<ISendEndpoint>();
    private readonly Guid _userId = Guid.NewGuid();

    public VideosControllerTests()
    {
        _sendProvider.GetSendEndpoint(Arg.Any<Uri>()).Returns(_sendEndpoint);
    }

    public void Dispose() => _db.Dispose();

    private VideosController CreateController(Guid? userId = null, MediaDbContext? context = null)
    {
        var claims = userId is { } id
            ? new[] { new Claim(ClaimTypes.NameIdentifier, id.ToString()), new Claim(ClaimTypes.Name, "john"), new Claim("displayName", "John Doe") }
            : [];

        return new VideosController(context ?? _db.CreateContext(), _sendProvider, _storage)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, userId is null ? null : "test")) }
            }
        };
    }

    private Video SeedVideo(VideoStatus status = VideoStatus.Ready, DateTime? createdAt = null)
    {
        var video = new Video { Title = $"Video {status}", VideoUrl = "http://cdn/v.mp4", Status = status, CreatedAt = createdAt ?? DateTime.UtcNow };
        using var db = _db.CreateContext();
        db.Videos.Add(video);
        db.SaveChanges();
        return video;
    }

    [Fact]
    public async Task Upload_stages_raw_file_saves_processing_row_and_sends_event_to_the_queue()
    {
        var file = TestFiles.Create("holiday.mp4", "video/mp4");
        int? rowsWhenSent = null;
        _sendEndpoint.When(e => e.Send(Arg.Any<VideoUploadedEvent>(), Arg.Any<CancellationToken>()))
            .Do(_ => { using var db = _db.CreateContext(); rowsWhenSent = db.Videos.Count(); });

        var result = await CreateController(_userId).UploadVideo(new UploadVideoRequest("Holiday", "Beach", file));

        Assert.IsType<AcceptedResult>(result);

        using var db = _db.CreateContext();
        var video = Assert.Single(db.Videos);
        Assert.Equal(VideoStatus.Processing, video.Status);
        Assert.Equal(_userId, video.AuthorId);
        Assert.Equal("John Doe", video.AuthorDisplayName);

        var expectedKey = $"{video.Id}.mp4";
        await _storage.Received(1).UploadRawAsync(Arg.Any<Stream>(), expectedKey, "video/mp4", Arg.Any<CancellationToken>());
        // Send to the explicit queue (Azure Service Bus Basic has no topics, so no Publish).
        await _sendProvider.Received(1).GetSendEndpoint(new Uri($"queue:{MessagingQueues.VideoProcessing}"));
        await _sendEndpoint.Received(1).Send(
            new VideoUploadedEvent(video.Id, expectedKey, "holiday.mp4", "video/mp4"), Arg.Any<CancellationToken>());
        // Bus outbox: a Send after SaveChangesAsync is never stored, so it must come first.
        Assert.Equal(0, rowsWhenSent);
    }

    [Fact]
    public async Task Upload_does_not_save_or_send_when_staging_fails()
    {
        _storage.UploadRawAsync(Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new IOException("MinIO down"));

        await Assert.ThrowsAsync<IOException>(() =>
            CreateController(_userId).UploadVideo(new UploadVideoRequest("T", null, TestFiles.Create("a.mp4", "video/mp4"))));

        using var db = _db.CreateContext();
        Assert.Empty(db.Videos);
        await _sendProvider.DidNotReceiveWithAnyArgs().GetSendEndpoint(default!);
    }

    [Fact]
    public async Task List_returns_only_ready_videos_newest_first()
    {
        var older = SeedVideo(VideoStatus.Ready, DateTime.UtcNow.AddMinutes(-5));
        var newer = SeedVideo(VideoStatus.Ready);
        SeedVideo(VideoStatus.Processing);
        SeedVideo(VideoStatus.Failed);

        var result = Assert.IsType<OkObjectResult>(await CreateController().GetVideos(new GetVideosQuery()));

        var items = (IEnumerable<VideoDto>)result.Value!.GetType().GetProperty("items")!.GetValue(result.Value)!;
        Assert.Equal([newer.Id, older.Id], items.Select(v => v.Id));
    }

    [Fact]
    public async Task Get_by_id_increments_views_and_reports_like_state()
    {
        var video = SeedVideo();
        await CreateController(_userId).ToggleLike(video.Id);

        var anonymous = Assert.IsType<VideoDto>(Assert.IsType<OkObjectResult>(await CreateController().GetVideoById(video.Id)).Value);
        var liker = Assert.IsType<VideoDto>(Assert.IsType<OkObjectResult>(await CreateController(_userId).GetVideoById(video.Id)).Value);

        Assert.Equal(1, anonymous.ViewsCount);
        Assert.False(anonymous.IsLiked);
        Assert.Equal(2, liker.ViewsCount);
        Assert.True(liker.IsLiked);
        Assert.Equal(1, liker.LikesCount);
    }

    [Fact]
    public async Task Get_by_id_increments_the_stored_count_and_counts_likes_in_the_database()
    {
        var video = SeedVideo();
        using (var db = _db.CreateContext())
        {
            // A count written by other requests/replicas since any earlier read.
            await db.Videos.Where(v => v.Id == video.Id).ExecuteUpdateAsync(
                s => s.SetProperty(v => v.ViewsCount, 41), TestContext.Current.CancellationToken);
            db.VideoLikes.AddRange(
                new VideoLike { VideoId = video.Id, UserId = Guid.NewGuid() },
                new VideoLike { VideoId = video.Id, UserId = Guid.NewGuid() });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var dto = Assert.IsType<VideoDto>(Assert.IsType<OkObjectResult>(await CreateController(_userId).GetVideoById(video.Id)).Value);

        Assert.Equal(42, dto.ViewsCount);
        Assert.Equal(2, dto.LikesCount);
        Assert.False(dto.IsLiked); // liked by others, not by the current user
        using var check = _db.CreateContext();
        Assert.Equal(42, check.Videos.Single(v => v.Id == video.Id).ViewsCount);
    }

    [Fact]
    public async Task Get_by_id_does_not_lose_a_view_counted_by_a_concurrent_request()
    {
        var video = SeedVideo();
        // Another request counts its view just before this request writes its own.
        // A read-modify-write would overwrite it with a stale value (1 instead of 2).
        var concurrentView = new BeforeFirstVideoUpdate(() =>
        {
            using var other = _db.CreateContext();
            other.Videos.Where(v => v.Id == video.Id)
                .ExecuteUpdate(s => s.SetProperty(v => v.ViewsCount, v => v.ViewsCount + 1));
        });
        var options = new DbContextOptionsBuilder<MediaDbContext>()
            .UseSqlite(_db.Connection).AddInterceptors(concurrentView).Options;

        var dto = Assert.IsType<VideoDto>(Assert.IsType<OkObjectResult>(
            await CreateController(context: new MediaDbContext(options)).GetVideoById(video.Id)).Value);

        Assert.True(concurrentView.Fired);
        Assert.Equal(2, dto.ViewsCount);
        using var check = _db.CreateContext();
        Assert.Equal(2, check.Videos.Single(v => v.Id == video.Id).ViewsCount);
    }

    /// <summary>Runs <paramref name="onUpdate"/> once, right before the first UPDATE of "Videos".</summary>
    private sealed class BeforeFirstVideoUpdate(Action onUpdate) : DbCommandInterceptor
    {
        public bool Fired { get; private set; }

        private void Check(DbCommand command)
        {
            if (Fired || !command.CommandText.Contains("UPDATE \"Videos\"", StringComparison.OrdinalIgnoreCase)) return;
            Fired = true;
            onUpdate();
        }

        public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        { Check(command); return result; }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        { Check(command); return ValueTask.FromResult(result); }

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        { Check(command); return result; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        { Check(command); return ValueTask.FromResult(result); }
    }

    [Fact]
    public async Task Get_by_unknown_id_returns_404() =>
        Assert.IsType<NotFoundObjectResult>(await CreateController().GetVideoById(Guid.NewGuid()));

    [Fact]
    public async Task Toggle_like_twice_returns_to_unliked()
    {
        var video = SeedVideo();

        var first = Assert.IsType<OkObjectResult>(await CreateController(_userId).ToggleLike(video.Id));
        var second = Assert.IsType<OkObjectResult>(await CreateController(_userId).ToggleLike(video.Id));

        Assert.Equal(new LikeStatusResponse(true, 1), first.Value);
        Assert.Equal(new LikeStatusResponse(false, 0), second.Value);
    }

    [Fact]
    public async Task Toggle_like_on_unknown_video_returns_404() =>
        Assert.IsType<NotFoundObjectResult>(await CreateController(_userId).ToggleLike(Guid.NewGuid()));

    [Fact]
    public async Task Toggle_like_on_a_ready_video_sends_VideoIndexed_with_the_new_count_before_saving()
    {
        var video = SeedVideo();
        int? likesWhenSent = null;
        _sendEndpoint.When(e => e.Send(Arg.Any<VideoIndexed>(), Arg.Any<CancellationToken>()))
            .Do(_ => { using var db = _db.CreateContext(); likesWhenSent = db.VideoLikes.Count(); });

        await CreateController(_userId).ToggleLike(video.Id);

        await _sendProvider.Received(1).GetSendEndpoint(SearchQueues.IndexingAddress);
        await _sendEndpoint.Received(1).Send(
            Arg.Is<VideoIndexed>(m => m.Id == video.Id && m.LikesCount == 1 && m.Title == video.Title),
            Arg.Any<CancellationToken>());
        // Bus outbox: the message is stored by the same SaveChangesAsync as the like.
        Assert.Equal(0, likesWhenSent);

        _sendEndpoint.ClearReceivedCalls();
        await CreateController(_userId).ToggleLike(video.Id);

        await _sendEndpoint.Received(1).Send(
            Arg.Is<VideoIndexed>(m => m.Id == video.Id && m.LikesCount == 0), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(VideoStatus.Processing)]
    [InlineData(VideoStatus.Failed)]
    public async Task Toggle_like_on_a_video_that_is_not_ready_does_not_index_it(VideoStatus status)
    {
        var video = SeedVideo(status);

        Assert.IsType<OkObjectResult>(await CreateController(_userId).ToggleLike(video.Id));

        await _sendEndpoint.DidNotReceiveWithAnyArgs().Send(default(VideoIndexed)!, default);
    }
}
