using System.Net.NetworkInformation;
using Xunit;

namespace Pingt.Tests
{
    public class IcmpPacketTests
    {
        private const ushort Identifier = 0xABCD;
        private const ushort SequenceNumber = 0x1234;

        private static readonly byte[] s_data = "....."u8.ToArray();

        [Fact]
        public void EchoRequestForIPv4HasTypeIdentifierSequenceNumberAndData()
        {
            byte[] packet = IcmpPacket.CreateEchoRequest(false, Identifier, SequenceNumber, s_data);

            Assert.Equal(new byte[] { 8, 0 }, packet[..2]);
            Assert.Equal(new byte[] { 0xAB, 0xCD, 0x12, 0x34 }, packet[4..8]);
            Assert.Equal(s_data, packet[8..]);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(32)]
        [InlineData(65500)]
        public void ChecksumOfACompleteIPv4RequestIsZero(int bytesCount)
        {
            byte[] packet = IcmpPacket.CreateEchoRequest(false, Identifier, SequenceNumber, Enumerable.Repeat((byte)'.', bytesCount).ToArray());

            Assert.Equal(0, IcmpPacket.GetChecksum(packet));
        }

        [Fact]
        public void ChecksumMatchesTheExampleOfRfc1071()
        {
            Assert.Equal(0xFFFF - 0xDDF2, IcmpPacket.GetChecksum(new byte[] { 0x00, 0x01, 0xF2, 0x03, 0xF4, 0xF5, 0xF6, 0xF7 }));
        }

        [Fact]
        public void ChecksumForIPv6IsLeftToTheSystem()
        {
            byte[] packet = IcmpPacket.CreateEchoRequest(true, Identifier, SequenceNumber, s_data);

            Assert.Equal(new byte[] { 128, 0, 0, 0 }, packet[..4]);
        }

        [Theory]
        [InlineData(20)]
        [InlineData(24)]
        [InlineData(60)]
        public void EchoReplyForIPv4ContainsTheReceivedTtl(int headerLength)
        {
            IcmpReply reply = IcmpPacket.ParseReply(false, WithIPv4Header(CreateMessage(0, 0, s_data), 110, headerLength));

            Assert.Equal(new IcmpReply(IPStatus.Success, Identifier, SequenceNumber, s_data.Length, 110), reply);
        }

        [Fact]
        public void EchoReplyForIPv6HasNoTtl()
        {
            IcmpReply reply = IcmpPacket.ParseReply(true, CreateMessage(129, 0, s_data));

            Assert.Equal(new IcmpReply(IPStatus.Success, Identifier, SequenceNumber, s_data.Length, null), reply);
        }

        [Theory]
        [InlineData(3, 0, IPStatus.DestinationNetworkUnreachable)]
        [InlineData(3, 1, IPStatus.DestinationHostUnreachable)]
        [InlineData(3, 2, IPStatus.DestinationProtocolUnreachable)]
        [InlineData(3, 3, IPStatus.DestinationPortUnreachable)]
        [InlineData(3, 4, IPStatus.PacketTooBig)]
        [InlineData(3, 13, IPStatus.DestinationUnreachable)]
        [InlineData(4, 0, IPStatus.SourceQuench)]
        [InlineData(11, 0, IPStatus.TtlExpired)]
        [InlineData(11, 1, IPStatus.TtlReassemblyTimeExceeded)]
        [InlineData(12, 0, IPStatus.ParameterProblem)]
        public void ErrorForIPv4BelongsToTheOriginalRequest(byte type, byte code, IPStatus expectedStatus)
        {
            byte[] request = WithIPv4Header(IcmpPacket.CreateEchoRequest(false, Identifier, SequenceNumber, s_data), 1, 20);

            IcmpReply reply = IcmpPacket.ParseReply(false, WithIPv4Header([type, code, 0, 0, 0, 0, 0, 0, .. request], 250, 20));

            Assert.Equal((expectedStatus, Identifier, SequenceNumber), (reply.Status, reply.Identifier, reply.SequenceNumber));
        }

