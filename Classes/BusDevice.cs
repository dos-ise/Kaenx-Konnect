using Kaenx.Konnect.Addresses;
using Kaenx.Konnect.Classes.Helper;
using Kaenx.Konnect.Connections;
using Kaenx.Konnect.EMI.DataMessages;
using Kaenx.Konnect.EMI.LData;
using Kaenx.Konnect.Enums;
using Kaenx.Konnect.Exceptions;
using Newtonsoft.Json.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace Kaenx.Konnect.Classes
{
    public class BusDevice
    {
        private string _mask = "";

        public ManagementModels ManagmentModel { get; set; } = ManagementModels.None;
        public int MaxFrameLength { get; set; } = 15;
        public ushort? MaskVersion { get; private set; } = null;

        private bool _isIndividual = false;
        private bool _isConnected = false;
        private UnicastAddress _address;
        private IKnxConnection _conn;
        private Dictionary<int, ResponseHelper> responses = new Dictionary<int, ResponseHelper>();
        private Dictionary<int, CancellationTokenSource?> acks = new Dictionary<int, CancellationTokenSource?>();
        private Dictionary<string, string> features = new Dictionary<string, string>();
        private Dictionary<string, int> _elementCounts = new Dictionary<string, int>();
        private int timeoutForData = 3000;

        private byte _seqNum = 0;
        private byte _currentSeqNum
        {
            get
            {
                return _isIndividual ? (byte)255 : _seqNum;
            }

            set
            {
                _seqNum = value;
                if (_seqNum > 15)
                {
                    _seqNum = 0;
                }
            }
        }

        private VerifyMode verifyMode = VerifyMode.Unknown;

        public BusDevice(string address, IKnxConnection conn)
        {
            _address = UnicastAddress.FromString(address);
            _conn = conn;
        }
        public BusDevice(UnicastAddress address, IKnxConnection conn)
        {
            _address = address;
            _conn = conn;
        }

        public void SetTimeout(int timeout)
        {
            timeoutForData = timeout;
        }

        public bool IsConnected()
        {
            return _isConnected;
        }

        #region Waiters
        private async Task<IDataMessage> WaitForData(IDataMessage message, byte sequenceNumber = 255)
        {
            return await WaitForData<IDataMessage>(message, sequenceNumber);
        }

        private async Task<T> WaitForData<T>(IDataMessage message, byte sequenceNumber = 255)
        {
            if (responses.ContainsKey(sequenceNumber))
                responses.Remove(sequenceNumber);

            ResponseHelper helper = new ResponseHelper();
            responses.Add(sequenceNumber, helper);

            Debug.WriteLine($"Bus Device | Send  Dat: {sequenceNumber} | {message.GetType().FullName}");

            if (!_isIndividual)
            {
                for (int i = 0; i < 2; i++)
                {
                    try
                    {
                        await WaitForAck(message, sequenceNumber);
                        Debug.WriteLine($"Bus Device | Send Got Ack: {sequenceNumber}");
                        // We got an Ack
                        break;
                    }
                    catch (TaskCanceledException)
                    {
                        Debug.WriteLine($"Bus Device | Send Got no Ack: {sequenceNumber}");
                        // We got no Ack for sending data!
                    }
                    catch (TimeoutException)
                    {
                        Debug.WriteLine($"Bus Device | Send Timeout: {sequenceNumber}");
                    }
                    catch (Exception ex)
                    {
                        if (helper.Response != null)
                        {
                            Debug.WriteLine($"Bus Device | Send Got Response while waiting for Ack: {sequenceNumber}");
                            _currentSeqNum++;
                            break;
                        }
                        Debug.WriteLine("Got Exception: " + ex.Message);
                        throw new Exception($"Could not wait for Ack (Seq. {sequenceNumber})", ex);
                    }
                }
            }
            else
            {
                LDataBase lDataBase = new(_address, sequenceNumber != 255, sequenceNumber, message);
                await _conn.SendAsync(lDataBase);
            }

            // When we alrady got a response while waiting for an Ack, we can return it right away
            if (!helper.TokenSource.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(timeoutForData, helper.TokenSource.Token);
                    Debug.WriteLine($"Bus Device | Try   Dat: {sequenceNumber}");
                }
                catch
                {
                    Debug.WriteLine($"Bus Device | Catch Dat: {sequenceNumber}");
                    // If the Token was cancelled, we got the Response
                }
            }

            responses.Remove(sequenceNumber);
            if (helper.Response == null)
                throw new TimeoutException("Zeitüberschreitung beim Warten auf Antwort (Seq. Nummer: " + sequenceNumber + ")");
            Debug.WriteLine($"Bus Device | Received Data: {helper.Response.GetType().FullName}, SeqNum: {sequenceNumber}");
            try
            {
                return (T)Convert.ChangeType(helper.Response, typeof(T));
            }
            catch (Exception e)
            {
                throw new Exception($"IDataMessage kann nicht konvertieren: {helper.Response.GetType().Name} -> {typeof(T).Name}", e);
            }
        }

        private async Task WaitForAck(IDataMessage message, byte sequenceNumber, bool increaseSequence = true)
        {
            if (acks.ContainsKey(sequenceNumber))
                acks.Remove(sequenceNumber);


            bool isNumbered = true;
            if (sequenceNumber == 255)
            {
                sequenceNumber = 0;
                isNumbered = false;
            }


            CancellationTokenSource tokenS = new CancellationTokenSource();
            acks.Add(sequenceNumber, tokenS);
            //Debug.WriteLine("Bus Device | Send  Ack: " + message.SequenceNumber);
            LDataBase lDataBase = new(_address, isNumbered, sequenceNumber, message);
            await _conn.SendAsync(lDataBase);

            bool gotAck = true;

            if (!_isIndividual)
            {
                try
                {
                    await Task.Delay(timeoutForData, tokenS.Token);
                    gotAck = false;
                    //Debug.WriteLine("Bus Device | Try   Ack: " + message.SequenceNumber);
                }
                catch
                {
                    //Debug.WriteLine("Bus Device | Catch Ack: " + message.SequenceNumber);
                    // If the Token was cancelled, we got the Ack
                }
            }

            acks.Remove(sequenceNumber);
            if (!gotAck)
                throw new TimeoutException("Zeitüberschreitung beim Warten auf Ack");

            if (gotAck && increaseSequence)
                _currentSeqNum++;
        }
        #endregion


        #region Helper Functions
        public async Task InterfaceReset()
        {
            await _conn.Disconnect();
            await _conn.Connect();
        }

        public void SetMaxFrameLength(int maxFrameLength)
        {
            MaxFrameLength = maxFrameLength;
        }

        private async Task<string> GetMaskVersion()
        {
            if (_mask != "") return _mask;

            _mask = await DeviceDescriptorRead();
            return _mask;        }


        /// <summary>
        /// Checks if the Device is reachable. 
        /// May not work with older devices.
        /// </summary>
        /// <returns>Bool if device is reachable</returns>
        public async Task<bool> IsReachable()
        {
            try
            {
                int res = await PropertyRead<int>(0, 1);
                return true;
            }
            catch
            {
                return false;
            }
        }
        #endregion


        #region Connection

        public async Task ConnectIndividual(bool onlyConnect = false)
        {
            _isIndividual = true;

            await Connect(onlyConnect);
        }

        public async Task Connect(bool onlyConnect = false)
        {
            if (_isConnected && !_isIndividual)
                await Disconnect();

            _currentSeqNum = 0;
            _conn.OnReceivedMessage += OnTunnelResponse;

            if (!_isIndividual)
            {
                LDataBase request = new LDataBase(_address, false, _currentSeqNum, new Connect());
                await _conn.SendAsync(request);
                await Task.Delay(300);
            }

            _isConnected = true;

            if (onlyConnect)
            {
                MaxFrameLength = 15;
                return;
            }

            try
            {
                // PID 56 nur abfragen, wenn die Maske die Property kennt: ein ungefiltertes
                // PropertyRead auf Masken ohne MaxApduLength lässt viele Geräte (z. B. Gira mit
                // MV-FFFF-Deskriptor) verstummen.
                string maskId = await GetMaskVersion();
                if (MaskDefinesResource(maskId, "MaxApduLength"))
                {
                    int apdu = await PropertyRead<short>(0, 56);
                    MaxFrameLength = apdu < 15 ? 15 : apdu;
                }
                else
                {
                    MaxFrameLength = 15;
                }
            }
            catch
            {
                MaxFrameLength = 15;
                Debug.WriteLine("Bus Device | Gerät hat die Property MaxAPDU nicht. Es wird von 15 ausgegangen");
                if (!_isIndividual)
                {
                    _isConnected = false;
                    try { await Disconnect(); } catch { }
                    await Connect(true);
                }
            }
        }

        private async void OnTunnelResponse(LDataBase message)
        {
            if (message.IsControl)
            {
                switch (message.GetApciType())
                {
                    case ApciTypes.Ack:
                        if (acks.ContainsKey(message.SequenceNumber))
                            acks[message.SequenceNumber]?.Cancel();
                        break;

                    case ApciTypes.Disconnect:
                        if (_isConnected)
                            _isConnected = false;
                        break;
                }
            }
            else
            {
                if (message.Content == null)
                    return;

                if (message.Content.ApciType == ApciTypes.GroupValueRead ||
                   message.Content.ApciType == ApciTypes.GroupValueWrite ||
                   message.Content.ApciType == ApciTypes.GroupValueResponse)
                {
                    // Ignore Group Messages
                    return;
                }

                if (message.Content.GetType().Name.EndsWith("Response"))
                {
                    if (!_isIndividual)
                    {
                        try
                        {
                            LDataBase messageAck = new LDataBase((UnicastAddress)message.SourceAddress, message.IsNumbered, message.SequenceNumber, new Ack());
                            await _conn.SendAsync(messageAck);
                        }
                        catch (Exception ex)
                        {
                            //throw new Exception("Device sent answer but no Ack received", ex);
                            //return;
                        }
                    }

                    if (responses.ContainsKey(message.SequenceNumber))
                    {
                        responses[message.SequenceNumber].Response = message.Content;
                        responses[message.SequenceNumber].TokenSource.Cancel();
                    }
                }
            }
        }

        /// <summary>
        /// Trennt die Verbindung zum Gerät
        /// </summary>
        public async Task Disconnect()
        {
            _isConnected = false;
            _isIndividual = false;

            LDataBase message = new LDataBase(_address, false, 0, new Disconnect());
            await _conn.SendAsync(message);

            _currentSeqNum = 0;

            _conn.OnReceivedMessage -= OnTunnelResponse;
        }

        /// <summary>
        /// Startet das Gerät neu.
        /// </summary>
        public async Task Restart()
        {
            if (!_isConnected && !_isIndividual)
                throw new DeviceNotConnectedException();

            EMI.DataMessages.Restart message = new EMI.DataMessages.Restart();

            bool isNumbered = true;
            byte sequenceNumber = _currentSeqNum;
            if (sequenceNumber == 255)
            {
                sequenceNumber = 0;
                isNumbered = false;
            }

            LDataBase lDataBase = new(_address, isNumbered, sequenceNumber, message);
            await _conn.SendAsync(lDataBase);
        }
        #endregion


        #region Resource
        /// <summary>
        /// Schreibe den Wert in die Property des Gerätes
        /// </summary>
        /// <param name="maskId">Id der Maske (z.B. MV-0701)</param>
        /// <param name="resourceId">Name der Ressource (z.B. ApplicationId)</param>
        /// <returns></returns>
        /// <exception cref="Kaenx.Konnect.Exceptions.NotSupportedException">Wenn Gerät Ressource nicht unterstützt</exception>
        public async Task ResourceWrite(string resourceId, byte[] data, uint startIndex = 1, uint count = 1)
        {
            await ResourceWrite(resourceId, data, false, startIndex, count);
        }

        /// <summary>
        /// Prüft, ob die Maske dieses Gerätes verifizierte Speicherschreibvorgänge unterstützt.
        /// Ohne bekannte Maske wird <c>false</c> geliefert; die Rückleseprüfung bleibt dann die
        /// einzige Verifikation.
        /// </summary>
        private bool SupportsMemoryVerify()
        {
            return !string.IsNullOrEmpty(_mask) && GetFeature("VerifyMode") == "1";
        }

        /// <summary>
        /// Liefert die Definition einer Ressource für die Maske dieses Gerätes. Kennt die Maske die
        /// Ressource nicht, wird eine Definition mit <see cref="AddressSpace.None"/> zurückgegeben.
        /// </summary>
        /// <param name="resourceId">Name der Ressource (z.B. ProgrammingMode)</param>
        /// <exception cref="DeviceNotConnectedException" />
        public async Task<DeviceResource> GetResource(string resourceId)
        {
            if (!_isConnected && !_isIndividual)
                throw new DeviceNotConnectedException();

            string maskId = await GetMaskVersion();
            try
            {
                return ResourcenHelper.GetDeviceResource(resourceId, maskId);
            }
            catch
            {
                return new DeviceResource { Name = resourceId, AddressSpace = AddressSpace.None };
            }
        }

        /// <summary>
        /// Schreibt den Wert in die Property des Gerätes.
        /// </summary>
        /// <param name="resourceId">Name der Ressource (z.B. ProgrammingMode)</param>
        /// <param name="data">Daten die geschrieben werden sollen</param>
        /// <param name="waitForResponse">
        /// Bei <c>true</c> wird auf die Antwort des Gerätes (<c>A_PropertyValueResponse</c>)
        /// gewartet, statt nur die Link-Layer-Bestätigung des Interfaces abzuwarten. Nur damit ist
        /// die tatsächliche Übernahme durch das Gerät prüfbar. Für Speicher-Ressourcen wird
        /// stattdessen die Rücklesebestätigung des Schreibvorgangs geprüft.
        /// </param>
        /// <param name="startIndex">Startindex innerhalb der Property</param>
        /// <param name="count">Anzahl der Elemente</param>
        /// <returns>Antwort des Gerätes; <c>null</c> wenn nicht darauf gewartet wurde</returns>
        /// <exception cref="Kaenx.Konnect.Exceptions.NotSupportedException">Wenn Gerät Ressource nicht unterstützt</exception>
        /// <exception cref="System.TimeoutException" />
        public async Task<PropertyValueResponse?> ResourceWrite(string resourceId, byte[] data, bool waitForResponse, uint startIndex = 1, uint count = 1)
        {
            if (!_isConnected && !_isIndividual)
                throw new DeviceNotConnectedException();

            string maskId = await GetMaskVersion();
            DeviceResource resource = ResourcenHelper.GetDeviceResource(resourceId, maskId);

            if (data.Length > resource.Length)
            {
                data = data.Skip(data.Length - resource.Length).ToArray();
            }

            switch (resource.AddressSpace)
            {
                case AddressSpace.SystemProperty:
                case AddressSpace.Property:
                    return await PropertyWrite(resource.InterfaceObjectRef, resource.PropertyID, data, startIndex, count, waitForResponse);

                case AddressSpace.StandardMemory:
                    // Speicher kennt keine Eigenschaftsantwort. Mit verify:true vergleicht das Gerät
                    // die geschriebenen Bytes und antwortet nur bei Übereinstimmung. Ältere Masken
                    // (u.a. BCU1) können das nicht; dort bleibt nur die Rückleseprüfung des Aufrufers.
                    await MemoryWrite(resource.Address, data, null, waitForResponse && SupportsMemoryVerify());
                    return null;

                case AddressSpace.RelativeMemoy:
                    uint addr = await PropertyRead<uint>(resource.InterfaceObjectRef, resource.PropertyID);
                    await MemoryWrite(addr, data, null, waitForResponse && SupportsMemoryVerify());
                    return null;

                case AddressSpace.None:
                    throw new Exceptions.NotSupportedException($"Ressource {resourceId} ist für Maske {maskId} nicht definiert");

                default:
                    throw new Exception("AddressSpace not found or unknown");
            }
        }

        /// <summary>
        /// Schreibe den Wert in die Property des Gerätes und gibt die Antwort zurück
        /// </summary>
        /// <param name="objIdx">ObjektIndex</param>
        /// <param name="propId">PropertyId</param>
        /// <param name="data">Daten die geschrieben werden sollen</param>
        /// <returns>Property Wert</returns>
        /// <exception cref="System.TimeoutException" />
        public Task<byte[]> PropertyWriteResponse(byte objIdx, byte propId, byte[] data)
        {
            return PropertyWriteResponse<byte[]>(objIdx, propId, data);
        }

        /// <summary>
        /// Schreibe den Wert in die Property des Gerätes und gibt die Antwort zurück
        /// </summary>
        /// <param name="objIdx">ObjektIndex</param>
        /// <param name="propId">PropertyId</param>
        /// <param name="data">Daten die geschrieben werden sollen</param>
        /// <returns>Property Wert</returns>
        /// <exception cref="System.TimeoutException" />
        public async Task<T> PropertyWriteResponse<T>(byte objIdx, byte propId, byte[] data)
        {
            if (!_isConnected && !_isIndividual)
                throw new DeviceNotConnectedException();

            // TODO implement PropertyWriteResponse Message
            //MsgPropertyWriteReq message = new MsgPropertyWriteReq(objIdx, propId, data, _address);
            //message.SequenceNumber = _currentSeqNum;
            //MsgPropertyReadRes resp = new MsgPropertyReadRes(); // = (MsgPropertyReadRes)await WaitForData(message);
            return ConvertRawData<T>(new byte[0]);
        }


        /// <summary>
        /// Liest Property vom Gerät aus.
        /// </summary>
        /// <param name="maskId">Id der Maske (z.B. MV-0701)</param>
        /// <param name="resourceId">Name der Ressource (z.B. ApplicationId)</param>
        /// <returns>Property Wert as Byte Array</returns>
        /// <exception cref="Kaenx.Konnect.Exceptions.NotSupportedException">Wenn Gerät Ressource nicht unterstützt</exception>
        /// <exception cref="System.TimeoutException">Wenn Gerät Ressource nicht in angemessener Zeit antwortet</exception>
        public async Task<byte[]> ResourceRead(string resourceId, bool onlyAddress = false)
        {
            return await ResourceRead<byte[]>(resourceId, onlyAddress);
        }

        /// <summary>
        /// Liest Property vom Gerät aus.
        /// </summary>
        /// <param name="maskId">Id der Maske (z.B. MV-0701)</param>
        /// <param name="resourceId">Name der Ressource (z.B. ApplicationId)</param>
        /// <returns>Property Wert </returns>
        /// <exception cref="Kaenx.Konnect.Exceptions.NotSupportedException">Wenn Gerät Ressource nicht unterstützt</exception>
        public async Task<T> ResourceRead<T>(string resourceId, bool onlyAddress = false)
        {
            if (!_isConnected && !_isIndividual)
                throw new DeviceNotConnectedException();

            string maskId = await GetMaskVersion();
            DeviceResource resource = ResourcenHelper.GetDeviceResource(resourceId, maskId);

            switch (resource.AddressSpace)
            {
                case AddressSpace.SystemProperty:
                case AddressSpace.Property:
                    return await PropertyRead<T>(resource.InterfaceObjectRef, resource.PropertyID, 1, (uint)Math.Max(resource.Length, 1));

                case AddressSpace.StandardMemory:
                    if (onlyAddress)
                        return (T)Convert.ChangeType(resource.Address, typeof(T));
                    else
                        return await MemoryRead<T>(resource.Address, resource.Length);

                case AddressSpace.RelativeMemoy:
                    int addr = await PropertyRead<int>(resource.InterfaceObjectRef, resource.PropertyID);
                    byte[] data = await MemoryRead((uint)addr, resource.Length);
                    return (T)(object)data;

                case AddressSpace.Adc:
                    byte[] adc = await AdcRead(resource.AdcChannel, AdcSampleCount);
                    return (T)(object)adc;

                case AddressSpace.None:
                    throw new Exceptions.NotSupportedException($"Ressource {resourceId} ist für Maske {maskId} nicht definiert");
            }

            //TODO property aus knx_master auslesen
            object? objt = Convert.ChangeType(null, typeof(T));
            if (objt == null)
                throw new Exception("Data kann nicht in angegebenen Type konvertiert werden. " + typeof(T).ToString());
            return (T)objt;
        }

        /// <summary>
        /// Liest eine Ressource byteweise und berücksichtigt dabei die vom Gerät gemeldete
        /// Elementanzahl.
        /// </summary>
        /// <remarks>
        /// Die Längenangaben aus <c>knx_master.xml</c> sind nur Obergrenzen. Geräte beantworten einen
        /// <c>A_PropertyValueRead</c> mit dem Rückgabecode „keine Elemente“ (0), wenn <c>count</c> die
        /// tatsächliche Elementanzahl der Property überschreitet – die Antwort enthält dann keine
        /// Nutzdaten. Deshalb wird die Anzahl vorher über <c>A_PropertyDescriptionRead</c> bestimmt.
        /// </remarks>
        public async Task<byte[]> ResourceReadBytes(string resourceId)
        {
            if (!_isConnected && !_isIndividual)
            {
                // Während der langen Auslesesequenz kann das Gerät die Tunneling-Verbindung
                // trennen (A_Disconnect). Das ist kein Fehlerfall für die Anzeige: die
                // Verbindung wird einmal neu aufgebaut und der Wert erneut gelesen.
                await Connect(true);
            }

            string maskId = await GetMaskVersion();
            DeviceResource resource = ResourcenHelper.GetDeviceResource(resourceId, maskId);

            switch (resource.AddressSpace)
            {
                case AddressSpace.SystemProperty:
                case AddressSpace.Property:
                    return await PropertyReadSafeAsync(resource.InterfaceObjectRef, resource.PropertyID, Math.Max(resource.Length, 1));

                case AddressSpace.StandardMemory:
                    return await MemoryRead(resource.Address, resource.Length);

                case AddressSpace.RelativeMemoy:
                    int addr = await PropertyRead<int>(resource.InterfaceObjectRef, resource.PropertyID);
                    return await MemoryRead((uint)addr, resource.Length);

                case AddressSpace.Adc:
                    return await AdcRead(resource.AdcChannel, AdcSampleCount);

                case AddressSpace.None:
                    throw new Exceptions.NotSupportedException($"Ressource {resourceId} ist für Maske {maskId} nicht definiert");
            }

            throw new Exceptions.NotSupportedException($"Ressource {resourceId} ist für Maske {maskId} nicht lesbar");
        }

        /// <summary>
        /// Liest eine Property und begrenzt <paramref name="count"/> auf die vom Gerät gemeldete
        /// Elementanzahl bzw. die größte in einem Telegramm übertragbare Anzahl.
        /// </summary>
        public async Task<byte[]> PropertyReadSafeAsync(uint objIdx, uint propId, int desiredLength, uint start = 1)
        {
            int available = await ReadElementCountAsync(objIdx, propId, desiredLength);
            int limit = MaxFrameLength - 3;
            if (limit < 1) limit = 1;
            if (limit > 15) limit = 15;
            uint count = (uint)Math.Min(Math.Min(Math.Max(available, 1), desiredLength), limit);
            return await PropertyRead(objIdx, propId, start, count);
        }

        /// <summary>
        /// Anzahl der ADC-Einzelmessungen, die das Gerät zu einem Summenwert aufaddiert.
        /// </summary>
        /// <remarks>
        /// Ein <c>A_ADC_Read</c> liefert nicht einen einzelnen Messwert, sondern die Summe über
        /// <c>count</c> Messungen. ETS6 fordert immer 8 Messungen an und rechnet den Summenwert
        /// anschließend herunter (z.B. Busspannung: <c>sum / 8 * 0.15 * 10</c>).
        /// Mit <c>count = 1</c> entstehen daher um den Faktor 8 zu kleine Werte.
        /// </remarks>
        public const uint AdcSampleCount = 8;

        /// <summary>
        /// Liest einen ADC-Kanal (z.B. Busspannung, PEI-Typ bei BCU1).
        /// </summary>
        /// <param name="channel">ADC-Kanal (0-basiert, aus <c>knx_master.xml</c>)</param>
        /// <param name="count">Anzahl der Einzelmessungen, die summiert werden. ETS6 nutzt 8.</param>
        public async Task<byte[]> AdcRead(uint channel, uint count)
        {
            if (!_isConnected && !_isIndividual)
                throw new DeviceNotConnectedException();

            AdcResponse response = await WaitForData<AdcResponse>(new EMI.DataMessages.AdcRead(channel, count), _currentSeqNum);
            return response.Data;
        }
        #endregion


        #region Property
        /// <summary>
        /// Liest Property vom Gerät aus.
        /// </summary>
        /// <param name="objIdx">Objekt Index</param>
        /// <param name="propId">Property Id</param>
        /// <param name="length">Anzahl der zu lesenden Bytes</param>
        /// <param name="start">Startindex</param>
        /// <returns>Property Wert</returns>
        public async Task<byte[]> PropertyRead(uint objIdx, uint propId, uint start = 1, uint count = 1)
        {
            return await PropertyRead<byte[]>(objIdx, propId, start, count);
        }

        /// <summary>
        /// Liest Property vom Gerät aus.
        /// </summary>
        /// <param name="objIdx">Objekt Index</param>
        /// <param name="propId">Property Id</param>
        /// <param name="length">Anzahl der zu lesenden Bytes</param>
        /// <param name="start">Startindex</param>
        /// <returns>Property Wert</returns>
        /// <exception cref="System.TimeoutException" />
        public async Task<T> PropertyRead<T>(uint objIdx, uint propId, uint start = 1, uint count = 1)
        {
            if (objIdx > 255 || propId > 255)
            {
                throw new NotImplementedException("PropertyExtendedRead is not implemented");
            }
            else
            {
                PropertyValueResponse response = await WaitForData<PropertyValueResponse>(new PropertyValueRead(objIdx, propId, start, count), _currentSeqNum);

                if (response.Data == null || response.Data.Length == 0)
                    throw new Exceptions.NotSupportedException($"Property {propId} an Objekt {objIdx} liefert keine Daten (nicht vorhanden)");

                return ConvertRawData<T>(response.Data);
            }
        }

        /// <summary>
        /// Liest Property Description vom Gerät aus.
        /// </summary>
        /// <param name="objIdx">Objekt Index</param>
        /// <param name="propId">Property Id</param>
        /// <returns>Direkte Antwort vom Gerät</returns>
        /// <exception cref="System.TimeoutException" />
        public async Task<PropertyDescriptionResponse> PropertyDescriptionRead(uint objIdx, uint propId, uint propIndex = 0)
        {
            if (!_isConnected && !_isIndividual)
                throw new DeviceNotConnectedException();

            PropertyDescriptionResponse response = await WaitForData<PropertyDescriptionResponse>(new PropertyDescriptionRead(objIdx, propId, propIndex), _currentSeqNum);
            return response;
        }



        /// <summary>
        /// Schreibe den Wert in die Property des Gerätes
        /// </summary>
        /// <param name="objIdx">ObjektIndex</param>
        /// <param name="propId">PropertyId</param>
        /// <param name="data">Daten die geschrieben werden sollen</param>
        /// <param name="waitForResp">Gibt an, ob auf eine Antwort gewartet werden soll</param>
        /// <returns></returns>
        /// <exception cref="System.TimeoutException" />
        public async Task<PropertyValueResponse?> PropertyWrite(uint objIdx, uint propId, byte[] data, uint startIndex = 1, uint count = 1, bool waitForResp = false)
        {
            if (!_isConnected && !_isIndividual)
                throw new DeviceNotConnectedException();

            var message = new PropertyValueWrite(objIdx, propId, startIndex, count, data);

            // TODO also make for that the response will be returned
            if (waitForResp)
                return await WaitForData<PropertyValueResponse>(message, _currentSeqNum);

            await WaitForAck(message, _currentSeqNum);
            return null;
        }

        /// <summary>
        /// Führt eine Function Propety 
        /// </summary>
        /// <param name="objIdx">ObjektIndex</param>
        /// <param name="propId">PropertyId</param>
        /// <param name="data">Daten die übergeben werden sollen</param>
        /// <returns></returns>
        /// <exception cref="System.TimeoutException" />
        public async Task<FunctionPropertyStateResponse> InvokeFunctionProperty(uint objIdx, uint propId, byte[]? data = null)
        {
            if (!_isConnected && !_isIndividual)
                throw new DeviceNotConnectedException();

            if (data == null)
                data = new byte[0];

            FunctionPropertyStateResponse response = await WaitForData<FunctionPropertyStateResponse>(new FunctionPropertyCommand(objIdx, propId, data), _currentSeqNum);
            return response;
        }

        /// <summary>
        /// Liest den Status einer Function Property aus
        /// </summary>
        /// <param name="objIdx">ObjektIndex</param>
        /// <param name="propId">PropertyId</param>
        /// <param name="data">Daten die übergeben werden sollen</param>
        /// <returns></returns>
        /// <exception cref="System.TimeoutException" />
        public async Task<FunctionPropertyStateResponse> ReadFunctionProperty(byte objIdx, byte propId, byte[] data, bool waitForResp = false)
        {
            if (!_isConnected && !_isIndividual)
                throw new DeviceNotConnectedException();

            if (data == null)
                data = new byte[0];

            throw new NotImplementedException("ReadFunctionProperty is not implemented");

            //MsgFunctionPropertyStateReq message = new MsgFunctionPropertyStateReq(objIdx, propId, data, _address);
            //message.SequenceNumber = _currentSeqNum;

            //if (waitForResp)
            //    return (MsgFunctionPropertyStateRes)await WaitForData(message);

            // TODO implement ReadFunctionProperty Message
            //await WaitForAck(message);
            return null;
        }
        #endregion


        #region Memory
        /// <summary>
        /// Schreibt Daten in den Speicher und wartet auf RÜckmeldung vom Interface
        /// </summary>
        /// <param name="address"></param>
        /// <param name="databytes"></param>
        /// <param name="verify">Falls true werden die geschriebenen Daten überprüft</param>
        /// <returns></returns>
        /// <exception cref="System.TimeoutException" />
        public async Task MemoryWrite(uint address, byte[] databytes, IProgress<float>? progress = null, bool verify = false)
        {
            if (!_isConnected && !_isIndividual)
                throw new DeviceNotConnectedException();

            List<byte> datalist = databytes.ToList();
            uint currentPosition = address;

            MaxFrameLength = 35;
            int maxCount = MaxFrameLength - 6;

            // TODO implement MemoryWriteExtended
            byte deviceControl = 0;

            if (verifyMode == VerifyMode.Unknown)
            {
                // Wenn keine Maske bekannt (z.B. Connect mit onlyConnect: true),
                // VerifyMode als NotSupported behandeln — kein GetFeature-Aufruf möglich
                if (string.IsNullOrEmpty(_mask))
                {
                    verifyMode = VerifyMode.NotSupported;
                }
                else if (GetFeature("VerifyMode") == "1")
                {
                    deviceControl = await PropertyRead<byte>(0, 14);
                    bool verifyEnabled = (deviceControl & (1 << 2)) != 0;
                    verifyMode = verifyEnabled ? VerifyMode.Enabled : VerifyMode.Disabled;
                }
                else
                {
                    verifyMode = VerifyMode.NotSupported;
                }
            }

            if (verify && verifyMode == VerifyMode.NotSupported)
            {
                throw new Exceptions.NotSupportedException("VerifyMode is not supported by this device");
            }

            if (!verify && verifyMode == VerifyMode.Enabled)
            {
                deviceControl &= 0b1111_1011;
                await PropertyWrite(0, 14, new byte[] { deviceControl }, waitForResp: true);
                verifyMode = VerifyMode.Disabled;
            }
            else if (verify && verifyMode == VerifyMode.Disabled)
            {
                deviceControl |= 0b0000_0100;
                await PropertyWrite(0, 14, new byte[] { deviceControl }, waitForResp: true);
                verifyMode = VerifyMode.Enabled;
            }

            bool mustUseExtendedMemoryWrite = address > 0xFFFF;
            bool useExtendedMemoryWrite = maxCount > 63;
            bool firstTry = true;

            int errorCount = 0;

            while (datalist.Count != 0)
            {
                if (errorCount > 2)
                {
                    throw new Exception("Too many errors while writing memory");
                }

                List<byte> data_temp = new List<byte>();
                if (datalist.Count >= maxCount)
                {
                    data_temp.AddRange(datalist.Take(maxCount));
                }
                else
                {
                    data_temp.AddRange(datalist.Take(datalist.Count));
                }

                if (useExtendedMemoryWrite || mustUseExtendedMemoryWrite)
                {
                    MemoryExtendedWrite write = new MemoryExtendedWrite(address, (uint)maxCount, datalist.ToArray());
                    try
                    {
                        if (verifyMode == VerifyMode.Enabled)
                        {
                            MemoryExtendedWriteResponse response = await WaitForData<MemoryExtendedWriteResponse>(
                                new MemoryExtendedWrite(currentPosition, (uint)data_temp.Count, data_temp.ToArray()),
                                _currentSeqNum);
                        }
                        else
                        {
                            throw new NotImplementedException("MemoryExtendedWrite without verify is not implemented");
                        }
                    }
                    catch (Exception ex)
                    {
                        if (firstTry && !mustUseExtendedMemoryWrite)
                            useExtendedMemoryWrite = false;
                    }
                    firstTry = false;
                }
                else
                {
                    MemoryWrite write = new MemoryWrite(currentPosition, (uint)data_temp.Count, data_temp.ToArray());
                    if (verifyMode == VerifyMode.Enabled)
                    {
                        try
                        {
                            MemoryResponse response = await WaitForData<MemoryResponse>(write, _currentSeqNum);

                            // Eine Fehlerantwort (APCI-Fehlerflag) bedeutet, dass das Gerät den
                            // Schreibvorgang abgelehnt hat. Ein erneuter Versuch an derselben
                            // Adresse scheitert identisch, deshalb sofort abbrechen.
                            if (response.IsError)
                                throw new Exceptions.NotSupportedException(
                                    $"Gerät hat das Schreiben auf Adresse 0x{currentPosition:X4} abgelehnt (Fehlerantwort ohne Daten)");

                            if (BitConverter.ToString(response.Data) != BitConverter.ToString(data_temp.ToArray()))
                                throw new Exception("Written Memory is not requested bytes to write");
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine($"Error ({errorCount.ToString("D2")}): {ex.Message}");
                            errorCount++;
                            await Disconnect();
                            await Task.Delay(2000);
                            await Connect(true);
                            continue;
                        }
                    }
                    else
                    {
                        await WaitForAck(write, _currentSeqNum);
                    }
                }

                errorCount = 0;

                if (datalist.Count >= maxCount)
                    datalist.RemoveRange(0, maxCount);
                else
                    datalist.Clear();

                currentPosition += (uint)data_temp.Count;
                if (progress != null)
                {
                    float prog = (databytes.Length - datalist.Count) / (float)databytes.Length;
                    progress.Report(prog);
                }

                await Task.Delay(300);
            }
        }

        /// <summary>
        /// Liest den Speicher des Gerätes aus.
        /// </summary>
        /// <param name="address">Start Adresse</param>
        /// <param name="length">Anzahl der Bytes die gelesen werden sollen</param>
        /// <returns>Daten aus Speicher</returns>
        public async Task<byte[]> MemoryRead(uint address, int length)
        {
            return await MemoryRead<byte[]>(address, length);
        }

        public async Task<T> MemoryRead<T>(uint address, int length)
        {
            if (!_isConnected && !_isIndividual)
                throw new DeviceNotConnectedException();

            List<byte> readed = new List<byte>();
            uint currentPosition = address;
            uint toRead;
            uint maxCount = (uint)MaxFrameLength - 3;
            if (maxCount > 63) maxCount = 63;

            while (length > 0)
            {
                toRead = (uint)Math.Min(length, (int)maxCount);

                MemoryResponse resp = await WaitForData<MemoryResponse>(
                    new MemoryRead(currentPosition, toRead),
                    _currentSeqNum);

                if (resp.IsError)
                    throw new Exceptions.NotSupportedException(
                        $"Gerät hat das Lesen von Adresse 0x{currentPosition:X4} abgelehnt (Fehlerantwort ohne Daten)");

                readed.AddRange(resp.Data);
                currentPosition += toRead;
                length -= (int)toRead;
            }

            // Konvertierung (identisch zu vorhandenem Switch-Block)
            switch (Type.GetTypeCode(typeof(T)))
            {
                case TypeCode.String:
                    string datas = BitConverter.ToString(readed.ToArray()).Replace("-", "");
                    return (T)Convert.ChangeType(datas, typeof(T));

                case TypeCode.Int32:
                    byte[] datai = readed.ToArray();
                    byte[] xint = new byte[4];
                    for (int i = 0; i < datai.Length; i++)
                        xint[i] = datai[i];
                    return (T)Convert.ChangeType(BitConverter.ToUInt32(xint, 0), typeof(T));

                default:
                    try { return (T)Convert.ChangeType(readed.ToArray(), typeof(T)); }
                    catch (Exception e)
                    {
                        throw new Exception("Data kann nicht in angegebenen Type konvertiert werden. " + typeof(T).ToString(), e);
                    }
            }
        }

        #endregion

        /// <summary>
        /// Autorisiert sich mit angegebenen key
        /// </summary>
        /// <param name="key">Schlüssel</param>
        /// <returns>Zugriffslevel</returns>
        public async Task<byte> Authorize(uint key)
        {
            if (!_isConnected && !_isIndividual)
                throw new DeviceNotConnectedException();

            throw new NotImplementedException("Authorize is not implemented");

            //MsgAuthorizeReq message = new MsgAuthorizeReq(key, _address);
            //message.SequenceNumber = _currentSeqNum;
            //// TODO implement Authorize Message
            //MsgAuthorizeRes resp = new MsgAuthorizeRes(); // = (MsgAuthorizeRes)await WaitForData(message);
            return 0;
        }

        /// <summary>
        /// Liest die Maskenversion des Gerätes aus
        /// </summary>
        /// <returns>Maskenversion als HexString</returns>
        /// <exception cref="System.TimeoutException" />
        public async Task<string> DeviceDescriptorRead()
        {
            if (!_isConnected && !_isIndividual)
                throw new DeviceNotConnectedException();

            DeviceDescriptorResponse response = await WaitForData<DeviceDescriptorResponse>(new DeviceDescriptorRead(), _currentSeqNum);
            if (response.DescriptorData == null || response.DescriptorData.Length < 2)
                throw new Exceptions.NotSupportedException("Gerät antwortet ohne gültigen Gerätedeskriptor");
            MaskVersion = (ushort)(response.DescriptorData[0] << 8 | response.DescriptorData[1]);
            _mask = "MV-" + BitConverter.ToString(response.DescriptorData).Replace("-", "");

            // MV-FFFF ist keine echte Maske, sondern die Antwort eines Geräts, das seinen
            // Descriptor nicht preisgibt. Dann gilt die Maske aus der knxproj.
            if (IsUnknownDescriptor(MaskVersion.Value))
            {
                if (!string.IsNullOrEmpty(ProjectMaskVersion) && TryParseMask(ProjectMaskVersion!, out ushort projectMask))
                {
                    MaskVersion = projectMask;
                    _mask = ProjectMaskVersion!;
                }
                else
                {
                    // Ohne Projektangabe bleibt die Maske unbekannt; sie darf nicht in die
                    // Ressourcenauflösung gelangen (dort würde 0x0FFF falsche Felder liefern).
                    MaskVersion = null;
                    _mask = "";
                }
            }

            return _mask;
        }

        private static bool IsUnknownDescriptor(ushort descriptor)
            => (descriptor & 0x0FFF) == 0x0FFF;

        /// <summary>
        /// Prüft, ob ein Speicherbereich unprogrammiert ist (nur <c>FF</c>-Bytes). Solche Werte
        /// sind kein Geräteinhalt und dürfen nicht in der Anzeige landen.
        /// </summary>
        private static bool IsErasedWord(byte[] raw)
        {
            if (raw.Length == 0) return false;

            foreach (byte b in raw)
                if (b != 0xFF) return false;

            return true;
        }

        /// <summary>
        /// Hersteller- und Applikationskennungen gelten als nicht belegt, wenn sie
        /// gelöscht (FF FF) oder auf Null gesetzt (00 00) sind.
        /// </summary>
        private static bool IsUnsetId(byte[] raw)
        {
            if (raw.Length == 0) return true;

            bool allZero = true;
            bool allOnes = true;
            foreach (byte b in raw)
            {
                if (b != 0x00) allZero = false;
                if (b != 0xFF) allOnes = false;
            }

            return allZero || allOnes;
        }

        private static bool TryParseMask(string maskId, out ushort mask)
        {
            mask = 0;

            // "MV-07B0" → 0x07B0; "MV-07B0-…" (Gerätevarianten) wird am ersten Bindestrich gekappt.
            var id = maskId.StartsWith("MV-", StringComparison.OrdinalIgnoreCase) ? maskId[3..] : maskId;
            var separator = id.IndexOf('-');
            if (separator >= 0) id = id[..separator];

            return id.Length == 4 &&
                   ushort.TryParse(id, System.Globalization.NumberStyles.HexNumber, null, out mask);
        }

        /// <summary>
        /// Ermittelt die maximal nutzbare APDU-Länge des Gerätes.
        /// </summary>
        /// <remarks>
        /// Die Property <c>MaxApduLength</c> (PID 56) wird nur abgefragt, wenn die Maske sie laut
        /// <c>knx_master.xml</c> überhaupt definiert. Ein ungefilterter Leseversuch auf Masken ohne
        /// diese Ressource erzeugt ein Telegramm, auf das viele Geräte (z. B. Gira mit
        /// <c>MV-FFFF</c>-Deskriptor) gar nicht mehr antworten – die Verbindung bleibt danach stumm.
        /// </remarks>
        public async Task<int> ReadMaxAPDULength()
        {
            MaxFrameLength = 15;

            string maskId;
            try
            {
                maskId = await GetMaskVersion();
            }
            catch
            {
                return MaxFrameLength;
            }

            if (!MaskDefinesResource(maskId, "MaxApduLength"))
                return MaxFrameLength;

            try
            {
                byte[] raw = await PropertyReadSafeAsync(0, 56, 2);
                if (raw.Length >= 2)
                {
                    int apdu = (raw[0] << 8) | raw[1];
                    // Kleinere Werte als der TP1-Standardrahmen sind keine gültige APDU-Länge.
                    if (apdu >= 15) MaxFrameLength = apdu;
                }
            }
            catch { }

            return MaxFrameLength;
        }

        /// <summary>Prüft, ob eine Maske die angegebene Ressource in <c>knx_master.xml</c> definiert.</summary>
        private static bool MaskDefinesResource(string maskId, string resourceId)
        {
            try
            {
                return ResourcenHelper.GetDeviceResource(resourceId, maskId).AddressSpace != AddressSpace.None;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Liest die Geräteinformationen in der Reihenfolge und mit den Bezeichnungen der ETS6 aus.
        /// Welche Felder ein Gerät überhaupt hat, steht in <c>knx_master.xml</c> pro Maske
        /// (<c>HawkConfigurationData/Resource</c>); die Aufbereitung übernimmt
        /// <see cref="DeviceInfoFormatter"/>.
        /// </summary>
        /// <remarks>
        /// Die Methode wirft bewusst keine Exception: Geräte beantworten je nach Maskenprofil,
        /// Programmierzustand und Buslast unterschiedliche Teilmengen. Nicht lesbare Werte bleiben
        /// leer, die Anzeige blendet sie dann aus – so wie ETS6 Felder ohne Wert weglässt.
        /// </remarks>
        public async Task<KnxDeviceInfo> ReadDeviceInfo()
        {
            KnxDeviceInfo info = new KnxDeviceInfo { IndividualAddress = _address };

            string? maskId;
            try
            {
                maskId = await DeviceDescriptorRead();
            }
            catch
            {
                // Antwortet das Gerät nicht auf den Deskriptor-Aufruf (typisch für Gira mit
                // MV-FFFF, das gar nicht antwortet), gilt die Maske aus der knxproj.
                if (!string.IsNullOrEmpty(ProjectMaskVersion) && TryParseMask(ProjectMaskVersion!, out ushort projectMask))
                {
                    MaskVersion = projectMask;
                    maskId = ProjectMaskVersion!;
                }
                else
                {
                    return info;
                }
            }

            info.MaskVersion = MaskVersion ?? 0;
            info.Descriptor = MaskVersion.HasValue
                ? new byte[] { (byte)(info.MaskVersion >> 8), (byte)(info.MaskVersion & 0xFF) }
                : Array.Empty<byte>();

            // Ohne Maske kennt das Gerät keine Ressourcen; dann sind weitere Leseversuche sinnlos
            // und würden nur die Verbindung belasten.
            if (!MaskVersion.HasValue || maskId is "MV-FFFF" or "MV-0000")
                return info;

            MaskResources resources = new MaskResources(maskId);
            info.MediumType = resources.MediumTypeId;

            await ReadGeneralAsync(info, resources);
            await ReadApplicationProgramsAsync(info, resources);
            await ReadGroupCommunicationAsync(info, resources);
            await ReadSecurityAsync(info);
            await ReadRfAsync(info, resources);
            await ReadIpAsync(info);

            return info;
        }

        #region Geräteinfo: Allgemein
        private async Task ReadGeneralAsync(KnxDeviceInfo info, MaskResources resources)
        {
            // Physikalische Adresse: ETS zeigt die Adresse, unter der das Gerät angesprochen wird.
            // Manche Geräte (BCU1) liefern im Speicher FF, deshalb gilt die abgefragte Adresse.
            info.IndividualAddress = _address;
            try
            {
                byte[] raw = await resources.ReadAsync(this, "IndividualAddress");
                if (raw.Length == 1) info.IndividualAddress = new UnicastAddress(0, 0, raw[0]);
            }
            catch { }

            // Hersteller
            ushort manufacturerId = 0;
            try
            {
                byte[] raw = await resources.ReadAsync(this, "DeviceManufacturerId");
                if (raw.Length > 0 && !IsUnsetId(raw))
                {
                    if (raw.Length >= 2)
                    {
                        info.ManufacturerId = raw;
                        manufacturerId = DeviceInfoFormatter.ExtractWordBigEndian(raw, 0);
                    }
                    else
                    {
                        info.ManufacturerId = raw;
                        manufacturerId = raw[0];
                    }

                    if (manufacturerId != 0)
                        info.ManufacturerName = ResourcenHelper.GetManufacturerName(manufacturerId, ProjectMaster);
                }
            }
            catch { }

            // Bestellnummer – ETS wertet das Herstellerskript aus knx_master.xml aus
            try
            {
                byte[] raw = await resources.ReadAsync(this, "DeviceOrderId");
                if (raw.Length > 0 && !IsErasedWord(raw))
                {
                    // Die knxproj führt bereits die fertige Bestellnummer (MDT z. B.
                    // "BE-02230.02 - R5.3"). Ohne Projekt gilt das Herstellerskript; fehlt es
                    // zusätzlich (MDT im eingebetteten Master), bleibt die Rohdarstellung.
                    if (!string.IsNullOrWhiteSpace(ProjectOrderNumber))
                    {
                        info.OrderNumber = ProjectOrderNumber;
                    }
                    else
                    {
                        string? script = manufacturerId != 0
                            ? ResourcenHelper.GetOrderNumberScript(manufacturerId, ProjectMaster)
                            : null;
                        info.OrderNumber = DeviceInfoFormatter.StripOrderNumberRaw(
                            DeviceInfoFormatter.FormatOrderNumber(raw, script));
                    }
                }
            }
            catch { }

            // Seriennummer
            try
            {
                byte[] raw = await resources.ReadAsync(this, "DeviceSerialNumber");
                if (raw.Length > 0 && !IsErasedWord(raw))
                {
                    info.SerialNumber = raw;
                    info.SerialNumberText = DeviceInfoFormatter.FormatSerialNumber(raw);
                    if (raw.Length == 6) info.SerialNumberDisplay = DeviceInfoFormatter.ExtractWordBigEndian(raw, 0);
                }
            }
            catch { }

            // Domänenadresse (nur RF)
            try
            {
                byte[] raw = await resources.ReadAsync(this, "DomainAddress");
                if (raw.Length > 0)
                {
                    info.DomainAddress = raw;
                    info.DomainAddressText = DeviceInfoFormatter.FormatSerialNumber(raw);
                }
            }
            catch { }

            // Hardware-Typ
            try
            {
                // HardwareConfig1 ist ein anderes Feld (1 Byte) und darf nicht als HardwareType dienen.
                byte[] raw = await resources.ReadAsync(this, "HardwareType");
                if (raw.Length > 0 && !IsErasedWord(raw))
                {
                    info.HardwareType = DeviceInfoFormatter.FormatRawData(raw);
                    info.HardwareTypeText = info.HardwareType;
                }
            }
            catch { }

            // Firmware-Version
            try
            {
                byte[] raw = await resources.ReadAsync(this, "FirmwareVersion");
                if (raw.Length >= 2 && !IsErasedWord(raw))
                {
                    info.FirmwareVersionRaw = DeviceInfoFormatter.ExtractWordBigEndian(raw, 0);
                    info.FirmwareVersion = DeviceInfoFormatter.FormatFirmwareVersion(info.FirmwareVersionRaw);
                }
            }
            catch { }

            // Herstellerdaten
            try
            {
                byte[] raw = await resources.ReadAsync(this, "ManufacturerData");
                if (raw.Length > 0 && !IsErasedWord(raw))
                {
                    info.ManufacturerData = raw;
                    info.ManufacturerDataText = DeviceInfoFormatter.FormatRawData(raw);
                }
            }
            catch { }

            // Busspannung
            try
            {
                DeviceResource resource = resources.Get("DeviceBusVoltage");
                byte[] raw = Array.Empty<byte>();
                if (resource.AddressSpace == AddressSpace.Adc)
                    raw = await AdcRead(resource.AdcChannel, AdcSampleCount);
                else if (resource.AddressSpace != AddressSpace.None)
                    raw = await ResourceRead("DeviceBusVoltage");

                string? voltage = DeviceInfoFormatter.FormatBusVoltage(raw, resource.Flavour, resource.Length);
                if (!string.IsNullOrEmpty(voltage)) info.BusVoltage = voltage;
            }
            catch { }

            // Programmiermodus
            try
            {
                byte[] raw = await resources.ReadAsync(this, "ProgrammingMode");
                if (raw.Length > 0)
                {
                    info.ProgrammingMode = (raw[0] & 0x01) != 0;
                    info.ProgrammingModeText = DeviceInfoFormatter.FormatProgrammingMode(info.ProgrammingMode);
                }
            }
            catch { }

            // Ausführungsfehler
            try
            {
                byte[] raw = await resources.ReadAsync(this, "RunError");
                if (raw.Length > 0)
                {
                    info.RunError = raw[0];
                    info.RunErrorText = DeviceInfoFormatter.FormatRunError(raw[0]);
                }
            }
            catch { }

            // Hardware-PEI-Typ
            try
            {
                DeviceResource resource = resources.Get("DevicePeiType");
                byte[] raw = Array.Empty<byte>();
                if (resource.AddressSpace == AddressSpace.Adc)
                    raw = await AdcRead(resource.AdcChannel, AdcSampleCount);
                else if (resource.AddressSpace != AddressSpace.None)
                    raw = await ResourceRead("DevicePeiType");

                byte? peiType = DeviceInfoFormatter.FormatPeiTypeRaw(raw, resource.Flavour, resource.Length);
                if (peiType.HasValue)
                {
                    info.PeiType = peiType.Value;
                    info.PeiTypeLabel = DeviceInfoFormatter.FormatPeiType(peiType.Value);
                }
            }
            catch { }

            // RF-Gerätemodus
            try
            {
                byte[] raw = await resources.ReadAsync(this, "RfDeviceMode");
                if (raw.Length > 0)
                {
                    info.RfDeviceModeRaw = raw[0];
                    info.RfDeviceMode = DeviceInfoFormatter.FormatRfDeviceMode(raw[0]);
                }
            }
            catch { }

            // Re-Konfiguration (bei RF identisch mit der Retransmitter-Eigenschaft)
            try
            {
                DeviceResource resource = resources.Get("ReConfig");
                if (resource.AddressSpace != AddressSpace.None)
                {
                    byte[] raw = await ResourceRead("ReConfig");
                    if (raw.Length > 0)
                    {
                        info.ReConfig = DeviceInfoFormatter.FormatReConfig(raw[0], resource.Flavour);
                        if (resources.MediumTypeId == "MT-2")
                        {
                            info.RfRetransmitterRaw = raw[0];
                            info.RfRetransmitter = DeviceInfoFormatter.FormatRfRetransmitter(raw[0]);
                        }
                    }
                }
            }
            catch { }

            // Maximale APDU-Länge – in den ETS6-Referenzberichten nicht enthalten
            try
            {
                byte[] raw = await resources.ReadAsync(this, "MaxApduLength");
                if (raw.Length >= 2) info.MaxApduLength = DeviceInfoFormatter.ExtractWordBigEndian(raw, 0);
            }
            catch { }
        }
        #endregion

        #region Geräteinfo: Applikationsprogramme
        /// <summary>
        /// Liest einen Lade-/Ausführungszustand. Masken, die den Wert nur im Speicher ablegen
        /// (MV-0700/0701/0705/5705), liefern ihn nicht immer: Geräte ohne Speicherzugriff
        /// antworten auf <c>A_MemoryRead</c> mit Anzahl 0. Für diese Fälle wird die Property
        /// <c>PID_LOAD_STATE_CONTROL</c> der zugehörigen Interface-Objekte befragt, die den
        /// gleichen Zustand führt (bei 1.1.3 nachweislich <c>3/5</c> = <c>01</c>).
        /// </summary>
        private async Task<byte[]> ReadStatusWithFallback(MaskResources resources, string resourceId,
                                                          params (uint ObjectIndex, uint PropertyId)[] fallbacks)
        {
            DeviceResource resource = resources.Get(resourceId);
            if (resource.AddressSpace == AddressSpace.None) return Array.Empty<byte>();

            byte[] raw;
            try
            {
                raw = await resources.ReadAsync(this, resourceId);
            }
            catch
            {
                raw = Array.Empty<byte>();
            }

            if (raw.Length > 0) return raw;

            // Die Maske selbst nennt Objekt/Property – dieser Weg hat Vorrang.
            if (resource.AddressSpace is AddressSpace.SystemProperty or AddressSpace.Property)
                return raw;

            foreach ((uint objectIndex, uint propertyId) in fallbacks)
            {
                try
                {
                    byte[] probe = await PropertyReadSafeAsync(objectIndex, propertyId, 1);
                    if (probe.Length > 0 && !IsErasedWord(probe)) return probe;
                }
                catch { }
            }

            return Array.Empty<byte>();
        }

        private async Task ReadApplicationProgramsAsync(KnxDeviceInfo info, MaskResources resources)
        {
            try
            {
                byte[] raw = await resources.ReadAsync(this, "ApplicationId");
                if (raw.Length > 0 && !IsUnsetId(raw))
                {
                    info.AppProgramName = FormatApplicationId(raw, info.ManufacturerName,
                        out ushort manuId, out ushort appNo, out byte appVersion);
                    info.ApplicationManufacturerId = manuId;
                    info.ApplicationNumber = appNo;
                    info.AppVersion = appVersion;
                    info.DeviceType = appNo;
                    info.ApplicationIdText = BitConverter.ToString(raw).Replace("-", "");
                }
            }
            catch { }

            try
            {
                byte[] raw = await ReadStatusWithFallback(resources, "ApplicationLoadStatus", (3, 5), (4, 5), (7, 5));
                if (raw.Length > 0)
                {
                    info.LoadState = raw[0];
                    info.AppProgramLoadState = DeviceInfoFormatter.FormatLoadState(raw[0]);
                }
            }
            catch { }

            try
            {
                byte[] raw = await ReadStatusWithFallback(resources, "ApplicationRunStatus", (3, 6), (4, 6), (7, 6));
                if (raw.Length > 0)
                {
                    info.RunState = raw[0];
                    info.AppProgramRunState = DeviceInfoFormatter.FormatRunState(raw[0]);
                }
            }
            catch { }

            try
            {
                byte[] raw = await resources.ReadAsync(this, "ApplicationPeiType");
                if (raw.Length > 0)
                {
                    info.ApplicationPeiType = raw[0];
                    info.ApplicationPeiTypeLabel = DeviceInfoFormatter.FormatPeiType(raw[0]);
                }
            }
            catch { }

            // Applikationsprogramm 2 (Schnittstellenprogramm)
            try
            {
                byte[] raw = await resources.ReadAsync(this, "PeiprogId");
                if (raw.Length > 0 && !IsUnsetId(raw))
                {
                    info.App2Name = FormatApplicationId(raw, null, out _, out _, out _);
                    info.PeiprogIdText = BitConverter.ToString(raw).Replace("-", "");
                }
            }
            catch { }

            try
            {
                byte[] raw = await resources.ReadAsync(this, "PeiprogLoadStatus");
                if (raw.Length > 0)
                {
                    info.App2LoadStateRaw = raw[0];
                    info.App2LoadState = DeviceInfoFormatter.FormatLoadState(raw[0]);
                }
            }
            catch { }

            try
            {
                byte[] raw = await resources.ReadAsync(this, "PeiprogRunStatus");
                if (raw.Length > 0)
                {
                    info.App2RunStateRaw = raw[0];
                    info.App2State = DeviceInfoFormatter.FormatRunState(raw[0]);
                }
            }
            catch { }
        }

        private string? FormatApplicationId(byte[] raw, string? manufacturerName,
                                            out ushort manufacturerId, out ushort applicationNumber, out byte applicationVersion)
        {
            if (!DeviceInfoFormatter.ParseApplicationId(raw, out manufacturerId, out applicationNumber, out applicationVersion))
                return DeviceInfoFormatter.FormatRawData(raw);

            if (string.IsNullOrEmpty(manufacturerName))
                manufacturerName = ResourcenHelper.GetManufacturerName(manufacturerId);

            string? programName = null;
            Func<ushort, ushort, byte, string?>? lookup = ProjectLookup;
            if (lookup != null)
            {
                try { programName = lookup(manufacturerId, applicationNumber, applicationVersion); }
                catch { }
            }

            return DeviceInfoFormatter.FormatApplicationId(raw, manufacturerName, programName);
        }
        #endregion

        #region Geräteinfo: Gruppenkommunikation
        private async Task ReadGroupCommunicationAsync(KnxDeviceInfo info, MaskResources resources)
        {
            try
            {
                byte[] raw = await ReadStatusWithFallback(resources, "GroupAddressTableLoadStatus", (1, 5));
                if (raw.Length > 0) info.AddressTableLoadState = DeviceInfoFormatter.FormatLoadState(raw[0]);
            }
            catch { }

            try
            {
                byte[] raw = await ReadStatusWithFallback(resources, "GroupAssociationTableLoadStatus", (2, 5));
                if (raw.Length > 0) info.AssociationTableLoadState = DeviceInfoFormatter.FormatLoadState(raw[0]);
            }
            catch { }

            // Die Objekttabelle gibt es nicht in jeder Maske (z.B. BIM M112) – dann bleibt die Zeile leer.
            try
            {
                byte[] raw = await ReadStatusWithFallback(resources, "GroupObjectTableLoadStatus", (0, 5));
                if (raw.Length > 0) info.ObjectTableLoadState = DeviceInfoFormatter.FormatLoadState(raw[0]);
            }
            catch { }
        }
        #endregion

        #region Geräteinfo: Sicherheit
        private async Task ReadSecurityAsync(KnxDeviceInfo info)
        {
            int? securityObject = await FindObjectIndexAsync(ObjType.Security);
            if (securityObject == null) return;
            uint objIdx = (uint)securityObject.Value;

            try
            {
                FunctionPropertyStateResponse response = await InvokeFunctionProperty(objIdx, PropId.SecurityMode, new byte[2]);
                if (response.Data != null && response.Data.Length >= 2)
                    info.SecurityMode = DeviceInfoFormatter.FormatSecurityMode(response.Data[1]);
            }
            catch { }

            try
            {
                FunctionPropertyStateResponse response = await InvokeFunctionProperty(objIdx, PropId.SecurityFailureCounters, new byte[3]);
                if (response.Data != null)
                    info.SecurityFailureCounters = DeviceInfoFormatter.FormatSecurityCounters(response.Data);
            }
            catch { }

            try
            {
                FunctionPropertyStateResponse response = await InvokeFunctionProperty(objIdx, PropId.SecurityFailureCounters, new byte[] { 0, 1, 0 });
                if (response.Data != null)
                    info.SecurityLastFailure = DeviceInfoFormatter.FormatLastSecurityFailure(response.Data);
            }
            catch { }
        }
        #endregion

        #region Geräteinfo: RF
        private async Task ReadRfAsync(KnxDeviceInfo info, MaskResources resources)
        {
            if (resources.MediumTypeId != "MT-2") return;

            // RfDeviceMode am RF-Medienobjekt, falls die Maske es nicht über ReConfig abdeckt
            if (string.IsNullOrEmpty(info.RfDeviceMode))
            {
                try
                {
                    byte[] raw = await resources.ReadAsync(this, "RfDeviceMode");
                    if (raw.Length > 0)
                    {
                        info.RfDeviceModeRaw = raw[0];
                        info.RfDeviceMode = DeviceInfoFormatter.FormatRfDeviceMode(raw[0]);
                    }
                }
                catch { }
            }
        }
        #endregion

        #region Geräteinfo: IP
        private async Task ReadIpAsync(KnxDeviceInfo info)
        {
            int? ipObject = await FindObjectIndexAsync(ObjType.KnxnetIpParameter);
            if (ipObject == null) return;
            uint objIdx = (uint)ipObject.Value;

            try
            {
                byte[] raw = await PropertyReadSafeAsync(objIdx, PropId.FriendlyName, 30);
                if (raw.Length > 0) info.IpName = DeviceInfoFormatter.FormatFriendlyName(raw);
            }
            catch { }

            try
            {
                byte[] raw = await PropertyReadSafeAsync(objIdx, PropId.MacAddress, 6);
                if (raw.Length > 0) info.MacAddress = DeviceInfoFormatter.FormatMacAddress(raw);
            }
            catch { }

            try
            {
                byte[] raw = await PropertyReadSafeAsync(objIdx, PropId.CurrentIpAddress, 4);
                if (raw.Length > 0) info.IpAddress = DeviceInfoFormatter.FormatIpAddress(raw);
            }
            catch { }

            try
            {
                byte[] raw = await PropertyReadSafeAsync(objIdx, PropId.CurrentSubnetMask, 4);
                if (raw.Length > 0) info.SubnetMask = DeviceInfoFormatter.FormatIpAddress(raw);
            }
            catch { }

            try
            {
                byte[] raw = await PropertyReadSafeAsync(objIdx, PropId.CurrentDefaultGateway, 4);
                if (raw.Length > 0) info.DefaultGateway = DeviceInfoFormatter.FormatIpAddress(raw);
            }
            catch { }

            try
            {
                byte[] raw = await PropertyReadSafeAsync(objIdx, PropId.RoutingMulticastAddress, 4);
                if (raw.Length > 0) info.RoutingMulticastAddress = DeviceInfoFormatter.FormatIpAddress(raw);
            }
            catch { }

            // Zusätzliche Adressen: Eigenschaft 53 ist ein Array; ein Telegramm fasst maximal
            // (APDU - 4) Elemente, daher wird blockweise gelesen.
            try
            {
                int count = await ReadElementCountAsync(objIdx, PropId.AdditionalIndividualAddresses, 0);
                int perRequest = MaxFrameLength - 4;
                if (perRequest < 1) perRequest = 1;
                if (perRequest > 6) perRequest = 6;

                List<ushort> addresses = new List<ushort>();
                for (int start = 1; start <= count; start += perRequest)
                {
                    uint readCount = (uint)Math.Min(perRequest, count - start + 1);
                    byte[] raw = await PropertyRead(objIdx, PropId.AdditionalIndividualAddresses, (uint)start, readCount);
                    for (int i = 0; i + 1 < raw.Length; i += 2)
                        addresses.Add(DeviceInfoFormatter.ExtractWordBigEndian(raw, i));
                }
                if (addresses.Count > 0) info.AdditionalAddresses = DeviceInfoFormatter.FormatAdditionalAddresses(addresses);
            }
            catch { }
        }

        private async Task<int> ReadElementCountAsync(uint objIdx, uint propId, int fallback)
        {
            string key = objIdx + ":" + propId;
            if (_elementCounts.TryGetValue(key, out int known)) return known;

            int result = fallback;
            try
            {
                PropertyDescriptionResponse description = await PropertyDescriptionRead(objIdx, propId);
                if (description.MaxNumberOfElements > 0) result = (int)description.MaxNumberOfElements;
                else if (description.DataType == PropertyDataTypes.Control) result = 1;
            }
            catch { }

            _elementCounts[key] = result;
            return result;
        }
        #endregion

        #region Geräteinfo: Hilfen

        /// <summary>
        /// Zuordnung von Applikationsprogrammen (Hersteller, Applikationsnummer, Version) auf den
        /// Anzeigenamen. Die Programmdaten liegen nicht im Gerät, sondern in der KNX-Projektdatei;
        /// deshalb setzt die Anwendung diese Funktion, sobald ein Projekt geladen ist.
        /// </summary>
        public Func<ushort, ushort, byte, string?>? ProjectLookup { get; set; }

        /// <summary>
        /// Das <c>knx_master.xml</c> aus der geladenen knxproj. Es enthält die aktuellen
        /// Herstellernamen und Bestellnummernskripte; ohne Projekt wird das eingebettete
        /// Asset verwendet.
        /// </summary>
        public System.Xml.Linq.XDocument? ProjectMaster { get; set; }

        /// <summary>
        /// Maskenversion aus der knxproj (z. B. <c>MV-0011</c>), ermittelt über das Produkt des
        /// Geräts. Geräte ohne eigene Maskenabfrage antworten auf <c>DeviceDescriptorRead</c> mit
        /// <c>MV-FFFF</c>; in diesem Fall übernimmt die Projektangabe, die ETS ebenfalls verwendet.
        /// </summary>
        public string? ProjectMaskVersion { get; set; }

        /// <summary>
        /// Bestellnummer aus der knxproj (<c>Hardware.xml</c>/<c>Product/@OrderNumber</c>). Sie ist
        /// dort bereits in der ETS-Schreibweise hinterlegt und ersetzt die Auswertung des
        /// Herstellerskripts, wenn dessen Ergebnis unvollständig ist.
        /// </summary>
        public string? ProjectOrderNumber { get; set; }

        /// <summary>Zugriff auf die Ressourcen einer Maske ohne wiederholtes Parsen des KNX-Masters.</summary>
        private sealed class MaskResources
        {
            private readonly string _maskId;
            private readonly Dictionary<string, DeviceResource> _cache = new Dictionary<string, DeviceResource>();

            public MaskResources(string maskId)
            {
                _maskId = maskId;
                MediumTypeId = ResourcenHelper.GetMediumTypeRefId(maskId);
            }

            public string? MediumTypeId { get; }

            public DeviceResource Get(string resourceId)
            {
                if (_cache.TryGetValue(resourceId, out DeviceResource? known)) return known;

                DeviceResource resource;
                try
                {
                    resource = ResourcenHelper.GetDeviceResource(resourceId, _maskId);
                }
                catch
                {
                    resource = new DeviceResource { Name = resourceId, AddressSpace = AddressSpace.None };
                }

                _cache[resourceId] = resource;
                return resource;
            }

            /// <summary>Liest eine Ressource; liefert ein leeres Array, wenn die Maske sie nicht kennt.</summary>
            public async Task<byte[]> ReadAsync(BusDevice device, string resourceId)
            {
                if (Get(resourceId).AddressSpace == AddressSpace.None) return Array.Empty<byte>();
                byte[]? data = await device.ResourceReadBytes(resourceId);
                return data ?? Array.Empty<byte>();
            }
        }

        /// <summary>Standard-Property-IDs der KNX-Objekte (knx_master.xml, InterfaceObjectProperties).</summary>
        private static class PropId
        {
            public const uint ObjectType = 1;
            public const uint SecurityMode = 51;
            public const uint AdditionalIndividualAddresses = 53;
            public const uint SecurityFailureCounters = 55;
            public const uint CurrentIpAddress = 57;
            public const uint CurrentSubnetMask = 58;
            public const uint CurrentDefaultGateway = 59;
            public const uint MacAddress = 64;
            public const uint RoutingMulticastAddress = 66;
            public const uint IoList = 71;
            public const uint FriendlyName = 76;
        }

        /// <summary>Interface-Object-Typen (knx_master.xml, InterfaceObjectTypes).</summary>
        private static class ObjType
        {
            public const byte KnxnetIpParameter = 11;
            public const byte Security = 17;
            public const byte RfMedium = 19;
        }

        /// <summary>
        /// Ermittelt den Objekt-Index eines Interface Objects. Bevorzugt die IO-Liste (ein Request für
        /// alle Typen) und fällt nur bei Lücken auf einen kurzen Scan über PID_OBJECT_TYPE zurück.
        /// </summary>
        private async Task<int?> FindObjectIndexAsync(byte objectType)
        {
            try
            {
                byte[] raw = await PropertyRead(0, PropId.IoList, start: 1, count: 12);
                for (int i = 0; i + 1 < raw.Length; i += 2)
                {
                    if ((byte)((raw[i] << 8) | raw[i + 1]) == objectType)
                        return i / 2;
                }
            }
            catch { }

            int originalTimeout = timeoutForData;
            SetTimeout(500);
            try
            {
                for (int idx = 0; idx < 12; idx++)
                {
                    try
                    {
                        byte type = await PropertyRead<byte>((uint)idx, PropId.ObjectType);
                        if (type == objectType) return idx;
                    }
                    catch { }
                }
            }
            finally
            {
                SetTimeout(originalTimeout);
            }
            return null;
        }
        #endregion

        public T ConvertRawData<T>(byte[] data)
        {
            if (data == null || data.Length == 0)
                throw new ArgumentException($"Leere Daten können nicht nach {typeof(T).Name} konvertiert werden");

            switch (Type.GetTypeCode(typeof(T)))
            {
                case TypeCode.String:
                    string datas = BitConverter.ToString(data.ToArray()).Replace("-", "");
                    return (T)Convert.ChangeType(datas, typeof(T));

                case TypeCode.Byte:
                    return (T)Convert.ChangeType(data[0], typeof(T));

                case TypeCode.Int16:
                    if (data.Length < 2) throw new ArgumentException("Zu wenig Daten für Int16 (mind. 2 Byte erwartet)");
                    {
                        byte[] datai = data.Reverse().ToArray();
                        byte[] xint = new byte[2];
                        for (int i = 0; i < datai.Length && i < 2; i++) xint[i] = datai[i];
                        return (T)Convert.ChangeType(BitConverter.ToInt16(xint, 0), typeof(T));
                    }

                case TypeCode.UInt16:
                    if (data.Length < 2) throw new ArgumentException("Zu wenig Daten für UInt16 (mind. 2 Byte erwartet)");
                    {
                        byte[] datai = data.Reverse().ToArray();
                        byte[] xint = new byte[2];
                        for (int i = 0; i < datai.Length && i < 2; i++) xint[i] = datai[i];
                        return (T)Convert.ChangeType(BitConverter.ToUInt16(xint, 0), typeof(T));
                    }

                case TypeCode.Int32:
                    if (data.Length < 4) throw new ArgumentException("Zu wenig Daten für Int32 (mind. 4 Byte erwartet)");
                    {
                        byte[] datai = data.Reverse().ToArray();
                        byte[] xint = new byte[4];
                        for (int i = 0; i < datai.Length && i < 4; i++) xint[i] = datai[i];
                        return (T)Convert.ChangeType(BitConverter.ToInt32(xint, 0), typeof(T));
                    }

                case TypeCode.UInt32:
                    if (data.Length < 4) throw new ArgumentException("Zu wenig Daten für UInt32 (mind. 4 Byte erwartet)");
                    {
                        byte[] datai = data.Reverse().ToArray();
                        byte[] xint = new byte[4];
                        for (int i = 0; i < datai.Length && i < 4; i++) xint[i] = datai[i];
                        return (T)Convert.ChangeType(BitConverter.ToUInt32(xint, 0), typeof(T));
                    }

                default:
                    try { return (T)Convert.ChangeType(data.ToArray(), typeof(T)); }
                    catch (Exception e)
                    {
                        throw new Exception("Data kann nicht in angegebenen Type konvertiert werden. " + typeof(T).ToString(), e);
                    }
            }
        }

        public string GetFeature(string name)
        {
            if (features.Count == 0)
                LoadFeatures();

            if (features.ContainsKey(name))
                return features[name];
            return "";
        }

        private void LoadFeatures()
        {
            //Load Features
            features = new Dictionary<string, string>();

            XDocument master = ResourcenHelper.GetKnxMaster();
            if (master.Root == null)
                throw new Exception("Cant create Master");
            XNamespace ns = master.Root.Name.Namespace;
            XElement xmask = master.Root.Descendants(ns + "MaskVersion").Single(e => e.Attribute("Id")?.Value == _mask);
            foreach (XElement xfeature in xmask.Element(ns + "HawkConfigurationData")?.Descendants(ns + "Feature") ?? new List<XElement>())
            {
                string? name = xfeature.Attribute("Name")?.Value;
                string? value = xfeature.Attribute("Value")?.Value;

                if (name != null && value != null)
                    features[name] = value;
                else
                    throw new Exception("Feature has no Name or Value");
            }

            ManagmentModel = xmask.Attribute("ManagementModel")?.Value switch
            {
                "None" => ManagementModels.None,
                "SystemB" => ManagementModels.SystemB,
                "Bcu1" => ManagementModels.Bcu1,
                "Bcu2" => ManagementModels.Bcu2,
                "BimM112" => ManagementModels.BimM112,
                "PropertyBased" => ManagementModels.PropertyBased,
                _ => throw new Exception($"Unbekanntes ManagementModel: {xmask.Attribute("ManagementModel")?.Value ?? "null"}")
            };
        }


        private enum VerifyMode
        {
            Unknown, NotSupported, Disabled, Enabled
        }
    }
}
