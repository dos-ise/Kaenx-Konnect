using Kaenx.Konnect.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Kaenx.Konnect.Telegram.IP
{
    public abstract class IpTelegram
    {
        public KnxIpHeader Header { get; }
        public ServiceIdentifiers ServiceIdentifier { get; }
        public List<IContent> Contents { get; } = new List<IContent>();


        public IpTelegram(ServiceIdentifiers serviceIdentifier)
        {
            ServiceIdentifier = serviceIdentifier;
            Header = new KnxIpHeader(serviceIdentifier);
        }

        public abstract void Parse(byte[] data);

        /// <summary>
        /// Liest die Inhalte (HPAI + DIBs) ab <paramref name="offset"/>. Unbekannte DIBs werden
        /// anhand ihrer Längenangabe übersprungen; zuvor wurde nur ein einzelnes Byte
        /// weitergesprungen, wodurch die restliche Antwort unlesbar wurde.
        /// Der HPAI-Block ist optional: der Gira X1 liefert in der DescriptionResponse direkt
        /// den DeviceInfo-DIB, sodass der Endpunkt aus dem UDP-Absender übernommen werden muss.
        /// </summary>
        protected void ParseContents(byte[] data, int offset)
        {
            int pos = offset;
            if (data.Length - pos < 2) return;

            // HPAI beginnt immer mit 08 01; ein DeviceInfo-DIB hat die Länge 0x36.
            if (data[pos] == 0x08 && data[pos + 1] == 0x01 && data.Length - pos >= 8)
            {
                var hpai = new Telegram.Contents.HpaiContent(data.Skip(pos).ToArray());
                Contents.Add(hpai);
                pos += hpai.Length;
            }

            while (data.Length - pos >= 2)
            {
                int length = data[pos];
                if (length < 2 || pos + length > data.Length) break;

                byte[] dib = data.Skip(pos).Take(length).ToArray();
                switch ((Enums.DibTypes)dib[1])
                {
                    case Enums.DibTypes.DeviceInfo:
                        if (length >= 54) Contents.Add(new Telegram.IP.DIB.DeviceInfo(dib));
                        break;
                    case Enums.DibTypes.SuppSvcFamilies:
                        if (length >= 2) Contents.Add(new Telegram.IP.DIB.SupportedServiceFamilies(dib));
                        break;
                }

                pos += length;
            }
        }


        public byte[] ToByteArray()
        {
            List<byte> bytes = new List<byte>();
            // Header
            bytes.Add((byte)Header.HeaderLength);
            bytes.Add((byte)Header.ProtocolVersion);
            bytes.AddRange(BitConverter.GetBytes((ushort)Header.ServiceIdentifier).Reverse());
            bytes.Add(0x00); // Placeholder for length
            bytes.Add(0x00); // Placeholder for length
            // Contents
            foreach (var content in Contents)
            {
                bytes.AddRange(content.ToByteArray());
            }

            Header.TotalLength = Header.HeaderLength + Contents.Sum(c => c.Length);
            byte[] length = BitConverter.GetBytes((ushort)Header.TotalLength).Reverse().ToArray();
            bytes[4] = length[0];
            bytes[5] = length[1];

            return bytes.ToArray();
        }
    }
}