using System.Net.NetworkInformation;

namespace Pingt
{
    internal sealed record IcmpReply(IPStatus Status, ushort Identifier, ushort SequenceNumber, int BytesCount, int? Ttl);
}
