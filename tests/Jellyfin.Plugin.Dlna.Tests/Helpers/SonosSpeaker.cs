using System;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Dlna.PlayTo;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.Dlna.Tests.Helpers;

/// <summary>
/// Sets up a fake Sonos speaker that serves a device description and the AVTransport and
/// RenderingControl service descriptions, the way Play To finds them on a real speaker.
/// </summary>
internal static class SonosSpeaker
{
    public const string DescriptionPath = "/xml/device_description.xml";

    public static readonly Uri S1DescriptionUrl = new("http://192.168.1.50:1400" + DescriptionPath);

    public static readonly Uri S2DescriptionUrl = new("http://192.168.1.51:1400" + DescriptionPath);

    // A fake renderer that serves the given description and the two service descriptions.
    public static FakeRenderer Renderer(string descriptionFile = "Sonos/S1-device-description.xml")
        => new FakeRenderer()
            .ServeFile(DescriptionPath, descriptionFile)
            .ServeFile("/xml/AVTransport1.xml", "Sonos/AVTransport1.xml")
            .ServeFile("/xml/RenderingControl1.xml", "Sonos/RenderingControl1.xml");

    // Builds a Device the same way Play To does when it discovers a speaker.
    public static async Task<Device> CreateDeviceAsync(FakeRenderer renderer, Uri? descriptionUrl = null)
    {
        var device = await Device.CreateuPnpDeviceAsync(
            descriptionUrl ?? S1DescriptionUrl,
            renderer,
            NullLogger.Instance,
            CancellationToken.None);

        return device ?? throw new InvalidOperationException("The fake speaker's description did not parse.");
    }
}
