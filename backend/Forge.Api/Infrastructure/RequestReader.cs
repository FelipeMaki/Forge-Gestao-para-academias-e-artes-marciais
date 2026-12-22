using System.Text;

namespace Forge.Api.Infrastructure;

public static class RequestReader
{
    /// <summary>
    /// Reads the request body as UTF-8 text without ever buffering more than <paramref name="maxBytes"/>.
    /// Returns TooLarge=true as soon as the limit would be exceeded so callers can answer 413.
    /// </summary>
    public static async Task<(string Body, bool TooLarge)> ReadTextBoundedAsync(HttpRequest request, int maxBytes)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, request.HttpContext.RequestAborted)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                return (string.Empty, true);
            }

            buffer.Write(chunk, 0, read);
        }

        return (Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length), false);
    }
}
