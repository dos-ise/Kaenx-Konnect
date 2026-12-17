using Kaenx.Konnect.Addresses;
using Kaenx.Konnect.Classes.Helper;
using Kaenx.Konnect.Connections;
using Kaenx.Konnect.EMI.DataMessages;
using Kaenx.Konnect.EMI.LData;
using Kaenx.Konnect.Enums;
using Kaenx.Konnect.Exceptions;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

namespace Kaenx.Konnect.Classes
{
    public class BusCommon
    {
        private IKnxConnection _conn;
        private Dictionary<byte, LDataBase> responses = new Dictionary<byte, LDataBase>();

        public BusCommon(IKnxConnection conn)
        {
            _conn = conn;
            _conn.OnReceivedMessage += OnReceivedMessage;
        }

        private void OnReceivedMessage(LDataBase response)
        {
            responses[response.SequenceNumber] = response;
        }

        public async Task GroupValueWrite(MulticastAddress ga, bool value)
        {
            byte[] payload = new byte[] { value ? (byte)0x01 : (byte)0x00 };
            var content = new GroupValueWrite(payload);
            LDataBase message = new LDataBase(ga, false, 0, content);
            await _conn.SendAsync(message);
        }

        public async Task GroupValueWrite(MulticastAddress ga, byte value)
        {
            byte[] payload = new byte[] { 0x00, value };
            var content = new GroupValueWrite(payload);
            LDataBase message = new LDataBase(ga, false, 0, content);
            await _conn.SendAsync(message);
        }

        public async Task GroupValueWrite(MulticastAddress ga, byte[] data)
        {
            var content = new GroupValueWrite(data);
            LDataBase message = new LDataBase(ga, false, 0, content);
            await _conn.SendAsync(message);
        }

        public async Task<LDataBase?> GroupValueRead(MulticastAddress ga)
        {
            TaskCompletionSource<LDataBase> tcs = new TaskCompletionSource<LDataBase>();

            void ReceivedMessage(LDataBase response)
            {
                if (response.GetApciType() == ApciTypes.GroupValueResponse &&
                    response.DestinationAddress is MulticastAddress destGa &&
                    destGa.GetBytes().SequenceEqual(ga.GetBytes()))
                {
                    tcs.TrySetResult(response);
                }
            }

            _conn.OnReceivedMessage += ReceivedMessage;

            try
            {
                var content = new GroupValueRead();
                LDataBase message = new LDataBase(ga, false, 0, content);
                await _conn.SendAsync(message);

                if (await Task.WhenAny(tcs.Task, Task.Delay(3000)) != tcs.Task)
                    return null;

                return await tcs.Task;
            }
            finally
            {
                _conn.OnReceivedMessage -= ReceivedMessage;
            }
        }

        public async Task IndividualAddressRead()
        {
            await Task.CompletedTask;
        }

        public async Task IndividualAddressWrite(UnicastAddress newAddr)
        {
            await Task.CompletedTask;
        }

        public async Task IndividualAddressWrite(UnicastAddress newAddr, byte[] serialNumber)
        {
            await Task.CompletedTask;
        }

        public async Task<LDataBase> ReadSerialNumberByManufacturer(int manufacturerId)
        {
            byte[] data = BitConverter.GetBytes((ushort)IPAddress.HostToNetworkOrder((short)manufacturerId));
            await Task.CompletedTask;
            return null!;
        }

        public async Task<bool> GetProgrammingMode(UnicastAddress address)
        {
            var device = new BusDevice(address, _conn);
            await device.Connect(onlyConnect: true);  // ← true!
            try
            {
                byte[] data = await ReadProgrammingModeBytes(device);
                return data.Length > 0 && (data[0] & 0x01) != 0;
            }
            finally
            {
                await device.Disconnect();
            }
        }

        /// <summary>
        /// Schaltet den Programmiermodus und liefert den vom Gerät bestätigten Zustand zurück.
        /// </summary>
        /// <remarks>
        /// Ein Schreibbefehl allein genügt nicht: das Interface bestätigt nur den Link-Layer-Empfang.
        /// Deshalb wird die Antwort des Gerätes auf <c>A_PropertyValueWrite</c> abgewartet und
        /// anschließend der Wert zurückgelesen. Bleibt die Bestätigung aus, ändert sich der
        /// Programmiermodus nicht und es wird eine <see cref="TimeoutException"/> geworfen.
        /// </remarks>
        /// <returns>Zustand nach dem Zurücklesen.</returns>
        public async Task<bool> SetProgrammingMode(UnicastAddress address, bool enable)
        {
            var device = new BusDevice(address, _conn);
            await device.Connect(onlyConnect: true);  // ← true!
            try
            {
                return await WriteProgrammingMode(device, enable);
            }
            finally
            {
                await device.Disconnect();
            }
        }

        public async Task<bool> ToggleProgrammingMode(UnicastAddress address)
        {
            var device = new BusDevice(address, _conn);
            await device.Connect(onlyConnect: true);  // ← true!
            try
            {
                byte[] current = await ReadProgrammingModeBytes(device);
                bool isActive = current.Length > 0 && (current[0] & 0x01) != 0;
                return await WriteProgrammingMode(device, !isActive);
            }
            finally
            {
                await device.Disconnect();
            }
        }

