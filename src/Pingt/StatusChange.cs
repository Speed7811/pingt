using System;

namespace Pingt
{
    internal record StatusChange(DateTime Time, string TargetName, TargetState State, string Reason, Outage EndedOutage);
}
