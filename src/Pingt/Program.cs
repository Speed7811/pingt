using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Pingt.Resources;

namespace Pingt
{
    internal static partial class Program
    {
        private const string AppName = "Pingt";
        private static readonly string s_appVersion = System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(Program).Assembly).InformationalVersion;

        private const int MaxParallelPingHosts = 10;

        private const string CrashReportDateTimeFormat = "yyyy-MM-dd HH:mm:ss.fff";

        private const ConsoleColor ColorInfo = ConsoleColor.White;
        private const ConsoleColor ColorOk = ConsoleColor.Green;
        private const ConsoleColor ColorSlow = ConsoleColor.Cyan;
        private const ConsoleColor ColorWarn = ConsoleColor.Yellow;
        private const ConsoleColor ColorFailed = ConsoleColor.Red;

        private const int DefaultResponseTimeout = 4000;
        private const int DefaultTtl = 128;
        private const int DefaultSendBufferSize = 32;

        private const int TtlMin = 1;
        private const int TtlMax = int.MaxValue;

        private const int SendBufferSizeMin = 0;
        private const int SendBufferSizeMax = 65500;

        private const int SlowThresholdMin = 1;
        private const int SlowThresholdMax = int.MaxValue;

        private const int EchoRequestCountMin = 1;
        private const int EchoRequestCountMax = int.MaxValue;

        private const int ResponseTimeoutMin = 1;
        private const int ResponseTimeoutMax = int.MaxValue;

        private const int HelpLineWidth = 79;
        private const int HelpIndent = 4;
        private const int HelpNameWidth = 16;

        private const string ArgResolveHostName = "-a";
        private const string ArgDontFragment = "-f";
        private const string ArgTtl = "-i";
        private const string ArgSendBufferSize = "-l";
        private const string ArgSlowThreshold = "-m";
        private const string ArgEchoRequestCount = "-n";
        private const string ArgOutputFile = "-o";
        private const string ArgStatusChangesOnly = "-q";
        private const string ArgResponseTimeout = "-w";
        private const string ArgForceIPv4 = "-4";
        private const string ArgForceIPv6 = "-6";
        private const string ArgHelpQuestionMark = "/?";
        private const string ArgHelpH = "-h";
        private const string ArgHelpHelp = "--help";
        private const string ArgVersion = "-v";
        private const string ArgTargetName = "target_name";

        private const string RangeDelimiter = "..";
        private const string CountDelimiter = "+";
        private const char TargetDelimiter = ',';

        private enum ArgumentType : int
        {
            ResolveHostName = 0,
            TTL = 1,
            SendBufferSize = 2,
            EchoRequestCount = 3,
            OutputFile = 4,
            ResponseTimeout = 5,
            ForceIPv4 = 6,
            ForceIPv6 = 7,
            Destination = 8,
            DontFragment = 9,
            StatusChangesOnly = 10,
            SlowThreshold = 11
        }

        private enum WaitHandleIndex : byte
        {
            Shutdown = 0,
            PrintStatistics = 1,
            ConsoleTitleTaskShutdown = 2,
            PingReply = 3
        }

        private enum ParentProcessType : byte
        {
            IsWindowsTerminal = 1,
            IsCmd = 2,
            IsExplorer = 3,
            IsOther = 4
        }

        private static StreamWriter s_outputFile;

        private static readonly object s_consoleLock = new object();
        private static int s_statusLineLength;

