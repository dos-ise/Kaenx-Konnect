using Kaenx.Konnect.Enums;
using Kaenx.Konnect.Telegram.Contents;
using System.Net;

namespace Kaenx.Konnect.Telegram.IP
{
    /// <summary>
    /// Fordert die Gerätebeschreibung (HPAI + DIBs) eines einzelnen Gateways per Unicast an.
    /// </summary>
    public class DescriptionRequest : IpTelegram
    {
        public DescriptionRequest(IPEndPoint endpoint, HostProtocols protocol = HostProtocols.IPv4_UDP)
            : base(ServiceIdentifiers.DescriptionRequest)
        {
            Contents.Add(new HpaiContent(endpoint, protocol));
        }

        public override void Parse(byte[] data)
        {
            throw new System.NotImplementedException();
        }
    }
}
