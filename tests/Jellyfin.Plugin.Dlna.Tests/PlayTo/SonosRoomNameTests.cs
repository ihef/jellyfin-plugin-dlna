using System.Threading.Tasks;
using Jellyfin.Plugin.Dlna.PlayTo;
using Jellyfin.Plugin.Dlna.Tests.Helpers;
using Xunit;

namespace Jellyfin.Plugin.Dlna.Tests.PlayTo;

/// <summary>
/// Tests for the Sonos room name fix in PR #273. Sonos speakers report a friendlyName of
/// "IP - Model" (S1) or "IP - Model - RINCON_id" (S2), and the room in a separate roomName. With
/// the new FormatSonosDeviceNames option on, PlayToManager.FormatSonosDeviceName shows the speaker
/// as "Room - Model - IP" instead. Anything that doesn't look like a Sonos name keeps the name the
/// plugin always used.
/// </summary>
public class SonosRoomNameTests
{
    // Each row is (friendlyName, roomName, expected name). The first five rows are the cases in
    // the test plan. A name that doesn't fit the pattern keeps the plugin's usual name, which is
    // the friendlyName and room joined by a space.
    [Theory]
    [InlineData("192.168.1.50 - Sonos One - RINCON_ABCDEF012345", "Kitchen", "Kitchen - Sonos One - 192.168.1.50")]
    [InlineData("192.168.1.50 - Sonos Play:1", "Den", "Den - Sonos Play:1 - 192.168.1.50")]
    [InlineData("192.168.1.50 - Sonos Play:1", "", "192.168.1.50 - Sonos Play:1")]
    [InlineData("Living Room TV", "Den", "Living Room TV Den")]
    [InlineData("fe80::1 - Sonos One", "Kitchen", "fe80::1 - Sonos One Kitchen")]
    [InlineData("192.168.1.50 - Sonos One SL - RINCON_000E58A0B1C201400", "Office", "Office - Sonos One SL - 192.168.1.50")]
    [InlineData("10.0.0.7 - Sonos Port - RINCON_abcdef012345", "Hi-Fi", "Hi-Fi - Sonos Port - 10.0.0.7")]
    [InlineData("192.168.1.50 - Sonos - Arc - RINCON_000E58A0B1C201400", "Lounge", "Lounge - Sonos - Arc - 192.168.1.50")]
    [InlineData("192.168.1.50", "Kitchen", "192.168.1.50 Kitchen")]
    public void FormatSonosDeviceName_FromDescriptionValues(string friendlyName, string roomName, string expected)
    {
        var info = new DeviceInfo
        {
            FriendlyName = friendlyName,
            RoomName = roomName,
            Name = string.IsNullOrEmpty(roomName) ? friendlyName : friendlyName + " " + roomName
        };

        Assert.Equal(expected, PlayToManager.FormatSonosDeviceName(info));
    }

    // With no friendlyName at all, the usual name is kept.
    [Fact]
    public void FormatSonosDeviceName_NoFriendlyName_KeepsName()
    {
        var info = new DeviceInfo { Name = "Generic Device", RoomName = "Kitchen" };

        Assert.Equal("Generic Device", PlayToManager.FormatSonosDeviceName(info));
    }

    // The device description gives FriendlyName and RoomName as Sonos sends them. The root
    // device's friendlyName wins over the embedded Media Server and Media Renderer ones.
    [Theory]
    [InlineData("Sonos/S1-device-description.xml", "192.168.1.50 - Sonos Play:1", "Kitchen")]
    [InlineData("Sonos/S2-device-description.xml", "192.168.1.51 - Sonos One - RINCON_000E58A0B1C301400", "Living Room")]
    public async Task Description_ReadsFriendlyNameAndRoomName(string descriptionFile, string friendlyName, string roomName)
    {
        var device = await SonosSpeaker.CreateDeviceAsync(SonosSpeaker.Renderer(descriptionFile));

        Assert.Equal(friendlyName, device.Properties.FriendlyName);
        Assert.Equal(roomName, device.Properties.RoomName);
    }

    // From discovery to display: a Sonos S1 and S2 description each end up as "Room - Model - IP"
    // when the option is on.
    [Theory]
    [InlineData("Sonos/S1-device-description.xml", "Kitchen - Sonos Play:1 - 192.168.1.50")]
    [InlineData("Sonos/S2-device-description.xml", "Living Room - Sonos One - 192.168.1.51")]
    public async Task Description_FormatsAsRoomModelIp(string descriptionFile, string expected)
    {
        var device = await SonosSpeaker.CreateDeviceAsync(SonosSpeaker.Renderer(descriptionFile));

        Assert.Equal(expected, PlayToManager.FormatSonosDeviceName(device.Properties));
    }

    // Spaces and line breaks around the names in the description are trimmed, so the formatted
    // name has no stray spaces.
    [Fact]
    public async Task Description_TrimsSpacesAroundNames()
    {
        var renderer = new FakeRenderer().Serve(
            SonosSpeaker.DescriptionPath,
            "<?xml version=\"1.0\"?><root xmlns=\"urn:schemas-upnp-org:device-1-0\"><device>"
            + "<friendlyName>\n  192.168.1.50 - Sonos Play:1  \n</friendlyName>"
            + "<roomName>  Kitchen </roomName>"
            + "</device></root>");

        var device = await SonosSpeaker.CreateDeviceAsync(renderer);

        Assert.Equal("192.168.1.50 - Sonos Play:1", device.Properties.FriendlyName);
        Assert.Equal("Kitchen", device.Properties.RoomName);
        Assert.Equal("Kitchen - Sonos Play:1 - 192.168.1.50", PlayToManager.FormatSonosDeviceName(device.Properties));
    }

    // A renderer that isn't a Sonos keeps the name it always had, even with the option on.
    [Fact]
    public async Task NonSonosDescription_KeepsName()
    {
        var renderer = new FakeRenderer().Serve(
            SonosSpeaker.DescriptionPath,
            "<?xml version=\"1.0\"?><root xmlns=\"urn:schemas-upnp-org:device-1-0\"><device>"
            + "<friendlyName>Office TV</friendlyName></device></root>");

        var device = await SonosSpeaker.CreateDeviceAsync(renderer);

        Assert.Equal("Office TV", PlayToManager.FormatSonosDeviceName(device.Properties));
    }
}