        public static void Main()
        {
            Encoding outputEncoding;

            if (Console.IsOutputRedirected)
            {
                outputEncoding = ConsoleCodePageEncoding.Create();
            }
            else
            {
                // Encoding.Unicode makes .NET write with WriteConsoleW, so the console code page stays unchanged.
                // Encoding.UTF8 would switch the whole console to code page 65001 and .NET does not restore it on exit,
                // which breaks the redirected output of later runs in Windows PowerShell 5.1.
                Console.OutputEncoding = Encoding.Unicode;
                outputEncoding = new UnicodeEncoding(false, false);
            }

            using (StreamWriter bufferOutput = new StreamWriter(Console.OpenStandardOutput(1024), outputEncoding))
            {
                Console.SetOut(bufferOutput);

                try
                {
                    if (Environment.GetCommandLineArgs().Length == 1)
                    {
                        PrintParameterInfoAndExit();
                    }

                    // Arguments
                    ArgumentCollection args = GetArgs();

                    // TTL (-i)
                    int ttl = DefaultTtl;

                    if (args.IsSet(ArgumentType.TTL))
                    {
                        ttl = (int)args[ArgumentType.TTL];
                    }

                    // Send Buffer (-l)
                    int bytesCount = DefaultSendBufferSize;

                    if (args.IsSet(ArgumentType.SendBufferSize))
                    {
                        bytesCount = (int)args[ArgumentType.SendBufferSize];
                    }

                    // Ping Count (-n)
                    int pingMaxCount = -1;

                    if (args.IsSet(ArgumentType.EchoRequestCount))
                    {
                        pingMaxCount = (int)args[ArgumentType.EchoRequestCount];
                    }

                    // Output Filename (-o)
                    if (args.IsSet(ArgumentType.OutputFile))
                    {
                        var outputFileName = (string)args[ArgumentType.OutputFile];

                        try
                        {
                            var outputFileInfo = new FileInfo(outputFileName);
                            outputFileName = outputFileInfo.FullName;

                            s_outputFile = new StreamWriter(outputFileName, false, Encoding.UTF8);
                        }
                        catch (Exception ex)
                        {
                            PrintParameterInfoAndExit($"{string.Format(Strings.ArgInvalidOptionValue, "-o")} {string.Format(Strings.ArgOutputFileError, ex.Message)}");
                        }

                        WriteLineToOutputFile(string.Join(" ", Environment.GetCommandLineArgs()));
                    }

                    // Timeout (-w)
                    int timeout = DefaultResponseTimeout;

                    if (args.IsSet(ArgumentType.ResponseTimeout))
                    {
                        timeout = (int)args[ArgumentType.ResponseTimeout];
                    }

                    // Destinations
                    List<string> hosts = null;

                    try
                    {
                        hosts = ExpandTargets((List<string>)args[ArgumentType.Destination]);
                    }
                    catch (ParameterException ex)
                    {
                        PrintParameterInfoAndExit(string.Format(Strings.ArgInvalidTargetName, ex.Message));
                    }

                    // Start Terminal Sub-Processes
                    if (hosts.Count > 1)
                    {
                        StartTerminalSubProcesses(hosts.Skip(1), args);
                    }

                    // Name Resolution
                    string destination = hosts[0];
                    System.Net.IPAddress destinationIP = null;
                    bool hostNameResolved = false;

                    // Host name: resolve it to an IP address (with -4 or -6 only an address of this family).
                    if (!System.Net.IPAddress.TryParse(destination, out destinationIP))
                    {
                        try
                        {
                            AddressFamily addressFamily = args.IsSet(ArgumentType.ForceIPv6) ? AddressFamily.InterNetworkV6
                                : args.IsSet(ArgumentType.ForceIPv4) || args.IsSet(ArgumentType.DontFragment) ? AddressFamily.InterNetwork
                                : AddressFamily.Unspecified;
                            System.Net.IPHostEntry dnsHostEntry = HostResolver.GetHostEntry(destination, addressFamily);
                            destinationIP = dnsHostEntry.AddressList.First();

                            destination = dnsHostEntry.HostName; // Because of CNAME-Entries in DNS

                            hostNameResolved = true;
                        }
                        catch (Exception)
                        {
                            PrintParameterInfoAndExit(string.Format(Strings.HostNotFound, destination));
                            return;
                        }
                    }
                    // IP address of the other family, e.g. "-4 2001:db8::1": like ping, it is neither a valid address nor a host name.
                    else if ((args.IsSet(ArgumentType.ForceIPv4) && destinationIP.AddressFamily != AddressFamily.InterNetwork) ||
                             (args.IsSet(ArgumentType.ForceIPv6) && destinationIP.AddressFamily != AddressFamily.InterNetworkV6))
                    {
                        PrintParameterInfoAndExit(string.Format(Strings.HostNotFound, destination));
                        return;
                    }
                    // -a with an IP address: only look up the host name for the output, the given IP address is pinged unchanged (like ping -a).
                    // Without a host name for the address, it is pinged without a name.
                    else if (args.IsSet(ArgumentType.ResolveHostName) && HostResolver.TryGetHostName(destinationIP, out string hostName))
                    {
                        destination = hostName;
                        hostNameResolved = true;
                    }

                    if (args.IsSet(ArgumentType.DontFragment) && destinationIP.AddressFamily != AddressFamily.InterNetwork)
                    {
                        PrintParameterInfoAndExit(Strings.ArgDontFragmentUnsupported);
                        return;
                    }

                    // Ping
                    long countSend = 0;
                    long countReceived = 0;
                    long countLost = 0;
                    var roundTripTimes = new RoundTripTimeStatistics(args.IsSet(ArgumentType.SlowThreshold) ? (int)args[ArgumentType.SlowThreshold] : null);
                    bool isPreviousReplySlow = false;
                    DateTime pingStartTime = DateTime.UtcNow;
                    int pingCount = 0;
                    var pingRanges = new PingRangeCollection(pingStartTime);
                    bool statusChangesOnly = args.IsSet(ArgumentType.StatusChangesOnly);
                    bool showStatusLine = statusChangesOnly && !Console.IsOutputRedirected;

                    var shutdownEvent = new ManualResetEvent(false);
                    var printStatisticsEvent = new AutoResetEvent(false);

                    // Cancellation
                    Console.CancelKeyPress += (object sender, ConsoleCancelEventArgs e) =>
                    {
                        if (e.SpecialKey == ConsoleSpecialKey.ControlC)
                        {
                            shutdownEvent.Set();
                        }
                        else
                        {
                            printStatisticsEvent.Set();
                        }

                        e.Cancel = true;
                    };

                    void RefreshStatusLine()
                    {
                        if (showStatusLine)
                        {
                            WriteStatusLine(() => GetStatusLineText(DateTime.UtcNow.Subtract(pingStartTime), Interlocked.Read(ref countSend), Interlocked.Read(ref countLost), roundTripTimes.SlowCount), shutdownEvent);
                        }
                    }

                    // Console-Title
                    Task consoleTitleTask = Task.Factory.StartNew(() =>
                    {
                        long currentCountSend = 0;
                        long currentCountReceived = 0;
                        long currentCountLost = 0;

                        bool finish = false;
                        while (!finish)
                        {
                            try
                            {
                                currentCountSend = Interlocked.Read(ref countSend);
                                currentCountReceived = Interlocked.Read(ref countReceived);
                                currentCountLost = Interlocked.Read(ref countLost);

                                Console.Title = $"{AppName} {destination} - {currentCountSend}/{currentCountReceived}/{currentCountLost} ({GetPercentageText(currentCountSend, currentCountLost)}) - {GetDurationText(DateTime.UtcNow.Subtract(pingStartTime), false)}";

                                RefreshStatusLine();
                            }
                            finally
                            {
                                if (shutdownEvent.WaitOne(1000))
                                {
                                    finish = true;
                                }
                            }
                        }
                    });

                    // Ping
                    using (Ping ping = new Ping())
                    {
                        // WaitHandles
                        var pingWaitHandles = new WaitHandle[3];
                        pingWaitHandles[(int)WaitHandleIndex.Shutdown] = shutdownEvent;
                        pingWaitHandles[(int)WaitHandleIndex.PrintStatistics] = printStatisticsEvent;
                        pingWaitHandles[(int)WaitHandleIndex.ConsoleTitleTaskShutdown] = ((IAsyncResult)consoleTitleTask).AsyncWaitHandle;

                        var pingExecutionWaitHandles = new WaitHandle[4];
                        pingExecutionWaitHandles[(int)WaitHandleIndex.Shutdown] = shutdownEvent;
                        pingExecutionWaitHandles[(int)WaitHandleIndex.PrintStatistics] = printStatisticsEvent;
                        pingExecutionWaitHandles[(int)WaitHandleIndex.ConsoleTitleTaskShutdown] = ((IAsyncResult)consoleTitleTask).AsyncWaitHandle;

                        if (hostNameResolved)
                        {
                            WriteLine(Environment.NewLine + string.Format(Strings.PingingWithHostName, destination, destinationIP, bytesCount));
                        }
                        else
                        {
                            WriteLine(Environment.NewLine + string.Format(Strings.PingingWithoutHostName, destinationIP, bytesCount));
                        }

                        byte pingDataByte = Encoding.ASCII.GetBytes(".").First();
                        var buffer = new byte[bytesCount];
                        for (int index = 0; index <= bytesCount - 1; index++)
                        {
                            buffer[index] = pingDataByte;
                        }

                        var stopWatch = new Stopwatch();
                        var options = new PingOptions(ttl, args.IsSet(ArgumentType.DontFragment));

                        while (pingMaxCount == -1 || pingCount < pingMaxCount)
                        {
                            // Ping Execution
                            // Ping.Send in its own task instead of SendPingAsync: on Windows a SendPingAsync task only completes
                            // when the ping does (reply or timeout), even with a CancellationToken. WaitAny below therefore also
                            // waits for CTRL+C and CTRL+BREAK and reacts at once, leaving the running ping behind.
                            Task<PingReply> pingTask = Task.Factory.StartNew<PingReply>(() =>
                            {
                                return ping.Send(destinationIP.ToString(), timeout, buffer, options);
                            });
                            pingExecutionWaitHandles[(int)WaitHandleIndex.PingReply] = ((IAsyncResult)pingTask).AsyncWaitHandle;

                            // Handle Execution Events
                            bool waitUntilPingReplyed = true;
                            while (waitUntilPingReplyed)
                            {
                                switch (WaitHandle.WaitAny(pingExecutionWaitHandles))
                                {
                                    case (int)WaitHandleIndex.Shutdown:

                                        PrintStatisticInfo(countSend, countReceived, countLost, roundTripTimes, destinationIP, pingStartTime, pingRanges, true);
                                        Environment.Exit(0);
                                        break;

                                    case (int)WaitHandleIndex.PrintStatistics:

                                        PrintStatisticInfo(countSend, countReceived, countLost, roundTripTimes, destinationIP, pingStartTime, pingRanges, false);
                                        waitUntilPingReplyed = true; // Repeat to wait until Ping replyed
                                        break;

                                    case (int)WaitHandleIndex.ConsoleTitleTaskShutdown:

                                        if (consoleTitleTask.Status == TaskStatus.Faulted)
                                        {
                                            throw consoleTitleTask.Exception;
                                        }
                                        else
                                        {
                                            waitUntilPingReplyed = true; // Repeat to wait until Ping replyed
                                        }
                                        break;

                                    case (int)WaitHandleIndex.PingReply:

                                        waitUntilPingReplyed = false;
                                        Interlocked.Add(ref countSend, 1);

                                        if (pingTask.Status == TaskStatus.Faulted) // Exception in Ping-Task
                                        {
                                            if (pingTask.Exception.InnerException != null && pingTask.Exception.InnerException.GetType() == typeof(PingException))
                                            {
                                                Interlocked.Add(ref countLost, 1);
                                                bool isStatusChange = pingRanges.IncCount(RangeType.Failed);

                                                ConsoleColor consoleColor = ColorWarn;
                                                if (countLost == countSend)
                                                {
                                                    consoleColor = ColorFailed;
                                                }

                                                if (!statusChangesOnly || isStatusChange)
                                                {
                                                    WriteLineWithColor($"[{DateTime.Now.ToString(GetDateTimePattern(true))}] {string.Format(Strings.NoReplyFrom, destinationIP, countSend, Strings.StatusGeneralFailure)}", consoleColor);
                                                }
                                            }
                                            else
                                            {
                                                throw pingTask.Exception;
                                            }
                                        }
                                        else
                                        {
                                            PingReply pingReply = pingTask.Result;

                                            string replyAddress = null;
                                            if (hostNameResolved && pingReply.Address != null)
                                            {
                                                replyAddress = pingReply.Address.IsIPv6LinkLocal
                                                    ? $"{new System.Net.IPAddress(pingReply.Address.GetAddressBytes(), destinationIP.ScopeId)}"
                                                    : $"{pingReply.Address}";
                                            }
                                            else
                                            {
                                                replyAddress = $"{destinationIP.ToString()}";
                                            }

                                            if (pingReply.Status == IPStatus.Success)
                                            {
                                                Interlocked.Add(ref countReceived, 1);

                                                roundTripTimes.Add(pingReply.RoundtripTime);

                                                bool isSlow = roundTripTimes.IsSlow(pingReply.RoundtripTime);
                                                bool isStatusChange = pingRanges.IncCount(RangeType.Success) || isSlow != isPreviousReplySlow;
                                                isPreviousReplySlow = isSlow;

                                                var result = new StringBuilder();
                                                result.Append($"[{DateTime.Now.ToString(GetDateTimePattern(true))}] {string.Format(Strings.ReplyFrom, replyAddress, countSend, pingReply.Buffer.Length)}");

                                                if (pingReply.RoundtripTime < 1)
                                                {
                                                    result.Append(" " + Strings.ReplyTimeBelowOneMillisecond);
                                                }
                                                else
                                                {
                                                    result.Append(" " + string.Format(Strings.ReplyTime, pingReply.RoundtripTime));
                                                }

                                                if (pingReply.Options != null)
                                                {
                                                    result.Append(" " + string.Format(Strings.ReplyTtl, pingReply.Options.Ttl));
                                                }

                                                if (isSlow)
                                                {
                                                    result.Append(" " + Strings.ReplySlow);
                                                }

                                                if (!statusChangesOnly || isStatusChange)
                                                {
                                                    WriteLineWithColor(result.ToString(), isSlow ? ColorSlow : ColorOk);
                                                }
                                            }
                                            else
                                            {
                                                Interlocked.Add(ref countLost, 1);
                                                bool isStatusChange = pingRanges.IncCount(RangeType.Failed);

                                                ConsoleColor consoleColor = ColorWarn;
                                                if (countLost == countSend)
                                                {
                                                    consoleColor = ColorFailed;
                                                }

                                                if (!statusChangesOnly || isStatusChange)
                                                {
                                                    WriteLineWithColor($"[{DateTime.Now.ToString(GetDateTimePattern(true))}] {string.Format(Strings.NoReplyFrom, replyAddress, countSend, GetStatusText(pingReply.Status))}", consoleColor);
                                                }
                                            }
                                        }

                                        RefreshStatusLine();
                                        break;
                                }
                            }

                            if (pingMaxCount > -1) // Avoid an overflow
                            {
                                pingCount += 1;
                            }

                            // Pause
                            stopWatch.Start();

                            int maxPauseTime = 1000;
                            int pauseTime = maxPauseTime;
                            bool waitForPauseTimeReached = true;

                            while (waitForPauseTimeReached)
                            {
                                switch (WaitHandle.WaitAny(pingWaitHandles, pauseTime))
                                {
                                    case (int)WaitHandleIndex.Shutdown:

                                        PrintStatisticInfo(countSend, countReceived, countLost, roundTripTimes, destinationIP, pingStartTime, pingRanges, true);
                                        Environment.ExitCode = 2;
                                        Process.GetCurrentProcess().Kill();
                                        break;

                                    case (int)WaitHandleIndex.ConsoleTitleTaskShutdown:

                                        if (consoleTitleTask.Status == TaskStatus.Faulted)
                                        {
                                            throw consoleTitleTask.Exception;
                                        }
                                        else
                                        {
                                            pauseTime = Math.Max(maxPauseTime - (int)stopWatch.ElapsedMilliseconds, 0);
                                            waitForPauseTimeReached = true; // Repeat Wait for Pause Time reached
                                        }
                                        break;

                                    case (int)WaitHandleIndex.PrintStatistics:

                                        PrintStatisticInfo(countSend, countReceived, countLost, roundTripTimes, destinationIP, pingStartTime, pingRanges, false);

                                        pauseTime = Math.Max(maxPauseTime - (int)stopWatch.ElapsedMilliseconds, 0);
                                        waitForPauseTimeReached = true; // Repeat Wait for Pause Time reached
                                        break;

                                    default:
                                        waitForPauseTimeReached = false;
                                        break;
                                }
                            }

                            stopWatch.Reset();
                        }
                    }

                    // Shutdown Console Title task
                    shutdownEvent.Set();
                    consoleTitleTask.Wait(); // If an exception occurs in the task it will be throwed here

                    // Print Statistics at the end
                    PrintStatisticInfo(countSend, countReceived, countLost, roundTripTimes, destinationIP, pingStartTime, pingRanges, true);
                }
                catch (Exception ex)
                {
                    PrintFatalExceptionAndExit(ex);
                }
                finally
                {
                    if (s_outputFile != null)
                    {
                        s_outputFile.Dispose();
                        s_outputFile = null;
                    }
                }
            }
        }

