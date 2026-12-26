using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading.Tasks;

namespace Pingt
{
    internal sealed class SystemPingSender : IPingSender
    {
        private readonly ConcurrentBag<Ping> _idlePings = new ConcurrentBag<Ping>();
        private readonly PingOptions _options;

        public SystemPingSender(int ttl, bool dontFragment)
        {
            _options = new PingOptions(ttl, dontFragment);
        }

        public PingResult Send(IPAddress address, int timeout, byte[] buffer)
        {
            Ping ping = TakePing();

            try
            {
                return CreateResult(ping.Send(address.ToString(), timeout, buffer, _options));
            }
            finally
            {
                _idlePings.Add(ping);
            }
        }

        public async Task<PingResult> SendAsync(IPAddress address, int timeout, byte[] buffer)
        {
            Ping ping = TakePing();

            try
            {
                return CreateResult(await ping.SendPingAsync(address, timeout, buffer, _options));
            }
            finally
            {
                _idlePings.Add(ping);
            }
        }

        public void Dispose()
        {
            while (_idlePings.TryTake(out Ping ping))
            {
                ping.Dispose();
            }
        }

        private Ping TakePing()
        {
            return _idlePings.TryTake(out Ping ping) ? ping : new Ping();
        }

        private static PingResult CreateResult(PingReply reply)
        {
            return new PingResult(reply.Status, reply.Address, reply.RoundtripTime, reply.Buffer.Length, reply.Options?.Ttl);
        }
    }
}
