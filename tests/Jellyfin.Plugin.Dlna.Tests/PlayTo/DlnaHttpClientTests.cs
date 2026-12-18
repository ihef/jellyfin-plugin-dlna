using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Dlna.Common;
using Jellyfin.Plugin.Dlna.PlayTo;
using Jellyfin.Plugin.Dlna.Tests.Helpers;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.Dlna.Tests.PlayTo;

/// <summary>
/// Tests for DlnaHttpClient, which sends every Play To request to a renderer. SOAP commands are
/// HTTP POSTs with a SOAPACTION header naming the service and action. Renderers are strict about
/// that header, so a wrong format means the speaker ignores the command.
/// </summary>
public class DlnaHttpClientTests
{
    private const string ControlUrl = "http://192.168.1.50:1400/MediaRenderer/AVTransport/Control";

    private static readonly DeviceService AvTransport = new()
    {
        ServiceType = Soap.AvTransport,
        ControlUrl = "/MediaRenderer/AVTransport/Control"
    };

    // A command is a POST to the control URL, with the action in a quoted SOAPACTION header, an
    // XML body and no caching.
    [Fact]
    public async Task SendCommand_PostsSoapActionAndBody()
    {
        var renderer = new FakeRenderer().Answer("Play", Soap.Response("Play", Soap.AvTransport, string.Empty));
        var client = new DlnaHttpClient(NullLogger.Instance, renderer);

        await client.SendCommandAsync(ControlUrl, AvTransport, "Play", "<body/>", cancellationToken: CancellationToken.None);

        var request = Assert.Single(renderer.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(ControlUrl, request.Uri.ToString());
        Assert.Equal("\"urn:schemas-upnp-org:service:AVTransport:1#Play\"", request.SoapAction);
        Assert.Equal("<body/>", request.Body);
        Assert.Equal("text/xml; charset=utf-8", request.ContentType);
        Assert.Null(request.ContentFeatures);
    }

    // When the caller passes a DLNA content features value, it goes in its own header.
    [Fact]
    public async Task SendCommand_WithHeader_SendsContentFeatures()
    {
        var renderer = new FakeRenderer().Answer("SetAVTransportURI", Soap.Response("SetAVTransportURI", Soap.AvTransport, string.Empty));
        var client = new DlnaHttpClient(NullLogger.Instance, renderer);

        await client.SendCommandAsync(ControlUrl, AvTransport, "SetAVTransportURI", "<body/>", "DLNA.ORG_PN=MP3", CancellationToken.None);

        Assert.Equal("DLNA.ORG_PN=MP3", renderer.Requests.Single().ContentFeatures);
    }

    // The answer comes back parsed as XML.
    [Fact]
    public async Task SendCommand_ReturnsParsedAnswer()
    {
        var renderer = new FakeRenderer().Answer(
            "GetTransportInfo",
            Soap.Response("GetTransportInfo", Soap.AvTransport, "<CurrentTransportState>PLAYING</CurrentTransportState>"));
        var client = new DlnaHttpClient(NullLogger.Instance, renderer);

        var document = await client.SendCommandAsync(ControlUrl, AvTransport, "GetTransportInfo", "<body/>", cancellationToken: CancellationToken.None);

        Assert.Equal("PLAYING", document?.Descendants("CurrentTransportState").Single().Value);
    }

    // A renderer that refuses a command answers 500 with a UPnP error. The client logs it and
    // throws, so the caller knows the command did not take effect.
    [Fact]
    public async Task SendCommand_ErrorAnswer_Throws()
    {
        var fault = "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body><s:Fault>"
            + "<detail><UPnPError xmlns=\"urn:schemas-upnp-org:control-1-0\"><errorCode>701</errorCode>"
            + "<errorDescription>Transition not available</errorDescription></UPnPError></detail>"
            + "</s:Fault></s:Body></s:Envelope>";
        var renderer = new FakeRenderer().Answer("Play", fault, HttpStatusCode.InternalServerError);
        var client = new DlnaHttpClient(NullLogger.Instance, renderer);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(
            () => client.SendCommandAsync(ControlUrl, AvTransport, "Play", "<body/>", cancellationToken: CancellationToken.None));

        Assert.Equal(HttpStatusCode.InternalServerError, ex.StatusCode);
    }

    // An & that is not part of an entity is escaped before parsing, and entities that are already
    // escaped are left alone.
    [Fact]
    public async Task GetData_RepairsBareAmpersands()
    {
        var renderer = new FakeRenderer().Serve("/a.xml", "<a><b>Tom & Jerry &amp; Friends</b></a>");
        var client = new DlnaHttpClient(NullLogger.Instance, renderer);

        var document = await client.GetDataAsync("http://192.168.1.50:1400/a.xml", CancellationToken.None);

        Assert.Equal("Tom & Jerry & Friends", document?.Root?.Value);
    }
}
