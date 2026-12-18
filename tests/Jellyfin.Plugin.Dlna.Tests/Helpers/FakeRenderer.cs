using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Jellyfin.Plugin.Dlna.Tests.Helpers;

/// <summary>
/// A stand-in for a renderer on the network. It answers the plugin's HTTP requests from canned
/// responses and records every request, so tests can check what the plugin sent without a
/// speaker, a network or a running server.
/// </summary>
/// <remarks>
/// GET requests are answered by path, such as /xml/device_description.xml. SOAP requests are
/// answered by the action name in their SOAPACTION header, such as GetTransportInfo. Anything
/// else gets 404 Not Found, like a real device would answer for an unknown path.
/// </remarks>
internal sealed class FakeRenderer : HttpMessageHandler, IHttpClientFactory
{
    private readonly Dictionary<string, (HttpStatusCode Status, string Body)> _paths = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (HttpStatusCode Status, string Body)> _actions = new(StringComparer.Ordinal);

    /// <summary>
    /// Gets every request the plugin sent, in order.
    /// </summary>
    public List<RecordedRequest> Requests { get; } = [];

    /// <summary>
    /// Gets the SOAP requests only.
    /// </summary>
    public IEnumerable<RecordedRequest> SoapRequests => Requests.Where(r => r.SoapAction is not null);

    // Answers GET requests for a path with the given body.
    public FakeRenderer Serve(string path, string body, HttpStatusCode status = HttpStatusCode.OK)
    {
        _paths[path] = (status, body);
        return this;
    }

    // Answers GET requests for a path with a file from the TestData folder.
    public FakeRenderer ServeFile(string path, string testDataFile)
        => Serve(path, TestData.Read(testDataFile));

    // Answers SOAP requests for an action with the given body.
    public FakeRenderer Answer(string action, string body, HttpStatusCode status = HttpStatusCode.OK)
    {
        _actions[action] = (status, body);
        return this;
    }

    // The plugin asks the factory for a client for each request. Each client shares this handler,
    // and must not dispose it, so later requests still reach the fake renderer.
    public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var soapAction = request.Headers.TryGetValues("SOAPACTION", out var values) ? values.First() : null;
        var contentFeatures = request.Headers.TryGetValues("contentFeatures.dlna.org", out var features) ? features.First() : null;

        Requests.Add(new RecordedRequest(
            request.Method,
            request.RequestUri!,
            soapAction,
            body,
            contentFeatures,
            request.Content?.Headers.ContentType?.ToString()));

        (HttpStatusCode Status, string Body) answer;
        if (soapAction is not null)
        {
            // The header looks like "urn:schemas-upnp-org:service:AVTransport:1#Play", in quotes
            var action = soapAction.Trim('"').Split('#').Last();
            if (!_actions.TryGetValue(action, out answer))
            {
                answer = (HttpStatusCode.NotFound, string.Empty);
            }
        }
        else if (!_paths.TryGetValue(request.RequestUri!.AbsolutePath, out answer))
        {
            answer = (HttpStatusCode.NotFound, string.Empty);
        }

        return new HttpResponseMessage(answer.Status)
        {
            Content = new StringContent(answer.Body, Encoding.UTF8, "text/xml")
        };
    }
}

/// <summary>
/// One request the plugin sent to the fake renderer.
/// </summary>
internal sealed record RecordedRequest(
    HttpMethod Method,
    Uri Uri,
    string? SoapAction,
    string Body,
    string? ContentFeatures,
    string? ContentType);