        private static ArgumentCollection GetArgs()
        {
            var args = new ArgumentCollection();

            int argIndex = 1; // Ersten überspringen

            while (argIndex <= Environment.GetCommandLineArgs().Length - 1)
            {
                string arg = Environment.GetCommandLineArgs()[argIndex];

                switch (arg)
                {
                    case ArgResolveHostName:

                        if (args.IsSet(ArgumentType.ResolveHostName))
                        {
                            PrintParameterInfoAndExit(string.Format(Strings.ArgOptionSpecifiedSeveralTimes, arg));
                        }

                        args.Add(ArgumentType.ResolveHostName);
                        break;

                    case ArgDontFragment:

                        if (args.IsSet(ArgumentType.DontFragment))
                        {
                            PrintParameterInfoAndExit(string.Format(Strings.ArgOptionSpecifiedSeveralTimes, arg));
                        }

                        args.Add(ArgumentType.DontFragment);
                        break;

                    case ArgStatusChangesOnly:

                        if (args.IsSet(ArgumentType.StatusChangesOnly))
                        {
                            PrintParameterInfoAndExit(string.Format(Strings.ArgOptionSpecifiedSeveralTimes, arg));
                        }

                        args.Add(ArgumentType.StatusChangesOnly);
                        break;

                    case ArgTtl:

                        if (args.IsSet(ArgumentType.TTL))
                        {
                            PrintParameterInfoAndExit(string.Format(Strings.ArgOptionSpecifiedSeveralTimes, arg));
                        }

                        if (argIndex + 1 >= Environment.GetCommandLineArgs().Length)
                        {
                            PrintParameterInfoAndExit($"{string.Format(Strings.ArgInvalidOptionValue, arg)} {string.Format(Strings.ArgInvalidRange, TtlMin, TtlMax)}");
                        }

                        int ttl = 0;

                        if (int.TryParse(Environment.GetCommandLineArgs()[argIndex + 1], out ttl) && ttl >= TtlMin && ttl <= TtlMax)
                        {
                            args.Add(ArgumentType.TTL, ttl);
                            argIndex += 1;
                        }
                        else
                        {
                            PrintParameterInfoAndExit($"{string.Format(Strings.ArgInvalidOptionValue, arg)} {string.Format(Strings.ArgInvalidRange, TtlMin, TtlMax)}");
                        }
                        break;

                    case ArgSendBufferSize:

                        if (args.IsSet(ArgumentType.SendBufferSize))
                        {
                            PrintParameterInfoAndExit(string.Format(Strings.ArgOptionSpecifiedSeveralTimes, arg));
                        }

                        if (argIndex + 1 >= Environment.GetCommandLineArgs().Length)
                        {
                            PrintParameterInfoAndExit($"{string.Format(Strings.ArgInvalidOptionValue, arg)} {string.Format(Strings.ArgInvalidRange, SendBufferSizeMin, SendBufferSizeMax)}");
                        }

                        int sendBufferSize = 0;

                        if (int.TryParse(Environment.GetCommandLineArgs()[argIndex + 1], out sendBufferSize) && sendBufferSize >= SendBufferSizeMin && sendBufferSize <= SendBufferSizeMax)
                        {
                            args.Add(ArgumentType.SendBufferSize, sendBufferSize);
                            argIndex += 1;
                        }
                        else
                        {
                            PrintParameterInfoAndExit($"{string.Format(Strings.ArgInvalidOptionValue, arg)} {string.Format(Strings.ArgInvalidRange, SendBufferSizeMin, SendBufferSizeMax)}");
                        }
                        break;

                    case ArgSlowThreshold:

                        if (args.IsSet(ArgumentType.SlowThreshold))
                        {
                            PrintParameterInfoAndExit(string.Format(Strings.ArgOptionSpecifiedSeveralTimes, arg));
                        }

                        if (argIndex + 1 >= Environment.GetCommandLineArgs().Length)
                        {
                            PrintParameterInfoAndExit($"{string.Format(Strings.ArgInvalidOptionValue, arg)} {string.Format(Strings.ArgInvalidRange, SlowThresholdMin, SlowThresholdMax)}");
                        }

                        int slowThreshold = 0;

                        if (int.TryParse(Environment.GetCommandLineArgs()[argIndex + 1], out slowThreshold) && slowThreshold >= SlowThresholdMin && slowThreshold <= SlowThresholdMax)
                        {
                            args.Add(ArgumentType.SlowThreshold, slowThreshold);
                            argIndex += 1;
                        }
                        else
                        {
                            PrintParameterInfoAndExit($"{string.Format(Strings.ArgInvalidOptionValue, arg)} {string.Format(Strings.ArgInvalidRange, SlowThresholdMin, SlowThresholdMax)}");
                        }
                        break;

                    case ArgEchoRequestCount:

                        if (args.IsSet(ArgumentType.EchoRequestCount))
                        {
                            PrintParameterInfoAndExit(string.Format(Strings.ArgOptionSpecifiedSeveralTimes, arg));
                        }

                        if (argIndex + 1 >= Environment.GetCommandLineArgs().Length)
                        {
                            PrintParameterInfoAndExit($"{string.Format(Strings.ArgInvalidOptionValue, arg)} {string.Format(Strings.ArgInvalidRange, EchoRequestCountMin, EchoRequestCountMax)}");
                        }

                        int count = 0;

                        if (int.TryParse(Environment.GetCommandLineArgs()[argIndex + 1], out count) && count >= EchoRequestCountMin && count <= EchoRequestCountMax)
                        {
                            args.Add(ArgumentType.EchoRequestCount, count);
                            argIndex += 1;
                        }
                        else
                        {
                            PrintParameterInfoAndExit($"{string.Format(Strings.ArgInvalidOptionValue, arg)} {string.Format(Strings.ArgInvalidRange, EchoRequestCountMin, EchoRequestCountMax)}");
                        }
                        break;

                    case ArgOutputFile:

                        if (args.IsSet(ArgumentType.OutputFile))
                        {
                            PrintParameterInfoAndExit(string.Format(Strings.ArgOptionSpecifiedSeveralTimes, arg));
                        }

                        if (argIndex + 1 >= Environment.GetCommandLineArgs().Length)
                        {
                            PrintParameterInfoAndExit($"{string.Format(Strings.ArgInvalidOptionValue, arg)} {Strings.ArgUnspecifiedFileName}");
                        }

                        string fileName = Environment.GetCommandLineArgs()[argIndex + 1];

                        if (fileName.StartsWith("-"))
                        {
                            WriteLineWithColor(string.Format(Strings.ArgOutputFileLooksLikeOption, fileName), ColorWarn);
                        }

                        args.Add(ArgumentType.OutputFile, fileName);
                        argIndex += 1;
                        break;

                    case ArgResponseTimeout:

                        if (args.IsSet(ArgumentType.ResponseTimeout))
                        {
                            PrintParameterInfoAndExit(string.Format(Strings.ArgOptionSpecifiedSeveralTimes, arg));
                        }

                        if (argIndex + 1 >= Environment.GetCommandLineArgs().Length)
                        {
                            PrintParameterInfoAndExit($"{string.Format(Strings.ArgInvalidOptionValue, arg)} {string.Format(Strings.ArgInvalidRange, ResponseTimeoutMin, ResponseTimeoutMax)}");
                        }

                        int timeout = 0;

                        if (int.TryParse(Environment.GetCommandLineArgs()[argIndex + 1], out timeout) && timeout >= ResponseTimeoutMin && timeout <= ResponseTimeoutMax)
                        {
                            args.Add(ArgumentType.ResponseTimeout, timeout);
                            argIndex += 1;
                        }
                        else
                        {
                            PrintParameterInfoAndExit($"{string.Format(Strings.ArgInvalidOptionValue, arg)} {string.Format(Strings.ArgInvalidRange, ResponseTimeoutMin, ResponseTimeoutMax)}");
                        }
                        break;

                    case ArgForceIPv4:

                        if (args.IsSet(ArgumentType.ForceIPv4))
                        {
                            PrintParameterInfoAndExit(string.Format(Strings.ArgOptionSpecifiedSeveralTimes, arg));
                        }

                        if (args.IsSet(ArgumentType.ForceIPv6))
                        {
                            PrintParameterInfoAndExit(Strings.ArgForceIPv4Unsupported);
                        }
                        else
                        {
                            args.Add(ArgumentType.ForceIPv4);
                        }
                        break;

                    case ArgForceIPv6:

                        if (args.IsSet(ArgumentType.ForceIPv6))
                        {
                            PrintParameterInfoAndExit(string.Format(Strings.ArgOptionSpecifiedSeveralTimes, arg));
                        }

                        if (args.IsSet(ArgumentType.ForceIPv4))
                        {
                            PrintParameterInfoAndExit(Strings.ArgForceIPv6Unsupported);
                        }
                        else
                        {
                            args.Add(ArgumentType.ForceIPv6);
                        }
                        break;

                    case ArgHelpQuestionMark:
                    case ArgHelpH:
                    case ArgHelpHelp:
                        PrintParameterInfoAndExit();
                        break;

                    case ArgVersion:
                        PrintVersionInfoAndExit();
                        break;

                    default:

                        if (arg.StartsWith("-"))
                        {
                            PrintParameterInfoAndExit(string.Format(Strings.ArgInvalidOption, arg));
                        }
                        else
                        {
                            if (!args.IsSet(ArgumentType.Destination))
                            {
                                args.Add(ArgumentType.Destination, new List<string>());
                            }

                            ((List<string>)args[ArgumentType.Destination]).Add(arg);
                        }
                        break;
                }

                argIndex += 1;
            }

            if (!args.IsSet(ArgumentType.Destination))
            {
                PrintParameterInfoAndExit(string.Format(Strings.ArgInvalidTargetName, Strings.ArgTargetNameMissing));
            }

            return args;
        }

