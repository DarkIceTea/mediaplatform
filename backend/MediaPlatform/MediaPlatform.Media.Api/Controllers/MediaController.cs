using MediaPlatform.Media.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediaPlatform.Media.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class MediaController : ControllerBase
{
    private readonly IFileStorageService _fileStorage;

    public MediaController(IFileStorageService fileStorage) => _fileStorage = fileStorage;

    [Authorize]
    [HttpPost("upload-image")]
    public async Task<IActionResult> UploadImage([FromForm] UploadImageRequest request)
    {
        var file = request.File;
        await using var stream = file.OpenReadStream();
        var url = await _fileStorage.UploadFileAsync(stream, file.FileName, file.ContentType);
        return Ok(new { url });
    }
}

public record UploadImageRequest(IFormFile File);