using System;
using System.Net;
using System.Threading.Tasks;

namespace Pingt
{
    internal interface IPingSender : IDisposable
    {
        PingResult Send(IPAddress address, int timeout, byte[] buffer);

        Task<PingResult> SendAsync(IPAddress address, int timeout, byte[] buffer);
    }
}
