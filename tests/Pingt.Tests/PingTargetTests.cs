using Xunit;

namespace Pingt.Tests
{
    public class PingTargetTests
    {
        private static readonly DateTime s_startTime = new DateTime(2026, 12, 19, 13, 0, 0, DateTimeKind.Utc);

        [Fact]
        public void WaitsUntilTheFirstResult()
        {
            PingTargetSnapshot snapshot = new PingTarget("router", s_startTime).GetSnapshot();

            Assert.Equal(TargetState.Waiting, snapshot.State);
            Assert.Equal(0, snapshot.SentCount);
            Assert.Null(snapshot.LastRoundTripTime);
        }

        [Fact]
        public void ReportsNoStatusChangeForTheFirstReply()
        {
            var target = new PingTarget("router", s_startTime);

            Assert.Null(target.AddReply(2, At(1)));
            Assert.Equal(TargetState.Reachable, target.GetSnapshot().State);
        }

        [Fact]
        public void ReportsTheStartAndTheEndOfAnOutageOnce()
        {
            var target = new PingTarget("router", s_startTime);
            target.AddReply(2, At(1));

            StatusChange start = target.AddLoss("Request timed out", At(1), At(5));
            Assert.Equal(TargetState.Outage, start.State);
            Assert.Equal("Request timed out", start.Reason);
            Assert.Equal(At(5), start.Time);
            Assert.Null(target.AddLoss("Request timed out", At(5), At(9)));

            StatusChange end = target.AddReply(3, At(12));
            Assert.Equal(TargetState.Reachable, end.State);
            Assert.Equal(new Outage("router", At(1), At(12), 2, true), end.EndedOutage);
            Assert.Null(target.AddReply(3, At(13)));
        }

        [Fact]
        public void TargetWithoutAnyReplyIsUnreachableSinceTheStart()
        {
            var target = new PingTarget("printer", s_startTime);

            Assert.Equal(TargetState.Unreachable, target.AddLoss("Request timed out", At(0), At(4)).State);
            Assert.Equal(s_startTime, target.GetSnapshot().OutageStartTime);

            StatusChange end = target.AddReply(3, At(12));
            Assert.False(end.EndedOutage.WasReachedBefore);
            Assert.Equal(TargetState.Outage, target.AddLoss("Request timed out", At(10), At(14)).State);
        }

        [Fact]
        public void CountsRepliesLossesAndOutages()
        {
            var target = new PingTarget("router", s_startTime, 100);
            target.AddReply(2, At(1));
            target.AddReply(148, At(2));
            target.AddLoss("Request timed out", At(2), At(6));
            target.AddReply(3, At(7));
            target.AddLoss("Request timed out", At(7), At(11));

            PingTargetSnapshot snapshot = target.GetSnapshot();

            Assert.Equal(5, snapshot.SentCount);
            Assert.Equal(3, snapshot.ReceivedCount);
            Assert.Equal(2, snapshot.LostCount);
            Assert.Equal(1, snapshot.SlowCount);
            Assert.Equal(2, snapshot.OutageCount);
            Assert.Equal(2, snapshot.Minimum);
            Assert.Equal(148, snapshot.Maximum);
            Assert.Equal(51, snapshot.Average);
            Assert.Null(snapshot.LastRoundTripTime);
            Assert.Equal(At(7), snapshot.OutageStartTime);
            Assert.Equal(2, target.GetOutages().Count);
        }

        [Fact]
        public void IsSlowOnlyAfterASlowReply()
        {
            var target = new PingTarget("router", s_startTime, 100);

            target.AddReply(148, At(1));
            Assert.True(target.GetSnapshot().IsSlow);

            target.AddReply(100, At(2));
            Assert.False(target.GetSnapshot().IsSlow);
        }

        [Fact]
        public void ReportsAnUnknownHost()
        {
            var target = new PingTarget("server99", s_startTime);

            Assert.Equal(TargetState.HostNotFound, target.SetHostNotFound(At(1)).State);
            Assert.Equal(TargetState.HostNotFound, target.GetSnapshot().State);
            Assert.Empty(target.GetOutages());
        }

        private static DateTime At(int seconds)
        {
            return s_startTime.AddSeconds(seconds);
        }
    }
}
