using Nexus.Driver.Architecture.Components;
using Nexus.Lutron.GrafikEyeQs.Driver.Interface;
using System;

namespace Nexus.Lutron.GrafikEyeQs.Driver.Controls
{
    public class Presets : IPreset
    {
        private const uint PressActionNumber = 3;

        public string _name;

        public uint _integrationId;

        public uint _componentNumber;

        private IComm comm_send;

        private readonly LutronGrafikEyeQsDriver _driver;

        public event Action<bool> OnPresetExecute;

        public event Action<string> OnResponseReceived;

        public event Action<uint> OnPresetChanged;

        public Presets(string name, uint integrationId, uint componentNumber, IComm comm, LutronGrafikEyeQsDriver driver)
        {
            _name = name;
            _integrationId = integrationId;
            _componentNumber = componentNumber;
            comm_send = comm;
            _driver = driver;

            comm_send.OnResponseReceived += Comm_send_OnResponseReceived;
        }

        private void Comm_send_OnResponseReceived(string obj)
        {
            this.OnResponseReceived?.Invoke(obj);
        }

        public bool TryHandlePresetChanged(uint integrationId, uint componentNumber, uint actionNumber)
        {
            if (integrationId != _integrationId || componentNumber != _componentNumber || actionNumber != PressActionNumber)
            {
                return false;
            }

            this.OnPresetExecute?.Invoke(true);
            this.OnPresetChanged?.Invoke(componentNumber);
            return true;
        }

        public void PresetRecall(uint number)
        {
            if (!_driver.ValidatePresetComponentNumber(number))
            {
                return;
            }

            comm_send.SendMessage($"#DEVICE,{_integrationId},{number},{PressActionNumber}\r");
        }

        public void PresetRecall(string name)
        {
            if (!_driver.ValidatePresetName(name, _name))
            {
                return;
            }

            PresetRecall(_componentNumber);
        }

        public void PresetSave(string name)
        {
            throw new NotImplementedException();
        }

        public void PresetRecall(string name, uint value)
        {
            throw new NotImplementedException();
        }

        public void PresetSave(string name, uint value)
        {
            throw new NotImplementedException();
        }

        public void PresetSave(uint number)
        {
            throw new NotImplementedException();
        }
    }
}
