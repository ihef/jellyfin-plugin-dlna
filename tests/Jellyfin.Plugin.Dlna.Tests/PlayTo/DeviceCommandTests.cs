using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Dlna.Tests.Helpers;
using Xunit;

namespace Jellyfin.Plugin.Dlna.Tests.PlayTo;

/// <summary>
/// Tests for the commands a Device sends when a Jellyfin user controls a speaker through Play To:
/// play, pause, stop, seek and volume. Each test checks the request that reaches the fake
/// renderer: the right address, the right action and the right values.
/// </summary>
public class DeviceCommandTests
{
    private const string AvTransportControl = "http://192.168.1.50:1400/MediaRenderer/AVTransport/Control";

    private const string RenderingControl = "http://192.168.1.50:1400/MediaRenderer/RenderingControl/Control";

    // Play goes to the AVTransport control URL, which the device resolves from the relative path
    // in its description.
    [Fact]
    public async Task SetPlay_SendsPlayToAvTransport()
    {
        var renderer = SonosSpeaker.Renderer().Answer("Play", Soap.Response("Play", Soap.AvTransport, string.Empty));
        using var device = await SonosSpeaker.CreateDeviceAsync(renderer);

        await device.SetPlay(CancellationToken.None);

        var request = Assert.Single(renderer.SoapRequests);
        Assert.Equal(AvTransportControl, request.Uri.ToString());
        Assert.Equal("\"urn:schemas-upnp-org:service:AVTransport:1#Play\"", request.SoapAction);
        Assert.Contains(">1</Speed>", request.Body, StringComparison.Ordinal);
    }

    // The service description is fetched the first time a command needs it and kept after that.
    [Fact]
    public async Task ServiceDescription_IsFetchedOnce()
    {
        var renderer = SonosSpeaker.Renderer()
            .Answer("Play", Soap.Response("Play", Soap.AvTransport, string.Empty))
            .Answer("Pause", Soap.Response("Pause", Soap.AvTransport, string.Empty));
        using var device = await SonosSpeaker.CreateDeviceAsync(renderer);

        await device.SetPlay(CancellationToken.None);
        await device.SetPause(CancellationToken.None);
        await device.SetPlay(CancellationToken.None);

        Assert.Single(renderer.Requests, r => r.Uri.AbsolutePath == "/xml/AVTransport1.xml");
        Assert.Equal(["Play", "Pause", "Play"], renderer.SoapRequests.Select(r => r.SoapAction!.Trim('"').Split('#')[1]));
    }

    // Pause is sent to AVTransport, and the device marks itself paused straight away so the
    // Jellyfin client updates without waiting for the next poll.
    [Fact]
    public async Task SetPause_SendsPauseAndMarksPaused()
    {
        var renderer = SonosSpeaker.Renderer().Answer("Pause", Soap.Response("Pause", Soap.AvTransport, string.Empty));
        using var device = await SonosSpeaker.CreateDeviceAsync(renderer);

        await device.SetPause(CancellationToken.None);

        Assert.Equal(AvTransportControl, Assert.Single(renderer.SoapRequests).Uri.ToString());
        Assert.True(device.IsPaused);
    }

    // Stop is sent to AVTransport.
    [Fact]
    public async Task SetStop_SendsStop()
    {
        var renderer = SonosSpeaker.Renderer().Answer("Stop", Soap.Response("Stop", Soap.AvTransport, string.Empty));
        using var device = await SonosSpeaker.CreateDeviceAsync(renderer);

        await device.SetStop(CancellationToken.None);

        Assert.EndsWith("#Stop\"", Assert.Single(renderer.SoapRequests).SoapAction, StringComparison.Ordinal);
    }

    // A seek is sent as a time from the start of the track, in hh:mm:ss.
    [Fact]
    public async Task Seek_SendsRelativeTime()
    {
        var renderer = SonosSpeaker.Renderer().Answer("Seek", Soap.Response("Seek", Soap.AvTransport, string.Empty));
        using var device = await SonosSpeaker.CreateDeviceAsync(renderer);

        await device.Seek(new TimeSpan(1, 2, 3), CancellationToken.None);

        var body = Assert.Single(renderer.SoapRequests).Body;
        Assert.Contains(">REL_TIME</Unit>", body, StringComparison.Ordinal);
        Assert.Contains(">01:02:03</Target>", body, StringComparison.Ordinal);
    }

    // A volume change goes to RenderingControl, and the device keeps the new volume.
    [Fact]
    public async Task SetVolume_SendsVolumeToRenderingControl()
    {
        var renderer = SonosSpeaker.Renderer().Answer("SetVolume", Soap.Response("SetVolume", Soap.RenderingControl, string.Empty));
        using var device = await SonosSpeaker.CreateDeviceAsync(renderer);

        await device.SetVolume(30, CancellationToken.None);

        var request = Assert.Single(renderer.SoapRequests);
        Assert.Equal(RenderingControl, request.Uri.ToString());
        Assert.Contains(">30</DesiredVolume>", request.Body, StringComparison.Ordinal);
        Assert.Equal(30, device.Volume);
    }
}
