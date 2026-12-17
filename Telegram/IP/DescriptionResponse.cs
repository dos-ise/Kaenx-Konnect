using Kaenx.Konnect.Enums;
using Kaenx.Konnect.Telegram.Contents;
using Kaenx.Konnect.Telegram.IP.DIB;
using System;
using System.Linq;
using System.Net;

namespace Kaenx.Konnect.Telegram.IP
{
    /// <summary>
    /// Antwort auf einen <see cref="DescriptionRequest"/>. Viele Gateways (z. B. Gira X1)
    /// beantworten nur diesen Unicast-Weg und nicht den Search-Request an die Multicast-Gruppe.
    /// </summary>
    public class DescriptionResponse : IpTelegram
    {
        public DescriptionResponse(byte[] data)
            : base(ServiceIdentifiers.DescriptionResponse)
        {
            Parse(data);
        }

        public HpaiContent? GetEndpoint()
        {
            return Contents.OfType<HpaiContent>().FirstOrDefault();
        }

        public DeviceInfo? GetDeviceInfo()
        {
            return Contents.OfType<DeviceInfo>().FirstOrDefault();
        }

        public SupportedServiceFamilies? GetSupportedServiceFamilies()
        {
            return Contents.OfType<SupportedServiceFamilies>().FirstOrDefault();
        }

        public override void Parse(byte[] data)
        {
            if (data.Length < 2)
                throw new ArgumentException("Antwort ist zu kurz für einen KNXnet/IP-Header.");

            Header.Parse(data);
            Contents.Clear();
            ParseContents(data, Header.HeaderLength);
        }
    }
}
