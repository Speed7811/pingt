using System.Collections.Generic;

namespace Pingt
{
    internal class HostEntry
    {
        public string HostName { get; set; }
        public List<System.Net.IPAddress> AddressList { get; set; }
    }
}
