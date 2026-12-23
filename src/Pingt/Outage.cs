using System;

namespace Pingt
{
    internal record Outage(string TargetName, DateTime StartTime, DateTime? EndTime, long LostCount, bool WasReachedBefore);
}
