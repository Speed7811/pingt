using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Pingt
{
    internal sealed class RawPingSender : IPingSender
    {
        private const int MaxPacketLength = ushort.MaxValue;
        private const int ReceiveBufferSize = 1024 * 1024;
        private const int ReceiveErrorPause = 10;

        private readonly ushort _identifier = (ushort)Random.Shared.Next(ushort.MaxValue + 1);
        private readonly ConcurrentDictionary<ushort, PendingPing> _pendingPings = new ConcurrentDictionary<ushort, PendingPing>();
        private readonly int _ttl;
        private readonly bool _dontFragment;
        private readonly Lazy<Socket> _ipv4Socket;
        private readonly Lazy<Socket> _ipv6Socket;
        private int _lastSequenceNumber;
        private volatile bool _isDisposed;

        public RawPingSender(int ttl, bool dontFragment)
        {
            _ttl = Math.Min(ttl, byte.MaxValue);
            _dontFragment = dontFragment;
            _ipv4Socket = new Lazy<Socket>(() => OpenSocket(false));
            _ipv6Socket = new Lazy<Socket>(() => OpenSocket(true));
        }

        public PingResult Send(IPAddress address, int timeout, byte[] buffer)
        {
            return SendAsync(address, timeout, buffer).GetAwaiter().GetResult();
        }

        public async Task<PingResult> SendAsync(IPAddress address, int timeout, byte[] buffer)
        {
            bool isIPv6 = address.AddressFamily == AddressFamily.InterNetworkV6;
            var pendingPing = new PendingPing(address);
            ushort sequenceNumber = AddPendingPing(pendingPing);

            try
            {
                Socket socket = (isIPv6 ? _ipv6Socket : _ipv4Socket).Value;
                byte[] packet = IcmpPacket.CreateEchoRequest(isIPv6, _identifier, sequenceNumber, buffer);

                pendingPing.Start();
                socket.SendTo(packet, new IPEndPoint(address, 0));

                return await pendingPing.Result.WaitAsync(TimeSpan.FromMilliseconds(timeout));
            }
            catch (TimeoutException)
            {
                return CreateFailedResult(IPStatus.TimedOut, address);
            }
            catch (SocketException ex)
            {
                return ex.SocketErrorCode switch
                {
                    SocketError.MessageSize => CreateFailedResult(IPStatus.PacketTooBig, address),
                    SocketError.HostUnreachable => CreateFailedResult(IPStatus.DestinationHostUnreachable, address),
                    SocketError.NetworkUnreachable => CreateFailedResult(IPStatus.DestinationNetworkUnreachable, address),
                    _ => throw new PingException(ex.Message, ex)
                };
            }
            finally
            {
                _pendingPings.TryRemove(sequenceNumber, out _);
            }
        }

        public void Dispose()
        {
            _isDisposed = true;

            foreach (Lazy<Socket> socket in new[] { _ipv4Socket, _ipv6Socket })
            {
                if (socket.IsValueCreated)
                {
                    socket.Value.Dispose();
                }
            }
        }

        private static PingResult CreateFailedResult(IPStatus status, IPAddress address)
        {
            return new PingResult(status, address, 0, 0, null);
        }

        private ushort AddPendingPing(PendingPing pendingPing)
        {
            ushort sequenceNumber;

            do
            {
                sequenceNumber = unchecked((ushort)Interlocked.Increment(ref _lastSequenceNumber));
            }
            while (!_pendingPings.TryAdd(sequenceNumber, pendingPing));

            return sequenceNumber;
        }

        private Socket OpenSocket(bool isIPv6)
        {
            Socket socket = isIPv6
                ? new Socket(AddressFamily.InterNetworkV6, SocketType.Raw, ProtocolType.IcmpV6)
                : new Socket(AddressFamily.InterNetwork, SocketType.Raw, ProtocolType.Icmp);

            socket.Ttl = (short)_ttl;
            socket.ReceiveBufferSize = ReceiveBufferSize;

            if (!isIPv6)
            {
                socket.DontFragment = _dontFragment;
            }

            socket.Bind(new IPEndPoint(isIPv6 ? IPAddress.IPv6Any : IPAddress.Any, 0));

            new Thread(() => ReceiveReplies(socket, isIPv6)) { IsBackground = true }.Start();

            return socket;
        }

        private void ReceiveReplies(Socket socket, bool isIPv6)
        {
            var packet = new byte[MaxPacketLength];
            EndPoint source = new IPEndPoint(isIPv6 ? IPAddress.IPv6Any : IPAddress.Any, 0);

            while (!_isDisposed)
            {
                int bytesCount;

                try
                {
                    bytesCount = socket.ReceiveFrom(packet, ref source);
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (SocketException)
                {
                    Thread.Sleep(ReceiveErrorPause);
                    continue;
                }

                long receiveTimestamp = Stopwatch.GetTimestamp();
                IcmpReply reply = IcmpPacket.ParseReply(isIPv6, packet.AsSpan(0, bytesCount));

                if (reply != null && reply.Identifier == _identifier && _pendingPings.TryGetValue(reply.SequenceNumber, out PendingPing pendingPing))
                {
                    pendingPing.TryComplete(reply, ((IPEndPoint)source).Address, receiveTimestamp);
                }
            }
        }

        private sealed class PendingPing
        {
            private readonly TaskCompletionSource<PingResult> _completion = new TaskCompletionSource<PingResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            private readonly IPAddress _address;
            private long _sendTimestamp;

            public PendingPing(IPAddress address)
            {
                _address = address;
            }

            public Task<PingResult> Result => _completion.Task;

            public void Start()
            {
                _sendTimestamp = Stopwatch.GetTimestamp();
            }

            public void TryComplete(IcmpReply reply, IPAddress source, long receiveTimestamp)
            {
                if (reply.Status == IPStatus.Success && !IsExpectedSource(source))
                {
                    return;
                }

                _completion.TrySetResult(new PingResult(reply.Status, source, (long)Stopwatch.GetElapsedTime(_sendTimestamp, receiveTimestamp).TotalMilliseconds, reply.BytesCount, reply.Ttl));
            }

            private bool IsExpectedSource(IPAddress source)
            {
                return _address.Equals(IPAddress.Any) || _address.Equals(IPAddress.IPv6Any) || _address.IsIPv6Multicast
                    || source.GetAddressBytes().AsSpan().SequenceEqual(_address.GetAddressBytes());
            }
        }
    }
}
