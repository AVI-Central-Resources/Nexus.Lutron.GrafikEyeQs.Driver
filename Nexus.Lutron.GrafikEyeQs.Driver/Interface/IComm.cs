using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Nexus.Lutron.GrafikEyeQs.Driver.Interface
{
    public interface IComm
    {
        void SendMessage(string msg);

        event Action<string> OnResponseReceived;

    }
}
