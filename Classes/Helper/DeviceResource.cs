using Kaenx.Konnect.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Kaenx.Konnect.Classes.Helper
{
    public class DeviceResource
    {
        public string? Name { get; set; }

        public AddressSpace AddressSpace { get; set; }

        public uint InterfaceObjectRef { get; set; }
        public uint PropertyID { get; set; }
        public uint Address { get; set; }

        public int Length { get; set; }

        /// <summary>ADC-Kanal (entspricht StartAddress bei AddressSpace="ADC").</summary>
        public uint AdcChannel { get; set; }

        /// <summary>ResourceType/Flavour aus dem KNX-Master (z.B. "Voltage_Adc", "ProgrammingMode_Prop").</summary>
        public string? Flavour { get; set; }

        /// <summary>ResourceType/Type aus dem KNX-Master (z.B. "UnsignedInt", "String").</summary>
        public string? ResourceType { get; set; }
    }
}
