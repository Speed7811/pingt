namespace Pingt
{
    internal record PingSettings(int Ttl, int BufferSize, long? MaxCount, int Timeout, bool DontFragment, int? SlowThreshold);
}
