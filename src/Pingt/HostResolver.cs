using System;
using System.Net.Sockets;

namespace Pingt
{
    internal static class HostResolver
    {
        public static System.Net.IPHostEntry GetHostEntry(string hostName, AddressFamily addressFamily)
        {
            var idn = new System.Globalization.IdnMapping(); // IDN (Internationalized Domain Names) convert to Punycode
            hostName = idn.GetAscii(hostName);

            return System.Net.Dns.GetHostEntry(hostName, addressFamily);
        }

        public static bool TryGetHostName(System.Net.IPAddress address, out string hostName)
        {
            try
            {
                hostName = System.Net.Dns.GetHostEntry(address).HostName;
                return true;
            }
            catch (Exception ex) when (ex is SocketException or ArgumentException)
            {
                hostName = null;
                return false;
            }
        }
    }
}
