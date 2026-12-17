using Kaenx.Konnect.Enums;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace Kaenx.Konnect.Classes.Helper
{
    public class ResourcenHelper
    {
        /// <summary>
        /// Anzahl der Einträge mit diesem Namen im Maskenprofil. Mehr als 1 bedeutet, dass die
        /// Ressource mehrdeutig ist (z.B. <c>ApplicationId</c> bei BCU1: 4 Byte ab 260 überlappend mit
        /// <c>DeviceManufacturerId</c> 1 Byte ab 260 über <c>StartAddress</c>, oder mehrere
        /// <c>LoadControl</c>-Einträge ab 260).
        /// </summary>
        public static int GetResourceCount(string resourceId, string maskId)
        {
            XDocument master = GetKnxMaster();
            XElement? mask = FindMask(master, maskId);
            if (mask == null) return 0;
            XNamespace ns = master.Root!.Name.Namespace;
            return mask.Descendants(ns + "Resource").Count(r => r.Attribute("Name")?.Value == resourceId);
        }

        /// <summary>
        /// Liest die Ressourcen-Definition aus knx_master.xml. Bevorzugt den nicht-legacy
        /// HawkConfigurationData-Block (LegacyVersion == null) und meldet <see cref="AddressSpace.None"/>,
        /// wenn das Maskenprofil die Ressource nicht kennt, statt eine Exception zu werfen.
        /// </summary>
        public static DeviceResource GetDeviceResource(string resourceId, string maskId)
        {
            XDocument master = GetKnxMaster();
            if (master.Root == null)
                throw new Exception("Cant create Master");
            XNamespace ns = master.Root.Name.Namespace;

            XElement? mask = FindMask(master, maskId);
            if (mask == null)
                throw new Exception($"MaskVersion {maskId} nicht im KNX-Master gefunden");

            XElement? prop = null;
            foreach (XElement hawk in mask.Elements(ns + "HawkConfigurationData"))
            {
                bool legacy = hawk.Attribute("LegacyVersion") != null;
                prop = hawk.Descendants(ns + "Resource")
                           .FirstOrDefault(r => r.Attribute("Name")?.Value == resourceId);
                if (prop != null && !legacy)
                    break;
            }

            if (prop == null)
                return new DeviceResource { Name = resourceId, AddressSpace = AddressSpace.None };

            XElement? loc = prop.Element(ns + "Location");
            if (loc == null)
                return new DeviceResource { Name = resourceId, AddressSpace = AddressSpace.None };

            XElement? resType = prop.Element(ns + "ResourceType");
            int length = int.Parse(resType?.Attribute("Length")?.Value ?? "0");

            DeviceResource device = new DeviceResource
            {
                Name = resourceId,
                Length = length,
                Flavour = resType?.Attribute("Flavour")?.Value,
                ResourceType = resType?.Attribute("Type")?.Value
            };

            switch (loc.Attribute("AddressSpace")?.Value)
            {
                case "None":
                    device.AddressSpace = AddressSpace.None;
                    return device;

                case "SystemProperty":
                case "RelativeMemory":
                {
                    // RelativeMemory liegt ebenfalls auf einer Eigenschaft (PtrResource),
                    // deren Wert die relative Speicheradresse enthält.
                    device.AddressSpace = loc.Attribute("AddressSpace")?.Value == "SystemProperty"
                        ? AddressSpace.SystemProperty
                        : AddressSpace.RelativeMemoy;
                    device.InterfaceObjectRef = uint.Parse(loc.Attribute("InterfaceObjectRef")?.Value ?? throw new Exception("InterfaceObjectRef not found"));
                    device.PropertyID = uint.Parse(loc.Attribute("PropertyID")?.Value ?? throw new Exception("PropertyID not found"));
                    return device;
                }

                case "Property":
                {
                    device.AddressSpace = AddressSpace.Property;
                    device.InterfaceObjectRef = uint.Parse(loc.Attribute("InterfaceObjectRef")?.Value ?? throw new Exception("InterfaceObjectRef not found"));
                    device.PropertyID = uint.Parse(loc.Attribute("PropertyID")?.Value ?? throw new Exception("PropertyID not found"));
                    return device;
                }

                case "StandardMemory":
                {
                    device.AddressSpace = AddressSpace.StandardMemory;
                    device.Address = uint.Parse(loc.Attribute("StartAddress")?.Value ?? throw new Exception("StartAddress not found"));
                    return device;
                }

                case "ADC":
                {
                    device.AddressSpace = AddressSpace.Adc;
                    device.AdcChannel = uint.Parse(loc.Attribute("StartAddress")?.Value ?? throw new Exception("StartAddress not found"));
                    return device;
                }

                case "Pointer":
                    string? newProp = loc.Attribute("PtrResource")?.Value;
                    if (newProp == null)
                        throw new Exception("Pointer Resource not found");
                    return GetDeviceResource(newProp, maskId);

                default:
                    return new DeviceResource { Name = resourceId, AddressSpace = AddressSpace.None };
            }
        }

        /// <summary>ManagementModel der Maske (Bcu1, SystemB, BimM112, ...).</summary>
        public static string? GetManagementModel(string maskId)
        {
            return FindMask(GetKnxMaster(), maskId)?.Attribute("ManagementModel")?.Value;
        }

        /// <summary>MediumTypeRefId der Maske (MT-0 = TP, MT-1 = PL, MT-2 = RF, MT-5 = IP, MT-6 = IoT).</summary>
        public static string? GetMediumTypeRefId(string maskId)
        {
            return FindMask(GetKnxMaster(), maskId)?.Attribute("MediumTypeRefId")?.Value;
        }

        /// <summary>Maskenversion als Dezimalzahl, wie sie im Maskenprofil hinterlegt ist.</summary>
        public static ushort? GetMaskVersionId(string maskId)
        {
            string? v = FindMask(GetKnxMaster(), maskId)?.Attribute("MaskVersion")?.Value;
            return v != null && ushort.TryParse(v, out ushort parsed) ? parsed : null;
        }

        /// <summary>Alle im Maskenprofil definierten Ressourcen-Namen.</summary>
        public static IEnumerable<string> GetResourceNames(string maskId)
        {
            XDocument master = GetKnxMaster();
            XElement? mask = FindMask(master, maskId);
            if (mask == null) yield break;
            XNamespace ns = master.Root!.Name.Namespace;
            foreach (XElement hawk in mask.Elements(ns + "HawkConfigurationData").Where(h => h.Attribute("LegacyVersion") == null))
                foreach (XElement res in hawk.Descendants(ns + "Resource"))
                {
                    string? name = res.Attribute("Name")?.Value;
                    if (name != null) yield return name;
                }
        }

        /// <summary>
        /// Anzeigename eines Herstellers aus knx_master.xml, gesucht über die KNX-Herstellerkennung
        /// (z.B. 8 = "GIRA Giersiepen"). Liefert null, wenn die Kennung unbekannt ist.
        /// </summary>
        public static string? GetManufacturerName(ushort knxManufacturerId)
        {
            XDocument master = GetKnxMaster();
            if (master.Root == null) return null;
            string wanted = knxManufacturerId.ToString();
            return master.Root
                         .Descendants(XName.Get("Manufacturer", master.Root.Name.NamespaceName))
                         .FirstOrDefault(m => m.Attribute("KnxManufacturerId")?.Value == wanted)
                         ?.Attribute("Name")?.Value;
        }

        /// <summary>
        /// Anzeigename eines Herstellers, wobei ein Projekt-Master (aus der knxproj) Vorrang hat.
        /// Der Projekt-Master ist aber oft älter als das eingebettete Asset: ETS6 exportiert den
        /// Master, der beim Anlegen des Projekts aktuell war (z.B. Version 289). Neuere Hersteller
        /// heißen dort anders ("MDT technologies" statt "MDT technologies GmbH") und haben teils
        /// noch kein Bestellnummernskript. Deshalb darf ein Eintrag aus dem Projekt-Master das
        /// eingebettete Asset nur ergänzen, nicht verdrängen, wenn dieses ihn genauer kennt.
        /// </summary>
        public static string? GetManufacturerName(ushort knxManufacturerId, XDocument? projectMaster)
        {
            string wanted = knxManufacturerId.ToString();

            string? fromProject = FindManufacturerName(projectMaster, wanted);
            string? fromEmbedded = FindManufacturerName(GetKnxMaster(), wanted);

            if (fromEmbedded is null) return fromProject;
            if (fromProject is null) return fromEmbedded;

            // Das Asset gilt als aktueller, wenn es den Hersteller überhaupt erst kennt oder ihn
            // unter einem längeren (vollständigeren) Namen führt.
            if (!ManufacturerExists(projectMaster, wanted)) return fromEmbedded;
            return fromEmbedded.Length >= fromProject.Length ? fromEmbedded : fromProject;
        }

        private static string? FindManufacturerName(XDocument? master, string knxManufacturerId)
        {
            if (master?.Root == null) return null;
            return master.Root
                         .Descendants(XName.Get("Manufacturer", master.Root.Name.NamespaceName))
                         .FirstOrDefault(m => m.Attribute("KnxManufacturerId")?.Value == knxManufacturerId)
                         ?.Attribute("Name")?.Value;
        }

        private static bool ManufacturerExists(XDocument? master, string knxManufacturerId) =>
            master?.Root != null &&
            master.Root.Descendants(XName.Get("Manufacturer", master.Root.Name.NamespaceName))
                       .Any(m => m.Attribute("KnxManufacturerId")?.Value == knxManufacturerId);

        /// <summary>
        /// Das <c>OrderNumberFormattingScript</c>-Element eines Herstellers als XML-Fragment.
        /// ETS6 wertet es aus, um aus den Rohbytes die angezeigte Bestellnummer zu bilden.
        /// Das eingebettete Asset hat Vorrang: der Projekt-Master ist der Stand vom Anlegen des
        /// Projekts und kann ein älteres oder gar kein Skript enthalten.
        /// Liefert null, wenn der Hersteller kein Skript hinterlegt hat.
        /// </summary>
        public static string? GetOrderNumberScript(ushort knxManufacturerId, XDocument? projectMaster = null)
        {
            string wanted = knxManufacturerId.ToString();

            foreach (XDocument? master in new[] { GetKnxMaster(), projectMaster })
            {
                if (master?.Root == null) continue;
                XElement? manufacturer = master.Root
                    .Descendants(XName.Get("Manufacturer", master.Root.Name.NamespaceName))
                    .FirstOrDefault(m => m.Attribute("KnxManufacturerId")?.Value == wanted);
                if (manufacturer == null) continue;

                XElement? script = manufacturer.Element(XName.Get("OrderNumberFormattingScript", master.Root.Name.NamespaceName));
                if (script != null && !string.IsNullOrWhiteSpace(script.Value))
                    return "<OrderNumberFormattingScript>" + script.Value + "</OrderNumberFormattingScript>";
            }

            return null;
        }

        private static XElement? FindMask(XDocument master, string maskId)
        {
            if (master.Root == null) return null;
            return master.Root.Descendants(XName.Get("MaskVersion", master.Root.Name.NamespaceName))
                               .FirstOrDefault(mv => mv.Attribute("Id")?.Value == maskId);
        }

        private static XDocument? _master;

        /// <summary>
        /// Geparster Inhalt von knx_master.xml. Wird einmal geladen und danach wiederverwendet,
        /// weil die Datei 1,6 MB groß ist und pro Geräteauslesung sonst erneut geparst würde.
        /// Der zurückgegebene Baum darf nicht verändert werden.
        /// </summary>
        public static XDocument GetKnxMaster()
        {
            if (_master != null) return _master;

            var assembly = System.Reflection.Assembly.GetExecutingAssembly();
            using (Stream stream = assembly.GetManifestResourceStream("Kaenx.Konnect.Assets.knx_master.xml"))
            using (StreamReader reader = new StreamReader(stream))
            {
                _master = XDocument.Parse(reader.ReadToEnd());
            }
            return _master;
        }
        
        public static XDocument GetKnxInterfaces()
        {
            var assembly = System.Reflection.Assembly.GetExecutingAssembly();
            using (Stream stream = assembly.GetManifestResourceStream("Kaenx.Konnect.Assets.knx_interfaces.xml"))
            using (StreamReader reader = new StreamReader(stream))
            {
                string content = reader.ReadToEnd();
                return XDocument.Parse(content);
            }
        }
    }
}
