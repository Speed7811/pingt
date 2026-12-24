namespace Pingt
{
    internal enum TargetState : byte
    {
        Waiting = 0,
        Reachable = 1,
        Outage = 2,
        Unreachable = 3,
        HostNotFound = 4
    }
}
