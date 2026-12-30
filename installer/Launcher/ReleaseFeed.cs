using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;

namespace Maimai.Updates;

internal static class ReleaseFeed
{
    internal static Version VersionFrom(byte[] bytes)
    {
        var text = Encoding.UTF8.GetString(bytes).Trim();
        if (!Version.TryParse(text, out var v) || v.Revision < 0 || v.ToString() != text)
            throw new InvalidDataException("更新バージョンの形式が不正です。");
        return v;
    }

    internal static async Task<byte[]> Download(HttpClient client, string repository, string asset,
        int limit, CancellationToken token)
    {
        if (!Regex.IsMatch(repository, @"\A[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9_-][A-Za-z0-9_.-]{0,99}\z") ||
            !Regex.IsMatch(asset, @"\A(?:latest\.txt|VoiceInputIME-\d+\.\d+\.\d+\.\d+\.pkg)\z"))
            throw new InvalidDataException("更新先が不正です。");
        var url = $"https://github.com/{repository}/releases/latest/download/{asset}";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("stt-maimai-updater/1.0");
        request.Headers.CacheControl = new() { NoCache = true };
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long length && (length <= 0 || length > limit))
            throw new InvalidDataException();
        await using var input = await response.Content.ReadAsStreamAsync(token);
        using var output = new MemoryStream();
        var buffer = new byte[Math.Min(limit + 1, 65536)];
        int n;
        while ((n = await input.ReadAsync(buffer, token)) != 0)
        {
            if (output.Length + n > limit) throw new InvalidDataException();
            output.Write(buffer, 0, n);
        }
        if (output.Length == 0) throw new InvalidDataException();
        return output.ToArray();
    }
}
