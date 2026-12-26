using System;
using System.Buffers.Binary;
using System.Net.NetworkInformation;

namespace Pingt
{
    internal static class IcmpPacket
    {
        private const int HeaderLength = 8;
        private const int IPv4MinHeaderLength = 20;
        private const int IPv4TtlOffset = 8;
        private const int IPv6HeaderLength = 40;

        private enum IPv4Type : byte
        {
            EchoReply = 0,
            DestinationUnreachable = 3,
            SourceQuench = 4,
            EchoRequest = 8,
            TimeExceeded = 11,
            ParameterProblem = 12
        }

        private enum IPv6Type : byte
        {
            DestinationUnreachable = 1,
            PacketTooBig = 2,
            TimeExceeded = 3,
            ParameterProblem = 4,
            EchoRequest = 128,
            EchoReply = 129
        }

        public static byte[] CreateEchoRequest(bool isIPv6, ushort identifier, ushort sequenceNumber, ReadOnlySpan<byte> data)
        {
            var packet = new byte[HeaderLength + data.Length];
            packet[0] = isIPv6 ? (byte)IPv6Type.EchoRequest : (byte)IPv4Type.EchoRequest;
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(4), identifier);
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(6), sequenceNumber);
            data.CopyTo(packet.AsSpan(HeaderLength));

            if (!isIPv6)
            {
                BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2), GetChecksum(packet));
            }

            return packet;
        }

        public static IcmpReply ParseReply(bool isIPv6, ReadOnlySpan<byte> packet)
        {
            int? ttl = null;

            if (!isIPv6)
            {
                if (packet.Length < IPv4MinHeaderLength)
                {
                    return null;
                }

                ttl = packet[IPv4TtlOffset];
                packet = SkipIPv4Header(packet);
            }

            if (packet.Length < HeaderLength)
            {
                return null;
            }

            IPStatus? status = isIPv6 ? GetIPv6Status(packet[0], packet[1]) : GetIPv4Status(packet[0], packet[1]);

            if (status == null)
            {
                return null;
            }

            if (status != IPStatus.Success)
            {
                packet = GetOriginalRequest(isIPv6, packet.Slice(HeaderLength));

                if (packet.Length < HeaderLength)
                {
                    return null;
                }
            }

            return new IcmpReply(status.Value, BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(4)), BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(6)), packet.Length - HeaderLength, ttl);
        }

        internal static ushort GetChecksum(ReadOnlySpan<byte> packet)
        {
            uint sum = 0;

            for (int index = 0; index <= packet.Length - 1; index += 2)
            {
                sum += (uint)packet[index] << 8;

                if (index + 1 < packet.Length)
                {
                    sum += packet[index + 1];
                }
            }

            while (sum > ushort.MaxValue)
            {
                sum = (sum & ushort.MaxValue) + (sum >> 16);
            }

            return (ushort)(ushort.MaxValue - sum);
        }

        private static ReadOnlySpan<byte> GetOriginalRequest(bool isIPv6, ReadOnlySpan<byte> packet)
        {
            ReadOnlySpan<byte> request = !isIPv6 ? SkipIPv4Header(packet)
                : packet.Length > IPv6HeaderLength ? packet.Slice(IPv6HeaderLength)
                : ReadOnlySpan<byte>.Empty;
            byte requestType = isIPv6 ? (byte)IPv6Type.EchoRequest : (byte)IPv4Type.EchoRequest;

            return request.Length > 0 && request[0] == requestType ? request : ReadOnlySpan<byte>.Empty;
        }

        private static ReadOnlySpan<byte> SkipIPv4Header(ReadOnlySpan<byte> packet)
        {
            if (packet.Length < IPv4MinHeaderLength)
            {
                return ReadOnlySpan<byte>.Empty;
            }

            int headerLength = (packet[0] & 0x0F) * 4;

            return headerLength >= IPv4MinHeaderLength && headerLength <= packet.Length ? packet.Slice(headerLength) : ReadOnlySpan<byte>.Empty;
        }

        private static IPStatus? GetIPv4Status(byte type, byte code)
        {
            return (IPv4Type)type switch
            {
                IPv4Type.EchoReply => IPStatus.Success,
                IPv4Type.DestinationUnreachable => code switch
                {
                    0 or 6 => IPStatus.DestinationNetworkUnreachable,
                    1 or 7 => IPStatus.DestinationHostUnreachable,
                    2 => IPStatus.DestinationProtocolUnreachable,
                    3 => IPStatus.DestinationPortUnreachable,
                    4 => IPStatus.PacketTooBig,
                    _ => IPStatus.DestinationUnreachable
                },
                IPv4Type.SourceQuench => IPStatus.SourceQuench,
                IPv4Type.TimeExceeded => code == 0 ? IPStatus.TtlExpired : IPStatus.TtlReassemblyTimeExceeded,
                IPv4Type.ParameterProblem => IPStatus.ParameterProblem,
                _ => null
            };
        }

        private static IPStatus? GetIPv6Status(byte type, byte code)
        {
            return (IPv6Type)type switch
            {
                IPv6Type.EchoReply => IPStatus.Success,
                IPv6Type.DestinationUnreachable => code switch
                {
                    0 => IPStatus.DestinationNetworkUnreachable,
                    2 => IPStatus.DestinationScopeMismatch,
                    3 => IPStatus.DestinationHostUnreachable,
                    4 => IPStatus.DestinationPortUnreachable,
                    _ => IPStatus.DestinationUnreachable
                },
                IPv6Type.PacketTooBig => IPStatus.PacketTooBig,
                IPv6Type.TimeExceeded => code == 0 ? IPStatus.TtlExpired : IPStatus.TtlReassemblyTimeExceeded,
                IPv6Type.ParameterProblem => IPStatus.ParameterProblem,
                _ => null
            };
        }
    }
}
