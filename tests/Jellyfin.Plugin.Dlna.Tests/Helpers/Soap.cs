namespace Jellyfin.Plugin.Dlna.Tests.Helpers;

/// <summary>
/// Builds SOAP answers in the shape renderers send them, for tests that only need a few values.
/// </summary>
internal static class Soap
{
    public const string AvTransport = "urn:schemas-upnp-org:service:AVTransport:1";

    public const string RenderingControl = "urn:schemas-upnp-org:service:RenderingControl:1";

    // Wraps the output arguments of an action in a SOAP envelope, for example
    // Response("GetTransportInfo", AvTransport, "<CurrentTransportState>PLAYING</CurrentTransportState>").
    public static string Response(string action, string serviceType, string arguments)
        => "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
            + "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\">"
            + "<s:Body><u:" + action + "Response xmlns:u=\"" + serviceType + "\">"
            + arguments
            + "</u:" + action + "Response></s:Body></s:Envelope>";
}