        internal static List<string> ExpandTargets(IEnumerable<string> targetNames)
        {
            var hosts = new List<string>();
            var hostKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string targetName in targetNames.SelectMany(name => name.Split(TargetDelimiter, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
            {
                foreach (string host in ExpandHosts(targetName))
                {
                    string hostKey = System.Net.IPAddress.TryParse(host, out System.Net.IPAddress address) ? address.ToString() : host;

                    if (hostKeys.Add(hostKey))
                    {
                        hosts.Add(host);
                    }
                }
            }

            if (hosts.Count == 0)
            {
                throw new ParameterException(Strings.ArgTargetNameMissing);
            }

            if (hosts.Count > MaxParallelPingHosts)
            {
                throw new ParameterException(string.Format(Strings.TargetsTooMany, MaxParallelPingHosts));
            }

            return hosts;
        }

        internal static List<string> ExpandHosts(string rangePattern)
        {
            var hosts = new List<string>();

            if (rangePattern.Contains(RangeDelimiter)) // Range
            {
                string[] parts = rangePattern.Split(new string[] { RangeDelimiter }, StringSplitOptions.None);
                string startPart = parts[0].Trim();
                string endPart = parts[1].Trim();

                // Check if the start part is an IP
                System.Net.IPAddress startIP = null;
                if (System.Net.IPAddress.TryParse(startPart, out startIP))
                {
                    // IP

                    byte[] startBytes = startIP.GetAddressBytes();
                    System.Net.IPAddress endIP = null;

                    // Endpart: Either a full IP or a partial end part
                    if (IPAddressParser.TryParseStrict(endPart, ref endIP))
                    {
                        hosts.AddRange(GenerateIPRange(startBytes, endIP.GetAddressBytes(), MaxParallelPingHosts, GetScopeId(startIP))); // Full IP
                    }
                    else
                    {
                        // Partial end part
                        switch (startIP.AddressFamily)
                        {
                            case AddressFamily.InterNetwork:
                                {
                                    string patternEndPart = @"^([0-9]+)(\.[0-9]+){0,3}$";
                                    Match matchEndPart = Regex.Match(endPart, patternEndPart);

                                    if (Regex.IsMatch(endPart, patternEndPart))
                                    {
                                        MatchCollection matches = Regex.Matches(endPart, @"[0-9]+");
                                        var endBytes = (byte[])startBytes.Clone();

                                        for (int index = matches.Count - 1; index >= 0; index--)
                                        {
                                            if (!byte.TryParse(matches[index].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out byte value))
                                            {
                                                throw new ParameterException(Strings.RangePatternInvalid);
                                            }

                                            endBytes[endBytes.Length - matches.Count + index] = value;
                                        }

                                        hosts.AddRange(GenerateIPRange(startBytes, endBytes, MaxParallelPingHosts, GetScopeId(startIP)));
                                    }
                                    else
                                    {
                                        throw new ParameterException(Strings.RangePatternInvalid);
                                    }

                                    break;
                                }

                            case AddressFamily.InterNetworkV6:
                                {
                                    string patternEndPart = "^([0-9A-Fa-f]{1,4})(:([0-9A-Fa-f]{1,4})){0,7}$";
                                    Match matchEndPart = Regex.Match(endPart, patternEndPart);

                                    if (Regex.IsMatch(endPart, patternEndPart))
                                    {
                                        // Partial end part: replaces the last blocks of the start address.
                                        // The first block of the end part only replaces the given digits, every further block is complete.
                                        //
                                        //   Input               Start blocks    Mask            End blocks      End address
                                        //   FE80::FFFD..FF      FFFD            00FF            FFFF            FE80::FFFF
                                        //   FE80::1:FFFE..2:1   0001 : FFFE     000F : FFFF     0002 : 0001     FE80::2:1
                                        //
                                        // Per block: end = (start AND NOT mask) OR given, the mask has 4 bits per given digit.
                                        string[] blocks = endPart.Split(':');
                                        var endBytes = (byte[])startBytes.Clone();
                                        int firstBlockIndex = 8 - blocks.Length;

                                        for (int index = 0; index <= blocks.Length - 1; index++)
                                        {
                                            int blockIndex = firstBlockIndex + index;
                                            int startValue = (endBytes[blockIndex * 2] << 8) | endBytes[blockIndex * 2 + 1];
                                            int givenValue = Convert.ToInt32(blocks[index], 16);
                                            int givenDigits = index == 0 ? blocks[index].Length : 4;
                                            int givenMask = (1 << (4 * givenDigits)) - 1; // 1 digit -> 000F, 2 digits -> 00FF, complete block -> FFFF
                                            int blockValue = (startValue & ~givenMask) | givenValue;

                                            endBytes[blockIndex * 2] = (byte)(blockValue >> 8);
                                            endBytes[blockIndex * 2 + 1] = (byte)(blockValue & 0xFF);
                                        }

                                        hosts.AddRange(GenerateIPRange(startBytes, endBytes, MaxParallelPingHosts, GetScopeId(startIP)));
                                    }
                                    else
                                    {
                                        throw new ParameterException(Strings.RangePatternInvalid);
                                    }

                                    break;
                                }
                        }
                    }
                }
                else
                {
                    // Hostname

                    string pattern = @"^(.*?)([0-9]+)\.\.([0-9]+)$";
                    Match match = Regex.Match(rangePattern, pattern);

                    if (match.Success)
                    {
                        string prefix = match.Groups[1].Value;
                        // BigInteger has no upper limit, so even numbers with hundreds of digits are reported as too large instead of overflowing.
                        BigInteger startNum = BigInteger.Parse(match.Groups[2].Value);
                        BigInteger endNum = BigInteger.Parse(match.Groups[3].Value);
                        int width = Math.Max(match.Groups[2].Value.Length, match.Groups[3].Value.Length);

                        BigInteger count = BigInteger.Abs(endNum - startNum) + 1;

                        if (count > MaxParallelPingHosts)
                        {
                            throw new ParameterException(string.Format(Strings.RangeTooLarge, MaxParallelPingHosts));
                        }

                        // Order
                        int step = 1;
                        if (startNum > endNum)
                        {
                            step = -1;
                        }

                        for (BigInteger index = startNum; step > 0 ? index <= endNum : index >= endNum; index += step)
                        {
                            hosts.Add($"{prefix}{index.ToString().PadLeft(width, '0')}");
                        }
                    }
                    else
                    {
                        throw new ParameterException(Strings.RangePatternInvalid);
                    }
                }
            }
            else if (rangePattern.Contains(CountDelimiter)) // Count
            {
                string[] parts = rangePattern.Split(new string[] { CountDelimiter }, StringSplitOptions.None);
                string startPart = parts[0].Trim();
                string endPart = parts[1].Trim();

                System.Net.IPAddress startIP = null;
                if (System.Net.IPAddress.TryParse(startPart, out startIP))
                {
                    // IP

                    string pattern = @"^[0-9]+$";

                    Match match = Regex.Match(endPart, pattern);
                    if (match.Success)
                    {
                        // BigInteger has no upper limit, so even numbers with hundreds of digits are reported as too large instead of overflowing.
                        BigInteger count = BigInteger.Parse(match.Value);

                        if (count + 1 > MaxParallelPingHosts)
                        {
                            throw new ParameterException(string.Format(Strings.CountTooLarge, MaxParallelPingHosts));
                        }

                        hosts.AddRange(GenerateIPRange(startIP.GetAddressBytes(), (int)count, GetScopeId(startIP)));
                    }
                    else
                    {
                        throw new ParameterException(Strings.CountPatternInvalid);
                    }
                }
                else
                {
                    // Hostname

                    string pattern = @"^(.*?)([0-9]+)\+([0-9]+)$";
                    Match match = Regex.Match(rangePattern, pattern);

                    if (match.Success)
                    {
                        string prefix = match.Groups[1].Value;
                        // BigInteger has no upper limit, so even numbers with hundreds of digits are reported as too large instead of overflowing.
                        BigInteger startNum = BigInteger.Parse(match.Groups[2].Value);
                        BigInteger count = BigInteger.Parse(match.Groups[3].Value);
                        int width = match.Groups[2].Value.Length;

                        if (count + 1 > MaxParallelPingHosts)
                        {
                            throw new ParameterException(string.Format(Strings.CountTooLarge, MaxParallelPingHosts));
                        }

                        for (BigInteger index = startNum; index <= startNum + count; index++)
                        {
                            hosts.Add($"{prefix}{index.ToString().PadLeft(width, '0')}");
                        }
                    }
                    else
                    {
                        throw new ParameterException(Strings.CountPatternInvalid);
                    }
                }
            }

            // Fallback: No range pattern detected, just a single host
            if (hosts.Count == 0)
            {
                hosts.Add(rangePattern);
            }

            return hosts;
        }

        private static List<string> GenerateIPRange(byte[] startBytes, byte[] endBytes, int maxCount, long scopeId)
        {
            var result = new List<string>();
            var current = (byte[])startBytes.Clone();

            // Reihenfolge prüfen
            if (CompareBytes(startBytes, endBytes) > 0)
            {
                byte[] tmp = startBytes;
                startBytes = endBytes;
                endBytes = tmp;
                current = (byte[])startBytes.Clone();
            }

            do
            {
                if (result.Count >= maxCount)
                {
                    throw new ParameterException(string.Format(Strings.RangeTooLarge, maxCount));
                }

                result.Add(CreateIPAddress(current, scopeId).ToString());
            }
            while (IncrementIP(ref current) && CompareBytes(current, endBytes) <= 0);

            return result;
        }

        private static List<string> GenerateIPRange(byte[] startBytes, int count, long scopeId)
        {
            var result = new List<string>();
            var current = (byte[])startBytes.Clone();

            for (int index = 0; index <= count; index++)
            {
                result.Add(CreateIPAddress(current, scopeId).ToString());

                if (!IncrementIP(ref current))
                {
                    return result;
                }
            }

            return result;
        }

        private static long GetScopeId(System.Net.IPAddress address)
        {
            return address.AddressFamily == AddressFamily.InterNetworkV6 ? address.ScopeId : 0;
        }

        private static System.Net.IPAddress CreateIPAddress(byte[] bytes, long scopeId)
        {
            return bytes.Length == 16 ? new System.Net.IPAddress(bytes, scopeId) : new System.Net.IPAddress(bytes);
        }

        private static int CompareBytes(byte[] a, byte[] b)
        {
            for (int index = 0; index <= a.Length - 1; index++)
            {
                if (a[index] < b[index]) return -1;
                if (a[index] > b[index]) return 1;
            }

            return 0;
        }

        private static bool IncrementIP(ref byte[] bytes)
        {
            int carry = 1;

            for (int index = bytes.Length - 1; index >= 0; index--)
            {
                int sum = bytes[index] + carry;

                bytes[index] = (byte)(sum & 0xFF);

                carry = sum >> 8;

                if (carry == 0) return true;
            }

            return carry == 0;
        }

        internal static string GetRoundTripTimeText(double? roundTripTime)
        {
            return roundTripTime.HasValue ? Math.Round(roundTripTime.Value, 2, MidpointRounding.AwayFromZero).ToString() + "ms" : Strings.NotAvailable;
        }

        internal static string GetPercentageText(long totalCount, long count)
        {
            double percentage = Math.Round((double)(count * 100) / totalCount, 2, MidpointRounding.AwayFromZero);

            if (double.IsNaN(percentage))
            {
                percentage = 0;
            }

            string format = null;
            if (percentage == 0)
            {
                if (count > 0)
                {
                    percentage = 0.01;
                    format = "<{0:0.00}%";
                }
                else
                {
                    format = "{0:0.##}%";
                }
            }
            else if (percentage == 100 && count < totalCount)
            {
                percentage = 99.99;
                format = ">{0:0.00}%";
            }
            else
            {
                format = "{0:0.00}%";
            }

            return string.Format(format, percentage);
        }

        internal static string GetStatusText(IPStatus status)
        {
            switch (status)
            {
                case IPStatus.Success:
                    throw new NotSupportedException(); // Ist nicht 'Failed'

                case IPStatus.BadDestination:
                    return Strings.StatusBadDestination;

                case IPStatus.BadHeader:
                    return Strings.StatusBadHeader;

                case IPStatus.BadOption:
                    return Strings.StatusBadOption;

                case IPStatus.BadRoute:
                    return Strings.StatusBadRoute;

                case IPStatus.DestinationHostUnreachable:
                    return Strings.StatusDestinationHostUnreachable;

                case IPStatus.DestinationNetworkUnreachable:
                    return Strings.StatusDestinationNetworkUnreachable;

                case IPStatus.DestinationPortUnreachable:
                    return Strings.StatusDestinationPortUnreachable;

                case IPStatus.DestinationProtocolUnreachable:
                    return Strings.StatusDestinationProtocolUnreachable;

                case IPStatus.DestinationScopeMismatch:
                    return Strings.StatusDestinationScopeMismatch;

                case IPStatus.DestinationUnreachable:
                    return Strings.StatusDestinationUnreachable;

                case IPStatus.HardwareError:
                    return Strings.StatusHardwareError;

                case IPStatus.IcmpError:
                    return Strings.StatusIcmpError;

                case IPStatus.NoResources:
                    return Strings.StatusNoResources;

                case IPStatus.PacketTooBig:
                    return Strings.StatusPacketTooBig;

                case IPStatus.ParameterProblem:
                    return Strings.StatusParameterProblem;

                case IPStatus.SourceQuench:
                    return Strings.StatusSourceQuench;

                case IPStatus.TimeExceeded:
                    return Strings.StatusTimeExceeded;

                case IPStatus.TimedOut:
                    return Strings.StatusTimedOut;

                case IPStatus.TtlExpired:
                    return Strings.StatusTtlExpired;

                case IPStatus.TtlReassemblyTimeExceeded:
                    return Strings.StatusTtlReassemblyTimeExceeded;

                case IPStatus.Unknown:
                    return Strings.StatusUnknown;

                case IPStatus.UnrecognizedNextHeader:
                    return Strings.StatusUnrecognizedNextHeader;

                default:
                    return string.Format(Strings.StatusUnknownStatus, status);
            }
        }

        internal static string GetDateTimePattern(bool withDate)
        {
            DateTimeFormatInfo dateTimeFormat = CultureInfo.CurrentCulture.DateTimeFormat;
            string timePattern = new Regex("s+").Replace(dateTimeFormat.LongTimePattern, "$0.fff", 1);

            if (withDate)
            {
                return $"{dateTimeFormat.ShortDatePattern} {timePattern}";
            }
            else
            {
                return timePattern;
            }
        }

        internal static string GetDurationText(TimeSpan duration)
        {
            return GetDurationText(duration, true);
        }

        internal static string GetDurationText(TimeSpan duration, bool withMilliseconds)
        {
            string msFormatString = null;
            if (withMilliseconds)
            {
                msFormatString = @"\.fff";
            }

            if (duration.TotalHours < 24)
            {
                return duration.ToString($@"hh\:mm\:ss{msFormatString}");
            }
            else
            {
                return duration.ToString($@"d\.hh\:mm\:ss{msFormatString}");
            }
        }

        internal static string GetStatusLineText(TimeSpan duration, long countSend, long countLost, long? countSlow)
        {
            return countSlow.HasValue
                ? string.Format(Strings.StatusLineWithSlow, GetDurationText(duration, false), countSend, countLost, countSlow.Value)
                : string.Format(Strings.StatusLine, GetDurationText(duration, false), countSend, countLost);
        }

        private static void PrintFatalExceptionAndExit(Exception ex)
        {
            DateTime now = DateTime.Now;

            WriteToEventLog($"Application: {AppName}.exe{Environment.NewLine}" +
                            $"Version: {s_appVersion}{Environment.NewLine}" +
                            $"Command: {string.Join(" ", Environment.GetCommandLineArgs())}{Environment.NewLine}" +
                            $"Date/Time: {now.ToString(CrashReportDateTimeFormat, CultureInfo.InvariantCulture)} (UTC: {now.ToUniversalTime().ToString(CrashReportDateTimeFormat, CultureInfo.InvariantCulture)}){Environment.NewLine}" +
                            $"{Environment.NewLine}Exception:{Environment.NewLine}" +
                            $"{ex.ToString().Trim()}");

            try
            {
                WriteLineWithColor($"{Environment.NewLine}Oooopppssss... FATAL EXCEPTION OCCURED! Please mail the following information to support@speed-soft.de!{Environment.NewLine}" +
                                   $"{Environment.NewLine}-------------------------------------------------------------------------------------------------------{Environment.NewLine}" +
                                   $"Date/Time:  {now.ToString(CrashReportDateTimeFormat, CultureInfo.InvariantCulture)} (UTC: {now.ToUniversalTime().ToString(CrashReportDateTimeFormat, CultureInfo.InvariantCulture)}){Environment.NewLine}" +
                                   $"Version:    {s_appVersion}{Environment.NewLine}" +
                                   $"Command:    {string.Join(" ", Environment.GetCommandLineArgs())}{Environment.NewLine}" +
                                   $"{Environment.NewLine}Exception:{Environment.NewLine}" +
                                   $"{ex.ToString().Trim()}" +
                                   $"{Environment.NewLine}-------------------------------------------------------------------------------------------------------", ColorFailed);
                WriteLineWithColor($"{Environment.NewLine}:) Thank you! :)", ColorOk);
            }
            catch (IOException) // This can occur when console window will be closing is not accessable (e.g. Shutdown of windows)
            {
                // NOP
            }

            Environment.Exit(1);
        }

        private static void PrintVersionInfoAndExit()
        {
            WriteLine($"v{s_appVersion}");

            Environment.Exit(0);
        }

        private static void PrintParameterInfoAndExit()
        {
            PrintParameterInfoAndExit(null);
        }

        private static void PrintParameterInfoAndExit(string message)
        {
            if (!string.IsNullOrEmpty(message))
            {
                WriteLineWithColor($"{Environment.NewLine}{message}", ColorFailed);
            }

            WriteLine($"{Environment.NewLine}{Strings.HelpUsage} pingt [options] {ArgTargetName}[{RangeDelimiter}range|{CountDelimiter}count] [{ArgTargetName} ...]");
            WriteLine();
            WriteLine(Strings.HelpOptions);
            WriteHelpEntry("-a", Strings.HelpResolveHostName);
            WriteHelpEntry("-f", Strings.HelpDontFragment);
            WriteHelpEntry("-i TTL", Strings.HelpTtl);
            WriteHelpEntry("-l size", Strings.HelpSendBufferSize);
            WriteHelpEntry("-m threshold", Strings.HelpSlowThreshold);
            WriteHelpEntry("-n count", Strings.HelpEchoRequestCount);
            WriteHelpEntry("-o <output_file>", Strings.HelpOutputFile);
            WriteHelpEntry("-q", Strings.HelpStatusChangesOnly);
            WriteHelpEntry("-w timeout", Strings.HelpResponseTimeout);
            WriteHelpEntry("-4", Strings.HelpForceIPv4);
            WriteHelpEntry("-6", Strings.HelpForceIPv6);
            WriteHelpEntry("-v", Strings.HelpVersion);
            WriteHelpEntry("-h, --help, /?", Strings.HelpHelp);
            WriteLine();
            WriteLine(string.Format(Strings.HelpTargetNameModifiers, MaxParallelPingHosts));
            WriteHelpEntry($"{RangeDelimiter}range", Strings.HelpRange);
            WriteLine($"                       host01{RangeDelimiter}03     -> host01, host02, host03");
            WriteLine($"                       192.168.1.1{RangeDelimiter}3 -> 192.168.1.1, 192.168.1.2, 192.168.1.3");
            WriteLine($"                       FE80::FFFD{RangeDelimiter}FF -> FE80::FFFD, FE80::FFFE, FE80::FFFF");
            WriteLine();
            WriteHelpEntry($"{CountDelimiter}count", Strings.HelpCount);
            WriteLine($"                       host01{CountDelimiter}2       -> host01, host02, host03");
            WriteLine($"                       192.168.1.1{CountDelimiter}2  -> 192.168.1.1, 192.168.1.2, 192.168.1.3");
            WriteLine($"                       FE80::FFFD{CountDelimiter}2   -> FE80::FFFD, FE80::FFFE, FE80::FFFF");
            WriteLine();
            WriteLine(string.Format(Strings.HelpMultipleTargets, MaxParallelPingHosts));
            WriteLine($"                       host01 host05{RangeDelimiter}06 -> host01, host05, host06");
            WriteLine($"                       host01{TargetDelimiter}host05{CountDelimiter}1   -> host01, host05, host06");
            WriteLine();
            WriteLine(Strings.HelpKeys);
            WriteHelpEntry(Strings.KeyCtrlBreak, Strings.HelpShowStatistics);
            WriteHelpEntry(Strings.KeyCtrlC, Strings.HelpStopPinging);

            Environment.Exit(0);
        }

        private static void WriteHelpEntry(string name, string description)
        {
            WriteWithColor($"{new string(' ', HelpIndent)}{name.PadRight(HelpNameWidth)} ", ColorInfo);
            WriteLine(WrapHelpText(description, HelpIndent + HelpNameWidth + 1));
        }

        internal static string WrapHelpText(string text, int indent)
        {
            int width = HelpLineWidth - indent;
            var lines = new List<string>();
            var line = new StringBuilder();

            foreach (string word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.Length > 0 && line.Length + 1 + word.Length > width)
                {
                    lines.Add(line.ToString());
                    line.Clear();
                }

                if (line.Length > 0)
                {
                    line.Append(' ');
                }

                line.Append(word);
            }

            lines.Add(line.ToString());

            return string.Join(Environment.NewLine + new string(' ', indent), lines);
        }

        private static void PrintStatisticInfo(long countSend, long countReceived, long countLost, RoundTripTimeStatistics roundTripTimes,
                                               System.Net.IPAddress destinationIP, DateTime pingStartTime, PingRangeCollection pingRanges, bool isFinished)
        {
            if (!(countSend == 0 && countReceived == 0 && countLost == 0))
            {
                WriteLine(Environment.NewLine + string.Format(Strings.StatisticsFor, destinationIP));

                ConsoleColor totalColor = ColorWarn;
                if (countSend == countLost)
                {
                    totalColor = ColorFailed;
                }
                else if (countSend == countReceived)
                {
                    totalColor = ColorOk;
                }

                var statisticsColumns = new List<ConsoleGrid.Column> {
            new ConsoleGrid.Column(Strings.ColumnSent, ConsoleGrid.TextAlignment.Right),
            new ConsoleGrid.Column(Strings.ColumnReceived, ConsoleGrid.TextAlignment.Right),
            new ConsoleGrid.Column(Strings.ColumnLost, ConsoleGrid.TextAlignment.Right),
            new ConsoleGrid.Column(Strings.ColumnRttMin, ConsoleGrid.TextAlignment.Right),
            new ConsoleGrid.Column(Strings.ColumnRttMax, ConsoleGrid.TextAlignment.Right),
            new ConsoleGrid.Column(Strings.ColumnRttAverage, ConsoleGrid.TextAlignment.Right),
            new ConsoleGrid.Column(Strings.ColumnRttMedian, ConsoleGrid.TextAlignment.Right),
            new ConsoleGrid.Column(Strings.ColumnRttPercentile95, ConsoleGrid.TextAlignment.Right),
            new ConsoleGrid.Column(Strings.ColumnRttJitter, ConsoleGrid.TextAlignment.Right)
          };

                var statisticsValues = new List<ConsoleGrid.RowColumnValue> {
                                                new ConsoleGrid.RowColumnValue(Strings.ColumnSent, countSend.ToString()),
                                                new ConsoleGrid.RowColumnValue(Strings.ColumnReceived, countReceived.ToString()),
                                                new ConsoleGrid.RowColumnValue(Strings.ColumnLost, $"{countLost} ({GetPercentageText(countSend, countLost)})"),
                                                new ConsoleGrid.RowColumnValue(Strings.ColumnRttMin, GetRoundTripTimeText(roundTripTimes.Minimum)),
                                                new ConsoleGrid.RowColumnValue(Strings.ColumnRttMax, GetRoundTripTimeText(roundTripTimes.Maximum)),
                                                new ConsoleGrid.RowColumnValue(Strings.ColumnRttAverage, GetRoundTripTimeText(roundTripTimes.Average)),
                                                new ConsoleGrid.RowColumnValue(Strings.ColumnRttMedian, GetRoundTripTimeText(roundTripTimes.Median)),
                                                new ConsoleGrid.RowColumnValue(Strings.ColumnRttPercentile95, GetRoundTripTimeText(roundTripTimes.Percentile95)),
                                                new ConsoleGrid.RowColumnValue(Strings.ColumnRttJitter, GetRoundTripTimeText(roundTripTimes.Jitter))
                                              };

                if (roundTripTimes.SlowCount.HasValue)
                {
                    int slowColumnIndex = statisticsColumns.FindIndex(column => column.Name == Strings.ColumnLost) + 1;

                    statisticsColumns.Insert(slowColumnIndex, new ConsoleGrid.Column(Strings.ColumnSlow, ConsoleGrid.TextAlignment.Right));
                    statisticsValues.Insert(slowColumnIndex, new ConsoleGrid.RowColumnValue(Strings.ColumnSlow, $"{roundTripTimes.SlowCount} ({GetPercentageText(countReceived, roundTripTimes.SlowCount.Value)})"));
                }

                var consoleGridStatistics = new ConsoleGrid(statisticsColumns.ToArray());

                consoleGridStatistics.AddRowLine();
                consoleGridStatistics.AddColumnHeader();
                consoleGridStatistics.AddRowLine();
                consoleGridStatistics.AddRowValues(statisticsValues.ToArray(), totalColor);

                consoleGridStatistics.WriteLinesToConsole();

                WriteLine();

                if (pingRanges.Count() > 0)
                {
                    DateTime pingEndTime = DateTime.UtcNow;

                    string dateTimeFormat = GetDateTimePattern(pingEndTime.Date != pingStartTime.Date);

                    var consoleGridRanges = new ConsoleGrid(new[] {
            new ConsoleGrid.Column(Strings.ColumnRange, ConsoleGrid.TextAlignment.Right),
            new ConsoleGrid.Column(Strings.ColumnStart, ConsoleGrid.TextAlignment.Left),
            new ConsoleGrid.Column(Strings.ColumnFinish, ConsoleGrid.TextAlignment.Left),
            new ConsoleGrid.Column(Strings.ColumnDuration, ConsoleGrid.TextAlignment.Left),
            new ConsoleGrid.Column(Strings.ColumnCount, ConsoleGrid.TextAlignment.Right),
            new ConsoleGrid.Column(Strings.ColumnStatus, ConsoleGrid.TextAlignment.Left)
          });

                    consoleGridRanges.AddRowLine();
                    consoleGridRanges.AddColumnHeader();
                    consoleGridRanges.AddRowLine();

                    for (int index = 0; index <= pingRanges.Count() - 1; index++)
                    {
                        PingRange pingRange = pingRanges.ElementAtOrDefault(index);

                        var rangeText = new StringBuilder();

                        ConsoleColor rangeColor;
                        string status = null;
                        switch (pingRange.RangeType.Value) // RangeType must have an value because this code will only be executed when some ping was received
                        {
                            case RangeType.Success:
                                status = Strings.RangeSuccess;
                                rangeColor = ColorOk;
                                break;
                            case RangeType.Failed:
                                status = Strings.RangeFailed;
                                rangeColor = totalColor;
                                break;
                            default:
                                throw new Exception($"Invalid value '{pingRange.RangeType.Value}' of '{nameof(pingRange.RangeType)}'");
                        }

                        if (!isFinished && index == pingRanges.Count() - 1)
                        {
                            status += " " + Strings.RangeRunning;
                        }

                        consoleGridRanges.AddRowValues(new[] {
                                                new ConsoleGrid.RowColumnValue(Strings.ColumnRange, (index + 1).ToString()),
                                                new ConsoleGrid.RowColumnValue(Strings.ColumnStart, pingRange.StartDate.ToLocalTime().ToString(dateTimeFormat)),
                                                new ConsoleGrid.RowColumnValue(Strings.ColumnFinish, pingRange.EndDate.GetValueOrDefault(pingEndTime).ToLocalTime().ToString(dateTimeFormat)),
                                                new ConsoleGrid.RowColumnValue(Strings.ColumnDuration, GetDurationText(pingRange.EndDate.GetValueOrDefault(pingEndTime).Subtract(pingRange.StartDate))),
                                                new ConsoleGrid.RowColumnValue(Strings.ColumnCount, pingRange.Count.ToString()),
                                                new ConsoleGrid.RowColumnValue(Strings.ColumnStatus, status)
                                              }, rangeColor);
                    }

                    consoleGridRanges.AddRowLine();
                    consoleGridRanges.AddRowValues(new[] {
                                              new ConsoleGrid.RowColumnValue(Strings.ColumnRange, Strings.RangeTotal),
                                              new ConsoleGrid.RowColumnValue(Strings.ColumnStart, pingStartTime.ToLocalTime().ToString(dateTimeFormat)),
                                              new ConsoleGrid.RowColumnValue(Strings.ColumnFinish, pingEndTime.ToLocalTime().ToString(dateTimeFormat)),
                                              new ConsoleGrid.RowColumnValue(Strings.ColumnDuration, GetDurationText(pingEndTime.Subtract(pingStartTime))),
                                              new ConsoleGrid.RowColumnValue(Strings.ColumnCount, pingRanges.TotalCount.ToString())
                                            });

                    consoleGridRanges.WriteLinesToConsole();
                }
            }

            WriteLine();

            if (isFinished)
            {
                WriteLine(Strings.PingFinished);
            }
        }

        #region Terminal Sub-Processes

        private static void StartTerminalSubProcesses(IEnumerable<string> hosts, ArgumentCollection args)
        {
            Process currentProcess = Process.GetCurrentProcess();
            ParentProcessType parentProcessType = GetParentConsoleProcess(currentProcess);

            foreach (string host in hosts)
            {
                // Executable path
                string exePath = currentProcess.MainModule.FileName;

                // Build args
                var exeArgs = new StringBuilder();
                foreach (Argument arg in args)
                {
                    switch (arg.ArgumentType)
                    {
                        case ArgumentType.ResolveHostName:
                            exeArgs.Append($" {ArgResolveHostName}");
                            break;
                        case ArgumentType.DontFragment:
                            exeArgs.Append($" {ArgDontFragment}");
                            break;
                        case ArgumentType.StatusChangesOnly:
                            exeArgs.Append($" {ArgStatusChangesOnly}");
                            break;
                        case ArgumentType.TTL:
                            exeArgs.Append($" {ArgTtl} {Convert.ToString(arg.Value)}");
                            break;
                        case ArgumentType.SendBufferSize:
                            exeArgs.Append($" {ArgSendBufferSize} {Convert.ToString(arg.Value)}");
                            break;
                        case ArgumentType.SlowThreshold:
                            exeArgs.Append($" {ArgSlowThreshold} {Convert.ToString(arg.Value)}");
                            break;
                        case ArgumentType.EchoRequestCount:
                            exeArgs.Append($" {ArgEchoRequestCount} {Convert.ToString(arg.Value)}");
                            break;
                        case ArgumentType.OutputFile:

                            var outputFileInfo = new FileInfo((string)arg.Value);

                            // Sanitize filename
                            string filenameSuffix = host;
                            foreach (char invalidChar in Path.GetInvalidFileNameChars())
                            {
                                filenameSuffix = filenameSuffix.Replace(invalidChar, '_');
                            }

                            var processOutputFile = new FileInfo($"{outputFileInfo.Directory.FullName}\\{outputFileInfo.Name.Substring(0, outputFileInfo.Name.Length - outputFileInfo.Extension.Length)}_{filenameSuffix}{outputFileInfo.Extension}");

                            exeArgs.Append($" {ArgOutputFile} \"{processOutputFile.FullName}\"");

                            break;

                        case ArgumentType.ResponseTimeout:
                            exeArgs.Append($" {ArgResponseTimeout} {Convert.ToString(arg.Value)}");
                            break;
                        case ArgumentType.ForceIPv4:
                            exeArgs.Append($" {ArgForceIPv4}");
                            break;
                        case ArgumentType.ForceIPv6:
                            exeArgs.Append($" {ArgForceIPv6}");
                            break;
                        case ArgumentType.Destination:
                            // NOP - Will be set later
                            break;
                    }
                }

                if (exeArgs.Length > 0)
                {
                    exeArgs.Append(" ");
                }

                // Start process
                try
                {
                    switch (parentProcessType)
                    {
                        case ParentProcessType.IsWindowsTerminal:
                            {
                                var startInfo = new ProcessStartInfo();
                                startInfo.FileName = "wt.exe";
                                startInfo.Arguments = GetWindowsTerminalArguments(GetSubProcessCommandLine(exePath, exeArgs.ToString(), host));
                                startInfo.UseShellExecute = true;
                                Process.Start(startInfo);
                                break;
                            }

                        case ParentProcessType.IsCmd:
                            {
                                var startInfo = new ProcessStartInfo();
                                startInfo.FileName = "cmd.exe";
                                startInfo.Arguments = GetCmdArguments(GetSubProcessCommandLine(exePath, exeArgs.ToString(), host));
                                startInfo.UseShellExecute = true;
                                Process.Start(startInfo);
                                break;
                            }

                        case ParentProcessType.IsExplorer:
                        case ParentProcessType.IsOther:
                            {
                                var startInfo = new ProcessStartInfo();
                                startInfo.FileName = exePath;
                                startInfo.Arguments = $"{exeArgs.ToString()}{host}";
                                startInfo.UseShellExecute = true;
                                Process.Start(startInfo);
                                break;
                            }
                    }

                    Thread.Sleep(100);
                }
                catch (Exception)
                {
                    // Fallback: Start default instance
                    var startInfo = new ProcessStartInfo();
                    startInfo.FileName = exePath;
                    startInfo.Arguments = $"{exeArgs.ToString()}{host}";
                    startInfo.UseShellExecute = true;
                    Process.Start(startInfo);
                }
            }
        }

        internal static string GetSubProcessCommandLine(string exePath, string exeArgs, string host)
        {
            return $"\"{exePath}\" {exeArgs}{host}";
        }

        internal static string GetCmdArguments(string commandLine)
        {
            return $"/k \"{commandLine}\"";
        }

        internal static string GetWindowsTerminalArguments(string commandLine)
        {
            return $"-w 0 nt -p --remain-on-exit cmd /k \"{commandLine.Replace("\"", "\\\"")}\"";
        }

        private static ParentProcessType GetParentConsoleProcess(Process currentProcess)
        {
            var parentProcessNames = new List<string>();
            Dictionary<int, ProcessSnapshotEntry> processes = GetProcessSnapshot();

            int childId = currentProcess.Id;
            DateTime childStartTime = currentProcess.StartTime.ToUniversalTime();

            // While the parent process exists -> get its parent
            while (processes.TryGetValue(childId, out ProcessSnapshotEntry child)
                && processes.TryGetValue(child.ParentProcessId, out ProcessSnapshotEntry parent)
                && TryGetStartTime(child.ParentProcessId, out DateTime parentStartTime)
                && parentStartTime < childStartTime)
            {
                parentProcessNames.Add(parent.ProcessName);

                childId = child.ParentProcessId;
                childStartTime = parentStartTime;
            }

            ParentProcessType result = ParentProcessType.IsOther;
            bool isWindows11 = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);

            foreach (string processName in parentProcessNames)
            {
                if (string.Equals(processName, "WindowsTerminal", StringComparison.OrdinalIgnoreCase))
                {
                    return ParentProcessType.IsWindowsTerminal;
                }
                else if (string.Equals(processName, "cmd", StringComparison.OrdinalIgnoreCase))
                {
                    if (isWindows11)
                    {
                        return ParentProcessType.IsWindowsTerminal;
                    }
                    else
                    {
                        if (result == ParentProcessType.IsOther)
                        {
                            result = ParentProcessType.IsCmd;
                        }
                    }
                }
                else if (string.Equals(processName, "explorer", StringComparison.OrdinalIgnoreCase))
                {
                    if (result != ParentProcessType.IsCmd)
                    {
                        result = ParentProcessType.IsExplorer;
                    }
                }
            }

            return result;
        }

        private static unsafe Dictionary<int, ProcessSnapshotEntry> GetProcessSnapshot()
        {
            var processes = new Dictionary<int, ProcessSnapshotEntry>();

            IntPtr snapshotHandle = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);

            if (snapshotHandle == INVALID_HANDLE_VALUE)
            {
                return processes;
            }

            try
            {
                var processEntry = new ProcessEntry32W();
                processEntry.dwSize = (uint)Marshal.SizeOf<ProcessEntry32W>();

                bool hasEntry = Process32FirstW(snapshotHandle, ref processEntry);
                while (hasEntry)
                {
                    string exeFile = new string((char*)processEntry.szExeFile);

                    processes[(int)processEntry.th32ProcessID] = new ProcessSnapshotEntry((int)processEntry.th32ParentProcessID, Path.GetFileNameWithoutExtension(exeFile));

                    hasEntry = Process32NextW(snapshotHandle, ref processEntry);
                }
            }
            finally
            {
                CloseHandle(snapshotHandle);
            }

            return processes;
        }

        private static bool TryGetStartTime(int processId, out DateTime startTime)
        {
            try
            {
                using Process process = Process.GetProcessById(processId);

                startTime = process.StartTime.ToUniversalTime();

                return true;
            }
            catch (Exception)
            {
                // Parent process has already exited
            }

            startTime = default;

            return false;
        }

        private readonly record struct ProcessSnapshotEntry(int ParentProcessId, string ProcessName);

        private const uint TH32CS_SNAPPROCESS = 0x00000002;
        private static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential)]
        private unsafe struct ProcessEntry32W
        {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ProcessID;
            public UIntPtr th32DefaultHeapID;
            public uint th32ModuleID;
            public uint cntThreads;
            public uint th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            public fixed ushort szExeFile[260];
        }

        [LibraryImport("kernel32.dll", SetLastError = true)]
        private static partial IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool Process32FirstW(IntPtr hSnapshot, ref ProcessEntry32W lppe);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool Process32NextW(IntPtr hSnapshot, ref ProcessEntry32W lppe);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool CloseHandle(IntPtr hObject);

        #endregion

        #region Console Output / Grid

        private static void WriteWithColor(string value, ConsoleColor? consoleColor)
        {
            if (consoleColor == null)
            {
                Console.ResetColor();
                Console.Write(value);
                Console.Out.Flush();
            }
            else
            {
                Console.ForegroundColor = consoleColor.Value;
                Console.Write(value);
                Console.Out.Flush();
                Console.ResetColor();
            }

            WriteToOutputFile(value);
        }

        private static void WriteLine()
        {
            WriteLine(string.Empty);
        }

        private static void WriteLine(string value)
        {
            WriteLineWithColor(value, null);
        }

        private static void WriteLineWithColor(string value, ConsoleColor? consoleColor)
        {
            lock (s_consoleLock)
            {
                ClearStatusLine();

                if (consoleColor == null)
                {
                    Console.ResetColor();
                    Console.WriteLine(value);
                    Console.Out.Flush();
                }
                else
                {
                    Console.ForegroundColor = consoleColor.Value;
                    Console.WriteLine(value);
                    Console.Out.Flush();
                    Console.ResetColor();
                }
            }

            WriteLineToOutputFile(value);
        }

        private static void WriteStatusLine(Func<string> getText, WaitHandle shutdownEvent)
        {
            lock (s_consoleLock)
            {
                if (shutdownEvent.WaitOne(0))
                {
                    return;
                }

                ClearStatusLine();

                string value = getText();
                string visibleValue = value.Substring(0, Math.Min(value.Length, GetStatusLineMaxLength()));

                Console.Write(visibleValue);
                Console.Out.Flush();

                s_statusLineLength = visibleValue.Length;
            }
        }

        private static void ClearStatusLine()
        {
            if (s_statusLineLength > 0)
            {
                Console.Write("\r" + new string(' ', Math.Min(s_statusLineLength, GetStatusLineMaxLength())) + "\r");

                s_statusLineLength = 0;
            }
        }

        private static int GetStatusLineMaxLength()
        {
            return Math.Max(Console.WindowWidth - 1, 0);
        }

        private static void WriteToOutputFile(string value)
        {
            if (s_outputFile != null)
            {
                s_outputFile.Write(value);
                s_outputFile.Flush();
            }
        }

        private static void WriteLineToOutputFile(string value)
        {
            if (s_outputFile != null)
            {
                s_outputFile.Write(value + Environment.NewLine);
                s_outputFile.Flush();
            }
        }

        #endregion

        #region Event Log

        private static void WriteToEventLog(string message)
        {
            const int MaxEventLogText = 31389;
            const string DotSuffix = "...";

            if (!OperatingSystem.IsWindows())
            {
                return;
            }

            using (EventLog eventLog = new EventLog("Application"))
            {
                if (message.Length > MaxEventLogText)
                {
                    message = message.Substring(0, MaxEventLogText - DotSuffix.Length) + DotSuffix;
                }

                eventLog.Source = ".NET Runtime";
                eventLog.WriteEntry(message, EventLogEntryType.Error, 1026);
            }
        }

        #endregion
    }
}
