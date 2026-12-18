using System;
using System.Xml.Linq;
using Jellyfin.Plugin.Dlna.PlayTo;
using Xunit;

namespace Jellyfin.Plugin.Dlna.Tests.PlayTo;

/// <summary>
/// Tests for Device.ParseResponse and Device.CreateUBaseObject. Renderers report what they are
/// playing as DIDL-Lite XML inside a SOAP answer, and they don't all send it the same way: some
/// send valid XML, some leave out a namespace declaration, some escape it twice and some leave a
/// bare &amp; in it. ParseResponse tries each repair in turn. CreateUBaseObject then reads the track
/// id, title, address and protocol info that Play To uses to match the track to a Jellyfin item.
/// </summary>
public class ParseResponseTests
{
    private const string DidlOpen = "<DIDL-Lite xmlns=\"urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/\" "
        + "xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:upnp=\"urn:schemas-upnp-org:metadata-1-0/upnp/\">";

    private static readonly XNamespace Didl = "urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/";

    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";

    // Valid DIDL-Lite parses as it is.
    [Fact]
    public void WellFormedDidl_Parses()
    {
        var element = Device.ParseResponse(DidlOpen + "<item id=\"1\"><dc:title>So What</dc:title></item></DIDL-Lite>");

        Assert.Equal(Didl + "DIDL-Lite", element?.Name);
        Assert.Equal("So What", element?.Element(Didl + "item")?.Element(Dc + "title")?.Value);
    }

    // Some renderers use the dlna: prefix without declaring it. The parser wraps the XML in an
    // element that declares it, then returns the first element inside.
    [Fact]
    public void UndeclaredDlnaPrefix_IsDeclaredForIt()
    {
        var element = Device.ParseResponse("<item id=\"1\" dlna:dlnaManaged=\"1\">x</item>");

        Assert.Equal("item", element?.Name.LocalName);
        Assert.Equal("1", element?.Attribute("id")?.Value);
    }

    // Some renderers escape the DIDL a second time, so after the SOAP layer is removed it is still
    // text, not elements. The parser unescapes it once more.
    [Fact]
    public void DoubleEscapedDidl_IsUnescaped()
    {
        var once = DidlOpen + "<item id=\"1\"><dc:title>So What</dc:title></item></DIDL-Lite>";
        var twice = new XText(once).ToString();

        var element = Device.ParseResponse(twice);

        Assert.Equal(Didl + "DIDL-Lite", element?.Name);
        Assert.Equal("So What", element?.Element(Didl + "item")?.Element(Dc + "title")?.Value);
    }

    // Some renderers leave a bare & in a title. The parser escapes it and tries again.
    [Fact]
    public void BareAmpersand_IsRepaired()
    {
        var element = Device.ParseResponse(DidlOpen + "<item id=\"1\"><dc:title>Tom & Jerry</dc:title></item></DIDL-Lite>");

        Assert.Equal("Tom & Jerry", element?.Element(Didl + "item")?.Element(Dc + "title")?.Value);
    }

    // When a response has both a bare & and escaped entities, only the bare & is escaped. Before
    // the fix every & was escaped, so &amp; turned into &amp;amp; and the title showed "&amp;".
    [Theory]
    [InlineData("Tom & Jerry &amp; Friends", "Tom & Jerry & Friends")]
    [InlineData("Tom & Jerry &#38; Friends", "Tom & Jerry & Friends")]
    [InlineData("Tom & Jerry &#x26; Friends", "Tom & Jerry & Friends")]
    [InlineData("Rock & Roll &lt;Live&gt;", "Rock & Roll <Live>")]
    public void MixedAmpersands_KeepsEscapedOnes(string title, string expected)
    {
        var element = Device.ParseResponse(DidlOpen + "<item id=\"1\"><dc:title>" + title + "</dc:title></item></DIDL-Lite>");

        Assert.Equal(expected, element?.Element(Didl + "item")?.Element(Dc + "title")?.Value);
    }

    // Nothing usable gives null, never an exception, so one bad answer doesn't stop polling.
    [Theory]
    [InlineData("")]
    [InlineData("not xml")]
    [InlineData("<unclosed")]
    public void Unusable_ReturnsNull(string xml)
    {
        Assert.Null(Device.ParseResponse(xml));
    }

    // The track's id, parent, title, cover art, address and protocol info are read from the item.
    [Fact]
    public void CreateUBaseObject_ReadsItem()
    {
        var item = Item(
            "<dc:title>So What</dc:title>"
            + "<upnp:albumArtURI>http://192.168.1.10:8096/art.jpg</upnp:albumArtURI>"
            + "<res protocolInfo=\"http-get:*:audio/mpeg:DLNA.ORG_PN=MP3\">http://192.168.1.10:8096/stream.mp3</res>");

        var track = Device.CreateUBaseObject(item, "http://192.168.1.10:8096/other.mp3");

        Assert.Equal("a1", track.Id);
        Assert.Equal("p1", track.ParentId);
        Assert.Equal("So What", track.Title);
        Assert.Equal("http://192.168.1.10:8096/art.jpg", track.IconUrl);
        Assert.Equal("http://192.168.1.10:8096/stream.mp3", track.Url);
        Assert.Equal(["http-get", "*", "audio/mpeg", "DLNA.ORG_PN=MP3"], track.ProtocolInfo);
        Assert.Equal(item.ToString(), track.MetaData);
    }

    // With no address in the item, the track URI from the SOAP answer is used instead.
    [Fact]
    public void CreateUBaseObject_NoRes_UsesTrackUri()
    {
        var track = Device.CreateUBaseObject(Item("<dc:title>So What</dc:title>"), "http://192.168.1.10:8096/stream.mp3");

        Assert.Equal("http://192.168.1.10:8096/stream.mp3", track.Url);
    }

    // With no protocol info, the result still has the four parts, all empty, so code that reads
    // them by position doesn't fail.
    [Fact]
    public void CreateUBaseObject_NoProtocolInfo_GivesFourEmptyParts()
    {
        var track = Device.CreateUBaseObject(Item("<dc:title>So What</dc:title>"), null);

        Assert.Equal(4, track.ProtocolInfo.Count);
        Assert.All(track.ProtocolInfo, Assert.Null);
        Assert.Equal(string.Empty, track.Url);
    }

    // A missing item is a programming error.
    [Fact]
    public void CreateUBaseObject_Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => Device.CreateUBaseObject(null, null));
    }

    // Builds a DIDL-Lite item with id a1 and parent p1 around the given child elements.
    private static XElement Item(string children)
        => XElement.Parse(DidlOpen + "<item id=\"a1\" parentID=\"p1\">" + children + "</item></DIDL-Lite>").Element(Didl + "item")!;
}
