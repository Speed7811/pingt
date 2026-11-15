using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace Pingt
{
    internal partial class HostResolver
    {
        public static HostEntry GetHostEntry(string hostName, bool forceIPv6)
        {
            var idn = new System.Globalization.IdnMapping(); // IDN (Internationalized Domain Names) convert to Punycode
            hostName = idn.GetAscii(hostName);

            // Option -6 on a system with IPv6 support:
            // Windows only queries IPv6 addresses (AAAA records) if the computer has a global IPv6 address.
            // With only a link-local address (fe80::...) the .NET resolver returns no IPv6 address and "pingt -6 <host>" fails.
            // GetAddrInfoW with AI_ALL returns the IPv6 addresses in this case too.
            if (Socket.OSSupportsIPv6 && forceIPv6)
            {
                var addressList = new List<System.Net.IPAddress>();
                IntPtr addrInfoPtr = IntPtr.Zero;
                try
                {
                    var hints = new AddrInfo
                    {
                        ai_family = AF_UNSPEC,
                        ai_flags = AI_CANONNAME | AI_ALL // IPv4 + IPv6 + Canonical Name
                    };

                    int errorCode = GetAddrInfo(hostName, null, ref hints, ref addrInfoPtr);
                    if (errorCode != 0)
                    {
                        throw new SocketException(errorCode);
                    }

                    string canonicalName = null;
                    IntPtr currentPtr = addrInfoPtr;
                    while (currentPtr != IntPtr.Zero)
                    {
                        AddrInfo addrInfo = Marshal.PtrToStructure<AddrInfo>(currentPtr);

                        if (string.IsNullOrEmpty(canonicalName) && addrInfo.ai_canonname != IntPtr.Zero)
                        {
                            canonicalName = Marshal.PtrToStringUni(addrInfo.ai_canonname);
                        }

                        if (addrInfo.ai_family == AF_INET) // IPv4 Address
                        {
                            SockAddrIn iPv4 = Marshal.PtrToStructure<SockAddrIn>(addrInfo.ai_addr);
                            byte[] iPv4Bytes = BitConverter.GetBytes(iPv4.sin_addr);
                            var iPv4Address = new System.Net.IPAddress(iPv4Bytes);
                            addressList.Add(iPv4Address);
                        }
                        else if (addrInfo.ai_family == AF_INET6) // IPv6 Address
                        {
                            SockAddrIn6 iPv6 = Marshal.PtrToStructure<SockAddrIn6>(addrInfo.ai_addr);
                            var iPv6Address = new System.Net.IPAddress(iPv6.GetAddressBytes(), iPv6.sin6_scope_id);
                            addressList.Add(iPv6Address);
                        }

                        currentPtr = addrInfo.ai_next;
                    }

                    return new HostEntry
                    {
                        HostName = string.IsNullOrEmpty(canonicalName) ? hostName : canonicalName,
                        AddressList = addressList
                    };
                }
                finally
                {
                    if (addrInfoPtr != IntPtr.Zero)
                    {
                        FreeAddrInfo(addrInfoPtr);
                    }
                }
            }
            else
            {
                // Without -6 the .NET resolver is sufficient. Without IPv6 support an IPv6 address could not be pinged anyway.
                System.Net.IPHostEntry hostEntry = System.Net.Dns.GetHostEntry(hostName);

                return new HostEntry
                {
                    HostName = hostEntry.HostName,
                    AddressList = hostEntry.AddressList.ToList()
                };
            }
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

        [StructLayout(LayoutKind.Sequential)]
        private struct AddrInfo
        {
            public int ai_flags;
            public int ai_family;
            public int ai_socktype;
            public int ai_protocol;
            public UIntPtr ai_addrlen; // size_t entspricht UIntPtr in .NET
            public IntPtr ai_canonname; // PWSTR (Pointer auf Wide-String)
            public IntPtr ai_addr; // sockaddr*
            public IntPtr ai_next; // addrinfoW*
        }

        [StructLayout(LayoutKind.Sequential)]
        private unsafe struct SockAddrIn
        {
            public short sin_family;
            public ushort sin_port;
            public int sin_addr; // IPv4-Address (32 Bit)
            public fixed byte sin_zero[8];
        }

        [StructLayout(LayoutKind.Sequential)]
        private unsafe struct SockAddrIn6
        {
            public short sin6_family;
            public ushort sin6_port;
            public uint sin6_flowinfo;
            public fixed byte sin6_addr[16]; // IPv6-Address (128 Bit)
            public uint sin6_scope_id;

            public byte[] GetAddressBytes()
            {
                var addressBytes = new byte[16];
                for (int index = 0; index <= addressBytes.Length - 1; index++)
                {
                    addressBytes[index] = sin6_addr[index];
                }
                return addressBytes;
            }
        }

        private const int AF_INET = 2;        // IPv4
        private const int AF_INET6 = 23;      // IPv6
        private const int AF_UNSPEC = 0;      // Unspecified address
        private const int AI_ALL = 0x100;     // IPv4 + IPv6
        private const int AI_CANONNAME = 0x2; // Canonical name

        [LibraryImport("ws2_32.dll", EntryPoint = "GetAddrInfoW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
        private static partial int GetAddrInfo(string nodeName, string serviceName, ref AddrInfo hints, ref IntPtr result);

        [LibraryImport("ws2_32.dll", EntryPoint = "freeaddrinfo", SetLastError = true)]
        private static partial void FreeAddrInfo(IntPtr ptr);
    }
}
