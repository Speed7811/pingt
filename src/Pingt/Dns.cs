using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace pingt
{

  internal class IPHostEntry
  {

    public string HostName { get; set; }
    public List<System.Net.IPAddress> AddressList { get; set; }

  }

  internal partial class Dns
  {

    public static IPHostEntry GetHostEntry(string strHostName, bool blnForceIPv6)
    {

      System.Globalization.IdnMapping objIdn = new System.Globalization.IdnMapping(); // IDN (Internationalized Domain Names) convert to Punycode
      strHostName = objIdn.GetAscii(strHostName);


      if (!Socket.OSSupportsIPv6 || !blnForceIPv6)
      {

        System.Net.IPHostEntry objHostEntry = System.Net.Dns.GetHostEntry(strHostName);

        return new IPHostEntry
        {
          HostName = objHostEntry.HostName,
          AddressList = objHostEntry.AddressList.ToList()
        };

      }
      else
      {

        List<System.Net.IPAddress> objAddressList = new List<System.Net.IPAddress>();
        IntPtr intAddrInfoPtr = IntPtr.Zero;
        try
        {

          addrinfo objHints = new addrinfo
          {
            ai_family = AF_UNSPEC,
            ai_flags = AI_CANONNAME | AI_ALL // IPv4 + IPv6 + Canonical Name
          };

          int intErrorCode = getaddrinfo(strHostName, null, ref objHints, ref intAddrInfoPtr);
          if (intErrorCode != 0)
          {
            throw new SocketException(intErrorCode);
          }

          string strCanonicalName = null;
          IntPtr intCurrentPtr = intAddrInfoPtr;
          while (intCurrentPtr != IntPtr.Zero)
          {
            addrinfo objAddrInfo = Marshal.PtrToStructure<addrinfo>(intCurrentPtr);

            if (string.IsNullOrEmpty(strCanonicalName) && objAddrInfo.ai_canonname != IntPtr.Zero)
            {
              strCanonicalName = Marshal.PtrToStringUni(objAddrInfo.ai_canonname);
            }

            if (objAddrInfo.ai_family == AF_INET) // IPv4 Address
            {

              sockaddr_in objIPv4 = Marshal.PtrToStructure<sockaddr_in>(objAddrInfo.ai_addr);
              byte[] objIPv4Bytes = BitConverter.GetBytes(objIPv4.sin_addr);
              System.Net.IPAddress objIPv4Address = new System.Net.IPAddress(objIPv4Bytes);
              objAddressList.Add(objIPv4Address);

            }
            else if (objAddrInfo.ai_family == AF_INET6) // IPv6 Address
            {

              sockaddr_in6 objIPv6 = Marshal.PtrToStructure<sockaddr_in6>(objAddrInfo.ai_addr);
              System.Net.IPAddress objIPv6Address = new System.Net.IPAddress(objIPv6.GetAddressBytes());
              objAddressList.Add(objIPv6Address);

            }

            intCurrentPtr = objAddrInfo.ai_next;

          }

          return new IPHostEntry
          {
            HostName = string.IsNullOrEmpty(strCanonicalName) ? strHostName : strCanonicalName,
            AddressList = objAddressList
          };

        }
        finally
        {
          if (intAddrInfoPtr != IntPtr.Zero)
          {
            freeaddrinfo(intAddrInfoPtr);
          }
        }

      }

    }

    [StructLayout(LayoutKind.Sequential)]
    private struct addrinfo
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
    private unsafe struct sockaddr_in
    {
      public short sin_family;
      public ushort sin_port;
      public int sin_addr; // IPv4-Address (32 Bit)
      public fixed byte sin_zero[8];
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct sockaddr_in6
    {
      public short sin6_family;
      public ushort sin6_port;
      public uint sin6_flowinfo;
      public fixed byte sin6_addr[16]; // IPv6-Address (128 Bit)
      public uint sin6_scope_id;

      public byte[] GetAddressBytes()
      {
        byte[] objAddressBytes = new byte[16];
        for (int intIndex = 0; intIndex <= objAddressBytes.Length - 1; intIndex++)
        {
          objAddressBytes[intIndex] = sin6_addr[intIndex];
        }
        return objAddressBytes;
      }
    }

    private const int AF_INET = 2;        // IPv4
    private const int AF_INET6 = 23;      // IPv6
    private const int AF_UNSPEC = 0;      // Unspecified address
    private const int AI_ALL = 0x100;     // IPv4 + IPv6
    private const int AI_CANONNAME = 0x2; // Canonical name

    [LibraryImport("ws2_32.dll", EntryPoint = "GetAddrInfoW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial int getaddrinfo(string nodeName, string serviceName, ref addrinfo hints, ref IntPtr result);

    [LibraryImport("ws2_32.dll", SetLastError = true)]
    private static partial void freeaddrinfo(IntPtr ptr);

  }
}
