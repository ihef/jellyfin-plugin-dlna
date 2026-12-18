using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Dlna.PlayTo;
using Jellyfin.Plugin.Dlna.Tests.Helpers;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.Dlna.Tests.PlayTo;

/// <summary>
/// Tests for Device.CreateuPnpDeviceAsync, which Play To calls when it discovers a renderer. It
/// fetches the device description XML from the address in the SSDP announcement and reads the
/// name, model, id and services from it. The name it builds is what users see in the Play To list
/// of Jellyfin clients, so this is where Sonos room names come from.
/// </summary>
public class DeviceDescriptionTests
{
    // A Sonos S1 speaker's identity fields come from the root device in its description.
    [Fact]
    public async Task SonosS1_ReadsIdentity()
    {
        var device = await SonosSpeaker.CreateDeviceAsync(SonosSpeaker.Renderer());
        var info = device.Properties;

        Assert.Equal("Sonos, Inc.", info.Manufacturer);
        Assert.Equal("Sonos Play:1", info.ModelName);
        Assert.Equal("S1", info.ModelNumber);
        Assert.Equal("Sonos Play:1", info.ModelDescription);
        Assert.Equal("uuid:RINCON_000E58A0B1C201400", info.UUID);
        Assert.Equal("00-0E-58-A0-B1-C2:0", info.SerialNumber);
        Assert.Equal("http://www.sonos.com", info.ManufacturerUrl);
        Assert.Equal("http://192.168.1.50:1400", info.BaseUrl);
        Assert.Equal(SonosSpeaker.S1DescriptionUrl, info.BaseUri);
    }

    // The icon is read from the first icon in the description.
    [Fact]
    public async Task SonosS1_ReadsIcon()
    {
        var device = await SonosSpeaker.CreateDeviceAsync(SonosSpeaker.Renderer());
        var icon = device.Properties.Icon;

        Assert.NotNull(icon);
        Assert.Equal("/img/icon-S1.png", icon.Url);
        Assert.Equal("image/png", icon.MimeType);
        Assert.Equal(48, icon.Width);
        Assert.Equal(48, icon.Height);
    }

    // The plugin names a device "friendlyName roomName". On Sonos the friendlyName is "IP - Model"
    // on S1, so the room name ends up last. PR #273 keeps this name when its new option is off
    // and only reformats it when the option is on, so these names must not change.
    //
    // The root device's friendlyName wins over the embedded Media Server and Media Renderer ones.
    [Theory]
    [InlineData("Sonos/S1-device-description.xml", "192.168.1.50 - Sonos Play:1 Kitchen")]
    [InlineData("Sonos/S2-device-description.xml", "192.168.1.51 - Sonos One - RINCON_000E58A0B1C301400 Living Room")]
    public async Task SonosName_IsFriendlyNameThenRoomName(string descriptionFile, string expected)
    {
        var device = await SonosSpeaker.CreateDeviceAsync(SonosSpeaker.Renderer(descriptionFile));

        Assert.Equal(expected, device.Properties.Name);
    }

    // A renderer with no roomName, which is every renderer but Sonos, keeps its friendlyName as is.
    [Fact]
    public async Task NoRoomName_NameIsFriendlyName()
    {
        var renderer = new FakeRenderer().Serve(SonosSpeaker.DescriptionPath, Description("<friendlyName>Office TV</friendlyName>"));

        var device = await SonosSpeaker.CreateDeviceAsync(renderer);

        Assert.Equal("Office TV", device.Properties.Name);
    }

    // Services are collected from the root device and every embedded device, so Play To finds
    // AVTransport and RenderingControl even though Sonos lists them under the Media Renderer.
    [Fact]
    public async Task SonosS1_CollectsServicesFromEmbeddedDevices()
    {
        var device = await SonosSpeaker.CreateDeviceAsync(SonosSpeaker.Renderer());
        var services = device.Properties.Services;

        Assert.Equal(6, services.Count);

        var avTransport = Assert.Single(services, s => s.ServiceType == "urn:schemas-upnp-org:service:AVTransport:1");
        Assert.Equal("urn:upnp-org:serviceId:AVTransport", avTransport.ServiceId);
        Assert.Equal("/MediaRenderer/AVTransport/Control", avTransport.ControlUrl);
        Assert.Equal("/MediaRenderer/AVTransport/Event", avTransport.EventSubUrl);
        Assert.Equal("/xml/AVTransport1.xml", avTransport.ScpdUrl);

        Assert.Contains(services, s => s.ServiceType == "urn:schemas-upnp-org:service:RenderingControl:1");
    }

    // A description can name a URLBase that relative URLs resolve against instead of the address
    // the description came from. It's treated as a folder, so a missing trailing slash is added.
    [Theory]
    [InlineData("http://192.168.1.50:1400/base", "http://192.168.1.50:1400/base/")]
    [InlineData("http://192.168.1.50:1400/base/", "http://192.168.1.50:1400/base/")]
    public async Task UrlBase_IsUsedAsBaseUri(string urlBase, string expected)
    {
        var renderer = new FakeRenderer().Serve(
            SonosSpeaker.DescriptionPath,
            Description("<friendlyName>Office TV</friendlyName>", "<URLBase>" + urlBase + "</URLBase>"));

        var device = await SonosSpeaker.CreateDeviceAsync(renderer);

        Assert.Equal(expected, device.Properties.BaseUri?.ToString());
    }

    // Some renderers put a bare & in their name. The HTTP client repairs it before parsing, so the
    // device still shows up with its real name.
    [Fact]
    public async Task BareAmpersandInName_IsRepaired()
    {
        var renderer = new FakeRenderer().Serve(SonosSpeaker.DescriptionPath, Description("<friendlyName>Tom & Jerry</friendlyName>"));

        var device = await SonosSpeaker.CreateDeviceAsync(renderer);

        Assert.Equal("Tom & Jerry", device.Properties.Name);
    }

    // A description that can't be parsed at all gives no device rather than an exception.
    [Fact]
    public async Task UnreadableDescription_ReturnsNull()
    {
        var renderer = new FakeRenderer().Serve(SonosSpeaker.DescriptionPath, "this is not xml <");

        var device = await Device.CreateuPnpDeviceAsync(SonosSpeaker.S1DescriptionUrl, renderer, NullLogger.Instance, CancellationToken.None);

        Assert.Null(device);
    }

    // When the renderer answers with an HTTP error, the error reaches the caller, which logs it
    // and tries again on the next announcement.
    [Fact]
    public async Task DescriptionNotFound_Throws()
    {
        var renderer = new FakeRenderer();

        var ex = await Assert.ThrowsAsync<HttpRequestException>(
            () => Device.CreateuPnpDeviceAsync(SonosSpeaker.S1DescriptionUrl, renderer, NullLogger.Instance, CancellationToken.None));

        Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);
    }

    // The renderer was asked for the description once, at the address in the announcement.
    [Fact]
    public async Task Description_IsFetchedOnceFromAnnouncedAddress()
    {
        var renderer = SonosSpeaker.Renderer();

        await SonosSpeaker.CreateDeviceAsync(renderer);

        var request = Assert.Single(renderer.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(SonosSpeaker.S1DescriptionUrl, request.Uri);
    }

    // Builds a minimal device description with the given elements inside the root device.
    private static string Description(string deviceElements, string rootElements = "")
        => "<?xml version=\"1.0\"?><root xmlns=\"urn:schemas-upnp-org:device-1-0\">"
            + rootElements
            + "<device><deviceType>urn:schemas-upnp-org:device:MediaRenderer:1</deviceType>"
            + deviceElements
            + "</device></root>";
}
