using System.Linq;
using System.Xml.Linq;
using Jellyfin.Plugin.Dlna.PlayTo;
using Jellyfin.Plugin.Dlna.Tests.Helpers;
using Xunit;

namespace Jellyfin.Plugin.Dlna.Tests.PlayTo;

/// <summary>
/// Tests for TransportCommands, which reads a renderer's service description (the SCPD XML) to
/// learn which actions it supports, then builds the SOAP body for each command. Each argument is
/// filled from the command's value, or from the allowed values the service lists for it.
/// </summary>
public class TransportCommandsTests
{
    private static TransportCommands AvTransport()
        => TransportCommands.Create(XDocument.Parse(TestData.Read("Sonos/AVTransport1.xml")));

    private static TransportCommands RenderingControl()
        => TransportCommands.Create(XDocument.Parse(TestData.Read("Sonos/RenderingControl1.xml")));

    // Every action in the service description is read, with its arguments and directions.
    [Fact]
    public void Create_ReadsActionsAndArguments()
    {
        var commands = AvTransport();

        Assert.Equal(
            ["SetAVTransportURI", "Play", "Pause", "Stop", "Seek", "GetTransportInfo", "GetPositionInfo", "GetMediaInfo"],
            commands.ServiceActions.Select(a => a.Name));

        var seek = commands.ServiceActions.Single(a => a.Name == "Seek");
        Assert.Equal(["InstanceID", "Unit", "Target"], seek.ArgumentList.Select(a => a.Name));
        Assert.All(seek.ArgumentList, a => Assert.Equal("in", a.Direction));
    }

    // State variables keep their data type and allowed values.
    [Fact]
    public void Create_ReadsStateVariables()
    {
        var seekMode = AvTransport().StateVariables.Single(v => v.Name == "A_ARG_TYPE_SeekMode");

        Assert.Equal("string", seekMode.DataType);
        Assert.Equal(["TRACK_NR", "REL_TIME", "TIME_DELTA"], seekMode.AllowedValues);
    }

    // A Play command names the action and service, always uses instance 0, and takes the play
    // speed from the only value the service allows ("1").
    [Fact]
    public void BuildPost_Play()
    {
        var commands = AvTransport();
        var play = commands.ServiceActions.Single(a => a.Name == "Play");

        var body = commands.BuildPost(play, Soap.AvTransport, 1);

        Assert.Contains("<m:Play xmlns:m=\"urn:schemas-upnp-org:service:AVTransport:1\">", body, System.StringComparison.Ordinal);
        Assert.Contains(">0</InstanceID>", body, System.StringComparison.Ordinal);
        Assert.Contains(">1</Speed>", body, System.StringComparison.Ordinal);
        XDocument.Parse(body);
    }

    // Output arguments are what the renderer sends back, so they are left out of the request.
    [Fact]
    public void BuildPost_LeavesOutOutputArguments()
    {
        var commands = AvTransport();
        var getTransportInfo = commands.ServiceActions.Single(a => a.Name == "GetTransportInfo");

        var body = commands.BuildPost(getTransportInfo, Soap.AvTransport);

        Assert.Contains("InstanceID", body, System.StringComparison.Ordinal);
        Assert.DoesNotContain("CurrentTransportState", body, System.StringComparison.Ordinal);
    }

    // A seek names the seek mode it wants out of the allowed ones (REL_TIME), and sends the
    // target time as given.
    [Fact]
    public void BuildPost_Seek_UsesRequestedSeekMode()
    {
        var commands = AvTransport();
        var seek = commands.ServiceActions.Single(a => a.Name == "Seek");

        var body = commands.BuildPost(seek, Soap.AvTransport, "01:02:03", "REL_TIME");

        Assert.Contains(">REL_TIME</Unit>", body, System.StringComparison.Ordinal);
        Assert.Contains(">01:02:03</Target>", body, System.StringComparison.Ordinal);
    }

    // A volume change goes to the Master channel, the first allowed channel, with the volume
    // as given.
    [Fact]
    public void BuildPost_SetVolume_UsesMasterChannel()
    {
        var commands = RenderingControl();
        var setVolume = commands.ServiceActions.Single(a => a.Name == "SetVolume");

        var body = commands.BuildPost(setVolume, Soap.RenderingControl, 30);

        Assert.Contains(">Master</Channel>", body, System.StringComparison.Ordinal);
        Assert.Contains(">30</DesiredVolume>", body, System.StringComparison.Ordinal);
    }
}
