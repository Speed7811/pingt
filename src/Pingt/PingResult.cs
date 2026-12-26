using System.Net;
using System.Net.NetworkInformation;

namespace Pingt
{
    internal sealed record PingResult(IPStatus Status, IPAddress Address, long RoundtripTime, int BytesCount, int? Ttl);
}
