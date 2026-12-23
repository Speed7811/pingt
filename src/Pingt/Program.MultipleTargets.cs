using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Pingt.Resources;

namespace Pingt
{
    internal static partial class Program
    {
        private const int PingPauseTime = 1000;
        private const int ScreenRefreshInterval = 500;

        private enum MultipleTargetsWaitHandleIndex : byte
        {
            Shutdown = 0,
            Finished = 1,
            PrintStatistics = 2,
            StatusChange = 3
        }

        private static void PingMultipleTargets(IReadOnlyList<string> hosts, ArgumentCollection args, PingSettings settings)
        {
            DateTime startTime = DateTime.UtcNow;
            List<PingTarget> targets = hosts.Select(host => new PingTarget(host, startTime, settings.SlowThreshold)).ToList();
            var reportedStatusChanges = new ConcurrentQueue<StatusChange>();
            var statusChanges = new List<StatusChange>();
            var table = new TargetTable();

            var cancellation = new CancellationTokenSource();
            var shutdownEvent = new ManualResetEvent(false);
            var printStatisticsEvent = new AutoResetEvent(false);
            var statusChangeEvent = new AutoResetEvent(false);

            HandleCancelKeys(shutdownEvent, printStatisticsEvent);

            WriteLine(Environment.NewLine + string.Format(Strings.PingingMultipleTargets, targets.Count, settings.BufferSize));

            using LiveScreen screen = Console.IsOutputRedirected ? null : new LiveScreen();

            void ReportStatusChange(StatusChange statusChange)
            {
                if (statusChange != null)
                {
                    reportedStatusChanges.Enqueue(statusChange);
                    statusChangeEvent.Set();
                }
            }

            Task pingTask = Task.WhenAll(targets.Select((target, index) => PingTargetAsync(target, hosts[index], args, settings, ReportStatusChange, cancellation)));

            var waitHandles = new WaitHandle[4];
            waitHandles[(int)MultipleTargetsWaitHandleIndex.Shutdown] = shutdownEvent;
            waitHandles[(int)MultipleTargetsWaitHandleIndex.Finished] = ((IAsyncResult)pingTask).AsyncWaitHandle;
            waitHandles[(int)MultipleTargetsWaitHandleIndex.PrintStatistics] = printStatisticsEvent;
            waitHandles[(int)MultipleTargetsWaitHandleIndex.StatusChange] = statusChangeEvent;

            bool isFinished = false;

            while (!isFinished)
            {
                RefreshTargets(targets, reportedStatusChanges, statusChanges, startTime, table, screen);

                switch (WaitHandle.WaitAny(waitHandles, ScreenRefreshInterval))
                {
                    case (int)MultipleTargetsWaitHandleIndex.Shutdown:
                    case (int)MultipleTargetsWaitHandleIndex.Finished:

                        isFinished = true;
                        break;

                    case (int)MultipleTargetsWaitHandleIndex.PrintStatistics:

                        screen?.Clear();
                        PrintMultipleTargetsStatistics(targets, startTime, table, false);
                        break;
                }
            }

            cancellation.Cancel();

            if (pingTask.IsFaulted)
            {
                pingTask.GetAwaiter().GetResult();
            }

            RefreshTargets(targets, reportedStatusChanges, statusChanges, startTime, table, screen);
            screen?.Clear();
            PrintMultipleTargetsStatistics(targets, startTime, table, true);
        }

