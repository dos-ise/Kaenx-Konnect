using Kaenx.Konnect.Enums;
using Kaenx.Konnect.Telegram.Contents;
using Kaenx.Konnect.Telegram.IP.DIB;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;

namespace Kaenx.Konnect.Telegram.IP
{
    public class SearchResponse : IpTelegram
    {
        public SearchResponse(IPEndPoint endpoint, HostProtocols protocol)
            : base(ServiceIdentifiers.SearchResponse)
        {
            Contents.Add(new HpaiContent(endpoint, protocol));
        }

        public SearchResponse(string ipAddress, int ipPort, HostProtocols protocol)
            : base(ServiceIdentifiers.SearchResponse)
        {
            Contents.Add(new HpaiContent(new IPEndPoint(IPAddress.Parse(ipAddress), ipPort), protocol));
        }

        public SearchResponse(byte[] data)
            : base(ServiceIdentifiers.SearchResponse)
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
