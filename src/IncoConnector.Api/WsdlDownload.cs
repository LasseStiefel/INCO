using System.Net;
using System.Xml;
using System.Xml.Linq;

namespace IncoConnector.Api;

internal static class WsdlDownload
{
    private const int MaxBytes = 2 * 1024 * 1024;
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
        MaxAutomaticRedirections = 5
    });

    public static async Task<string> Fetch(string? address, CancellationToken token)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") || string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidOperationException("Enter an HTTP or HTTPS WSDL URL without embedded credentials.");

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            using var response = await Client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"The WSDL server returned HTTP {(int)response.StatusCode}.");
            if (response.Content.Headers.ContentLength > MaxBytes)
                throw new InvalidOperationException("WSDL documents are limited to 2 MB.");

            await using var input = await response.Content.ReadAsStreamAsync(deadline.Token);
            using var xml = new MemoryStream();
            var buffer = new byte[8192];
            int count;
            while ((count = await input.ReadAsync(buffer, deadline.Token)) > 0)
            {
                if (xml.Length + count > MaxBytes)
                    throw new InvalidOperationException("WSDL documents are limited to 2 MB.");
                xml.Write(buffer, 0, count);
            }
            xml.Position = 0;
            using var reader = XmlReader.Create(xml, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            return XDocument.Load(reader).ToString(SaveOptions.DisableFormatting);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new InvalidOperationException("The WSDL download timed out.");
        }
        catch (HttpRequestException)
        {
            throw new InvalidOperationException("Could not reach the WSDL server.");
        }
        catch (XmlException)
        {
            throw new InvalidOperationException("The URL did not return valid WSDL XML.");
        }
    }
}
