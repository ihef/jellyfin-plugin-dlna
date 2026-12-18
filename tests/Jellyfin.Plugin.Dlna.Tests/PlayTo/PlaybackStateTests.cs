using System;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Jellyfin.Plugin.Dlna.PlayTo;
using Jellyfin.Plugin.Dlna.Tests.Helpers;
using Xunit;

namespace Jellyfin.Plugin.Dlna.Tests.PlayTo;

/// <summary>
/// Tests for the three questions Play To asks a renderer every few seconds while it plays:
/// GetTransportInfo (playing, paused or stopped?), GetPositionInfo (which track, how long, how
/// far in?) and GetMediaInfo (what was it told to play?). The answers drive the progress bar and
/// the now playing view in Jellyfin clients.
/// </summary>
public class PlaybackStateTests
{
    private static readonly TransportCommands AvCommands
        = TransportCommands.Create(XDocument.Parse(TestData.Read("Sonos/AVTransport1.xml")));

    // Each transport state the renderer can report maps to the matching TransportState, whatever
    // its case.
    [Theory]
    [InlineData("PLAYING", TransportState.PLAYING)]
    [InlineData("PAUSED_PLAYBACK", TransportState.PAUSED_PLAYBACK)]
    [InlineData("STOPPED", TransportState.STOPPED)]
    [InlineData("TRANSITIONING", TransportState.TRANSITIONING)]
    [InlineData("playing", TransportState.PLAYING)]
    public async Task GetTransportInfo_MapsState(string reported, TransportState expected)
    {
        using var device = await DeviceAnswering("GetTransportInfo", TransportInfo(reported));

        Assert.Equal(expected, await device.GetTransportInfo(AvCommands, CancellationToken.None));
    }

    // NO_MEDIA_PRESENT is a standard UPnP state, sent by a renderer with nothing loaded, but the
    // plugin has no TransportState for it, so it reads as no answer. The poller then treats the
    // renderer as idle.
    [Fact]
    public async Task GetTransportInfo_NoMediaPresent_GivesNull()
    {
        using var device = await DeviceAnswering("GetTransportInfo", TransportInfo("NO_MEDIA_PRESENT"));

        Assert.Null(await device.GetTransportInfo(AvCommands, CancellationToken.None));
    }

    // While a track plays, the position answer gives the track (from the escaped DIDL), its
    // length and how far in it is.
    [Fact]
    public async Task GetPositionInfo_Playing_ReadsTrackDurationAndPosition()
    {
        using var device = await DeviceAnswering("GetPositionInfo", TestData.Read("Sonos/GetPositionInfo-playing.xml"));

        var (success, track) = await device.GetPositionInfo(AvCommands, CancellationToken.None);

        Assert.True(success);
        Assert.NotNull(track);
        Assert.Equal("So What", track.Title);
        Assert.Equal("a1b2c3", track.Id);
        Assert.Equal("http://192.168.1.10:8096/Audio/a1b2c3/stream.mp3?Static=true&MediaSourceId=a1b2c3", track.Url);
        Assert.Equal("audio/mpeg", track.ProtocolInfo[2]);
        Assert.Equal(new TimeSpan(0, 3, 45), device.Duration);
        Assert.Equal(new TimeSpan(0, 1, 23), device.Position);
    }

    // A renderer that doesn't report the length or position says NOT_IMPLEMENTED. The length is
    // then unknown and the position stays where it was.
    [Fact]
    public async Task GetPositionInfo_NotImplementedTimes_LeavesDurationUnknown()
    {
        using var device = await DeviceAnswering(
            "GetPositionInfo",
            PositionInfo("<TrackDuration>NOT_IMPLEMENTED</TrackDuration><RelTime>NOT_IMPLEMENTED</RelTime>"));
        device.Position = TimeSpan.FromSeconds(10);

        await device.GetPositionInfo(AvCommands, CancellationToken.None);

        Assert.Null(device.Duration);
        Assert.Equal(TimeSpan.FromSeconds(10), device.Position);
    }

    // A live stream such as an internet radio station has no length. Sonos reports 0:00:00 for
    // it, which the plugin keeps as a zero length, not as unknown.
    [Fact]
    public async Task GetPositionInfo_LiveStream_GivesZeroDuration()
    {
        using var device = await DeviceAnswering(
            "GetPositionInfo",
            PositionInfo("<TrackDuration>0:00:00</TrackDuration><RelTime>0:12:34</RelTime>"));

        await device.GetPositionInfo(AvCommands, CancellationToken.None);

        Assert.Equal(TimeSpan.Zero, device.Duration);
        Assert.Equal(new TimeSpan(0, 12, 34), device.Position);
    }

