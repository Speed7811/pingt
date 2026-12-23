using System;
using System.Collections.Generic;

namespace Pingt
{
    internal class PingTarget
    {
        private readonly object _lock = new object();
        private readonly DateTime _startTime;
        private readonly RoundTripTimeStatistics _roundTripTimes;
        private readonly List<Outage> _outages = new List<Outage>();
        private string _name;
        private string _address;
        private TargetState _state = TargetState.Waiting;
        private long? _lastRoundTripTime;
        private long _lostCount;

        public PingTarget(string name, DateTime startTime, int? slowThreshold = null)
        {
            _name = name;
            _startTime = startTime;
            _roundTripTimes = new RoundTripTimeStatistics(slowThreshold);
        }

        public void SetAddress(string name, string address)
        {
            lock (_lock)
            {
                _name = name;
                _address = address;
            }
        }

        public StatusChange SetHostNotFound(DateTime time)
        {
            lock (_lock)
            {
                _state = TargetState.HostNotFound;

                return new StatusChange(time, _name, _state, null, null);
            }
        }

        public StatusChange AddReply(long roundTripTime, DateTime time)
        {
            lock (_lock)
            {
                bool isOutageEnd = _state is TargetState.Outage or TargetState.Unreachable;

                _roundTripTimes.Add(roundTripTime);
                _lastRoundTripTime = roundTripTime;
                _state = TargetState.Reachable;

                if (!isOutageEnd)
                {
                    return null;
                }

                _outages[^1] = _outages[^1] with { EndTime = time };

                return new StatusChange(time, _name, _state, null, _outages[^1]);
            }
        }

        public StatusChange AddLoss(string reason, DateTime sendTime, DateTime time)
        {
            lock (_lock)
            {
                _lostCount += 1;
                _lastRoundTripTime = null;

                if (_state is TargetState.Outage or TargetState.Unreachable)
                {
                    _outages[^1] = _outages[^1] with { LostCount = _outages[^1].LostCount + 1 };

                    return null;
                }

                bool wasReachedBefore = _state == TargetState.Reachable;

                _state = wasReachedBefore ? TargetState.Outage : TargetState.Unreachable;
                _outages.Add(new Outage(_name, wasReachedBefore ? sendTime : _startTime, null, 1, wasReachedBefore));

                return new StatusChange(time, _name, _state, reason, null);
            }
        }

        public PingTargetSnapshot GetSnapshot()
        {
            lock (_lock)
            {
                return new PingTargetSnapshot
                {
                    Name = _name,
                    Address = _address,
                    State = _state,
                    IsSlow = _lastRoundTripTime.HasValue && _roundTripTimes.IsSlow(_lastRoundTripTime.Value),
                    LastRoundTripTime = _lastRoundTripTime,
                    Minimum = _roundTripTimes.Minimum,
                    Maximum = _roundTripTimes.Maximum,
                    Average = _roundTripTimes.Average,
                    Median = _roundTripTimes.Median,
                    Percentile95 = _roundTripTimes.Percentile95,
                    Jitter = _roundTripTimes.Jitter,
                    SentCount = _roundTripTimes.Count + _lostCount,
                    ReceivedCount = _roundTripTimes.Count,
                    LostCount = _lostCount,
                    SlowCount = _roundTripTimes.SlowCount,
                    OutageCount = _outages.Count,
                    OutageStartTime = _state is TargetState.Outage or TargetState.Unreachable ? _outages[^1].StartTime : null
                };
            }
        }

        public List<Outage> GetOutages()
        {
            lock (_lock)
            {
                return new List<Outage>(_outages);
            }
        }
    }
}
