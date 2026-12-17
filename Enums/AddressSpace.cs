using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace Kaenx.Konnect.Enums
{
    /// <summary>
    /// Adressraum einer Ressource aus knx_master.xml (Attribut AddressSpace des Location-Knotens).
    /// </summary>
    public enum AddressSpace
    {
        /// <summary>Gerät unterstützt die Ressource nicht (kein Location-Knoten bzw. AddressSpace="None").</summary>
        None,
        SystemProperty,
        StandardMemory,
        Pointer,
        /// <summary>Historischer Tippfehler im KNX-Master (Pointer auf relative Speicheradresse).</summary>
        RelativeMemoy,
        /// <summary>ADC-Kanal, z.B. Busspannung oder PEI-Typ bei BCU1.</summary>
        Adc,
        /// <summary>Eigenschaft im "Property"-Adressraum (u.a. RF Medium Object).</summary>
        Property
    }
}
