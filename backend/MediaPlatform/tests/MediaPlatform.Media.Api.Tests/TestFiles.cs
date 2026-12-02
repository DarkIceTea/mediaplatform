using Microsoft.AspNetCore.Http;

namespace MediaPlatform.Media.Api.Tests;

internal static class TestFiles
{
    public static IFormFile Create(string fileName, string contentType, long length = 1024)
    {
        var stream = new MemoryStream(new byte[length]);
        return new FormFile(stream, 0, length, "file", fileName)
        {
            Headers = new HeaderDictionary(),
            ContentType = contentType
        };
    }
}