        [Theory]
        [InlineData(1, 0, IPStatus.DestinationNetworkUnreachable)]
        [InlineData(1, 1, IPStatus.DestinationUnreachable)]
        [InlineData(1, 2, IPStatus.DestinationScopeMismatch)]
        [InlineData(1, 3, IPStatus.DestinationHostUnreachable)]
        [InlineData(1, 4, IPStatus.DestinationPortUnreachable)]
        [InlineData(2, 0, IPStatus.PacketTooBig)]
        [InlineData(3, 0, IPStatus.TtlExpired)]
        [InlineData(3, 1, IPStatus.TtlReassemblyTimeExceeded)]
        [InlineData(4, 0, IPStatus.ParameterProblem)]
        public void ErrorForIPv6BelongsToTheOriginalRequest(byte type, byte code, IPStatus expectedStatus)
        {
            byte[] request = IcmpPacket.CreateEchoRequest(true, Identifier, SequenceNumber, s_data);

            IcmpReply reply = IcmpPacket.ParseReply(true, [type, code, 0, 0, 0, 0, 0, 0, .. new byte[40], .. request]);

            Assert.Equal((expectedStatus, Identifier, SequenceNumber), (reply.Status, reply.Identifier, reply.SequenceNumber));
        }

        [Fact]
        public void RequestsOfOthersAreIgnored()
        {
            Assert.Null(IcmpPacket.ParseReply(false, WithIPv4Header(CreateMessage(8, 0, s_data), 64, 20)));
            Assert.Null(IcmpPacket.ParseReply(true, CreateMessage(128, 0, s_data)));
        }

        [Fact]
        public void ErrorsForOtherPacketsAreIgnored()
        {
            byte[] udpPacket = WithIPv4Header(CreateMessage(0x30, 0x39, s_data), 1, 20);

            Assert.Null(IcmpPacket.ParseReply(false, WithIPv4Header([3, 1, 0, 0, 0, 0, 0, 0, .. udpPacket], 64, 20)));
            Assert.Null(IcmpPacket.ParseReply(true, [1, 3, 0, 0, 0, 0, 0, 0, .. new byte[40], .. CreateMessage(0x30, 0x39, s_data)]));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void IncompletePacketsAreIgnored(bool isIPv6)
        {
            byte[] request = IcmpPacket.CreateEchoRequest(isIPv6, Identifier, SequenceNumber, []);
            byte[] original = isIPv6 ? [.. new byte[40], .. request] : WithIPv4Header(request, 1, 20);
            byte[] error = [(byte)(isIPv6 ? 1 : 3), 1, 0, 0, 0, 0, 0, 0, .. original];
            byte[] packet = isIPv6 ? error : WithIPv4Header(error, 64, 20);

            Assert.NotNull(IcmpPacket.ParseReply(isIPv6, packet));
            Assert.All(Enumerable.Range(0, packet.Length), length => Assert.Null(IcmpPacket.ParseReply(isIPv6, packet.AsSpan(0, length))));
        }

        [Fact]
        public void InvalidHeaderLengthIsIgnored()
        {
            byte[] packet = WithIPv4Header(CreateMessage(0, 0, s_data), 64, 20);

            packet[0] = 0x4F;
            Assert.Null(IcmpPacket.ParseReply(false, packet));

            packet[0] = 0x41;
            Assert.Null(IcmpPacket.ParseReply(false, packet));
        }

        private static byte[] CreateMessage(byte type, byte code, byte[] data)
        {
            return [type, code, 0, 0, 0xAB, 0xCD, 0x12, 0x34, .. data];
        }

        private static byte[] WithIPv4Header(byte[] message, byte ttl, int headerLength)
        {
            var header = new byte[headerLength];
            header[0] = (byte)(0x40 | (headerLength / 4));
            header[8] = ttl;

            return [.. header, .. message];
        }
    }
}
