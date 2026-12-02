using Crestron.SimplSharpPro;
using Crestron.SimplSharpPro.DM;
using Forte.SimplSharp.Library.Comm.Common;
using Forte.SimplSharp.Library.Comm.Priority;
using Independentsoft.Exchange;
using Nexus.Driver.Architecture.Abstractions;
using Nexus.Driver.Architecture.Configuration;
using Nexus.Driver.Architecture.Enumerations;
using Nexus.Driver.Architecture.Transports;
using Nexus.Lutron.GrafikEyeQs.Driver.Controls;
using Nexus.Lutron.GrafikEyeQs.Driver.Interface;
using Nexus.Lutron.GrafikEyeQs.Driver.Settings;
using Nexus.Utility.TCPIP.Driver;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Nexus.Lutron.GrafikEyeQs.Driver
{
    public class LutronGrafikEyeQsDriver : ANexusDriver, ICommUtil<String>, IIpTransport, ISerialTransport, IComm
    {
        private TCPIP_Client _ipClient;

        readonly private PriorityCommUtil<String> _commUtil;

        public string IpAddress { get; set; } = "0.0.0.0";
        public string Username { get; set; } = "";
        public string Password { get; set; } = "";
        public int Port { get; set; } = 23;

        public int BufferSize { get; set; } = 1024;
        public byte Delimiter { get; set; } = 0x0a;

        public string HeartbeatQuery { get; set; } = ":V\r";

        public bool AutoReconnect { get; set; } = true;
        public bool IsConnected { get; private set; } = false;
        public bool IsLoggedIn { get; } = false;

        private bool userRequestConnect = true;

        private String lastMessage = String.Empty;

        private string _currentlyPolling = string.Empty;

        private bool _lastReportedOnline = false;

        private int _consecutiveFailedResponses = 0;
        private int _consecutiveFailureThreshold = 2;

        public string DeviceName { get; set; }

        public ComPort DeviceComPort { get; set; }
        public ComPort.eComBaudRates BaudRate { get; set; }
        public ComPort.eComDataBits DataBits { get; set; }
        public ComPort.eComStopBits StopBits { get; set; }
        public ComPort.eComParityType ParityType { get; set; }
        public ComPort.eComHardwareHandshakeType HardwareHandshake { get; set; }
        public ComPort.eComSoftwareHandshakeType SoftwareHandshake { get; set; }

        public NexusTransportTypes CurrentTransport { get; set; } = NexusTransportTypes.ISerialTransport;

        private ConcurrentDictionary<string, Presets> _sceneControl = new ConcurrentDictionary<string, Presets>();

        public event Action<bool> OnConnectedChange;

        public event Action<bool> OnLoggedInChange;

        public event Action<string> OnResponseReceived;

        public event Action<uint, uint> OnScenePresetChanged;

        public LutronGrafikEyeQsDriver(string UniqueName) : base(UniqueName)
        {
            _commUtil = new PriorityCommUtil<string>(this);

            DeviceName = UniqueName;
        }

        public override void ConfigurationChangeStarted()
        {
            this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver: Configuration change started");

            switch (CurrentTransport)
            {
                case NexusTransportTypes.IIpTransport:
                    Disconnect();
                    break;

                case NexusTransportTypes.ISerialTransport:
                    UnRegisterSerialPort();
                    break;
            }
        }

        public override void ConfigurationChangeFinished()
        {
            this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver: Configuration change finished");

            switch (CurrentTransport)
            {
                case NexusTransportTypes.IIpTransport:
                    Connect();
                    break;

                case NexusTransportTypes.ISerialTransport:
                    SetComSpec();
                    break;
            }
        }

        public override void ClearAllNexusSettings()
        {
            this.nexusSettings.Clear();
        }

        public override Dictionary<string, INexusSettings> GetAllNexusSettings()
        {
            return this.nexusSettings;
        }

        public void Initialize()
        {
            try
            {
                if (this._ipClient == null)
                {
                    this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver: Instantiate TCPIP client");

                    this._ipClient = new TCPIP_Client();

                    this._ipClient.NetclientInitialize(IpAddress, Port, BufferSize, Delimiter);

                    this._ipClient.ErrorMessageStringRecieved += _ipClient_ErrorMessageStringRecieved;

                    this._ipClient.NetclientByteDataReceived += _ipClient_NetclientByteDataReceived;

                    this._ipClient.NetclientConnectStatus += _ipClient_NetclientConnectStatus;
                }
                else
                {
                    this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} Driver: Instantiate ip client failed, client is null");
                }
            }
            catch (Exception err)
            {
                this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} Driver: Exception in: {nameof(Initialize)}: {err.Message}\n");

                this.LoggingService.Log(this, LoggingLevels.Exceptions, $"{DeviceName} Driver: Exception in: {nameof(Initialize)}: {err.Message}\n");
            }
        }



        public void Initialize(string ipAddress, uint port, string username, string password)
        {
            try
            {
                if (this._ipClient == null)
                {
                    this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} CommUtil: Initialize ip params, ip:{IpAddress}, port:P{Port}, username:{Username}, password:{Password}");

                    IpAddress = ipAddress;

                    Port = (int)port;

                    Username = username;

                    Password = password;
                }
                else
                {
                    this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} CommUtil: Initialize ip params failed, client not null:");
                }
            }
            catch (Exception err)
            {
                this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} Driver: Exception in: {nameof(Initialize)}: {err.Message}\n");

                this.LoggingService.Log(this, LoggingLevels.Exceptions, $"{DeviceName} Driver: Exception in: {nameof(Initialize)}: {err.Message}\n");
            }
        }

        public void Connect()
        {
            try
            {
                if (this.Communicating == false)
                {
                    this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} CommUtil: IP client connecting:");

                    userRequestConnect = true;

                    Initialize();
                    
                    this._commUtil.StartReconnectionTimer();
                }
                else
                {
                    this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} CommUtil: IP client connect failed, client already connected:");
                }
            }
            catch (Exception err)
            {
                this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} Driver: Exception in: {nameof(Initialize)}: {err.Message}\n");

                this.LoggingService.Log(this, LoggingLevels.Exceptions, $"{DeviceName} Driver: Exception in: {nameof(Initialize)}: {err.Message}\n");
            }
        }

        public void Disconnect()
        {
            try
            {
                if (this._ipClient != null)
                {
                    this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} CommUtil: Disconnecting _ipClient:");

                    this._commUtil.StopReconnectionTimer();

                    this._commUtil.Stop();

                    this._ipClient.NetClientDisconnect();

                    this._ipClient.ErrorMessageStringRecieved -= _ipClient_ErrorMessageStringRecieved;
                        
                    this._ipClient.NetclientByteDataReceived -= _ipClient_NetclientByteDataReceived;

                    this._ipClient.NetclientConnectStatus -= _ipClient_NetclientConnectStatus;

                    this._ipClient = null;

                    userRequestConnect = false;
                }
                else
                {
                    this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} CommUtil: Disconnect error, ip client already disconnected:");
                }
            }
            catch (Exception err)
            {
                this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} Driver: Exception in: {nameof(Disconnect)}: {err.Message}\n");

                this.LoggingService.Log(this, LoggingLevels.Exceptions, $"{DeviceName} Driver: Exception in: {nameof(Disconnect)}: {err.Message}");
            }
        }

        public void SetComSpec()
        {
            try
            {
                var regsuccess = this.DeviceComPort.Register();

                this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver: ComPort Registration: {regsuccess}");

                if (this.DeviceComPort.Registered)
                {
                    this.DeviceComPort.SetComPortSpec(this.BaudRate, this.DataBits, this.ParityType, this.StopBits, ComPort.eComProtocolType.ComspecProtocolRS232, this.HardwareHandshake, this.SoftwareHandshake, false);

                    this.DeviceComPort.SerialDataReceived += DeviceComPort_SerialDataReceived;

                    this.Communicating = false;
                    this.IsConnected = false;

                    this._commUtil.Start();

                    this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver: Serial port registered, waiting for device response before reporting online.");
                }
                else
                {
                    this.Communicating = false;
                    this.IsConnected = false;

                    this._commUtil.Stop();

                    OnConnectedChange?.Invoke(false);
                }

                this._commUtil.StopReconnectionTimer();
            }
            catch (Exception err)
            {
                this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} Driver: Exception in: {nameof(SetComSpec)}: {err.Message}\n");

                this.LoggingService.Log(this, LoggingLevels.Exceptions, $"{DeviceName} Driver: Exception in: {nameof(SetComSpec)}: {err.Message}\n");
            }
        }

        public void SetComSpec(ComPort.eComBaudRates baudrate, ComPort.eComDataBits databits, ComPort.eComStopBits stopbits, ComPort.eComParityType parity,
            ComPort.eComHardwareHandshakeType hardwareHandshake, ComPort.eComSoftwareHandshakeType softwareHandshake)
        {
            this.BaudRate = baudrate;
            this.DataBits = databits;
            this.StopBits = stopbits;
            this.ParityType = parity;
            this.HardwareHandshake = hardwareHandshake;
            this.SoftwareHandshake = softwareHandshake;
        }

        /// <summary>
        /// Callback for the SerialDataReceived event of the DeviceComPort. This method is triggered whenever data is received on the serial COM port.
        /// </summary>
        /// <param name="ReceivingComPort"></param>
        /// <param name="args"></param>
        private void DeviceComPort_SerialDataReceived(ComPort ReceivingComPort, ComPortSerialDataEventArgs args)
        {
            try
            {
                ProcessDeviceResponse(args.SerialData);
            }
            catch (Exception err)
            {
                this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} Driver: Exception in: {nameof(DeviceComPort_SerialDataReceived)}: {err.Message}\n");

                this.LoggingService.Log(this, LoggingLevels.Exceptions, $"{DeviceName} Driver: Exception in: {nameof(DeviceComPort_SerialDataReceived)}: {err.Message}\n");
            }
        }

        private void UnRegisterSerialPort()
        {
            try
            {
                this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver - UnRegisterSerialPort():");

                if (this.DeviceComPort != null)
                {
                    if (this.DeviceComPort.Registered)
                    {
                        var regsuccess = this.DeviceComPort.UnRegister();

                        if (regsuccess == eDeviceRegistrationUnRegistrationResponse.Success)
                        {
                            this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver - UnInitalizeSerialPort(): Serial port unregistered successfully.");

                            this.DeviceComPort.SerialDataReceived -= DeviceComPort_SerialDataReceived;

                            this.Communicating = false;
                            this.IsConnected = false;

                            this.Initialized = false;

                            OnConnectedChange?.Invoke(false);
                        }
                        else
                        {
                            this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} Driver - UnInitalizeSerialPort(): Failed to unregister serial port. Response: {regsuccess}");
                        }
                    }
                }
            }
            catch (Exception err)
            {
                this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} Driver: Exception in: {nameof(UnRegisterSerialPort)}: {err.Message}\n");

                this.LoggingService.Log(this, LoggingLevels.Exceptions, $"{DeviceName} Driver: Exception in: {nameof(UnRegisterSerialPort)}: {err.Message}\n");
            }
        }

        public void GetInitialized()
        {
            try
            {
                this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver: GetInitialized:");


            }
            catch (Exception err)
            {
                this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} Driver: Exception in: {nameof(GetInitialized)}: {err.Message}\n");

                this.LoggingService.Log(this, LoggingLevels.Exceptions, $"{DeviceName} Driver: Exception in: {nameof(GetInitialized)}: {err.Message}\n");
            }
        }


        public bool IsInitialized()
        {
            return true;
        }

        internal bool ValidatePresetComponentNumber(uint componentNumber)
        {
            if (componentNumber < 1 || componentNumber > 255)
            {
                this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver: PresetRecall rejected, component number '{componentNumber}' is out of range (1-255).");
                return false;
            }

            return true;
        }

        internal bool ValidatePresetName(string requestedName, string configuredName)
        {
            if (string.IsNullOrWhiteSpace(requestedName))
            {
                this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver: PresetRecall rejected, scene name is required.");
                return false;
            }

            if (!string.Equals(requestedName.Trim(), configuredName, StringComparison.OrdinalIgnoreCase))
            {
                this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver: PresetRecall rejected, scene name '{requestedName}' does not match configured scene '{configuredName}'.");
                return false;
            }

            return true;
        }

        public void SendMessage(string msg)
        {
            try
            {
                var canSend = this.Communicating || (CurrentTransport == NexusTransportTypes.ISerialTransport && this.DeviceComPort?.Registered == true);

                if (canSend)
                {
                    this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver: SendMessage: {msg}");

                    lastMessage = msg;

                    switch (CurrentTransport)
                    {
                        case NexusTransportTypes.IIpTransport:
                            if (IsConnected && this._ipClient != null && IsLoggedIn)
                            {

                                this._ipClient?.NetclientSendDataPacket(msg);
                            }
                            else
                            {
                                string reason = !IsConnected || this._ipClient == null
                                    ? "sshClient not connected"
                                    : "Telnet authentication has not completed";

                                this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} driver - SendMessage() failed: {reason}.");
                            }
                            break;

                        case NexusTransportTypes.ISerialTransport:
                            if (this.DeviceComPort?.IsOnline == true && this.DeviceComPort?.Registered == true)
                            {
                                this.DeviceComPort?.Send(msg);
                            }
                            else
                            {
                                this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} driver - SendMessage() failed, serial port not registered.");
                            }
                            break;

                        default:
                            this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} driver - SendMessage() failed: unsupported transport {CurrentTransport}.");
                            break;
                    }
                }
                else
                {
                    this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} Driver: SendMessage failed, ip not connected:");
                }
            }
            catch (Exception err)
            {
                this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} Driver: Exception in: {nameof(SendMessage)}: {err.Message}\n");

                this.LoggingService.Log(this, LoggingLevels.Exceptions, $"{DeviceName} Driver: Exception in: {nameof(SendMessage)}: {err.Message}\n");
            }
        }

        

        public void SendHeartbeat()
        {
            try
            {
                this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver: SendHeartbeat:");

                if (this._commUtil.QueueSize() == 0)
                {
                    if (string.IsNullOrWhiteSpace(this.HeartbeatQuery))
                    {
                        this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver: HeartbeatQuery is not configured. Skipping heartbeat send.");
                        return;
                    }

                    var heartbeatCommand = this.HeartbeatQuery.EndsWith("\r") || this.HeartbeatQuery.EndsWith("\n")
                        ? this.HeartbeatQuery
                        : $"{this.HeartbeatQuery}\r";

                    this._commUtil.Enqueue(heartbeatCommand, 1);
                }
            }
            catch (Exception err)
            {
                this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} Driver: Exception in: {nameof(SendHeartbeat)}: {err.Message}\n");

                this.LoggingService.Log(this, LoggingLevels.Exceptions, $"{DeviceName} Driver: Exception in: {nameof(SendHeartbeat)}: {err.Message}\n");
            }
        }

        public int GetResponseTime()
        {
            return 5000;
        }

        public int GetHeartbeatTime()
        {
            return 10000;
        }

        public void Strikeout()
        {
            this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} CommUtil: Strikeout:");

            this.LoggingService.Log(this, LoggingLevels.Errors, $"{DeviceName} CommUtil: Strikeout:");

            if (_consecutiveFailedResponses >= _consecutiveFailureThreshold)
            {
                if (this.IsConnected || this.Communicating)
                {
                    this.IsConnected = false;
                    this.Communicating = false;
                    this.Initialized = false;
                    _lastReportedOnline = false;
                    OnConnectedChange?.Invoke(false);
                    this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver: Device not responding after {_consecutiveFailedResponses} failures, reporting offline.");
                }
            }

            Reconnect();
        }

        public void Reconnect()
        {
            try
            {
                if (!this.IsConnected && userRequestConnect)
                {
                    this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver: Reconnect:");

                    switch (CurrentTransport)
                    {
                        case NexusTransportTypes.IIpTransport:
                            Disconnect();
                            Connect();
                            break;

                        case NexusTransportTypes.ISerialTransport:
                            UnRegisterSerialPort();
                            SetComSpec();
                            break;
                    }
                }
            }
            catch (Exception err)
            {
                this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} Driver: Exception in: {nameof(Reconnect)}: {err.Message}\n");

                this.LoggingService.Log(this, LoggingLevels.Exceptions, $"{DeviceName} Driver: Exception in: {nameof(Reconnect)}: {err.Message}\n");
            }
        }

        public void SendTrace(string msg)
        {
            this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} CommUtil: SendTrace: {msg}");

            this.LoggingService.Log(this, LoggingLevels.Errors, $"{DeviceName} CommUtil: SendTrace: {msg}");
        }

        public void FailedResponse()
        {
            this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} CommUtil: FailedResponse:");

            this.LoggingService.Log(this, LoggingLevels.Errors, $"{DeviceName} CommUtil: FailedResponse:");

            _consecutiveFailedResponses++;
            this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver: Consecutive failed responses: {_consecutiveFailedResponses}/{_consecutiveFailureThreshold}");
        }
        

        private void ProcessDeviceResponse(string response)
        {
            try
            {
                string receivedString = response;

                this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver: received: {receivedString}");

                if (_consecutiveFailedResponses > 0)
                {
                    this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver: Response received after {_consecutiveFailedResponses} failures, resetting counter.");
                    _consecutiveFailedResponses = 0;
                }

                bool matchedPresetFeedback = false;
                bool matchedVersionHeartbeat = false;
                var lines = receivedString.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var line in lines)
                {
                    var trimmedLine = line.Trim();
                    if (trimmedLine.Length == 0)
                    {
                        continue;
                    }

                    this.OnResponseReceived?.Invoke(trimmedLine);

                    if (IsVersionHeartbeatResponse(trimmedLine))
                    {
                        matchedVersionHeartbeat = true;
                        this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver: Heartbeat response matched: {trimmedLine}");
                    }

                    if (TryParsePresetFeedback(trimmedLine, out var integrationId, out var componentNumber, out var actionNumber))
                    {
                        matchedPresetFeedback = true;

                        foreach (var sceneControl in _sceneControl.Values)
                        {
                            sceneControl.TryHandlePresetChanged(integrationId, componentNumber, actionNumber);
                        }

                        this.OnScenePresetChanged?.Invoke(integrationId, componentNumber);
                    }
                }

                if (receivedString.Contains("OK") || receivedString.Contains("ERROR") || matchedPresetFeedback || matchedVersionHeartbeat)
                {
                    this._commUtil.GoodResponse();
                }

                if (this.CurrentTransport == NexusTransportTypes.ISerialTransport && !this.IsConnected)
                {
                    this.Communicating = true;
                    this.IsConnected = true;
                    if (!_lastReportedOnline)
                    {
                        _lastReportedOnline = true;
                        OnConnectedChange?.Invoke(true);
                        this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver: Serial device response received, reporting online.");
                    }
                }
                else if (this.IsConnected)
                {
                    _lastReportedOnline = true;
                }

                this.Initialized = true;
                this.lastMessage = String.Empty;

                if (receivedString.Contains("login"))
                {
                    this._commUtil.Enqueue($"{Username}\r", 1);
                }

                if (receivedString.Contains("Password"))
                {
                    this._commUtil.Enqueue($"{Password}\r", 1);
                }
            }
            catch (Exception err)
            {
                this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} Driver: Exception in: {nameof(ProcessDeviceResponse)}: {err.Message}\n");

                this.LoggingService.Log(this, LoggingLevels.Exceptions, $"{DeviceName} Driver: Exception in: {nameof(ProcessDeviceResponse)}: {err.Message}\n");
            }
        }

        private bool TryParsePresetFeedback(string responseLine, out uint integrationId, out uint componentNumber, out uint actionNumber)
        {
            integrationId = 0;
            componentNumber = 0;
            actionNumber = 0;

            if (!responseLine.StartsWith("~DEVICE,", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var parts = responseLine.Split(',');
            if (parts.Length != 4)
            {
                return false;
            }

            if (!uint.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out integrationId))
            {
                return false;
            }

            if (!uint.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out componentNumber))
            {
                return false;
            }

            return uint.TryParse(parts[3].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out actionNumber);
        }

        private bool IsVersionHeartbeatResponse(string responseLine)
        {
            if (string.IsNullOrWhiteSpace(responseLine))
            {
                return false;
            }

            if (!responseLine.StartsWith("V", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (responseLine.Length < 2)
            {
                return false;
            }

            return responseLine.Skip(1).All(c => char.IsDigit(c) || c == '.');
        }

        private void _ipClient_NetclientConnectStatus(bool obj)
        {
            try
            {
                this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} Driver: _ipClient_NetclientConnectStatus: {obj}");

                this.Communicating = obj;

                this.IsConnected = obj;

                _lastReportedOnline = obj;

                OnConnectedChange?.Invoke(obj);

                if (obj)
                {
                    _commUtil.Start();

                    _commUtil.StopReconnectionTimer();
                }
                else
                {
                    _commUtil.Stop();

                    if (AutoReconnect)
                    {
                        _commUtil.StartReconnectionTimer();
                    }
                }
            }
            catch (Exception e)
            {
                this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} Driver: Exception in: {nameof(_ipClient_NetclientConnectStatus)}: {e.Message}\n");

                this.LoggingService.Log(this, LoggingLevels.Exceptions, $"{DeviceName} Driver: Exception in: {nameof(_ipClient_NetclientConnectStatus)}: {e.Message}\n");
            }
        }

        private void _ipClient_NetclientByteDataReceived(byte[] data)
        {
            if (data == null || data.Length == 0)
            {
                return;
            }

            var lastByte = data[data.Length - 1];
            var hasLineTerminator = lastByte == Delimiter || lastByte == 0x0d || lastByte == 0x0a;

            if (!hasLineTerminator)
            {
                return;
            }

            int receivedLength = data.Length;

            byte[] receivedBuffer = new byte[receivedLength];

            Array.Copy(data, receivedBuffer, receivedLength);

            string receivedString = Encoding.ASCII.GetString(receivedBuffer);

            ProcessDeviceResponse(receivedString);

            this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver: _ipClient_NetclientByteDataReceived: {receivedString}");
        }

        private void _ipClient_ErrorMessageStringRecieved(string data)
        {
            this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver: _ipClient_ErrorMessageStringRecieved: {data}");
        }

        public void AddSceneControl(string FriendlyName, INexusSettings settings)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(FriendlyName))
                {
                    throw new ArgumentException("A scene control requires a friendly name.", nameof(FriendlyName));
                }

                if (settings == null)
                {
                    throw new ArgumentNullException(nameof(settings));
                }

                this.RegisterNexusSettings(FriendlyName, settings);

                if (settings is SceneSettings scenesettings)
                {
                    var sceneName = string.IsNullOrWhiteSpace(scenesettings.Name)
                        ? FriendlyName
                        : scenesettings.Name.Trim();

                    if (_sceneControl.TryGetValue(FriendlyName, out var sceneControl))
                    {
                        sceneControl._integrationId = scenesettings.IntegrationId;
                        sceneControl._componentNumber = scenesettings.ComponentNumber;
                        sceneControl._name = sceneName;

                        this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver: AddScene: {FriendlyName} updated.");
                    }
                    else if (_sceneControl.TryAdd(FriendlyName, new Presets(sceneName, scenesettings.IntegrationId, scenesettings.ComponentNumber, this, this)))
                    {
                        this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver: AddScene: {FriendlyName} added.");
                    }
                    else
                    {
                        this.DebuggerService.Debug(this, DebuggingLevels.Info, $"{DeviceName} Driver: AddScene: {FriendlyName} not added or updated.");
                    }
                }
            }
            catch (Exception e)
            {
                this.DebuggerService.Debug(this, DebuggingLevels.Errors, $"{DeviceName} Driver: Exception in: {nameof(AddSceneControl)}: {e.Message}\n");

                this.LoggingService.Log(this, LoggingLevels.Exceptions, $"{DeviceName} Driver: Exception in: {nameof(AddSceneControl)}: {e.Message}\n");
            }
        }

        public Presets GetSceneControl(string FriendlyName)
        {
            if (_sceneControl.TryGetValue(FriendlyName, out var sceneControl))
            {
                return sceneControl;
            }

            return null;
        }
    }
}