    // With no track metadata, or NOT_IMPLEMENTED, the answer still counts as a success but gives
    // no track. The poller then asks GetMediaInfo instead.
    [Theory]
    [InlineData("<TrackMetaData></TrackMetaData>")]
    [InlineData("<TrackMetaData>NOT_IMPLEMENTED</TrackMetaData>")]
    [InlineData("")]
    public async Task GetPositionInfo_NoMetadata_SucceedsWithoutTrack(string metadata)
    {
        using var device = await DeviceAnswering("GetPositionInfo", PositionInfo("<TrackDuration>0:03:45</TrackDuration>" + metadata));

        var (success, track) = await device.GetPositionInfo(AvCommands, CancellationToken.None);

        Assert.True(success);
        Assert.Null(track);
    }

    // Metadata that can't be parsed gives no track, not an exception.
    [Fact]
    public async Task GetPositionInfo_UnreadableMetadata_SucceedsWithoutTrack()
    {
        using var device = await DeviceAnswering("GetPositionInfo", PositionInfo("<TrackMetaData>&lt;unclosed</TrackMetaData>"));

        var (success, track) = await device.GetPositionInfo(AvCommands, CancellationToken.None);

        Assert.True(success);
        Assert.Null(track);
    }

    // When the renderer refuses the command, the call fails and the poller counts it toward
    // dropping the device.
    [Fact]
    public async Task GetPositionInfo_RendererError_Throws()
    {
        using var device = await DeviceAnswering("GetPositionInfo", string.Empty, System.Net.HttpStatusCode.InternalServerError);

        await Assert.ThrowsAsync<System.Net.Http.HttpRequestException>(() => device.GetPositionInfo(AvCommands, CancellationToken.None));
    }

    // Renderers send CurrentURIMetaData escaped, the same way as TrackMetaData. GetMediaInfo
    // unescapes it to read the item. Before the fix it read the escaped text as it was, so the
    // title and id came back empty.
    [Fact]
    public async Task GetMediaInfo_EscapedMetadata_ReadsTitle()
    {
        using var device = await DeviceAnswering("GetMediaInfo", TestData.Read("Sonos/GetMediaInfo-playing.xml"));

        var media = await device.GetMediaInfo(AvCommands, CancellationToken.None);

        Assert.Equal("So What", media?.Title);
        Assert.Equal("a1b2c3", media?.Id);
        Assert.Equal("object.item.audioItem.musicTrack", media?.UpnpClass);
    }

    // With no metadata, GetMediaInfo falls back to the address the renderer was told to play.
    [Fact]
    public async Task GetMediaInfo_NoMetadata_UsesCurrentUri()
    {
        using var device = await DeviceAnswering(
            "GetMediaInfo",
            Soap.Response("GetMediaInfo", Soap.AvTransport, "<CurrentURI>http://192.168.1.10:8096/stream.mp3</CurrentURI><CurrentURIMetaData></CurrentURIMetaData>"));

        var media = await device.GetMediaInfo(AvCommands, CancellationToken.None);

        Assert.Equal("http://192.168.1.10:8096/stream.mp3", media?.Url);
    }

    // Metadata that isn't DIDL-Lite, such as NOT_IMPLEMENTED, still counts as media, as before
    // the fix, so the poller knows something is loaded.
    [Fact]
    public async Task GetMediaInfo_MetadataNotDidl_StillGivesMedia()
    {
        using var device = await DeviceAnswering(
            "GetMediaInfo",
            Soap.Response("GetMediaInfo", Soap.AvTransport, "<CurrentURI>http://192.168.1.10:8096/stream.mp3</CurrentURI><CurrentURIMetaData>NOT_IMPLEMENTED</CurrentURIMetaData>"));

        var media = await device.GetMediaInfo(AvCommands, CancellationToken.None);

        Assert.NotNull(media);
        Assert.Equal(string.Empty, media.Title);
    }

    // With nothing loaded, GetMediaInfo gives no media.
    [Fact]
    public async Task GetMediaInfo_NothingLoaded_GivesNull()
    {
        using var device = await DeviceAnswering(
            "GetMediaInfo",
            Soap.Response("GetMediaInfo", Soap.AvTransport, "<CurrentURI></CurrentURI><CurrentURIMetaData></CurrentURIMetaData>"));

        Assert.Null(await device.GetMediaInfo(AvCommands, CancellationToken.None));
    }

    private static string TransportInfo(string state)
        => Soap.Response(
            "GetTransportInfo",
            Soap.AvTransport,
            "<CurrentTransportState>" + state + "</CurrentTransportState><CurrentTransportStatus>OK</CurrentTransportStatus><CurrentSpeed>1</CurrentSpeed>");

    private static string PositionInfo(string arguments)
        => Soap.Response("GetPositionInfo", Soap.AvTransport, "<Track>1</Track>" + arguments + "<TrackURI>http://192.168.1.10:8096/stream.mp3</TrackURI>");

    // A Sonos S1 device whose renderer gives the answer for one action.
    private static Task<Device> DeviceAnswering(string action, string answer, System.Net.HttpStatusCode status = System.Net.HttpStatusCode.OK)
        => SonosSpeaker.CreateDeviceAsync(SonosSpeaker.Renderer().Answer(action, answer, status));
}
