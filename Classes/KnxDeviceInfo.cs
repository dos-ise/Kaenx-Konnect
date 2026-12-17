using Kaenx.Konnect.Addresses;
using System;

namespace Kaenx.Konnect.Classes
{
    public class KnxDeviceInfo
    {
        public UnicastAddress IndividualAddress { get; set; }
        public byte[] Descriptor { get; set; } = Array.Empty<byte>(); // MaskVersion als Rohbytes
        public bool ProgrammingMode { get; set; }
        public byte[] SerialNumber { get; set; } = Array.Empty<byte>();
        public byte[] ManufacturerId { get; set; } = Array.Empty<byte>();
        public ushort? MaxApduLength { get; set; }

        // Rohwerte der Masken-Ressourcen
        public byte[] DomainAddress { get; set; } = Array.Empty<byte>();
        public byte[] ManufacturerData { get; set; } = Array.Empty<byte>();
        public ushort DeviceType { get; set; }           // Applikationsprogramm-Nummer
        public byte AppVersion { get; set; }             // Applikationsprogramm-Version
        public string? ApplicationIdText { get; set; }   // Rohwert der ApplicationId (z.B. 008300B730)
        public string? PeiprogIdText { get; set; }       // Rohwert der PeiprogId
        public ushort ApplicationManufacturerId { get; set; }
        public ushort ApplicationNumber { get; set; }
        public byte RunError { get; set; }               // Ausführungsfehler (255 = OK)
        public byte PeiType { get; set; }                // Hardware-PEI-Typ
        public byte LoadState { get; set; }              // Ladezustand des Applikationsprogramms
        public ushort MaskVersion { get; set; }          // z.B. 0x07B0
        public byte ApplicationPeiType { get; set; }     // PEI-Typ des Applikationsprogramms
        public byte RunState { get; set; }               // Ausführungszustand des Applikationsprogramms
        public byte App2LoadStateRaw { get; set; }
        public byte App2RunStateRaw { get; set; }

        // Aufbereitete Anzeigewerte
        public string? ManufacturerName { get; set; }
        public string? SerialNumberText { get; set; }
        public ushort SerialNumberDisplay { get; set; }
        public string? OrderNumber { get; set; }
        public string? HardwareType { get; set; }
        public ushort FirmwareVersionRaw { get; set; }
        public string? FirmwareVersion { get; set; }
        public string? ManufacturerDataText { get; set; }
        public string? DomainAddressText { get; set; }
        public string? MediumType { get; set; }
        public string? PeiTypeLabel { get; set; }
        public string? ApplicationPeiTypeLabel { get; set; }
        public string? RunErrorText { get; set; }
        public string? ProgrammingModeText { get; set; }
        public string? RfDeviceMode { get; set; }
        public string? RfRetransmitter { get; set; }
        public byte RfDeviceModeRaw { get; set; }
        public byte RfRetransmitterRaw { get; set; }
        public string? ReConfig { get; set; }
        public string? BusVoltage { get; set; }
        public string? HardwareTypeText { get; set; }

        public string? IpName { get; set; }
        public string? MacAddress { get; set; }
        public string? IpAddress { get; set; }
        public string? SubnetMask { get; set; }
        public string? DefaultGateway { get; set; }
        public string? RoutingMulticastAddress { get; set; }
        public string? AdditionalAddresses { get; set; }

        public string? AppProgramName { get; set; }
        public string? AppProgramLoadState { get; set; }
        public string? AppProgramRunState { get; set; }
        public string? App2Name { get; set; }
        public string? App2LoadState { get; set; }
        public string? App2State { get; set; }

        public string? AddressTableLoadState { get; set; }
        public string? AssociationTableLoadState { get; set; }
        public string? ObjectTableLoadState { get; set; }
        public string? GroupCommunication { get; set; }

        public string? SecurityMode { get; set; }
        public string? SecurityFailureCounters { get; set; }
        public string? SecurityLastFailure { get; set; }
    }
}
