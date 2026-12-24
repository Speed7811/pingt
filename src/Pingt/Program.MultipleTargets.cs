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
        private const int MaxStartInterval = 10;
        private const int ScreenRefreshInterval = 500;
        private const int KeyCheckInterval = 50;
        private const ConsoleKey ToggleUnreachableTargetsKey = ConsoleKey.H;

        private enum MultipleTargetsWaitHandleIndex : byte
        {
            Shutdown = 0,
            Finished = 1,
            PrintStatistics = 2,
            StatusChange = 3,
            KeyPressed = 4
        }

        private static void PingMultipleTargets(IReadOnlyList<string> hosts, ArgumentCollection args, PingSettings settings)
        {
            DateTime startTime = DateTime.UtcNow;
            List<PingTarget> targets = hosts.Select(host => new PingTarget(host, startTime, settings.SlowThreshold)).ToList();
            var reportedStatusChanges = new ConcurrentQueue<StatusChange>();
            var table = new TargetTable { AcceptsKeys = !Console.IsOutputRedirected && !Console.IsInputRedirected };

            var cancellation = new CancellationTokenSource();
            var shutdownEvent = new ManualResetEvent(false);
            var printStatisticsEvent = new AutoResetEvent(false);
            var statusChangeEvent = new AutoResetEvent(false);
            var keyPressedEvent = new AutoResetEvent(false);
            var pressedKeys = new ConcurrentQueue<ConsoleKey>();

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

            Task pingTask = Task.WhenAll(targets.Select((target, index) => PingTargetAsync(target, hosts[index], GetStartDelay(index, targets.Count), args, settings, ReportStatusChange, cancellation)));

            var waitHandles = new WaitHandle[5];
            waitHandles[(int)MultipleTargetsWaitHandleIndex.Shutdown] = shutdownEvent;
            waitHandles[(int)MultipleTargetsWaitHandleIndex.Finished] = ((IAsyncResult)pingTask).AsyncWaitHandle;
            waitHandles[(int)MultipleTargetsWaitHandleIndex.PrintStatistics] = printStatisticsEvent;
            waitHandles[(int)MultipleTargetsWaitHandleIndex.StatusChange] = statusChangeEvent;
            waitHandles[(int)MultipleTargetsWaitHandleIndex.KeyPressed] = keyPressedEvent;

            if (table.AcceptsKeys)
            {
                _ = WatchKeysAsync(pressedKeys, keyPressedEvent, cancellation.Token);
            }

            bool isFinished = false;

            while (!isFinished)
            {
                RefreshTargets(targets, reportedStatusChanges, startTime, table, screen);

                switch (WaitHandle.WaitAny(waitHandles, ScreenRefreshInterval))
                {
                    case (int)MultipleTargetsWaitHandleIndex.Shutdown:
                    case (int)MultipleTargetsWaitHandleIndex.Finished:

                        isFinished = true;
                        break;

                    case (int)MultipleTargetsWaitHandleIndex.PrintStatistics:

                        screen?.Clear();
                        PrintOutages(targets, startTime, table);
                        break;

                    case (int)MultipleTargetsWaitHandleIndex.KeyPressed:

                        while (pressedKeys.TryDequeue(out ConsoleKey key))
                        {
                            table.HandleKey(key);
                        }

                        break;
                }
            }

            cancellation.Cancel();

            if (pingTask.IsFaulted)
            {
                pingTask.GetAwaiter().GetResult();
            }

            RefreshTargets(targets, reportedStatusChanges, startTime, table, screen);
            screen?.Clear();
            PrintMultipleTargetsStatistics(targets, startTime, table);
        }

        internal static int GetStartDelay(int targetIndex, int targetCount)
        {
            return Math.Min(targetIndex * PingPauseTime / targetCount, targetIndex * MaxStartInterval);
        }

        private static async Task WatchKeysAsync(ConcurrentQueue<ConsoleKey> pressedKeys, EventWaitHandle keyPressedEvent, CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                while (Console.KeyAvailable)
                {
                    pressedKeys.Enqueue(Console.ReadKey(true).Key);
                    keyPressedEvent.Set();
                }

                await Task.Delay(KeyCheckInterval, CancellationToken.None);
            }
        }

        private static async Task PingTargetAsync(PingTarget target, string host, int startDelay, ArgumentCollection args, PingSettings settings, Action<StatusChange> reportStatusChange, CancellationTokenSource cancellation)
        {
            try
            {
                await Task.Delay(startDelay, cancellation.Token);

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

                    DateTime sendTime = DateTime.UtcNow;
                    PingReply reply = await SendPingAsync(ping, address, buffer, options, settings.Timeout);

                    if (cancellation.IsCancellationRequested)
                    {
                        return;
                    }

                    reportStatusChange(reply?.Status == IPStatus.Success
                        ? target.AddReply(reply.RoundtripTime, DateTime.UtcNow)
                        : target.AddLoss(reply == null ? Strings.StatusGeneralFailure : GetStatusText(reply.Status), sendTime, DateTime.UtcNow));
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

        private static void RefreshTargets(IReadOnlyList<PingTarget> targets, ConcurrentQueue<StatusChange> reportedStatusChanges, DateTime startTime, TargetTable table, LiveScreen screen)
        {
            while (reportedStatusChanges.TryDequeue(out StatusChange statusChange))
            {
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

            List<PingTargetSnapshot> snapshots = targets.Select(target => target.GetSnapshot()).ToList();
            DateTime now = DateTime.UtcNow;

            Console.Title = TargetTable.GetTitleText(snapshots, now.Subtract(startTime));

            screen?.Draw((width, height) => table.GetScreenLines(snapshots, startTime, now, width, height));
        }

        private static void PrintMultipleTargetsStatistics(IReadOnlyList<PingTarget> targets, DateTime startTime, TargetTable table)
        {
            List<PingTargetSnapshot> snapshots = targets.Select(target => target.GetSnapshot()).ToList();
            DateTime now = DateTime.UtcNow;

            WriteLine(Environment.NewLine + string.Format(Strings.StatisticsForMultipleTargets, targets.Count, GetDurationText(now.Subtract(startTime), false)));
            WriteLine();
            WriteLines(table.GetTableLines(snapshots, now));
            PrintOutages(targets, startTime, table);
            WriteLine(Environment.NewLine + Strings.PingFinished);
        }

        private static void PrintOutages(IReadOnlyList<PingTarget> targets, DateTime startTime, TargetTable table)
        {
            List<PingTarget> visibleTargets = targets.Where(target => !table.IsHidden(target.GetSnapshot())).ToList();
            int hiddenCount = targets.Count - visibleTargets.Count;

            if (visibleTargets.All(target => target.GetOutages().Count == 0))
            {
                WriteLine(Environment.NewLine + Strings.NoOutages);

                if (hiddenCount > 0)
                {
                    WriteLine(TargetTable.GetHiddenTargetsText(hiddenCount));
                }

                return;
            }

            WriteLine(Environment.NewLine + Strings.OutagesOfMultipleTargets);
            WriteLine();
            WriteLines(TargetTable.GetOutageLines(visibleTargets, hiddenCount, startTime, DateTime.UtcNow));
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
