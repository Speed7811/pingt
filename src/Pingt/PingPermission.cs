using System;
using System.Net.Sockets;

namespace Pingt
{
    internal static class PingPermission
    {
        public static bool IsGranted()
        {
            if (!OperatingSystem.IsLinux())
            {
                return true;
            }

            try
            {
                using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Raw, ProtocolType.Icmp);
                return true;
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AccessDenied)
            {
                return false;
            }
        }

        public static string GetGrantCommand(string executablePath)
        {
            return $"sudo setcap cap_net_raw+ep '{executablePath.Replace("'", @"'\''")}'";
        }
    }
}