        private static async Task PingTargetAsync(PingTarget target, string host, ArgumentCollection args, PingSettings settings, Action<StatusChange> reportStatusChange, CancellationTokenSource cancellation)
        {
            try
            {
                System.Net.IPAddress address = await Task.Factory.StartNew(() => ResolveTarget(target, host, args), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

                if (address == null)
                {
                    reportStatusChange(target.SetHostNotFound(DateTime.UtcNow));
                    return;
                }

                using var ping = new Ping();
                byte[] buffer = CreatePingBuffer(settings.BufferSize);
                var options = new PingOptions(settings.Ttl, settings.DontFragment);

                for (long count = 0; settings.MaxCount == null || count < settings.MaxCount; count++)
                {
                    if (count > 0)
                    {
                        await Task.Delay(PingPauseTime, cancellation.Token);
                    }

                    PingReply reply = await SendPingAsync(ping, address, buffer, options, settings.Timeout);

                    if (cancellation.IsCancellationRequested)
                    {
                        return;
                    }

                    reportStatusChange(reply?.Status == IPStatus.Success
                        ? target.AddReply(reply.RoundtripTime, DateTime.UtcNow)
                        : target.AddLoss(reply == null ? Strings.StatusGeneralFailure : GetStatusText(reply.Status), DateTime.UtcNow));
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception)
            {
                cancellation.Cancel();
                throw;
            }
        }

        private static async Task<PingReply> SendPingAsync(Ping ping, System.Net.IPAddress address, byte[] buffer, PingOptions options, int timeout)
        {
            try
            {
                return await ping.SendPingAsync(address, timeout, buffer, options);
            }
            catch (PingException)
            {
                return null;
            }
        }

        private static System.Net.IPAddress ResolveTarget(PingTarget target, string host, ArgumentCollection args)
        {
            bool isAddress = System.Net.IPAddress.TryParse(host, out _);

            if (!TryResolveDestination(host, args, out string destination, out System.Net.IPAddress address, out bool hostNameResolved))
            {
                return null;
            }

            target.SetAddress(isAddress && hostNameResolved ? destination : isAddress ? address.ToString() : host, address.ToString());

            return address;
        }

        private static void RefreshTargets(IReadOnlyList<PingTarget> targets, ConcurrentQueue<StatusChange> reportedStatusChanges, List<StatusChange> statusChanges, DateTime startTime, TargetTable table, LiveScreen screen)
        {
            while (reportedStatusChanges.TryDequeue(out StatusChange statusChange))
            {
                statusChanges.Add(statusChange);

                ConsoleLine line = TargetTable.GetStatusChangeLine(statusChange);

                if (screen == null)
                {
                    WriteLineWithColor(line.Text, line.Color);
                }
                else
                {
                    WriteLineToOutputFile(line.Text);
                }
            }

            if (statusChanges.Count > TargetTable.MaxStatusChanges)
            {
                statusChanges.RemoveRange(0, statusChanges.Count - TargetTable.MaxStatusChanges);
            }

            List<PingTargetSnapshot> snapshots = targets.Select(target => target.GetSnapshot()).ToList();
            DateTime now = DateTime.UtcNow;

            Console.Title = $"{AppName} - {TargetTable.GetSummaryText(snapshots)} - {GetDurationText(now.Subtract(startTime), false)}";

            screen?.Draw((width, height) => table.GetScreenLines(snapshots, statusChanges, startTime, now, width, height));
        }

        private static void PrintMultipleTargetsStatistics(IReadOnlyList<PingTarget> targets, DateTime startTime, TargetTable table, bool isFinished)
        {
            List<PingTargetSnapshot> snapshots = targets.Select(target => target.GetSnapshot()).ToList();
            List<Outage> outages = targets.SelectMany(target => target.GetOutages()).ToList();
            DateTime now = DateTime.UtcNow;

            WriteLine(Environment.NewLine + string.Format(Strings.StatisticsForMultipleTargets, targets.Count, GetDurationText(now.Subtract(startTime), false)));
            WriteLine();
            WriteLines(table.GetTableLines(snapshots, now));
            WriteLine();

            if (outages.Count > 0)
            {
                WriteLine(Strings.OutagesOfMultipleTargets);
                WriteLine();
                WriteLines(TargetTable.GetOutageLines(outages, startTime, now));
            }
            else
            {
                WriteLine(Strings.NoOutages);
            }

            if (isFinished)
            {
                WriteLine(Environment.NewLine + Strings.PingFinished);
            }
        }

        private static void WriteLines(IEnumerable<ConsoleLine> lines)
        {
            foreach (ConsoleLine line in lines)
            {
                WriteLineWithColor(line.Text, line.Color);
            }
        }
    }
}