        /// <summary>
        /// Schreibt den Programmiermodus und prüft die Übernahme. Weicht die Ressourcenangabe der
        /// Maske von der tatsächlichen Geräteimplementierung ab (z. B. MV-0705: Master-Datei nennt
        /// Standardspeicher 96, das Gerät beantwortet nur die System-Property 54), wird die jeweils
        /// andere Zugriffsart versucht.
        /// </summary>
        private static async Task<bool> WriteProgrammingMode(BusDevice device, bool enable)
        {
            DeviceResource resource = await device.GetResource("ProgrammingMode");
            byte[] current = await ReadProgrammingModeBytes(device);

            // BCU1 und kompatible Masken speichern den Programmiermodus als eigenes Byte; bei allen
            // anderen Masken ist Bit 0 nur ein Teil eines Statusbytes.
            bool wholeByte = resource.Flavour == "ProgrammingMode_Bcu1";

            if (current.Length == 0 && !wholeByte)
                throw new InvalidOperationException(
                    "Programmiermodus konnte nicht gelesen werden; Schreiben würde andere Statusbits überschreiben");

            byte baseValue = current.Length > 0 ? current[0] : (byte)0x00;
            byte newValue;
            if (wholeByte)
                newValue = enable ? (byte)0x01 : (byte)0x00;
            else
                newValue = enable ? (byte)(baseValue | 0x01) : (byte)(baseValue & 0xFE);

            // Erste Wahl ist die Zugriffsart aus der Master-Datei; die Alternative greift nur, wenn
            // das Gerät sie ablehnt.
            foreach (DeviceResourceAccess access in Alternatives(resource))
            {
                try
                {
                    await WriteVia(device, access, newValue);
                }
                catch (Exceptions.NotSupportedException)
                {
                    continue;
                }

                byte[] verify = await ReadProgrammingModeBytes(device);
                if (verify.Length == 0)
                    throw new InvalidOperationException("Programmiermodus konnte nach dem Schreiben nicht zurückgelesen werden");

                bool accepted = (verify[0] & 0x01) != 0;
                if (accepted != enable)
                    throw new InvalidOperationException(
                        $"Gerät hat den Programmiermodus nicht übernommen (gesendet: {(enable ? "Ein" : "Aus")}, gelesen: {(accepted ? "Ein" : "Aus")})");

                return accepted;
            }

            throw new Exceptions.NotSupportedException(
                "Gerät hat das Schreiben des Programmiermodus auf allen bekannten Wegen abgelehnt");
        }

        /// <summary>
        /// Mögliche Zugriffsarten für den Programmiermodus: die von der Maske vorgegebene zuerst,
        /// danach die jeweils andere Variante.
        /// </summary>
        private static IEnumerable<DeviceResourceAccess> Alternatives(DeviceResource resource)
        {
            yield return new DeviceResourceAccess(resource.AddressSpace, resource.Address, resource.InterfaceObjectRef, resource.PropertyID);

            if (resource.AddressSpace == AddressSpace.SystemProperty)
                yield return new DeviceResourceAccess(AddressSpace.StandardMemory, 96, 0, 0);
            else
                yield return new DeviceResourceAccess(AddressSpace.SystemProperty, 0, 0, 54);
        }

        private sealed class DeviceResourceAccess
        {
            public AddressSpace AddressSpace { get; }
            public uint Address { get; }
            public uint InterfaceObjectRef { get; }
            public uint PropertyID { get; }

            public DeviceResourceAccess(AddressSpace addressSpace, uint address, uint interfaceObjectRef, uint propertyId)
            {
                AddressSpace = addressSpace;
                Address = address;
                InterfaceObjectRef = interfaceObjectRef;
                PropertyID = propertyId;
            }
        }

        private static async Task WriteVia(BusDevice device, DeviceResourceAccess access, byte value)
        {
            switch (access.AddressSpace)
            {
                case AddressSpace.SystemProperty:
                    // PID 54 führt den Programmiermodus in Bit 0; die übrigen Bits bleiben erhalten.
                    byte baseValue = 0x00;
                    try
                    {
                        byte[] read = await device.PropertyReadSafeAsync(access.InterfaceObjectRef, access.PropertyID, 1);
                        if (read.Length > 0) baseValue = read[0];
                    }
                    catch
                    {
                        // Property nicht lesbar: nur das Programmiermodus-Bit schreiben.
                    }

                    byte newValue = (byte)((baseValue & 0xFE) | (value & 0x01));
                    await device.PropertyWrite(access.InterfaceObjectRef, access.PropertyID, new byte[] { newValue }, waitForResp: true);
                    return;

                case AddressSpace.StandardMemory:
                    await device.MemoryWrite(access.Address, new byte[] { (byte)(value & 0x01) }, null, false);
                    return;

                default:
                    throw new Exceptions.NotSupportedException($"Zugriffsart {access.AddressSpace} wird für den Programmiermodus nicht unterstützt");
            }
        }

        /// <summary>
        /// Liest den Programmiermodus als Rohbytes. Geräte, die eine Ressource nicht beantworten,
        /// liefern ein leeres Array statt einer Exception – der Aufrufer entscheidet über den
        /// Ersatzwert, damit das Umschalten nicht mit einer Index-Exception abbricht.
        /// </summary>
        private static async Task<byte[]> ReadProgrammingModeBytes(BusDevice device)
        {
            try
            {
                return await device.ResourceReadBytes("ProgrammingMode");
            }
            catch (Exceptions.NotSupportedException)
            {
                return Array.Empty<byte>();
            }
            catch (TimeoutException)
            {
                return Array.Empty<byte>();
            }
        }

        public async Task<KnxDeviceInfo> ReadDeviceInfo(UnicastAddress address)
        {
            var device = new BusDevice(address, _conn);
            await device.Connect(onlyConnect: true);  // ← true!
            try
            {
                var info = await device.ReadDeviceInfo();
                return info;
            }
            finally
            {
                await device.Disconnect();
            }
        }
    }
}