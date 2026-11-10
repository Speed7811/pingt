using System;
using System.Collections.Generic;
using System.Diagnostics;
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
using Microsoft.Win32;

namespace Pingt
{
    internal static partial class Program
    {
        private const string AppName = "Pingt";
        private static readonly string s_appVersion = System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(Program).Assembly).InformationalVersion;

        private const int MaxParallelPingHosts = 10;

        private const string TimeFormat = "HH:mm:ss.fff";
        private const string DateTimeFormat = "dd.MM.yyyy HH:mm:ss.fff";

        private const ConsoleColor ColorInfo = ConsoleColor.White;
        private const ConsoleColor ColorOk = ConsoleColor.Green;
        private const ConsoleColor ColorWarn = ConsoleColor.Yellow;
        private const ConsoleColor ColorFailed = ConsoleColor.Red;

        private const int DefaultResponseTimeout = 4000;
        private const int DefaultTtl = 128;
        private const int DefaultSendBufferSize = 32;

        private const int TtlMin = 1;
        private const int TtlMax = int.MaxValue;

        private const int SendBufferSizeMin = 0;
        private const int SendBufferSizeMax = 65500;

        private const int EchoRequestCountMin = 1;
        private const int EchoRequestCountMax = int.MaxValue;

        private const int ResponseTimeoutMin = 1;
        private const int ResponseTimeoutMax = int.MaxValue;

        private const string ArgResolveHostName = "-a";
        private const string ArgTtl = "-i";
        private const string ArgSendBufferSize = "-l";
        private const string ArgEchoRequestCount = "-n";
        private const string ArgOutputFile = "-o";
        private const string ArgResponseTimeout = "-w";
        private const string ArgForceIPv4 = "-4";
        private const string ArgForceIPv6 = "-6";
        private const string ArgDebugMode = "-d";
        private const string ArgHelpQuestionMark = "/?";
        private const string ArgHelpH = "-h";
        private const string ArgHelpHelp = "--help";
        private const string ArgVersion = "-v";
        private const string ArgTargetName = "target_name";

        private const string ArgInvalidOption = "Invalid option '{0}'.";
        private const string ArgInvalidOptionValue = "Invalid value for option '{0}'.";
        private const string ArgInvalidRange = "The valid range is between {0} and {1}.";
        private const string ArgInvalidTargetName = "Invalid target_name. {0}";
        private const string ArgUnspecifiedFileName = "File name must be specified.";
        private const string ArgOptionSpecifiedSeveralTimes = "Option '{0}' is specified more than once.";
        private const string ArgOptionTargetNameSpecifiedSeveralTimes = "Option 'target_name' ({0}) is specified more than once.";

        private const string RangePatternInvalid = "Range pattern is invalid.";
        private const string CountPatternInvalid = "Count pattern is invalid.";

        private const string RangeTooLarge = "Range is too large (max. {0} hosts).";
        private const string CountTooLarge = "Count is too large (max. {0} hosts).";

        private const string RangeDelimiter = "..";
        private const string CountDelimiter = "+";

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
            DebugMode = 9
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
        private static bool s_debugMode = false;

        public static void Main()
        {
            Console.OutputEncoding = Encoding.UTF8;

            using (StreamWriter bufferOutput = new StreamWriter(Console.OpenStandardOutput(1024)))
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

                    // Debug Mode (-d)
                    if (args.IsSet(ArgumentType.DebugMode))
                    {
                        s_debugMode = true;
                    }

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
                            PrintParameterInfoAndExit(string.Format(ArgInvalidOptionValue, "-o") + $"Error: {ex.Message}");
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
                        hosts = ExpandHosts((string)args[ArgumentType.Destination]);
                    }
                    catch (ParameterException ex)
                    {
                        PrintParameterInfoAndExit(string.Format(ArgInvalidTargetName, ex.Message));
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
                            HostEntry dnsHostEntry = HostResolver.GetHostEntry(destination, args.IsSet(ArgumentType.ForceIPv6));

                            if (args.IsSet(ArgumentType.ForceIPv4))
                            {
                                destinationIP = dnsHostEntry.AddressList.Where(ipAddress => ipAddress.AddressFamily == global::System.Net.Sockets.AddressFamily.InterNetwork).First();
                            }
                            else if (args.IsSet(ArgumentType.ForceIPv6))
                            {
                                destinationIP = dnsHostEntry.AddressList.Where(ipAddress => ipAddress.AddressFamily == global::System.Net.Sockets.AddressFamily.InterNetworkV6).First();
                            }
                            else
                            {
                                destinationIP = dnsHostEntry.AddressList.First();
                            }

                            destination = dnsHostEntry.HostName; // Because of CNAME-Entries in DNS

                            hostNameResolved = true;
                        }
                        catch (Exception)
                        {
                            PrintParameterInfoAndExit($"Pingt request could not find host \"{destination}\". Please check the name and try again.");
                            return;
                        }
                    }
                    // IP address of the other family, e.g. "-4 2001:db8::1": like ping, it is neither a valid address nor a host name.
                    else if ((args.IsSet(ArgumentType.ForceIPv4) && destinationIP.AddressFamily != AddressFamily.InterNetwork) ||
                             (args.IsSet(ArgumentType.ForceIPv6) && destinationIP.AddressFamily != AddressFamily.InterNetworkV6))
                    {
                        PrintParameterInfoAndExit($"Pingt request could not find host \"{destination}\". Please check the name and try again.");
                        return;
                    }
                    // -a with an IP address: only look up the host name for the output, the given IP address is pinged unchanged (like ping -a).
                    // Without a host name for the address, it is pinged without a name.
                    else if (args.IsSet(ArgumentType.ResolveHostName) && HostResolver.TryGetHostName(destinationIP, out string hostName))
                    {
                        destination = hostName;
                        hostNameResolved = true;
                    }

                    // Ping
                    long countSend = 0;
                    long countReceived = 0;
                    long countLost = 0;
                    long? roundTripTimeMin = null;
                    long? roundTripTimeMax = null;
                    long roundTripTimeSum = 0;
                    DateTime pingStartTime = DateTime.UtcNow;
                    int pingCount = 0;
                    var pingRanges = new PingRangeCollection(pingStartTime);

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

                                Console.Title = $"{AppName} {destination} - {currentCountSend}/{currentCountReceived}/{currentCountLost} ({GetPercentageLossText(currentCountSend, currentCountLost)}) - {GetDurationText(DateTime.UtcNow.Subtract(pingStartTime), false)}";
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
                            WriteLine($"{Environment.NewLine}Pinging {destination} [{destinationIP}] with {bytesCount} bytes of data:");
                        }
                        else
                        {
                            WriteLine($"{Environment.NewLine}Pinging {destinationIP} with {bytesCount} bytes of data");
                        }

                        byte pingDataByte = Encoding.ASCII.GetBytes(".").First();
                        var buffer = new byte[bytesCount];
                        for (int index = 0; index <= bytesCount - 1; index++)
                        {
                            buffer[index] = pingDataByte;
                        }

                        var stopWatch = new Stopwatch();
                        var options = new PingOptions(ttl, false);

                        while (pingMaxCount == -1 || pingCount < pingMaxCount)
                        {
                            // Ping Execution
                            Task<PingReply> pingTask = Task.Factory.StartNew<PingReply>(() => // I don't use the SendPingAsync because the cancellation (CTRL+C) is not immediately when SendPingAsync is used.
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

                                        PrintStatisticInfo(countSend, countReceived, countLost, roundTripTimeMin, roundTripTimeMax, roundTripTimeSum, destinationIP, pingStartTime, pingRanges, true);
                                        Environment.Exit(0);
                                        break;

                                    case (int)WaitHandleIndex.PrintStatistics:

                                        PrintStatisticInfo(countSend, countReceived, countLost, roundTripTimeMin, roundTripTimeMax, roundTripTimeSum, destinationIP, pingStartTime, pingRanges, false);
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
                                                pingRanges.IncCount(RangeType.Failed);

                                                ConsoleColor consoleColor = ColorWarn;
                                                if (countLost == countSend)
                                                {
                                                    consoleColor = ColorFailed;
                                                }

                                                WriteLineWithColor($"[{DateTime.Now.ToString(DateTimeFormat)}] No reply from {destinationIP.ToString()}: seq={countSend} - Failed. General failure.", consoleColor);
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
                                                replyAddress = $"{pingReply.Address}";
                                            }
                                            else
                                            {
                                                replyAddress = $"{destinationIP.ToString()}";
                                            }

                                            if (pingReply.Status == IPStatus.Success)
                                            {
                                                Interlocked.Add(ref countReceived, 1);
                                                pingRanges.IncCount(RangeType.Success);

                                                roundTripTimeMin = Math.Min(roundTripTimeMin.GetValueOrDefault(long.MaxValue), pingReply.RoundtripTime);
                                                roundTripTimeMax = Math.Max(roundTripTimeMax.GetValueOrDefault(long.MinValue), pingReply.RoundtripTime);
                                                roundTripTimeSum += pingReply.RoundtripTime;

                                                var result = new StringBuilder();
                                                result.Append($"[{DateTime.Now.ToString(DateTimeFormat)}] Reply from {replyAddress}: seq={countSend} bytes={pingReply.Buffer.Length}");

                                                if (pingReply.RoundtripTime < 1)
                                                {
                                                    result.Append(" time<1ms");
                                                }
                                                else
                                                {
                                                    result.Append($" time={pingReply.RoundtripTime}ms");
                                                }

                                                if (pingReply.Options != null)
                                                {
                                                    result.Append($" TTL={pingReply.Options.Ttl}");
                                                }

                                                WriteLineWithColor(result.ToString(), ColorOk);
                                            }
                                            else
                                            {
                                                Interlocked.Add(ref countLost, 1);
                                                pingRanges.IncCount(RangeType.Failed);

                                                ConsoleColor consoleColor = ColorWarn;
                                                if (countLost == countSend)
                                                {
                                                    consoleColor = ColorFailed;
                                                }

                                                WriteLineWithColor($"[{DateTime.Now.ToString(DateTimeFormat)}] No reply from {replyAddress}: seq={countSend} - {GetStatusFailedText(pingReply.Status)}", consoleColor);
                                            }
                                        }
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

                                        PrintStatisticInfo(countSend, countReceived, countLost, roundTripTimeMin, roundTripTimeMax, roundTripTimeSum, destinationIP, pingStartTime, pingRanges, true);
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

                                        PrintStatisticInfo(countSend, countReceived, countLost, roundTripTimeMin, roundTripTimeMax, roundTripTimeSum, destinationIP, pingStartTime, pingRanges, false);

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
                    PrintStatisticInfo(countSend, countReceived, countLost, roundTripTimeMin, roundTripTimeMax, roundTripTimeSum, destinationIP, pingStartTime, pingRanges, true);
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

            string destination = null;

            int argIndex = 1; // Ersten überspringen

            while (argIndex <= Environment.GetCommandLineArgs().Length - 1)
            {
                string arg = Environment.GetCommandLineArgs()[argIndex];

                switch (arg)
                {
                    case ArgResolveHostName:

                        if (args.IsSet(ArgumentType.ResolveHostName))
                        {
                            PrintParameterInfoAndExit(string.Format(ArgOptionSpecifiedSeveralTimes, arg));
                        }

                        args.Add(ArgumentType.ResolveHostName);
                        break;

                    case ArgTtl:

                        if (args.IsSet(ArgumentType.TTL))
                        {
                            PrintParameterInfoAndExit(string.Format(ArgOptionSpecifiedSeveralTimes, arg));
                        }

                        if (argIndex + 1 >= Environment.GetCommandLineArgs().Length)
                        {
                            PrintParameterInfoAndExit($"{string.Format(ArgInvalidOptionValue, arg)} {string.Format(ArgInvalidRange, TtlMin, TtlMax)}");
                        }

                        int ttl = 0;

                        if (int.TryParse(Environment.GetCommandLineArgs()[argIndex + 1], out ttl) && ttl >= TtlMin && ttl <= TtlMax)
                        {
                            args.Add(ArgumentType.TTL, ttl);
                            argIndex += 1;
                        }
                        else
                        {
                            PrintParameterInfoAndExit($"{string.Format(ArgInvalidOptionValue, arg)} {string.Format(ArgInvalidRange, TtlMin, TtlMax)}");
                        }
                        break;

                    case ArgSendBufferSize:

                        if (args.IsSet(ArgumentType.SendBufferSize))
                        {
                            PrintParameterInfoAndExit(string.Format(ArgOptionSpecifiedSeveralTimes, arg));
                        }

                        if (argIndex + 1 >= Environment.GetCommandLineArgs().Length)
                        {
                            PrintParameterInfoAndExit($"{string.Format(ArgInvalidOptionValue, arg)} {string.Format(ArgInvalidRange, SendBufferSizeMin, SendBufferSizeMax)}");
                        }

                        int sendBufferSize = 0;

                        if (int.TryParse(Environment.GetCommandLineArgs()[argIndex + 1], out sendBufferSize) && sendBufferSize >= SendBufferSizeMin && sendBufferSize <= SendBufferSizeMax)
                        {
                            args.Add(ArgumentType.SendBufferSize, sendBufferSize);
                            argIndex += 1;
                        }
                        else
                        {
                            PrintParameterInfoAndExit($"{string.Format(ArgInvalidOptionValue, arg)} {string.Format(ArgInvalidRange, SendBufferSizeMin, SendBufferSizeMax)}");
                        }
                        break;

                    case ArgEchoRequestCount:

                        if (args.IsSet(ArgumentType.EchoRequestCount))
                        {
                            PrintParameterInfoAndExit(string.Format(ArgOptionSpecifiedSeveralTimes, arg));
                        }

                        if (argIndex + 1 >= Environment.GetCommandLineArgs().Length)
                        {
                            PrintParameterInfoAndExit($"{string.Format(ArgInvalidOptionValue, arg)} {string.Format(ArgInvalidRange, EchoRequestCountMin, EchoRequestCountMax)}");
                        }

                        int count = 0;

                        if (int.TryParse(Environment.GetCommandLineArgs()[argIndex + 1], out count) && count >= EchoRequestCountMin && count <= EchoRequestCountMax)
                        {
                            args.Add(ArgumentType.EchoRequestCount, count);
                            argIndex += 1;
                        }
                        else
                        {
                            PrintParameterInfoAndExit($"{string.Format(ArgInvalidOptionValue, arg)} {string.Format(ArgInvalidRange, EchoRequestCountMin, EchoRequestCountMax)}");
                        }
                        break;

                    case ArgOutputFile:

                        if (args.IsSet(ArgumentType.OutputFile))
                        {
                            PrintParameterInfoAndExit(string.Format(ArgOptionSpecifiedSeveralTimes, arg));
                        }

                        if (argIndex + 1 >= Environment.GetCommandLineArgs().Length)
                        {
                            PrintParameterInfoAndExit($"{string.Format(ArgInvalidOptionValue, arg)} {ArgUnspecifiedFileName}");
                        }

                        string fileName = Environment.GetCommandLineArgs()[argIndex + 1];

                        if (fileName.StartsWith("-"))
                        {
                            WriteLineWithColor($"Warning: The file name option '{fileName}' looks like a flag.", ColorWarn);
                        }

                        args.Add(ArgumentType.OutputFile, fileName);
                        argIndex += 1;
                        break;

                    case ArgResponseTimeout:

                        if (args.IsSet(ArgumentType.ResponseTimeout))
                        {
                            PrintParameterInfoAndExit(string.Format(ArgOptionSpecifiedSeveralTimes, arg));
                        }

                        if (argIndex + 1 >= Environment.GetCommandLineArgs().Length)
                        {
                            PrintParameterInfoAndExit($"{string.Format(ArgInvalidOptionValue, arg)} {string.Format(ArgInvalidRange, ResponseTimeoutMin, ResponseTimeoutMax)}");
                        }

                        int timeout = 0;

                        if (int.TryParse(Environment.GetCommandLineArgs()[argIndex + 1], out timeout) && timeout >= ResponseTimeoutMin && timeout <= ResponseTimeoutMax)
                        {
                            args.Add(ArgumentType.ResponseTimeout, timeout);
                            argIndex += 1;
                        }
                        else
                        {
                            PrintParameterInfoAndExit($"{string.Format(ArgInvalidOptionValue, arg)} {string.Format(ArgInvalidRange, ResponseTimeoutMin, ResponseTimeoutMax)}");
                        }
                        break;

                    case ArgForceIPv4:

                        if (args.IsSet(ArgumentType.ForceIPv4))
                        {
                            PrintParameterInfoAndExit(string.Format(ArgOptionSpecifiedSeveralTimes, arg));
                        }

                        if (args.IsSet(ArgumentType.ForceIPv6))
                        {
                            PrintParameterInfoAndExit("The option -4 is only supported for IPv4.");
                        }
                        else
                        {
                            args.Add(ArgumentType.ForceIPv4);
                        }
                        break;

                    case ArgForceIPv6:

                        if (args.IsSet(ArgumentType.ForceIPv6))
                        {
                            PrintParameterInfoAndExit(string.Format(ArgOptionSpecifiedSeveralTimes, arg));
                        }

                        if (args.IsSet(ArgumentType.ForceIPv4))
                        {
                            PrintParameterInfoAndExit("The option -6 is only supported for IPv6.");
                        }
                        else
                        {
                            args.Add(ArgumentType.ForceIPv6);
                        }
                        break;

                    case ArgDebugMode:
                        if (!args.IsSet(ArgumentType.DebugMode))
                        {
                            args.Add(ArgumentType.DebugMode);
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
                            PrintParameterInfoAndExit(string.Format(ArgInvalidOption, arg));
                        }
                        else if (args.IsSet(ArgumentType.Destination))
                        {
                            PrintParameterInfoAndExit(string.Format(ArgOptionTargetNameSpecifiedSeveralTimes, (string)args[ArgumentType.Destination] + " " + arg + "..."));
                        }
                        else
                        {
                            args.Add(ArgumentType.Destination, arg);
                        }
                        break;
                }

                argIndex += 1;
            }

            if (!args.IsSet(ArgumentType.Destination))
            {
                PrintParameterInfoAndExit(string.Format(ArgInvalidTargetName, "IP address or host name must be specified."));
            }

            return args;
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
                        hosts.AddRange(GenerateIPRange(startBytes, endIP.GetAddressBytes(), MaxParallelPingHosts)); // Full IP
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
                                                throw new ParameterException(RangePatternInvalid);
                                            }

                                            endBytes[endBytes.Length - matches.Count + index] = value;
                                        }

                                        hosts.AddRange(GenerateIPRange(startBytes, endBytes, MaxParallelPingHosts));
                                    }
                                    else
                                    {
                                        throw new ParameterException(RangePatternInvalid);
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

                                        hosts.AddRange(GenerateIPRange(startBytes, endBytes, MaxParallelPingHosts));
                                    }
                                    else
                                    {
                                        throw new ParameterException(RangePatternInvalid);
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
                            throw new ParameterException(string.Format(RangeTooLarge, MaxParallelPingHosts));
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
                        throw new ParameterException(RangePatternInvalid);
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
                            throw new ParameterException(string.Format(CountTooLarge, MaxParallelPingHosts));
                        }

                        hosts.AddRange(GenerateIPRange(startIP.GetAddressBytes(), (int)count));
                    }
                    else
                    {
                        throw new ParameterException(CountPatternInvalid);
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
                            throw new ParameterException(string.Format(CountTooLarge, MaxParallelPingHosts));
                        }

                        for (BigInteger index = startNum; index <= startNum + count; index++)
                        {
                            hosts.Add($"{prefix}{index.ToString().PadLeft(width, '0')}");
                        }
                    }
                    else
                    {
                        throw new ParameterException(CountPatternInvalid);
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

        private static List<string> GenerateIPRange(byte[] startBytes, byte[] endBytes, int maxCount)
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
                    throw new ParameterException(string.Format(RangeTooLarge, maxCount));
                }

                result.Add(new System.Net.IPAddress(current).ToString());
            }
            while (IncrementIP(ref current) && CompareBytes(current, endBytes) <= 0);

            return result;
        }

        private static List<string> GenerateIPRange(byte[] startBytes, int count)
        {
            var result = new List<string>();
            var current = (byte[])startBytes.Clone();

            for (int index = 0; index <= count; index++)
            {
                result.Add(new System.Net.IPAddress(current).ToString());

                if (!IncrementIP(ref current))
                {
                    return result;
                }
            }

            return result;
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

        private static string GetReplyIPAddress(PingReply pingReply)
        {
            if (pingReply != null && pingReply.Address != null)
            {
                return pingReply.Address.ToString();
            }

            return string.Empty;
        }

        internal static string GetPercentageLossText(long countSend, long countLost)
        {
            double percentageLoss = Math.Round((double)(countLost * 100) / countSend, 2, MidpointRounding.AwayFromZero);

            if (double.IsNaN(percentageLoss))
            {
                percentageLoss = 0;
            }

            string format = null;
            if (percentageLoss == 0)
            {
                if (countLost > 0)
                {
                    percentageLoss = 0.01;
                    format = "<{0:0.00}%";
                }
                else
                {
                    format = "{0:0.##}%";
                }
            }
            else if (percentageLoss == 100 && countLost < countSend)
            {
                percentageLoss = 99.99;
                format = ">{0:0.00}%";
            }
            else
            {
                format = "{0:0.00}%";
            }

            return string.Format(format, percentageLoss);
        }

        private static string GetStatusFailedText(IPStatus status)
        {
            switch (status)
            {
                case IPStatus.Success:
                    throw new NotSupportedException(); // Ist nicht 'Failed'

                case IPStatus.BadDestination:
                    return "Failed (Bad destination)";

                case IPStatus.BadHeader:
                    return "Failed (Invalid ICMP header)";

                case IPStatus.BadOption:
                    return "Failed (Invalid ICMP option)";

                case IPStatus.BadRoute:
                    return "Failed (There is no valid route to destination)";

                case IPStatus.DestinationHostUnreachable:
                    return "Failed (Destination host unreachable)";

                case IPStatus.DestinationNetworkUnreachable:
                    return "Failed (Destination network unreachable)";

                case IPStatus.DestinationPortUnreachable:
                    return "Failed (Destination port unreachable)";

                case IPStatus.DestinationProtocolUnreachable:
                    return "Failed (Destination protocol unreachable)";

                case IPStatus.DestinationScopeMismatch:
                    return "Failed (Destination scope mismatch)";

                case IPStatus.DestinationUnreachable:
                    return "Failed (Destination computer unreachable)";

                case IPStatus.HardwareError:
                    return "Failed (Hardware error)";

                case IPStatus.IcmpError:
                    return "Failed (ICMP error)";

                case IPStatus.NoResources:
                    return "Failed (Insufficient network resources)";

                case IPStatus.PacketTooBig:
                    return "Failed (Packet too big)";

                case IPStatus.ParameterProblem:
                    return "Failed (Parameter problem)";

                case IPStatus.SourceQuench:
                    return "Failed (Source quench)";

                case IPStatus.TimeExceeded:
                    return "Failed (TTL exceeded)";

                case IPStatus.TimedOut:
                    return "Failed (Request timed out)";

                case IPStatus.TtlExpired:
                    return "Failed (TTL expired)";

                case IPStatus.TtlReassemblyTimeExceeded:
                    return "Failed (TTL reassembly time exceeded)";

                case IPStatus.Unknown:
                    return "Failed (Unknown reason)";

                case IPStatus.UnrecognizedNextHeader:
                    return "Failed (Unrecognized next header)";

                default:
                    return $"Failed (Unknown status: {status.ToString()})";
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

            string formattedDuration = null;
            if (duration.TotalHours < 24)
            {
                return duration.ToString($@"hh\:mm\:ss{msFormatString}");
            }
            else
            {
                return duration.ToString($@"d\.hh\:mm\:ss{msFormatString}");
            }
        }

        private static void PrintFatalExceptionAndExit(Exception ex)
        {
            DateTime now = DateTime.Now;

            WriteToEventLog($"Application: {AppName}.exe{Environment.NewLine}" +
                            $"Version: {s_appVersion}{Environment.NewLine}" +
                            $"Command: {string.Join(" ", Environment.GetCommandLineArgs())}{Environment.NewLine}" +
                            $"Date/Time: {now.ToString(DateTimeFormat)} (UTC: {now.ToUniversalTime().ToString(DateTimeFormat)}){Environment.NewLine}" +
                            $"{Environment.NewLine}Exception:{Environment.NewLine}" +
                            $"{ex.ToString().Trim()}");

            try
            {
                WriteLineWithColor($"{Environment.NewLine}Oooopppssss... FATAL EXCEPTION OCCURED! Please mail the following information to support@speed-soft.de!{Environment.NewLine}" +
                                   $"{Environment.NewLine}-------------------------------------------------------------------------------------------------------{Environment.NewLine}" +
                                   $"Date/Time:  {now.ToString(DateTimeFormat)} (UTC: {now.ToUniversalTime().ToString(DateTimeFormat)}){Environment.NewLine}" +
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

            WriteLine($"{Environment.NewLine}Usage: pingt [options] {ArgTargetName}[{RangeDelimiter}range|{CountDelimiter}count]");
            WriteLine();
            WriteLine($"Options:");
            WriteWithColor("    -a               ", ColorInfo);
            WriteLine("Resolve addresses to hostnames.");

            WriteWithColor($"    -i TTL           ", ColorInfo);
            WriteLine($"Time To Live.");
            WriteWithColor($"    -l size          ", ColorInfo);
            WriteLine($"Send buffer size.");
            WriteWithColor($"    -n count         ", ColorInfo);
            WriteLine($"Number of echo requests to send.");
            WriteWithColor($"    -o <output_file> ", ColorInfo);
            WriteLine($"Writes the output to a file. ATTENTION: An existing file will be overwritten without prompting.");
            WriteWithColor($"    -w timeout       ", ColorInfo);
            WriteLine($"Timeout in milliseconds to wait for each reply.");
            WriteWithColor($"    -4               ", ColorInfo);
            WriteLine($"Force using IPv4.");
            WriteWithColor($"    -6               ", ColorInfo);
            WriteLine($"Force using IPv6.");
            WriteWithColor($"    -v               ", ColorInfo);
            WriteLine($"Print version and exit.");
            WriteWithColor($"    -h, --help, /?   ", ColorInfo);
            WriteLine($"Print help and exit.");
            WriteLine();
            WriteLine($"Target name modifiers (optional, choose one, max. {MaxParallelPingHosts} hosts):");
            WriteWithColor($"    {RangeDelimiter}range          ", ColorInfo);
            WriteLine("Ping to multiple hosts using ranges. Examples:");
            WriteLine($"                       host01{RangeDelimiter}03     -> host01, host02, host03");
            WriteLine($"                       192.168.1.1{RangeDelimiter}3 -> 192.168.1.1, 192.168.1.2, 192.168.1.3");
            WriteLine($"                       FE80::FFFD{RangeDelimiter}FF -> FE80::FFFD, FE80::FFFE, FE80::FFFF");
            WriteLine();
            WriteWithColor($"    {CountDelimiter}count           ", ColorInfo);
            WriteLine("Ping to multiple hosts using a count. Examples:");
            WriteLine($"                       host01{CountDelimiter}2       -> host01, host02, host03");
            WriteLine($"                       192.168.1.1{CountDelimiter}2  -> 192.168.1.1, 192.168.1.2, 192.168.1.3");
            WriteLine($"                       FE80::FFFD{CountDelimiter}2   -> FE80::FFFD, FE80::FFFE, FE80::FFFF");
            WriteLine();
            WriteLine("Keys:");
            WriteWithColor("    Ctrl+Break       ", ColorInfo);
            WriteLine("Shows statistics and continue.");
            WriteWithColor("    Ctrl+C           ", ColorInfo);
            WriteLine("Stops pinging.");

            Environment.Exit(0);
        }

        private static void PrintStatisticInfo(long countSend, long countReceived, long countLost, long? roundTripTimeMin, long? roundTripTimeMax, long roundTripTimeSum,
                                               System.Net.IPAddress destinationIP, DateTime pingStartTime, PingRangeCollection pingRanges, bool isFinished)
        {
            if (!(countSend == 0 && countReceived == 0 && countLost == 0))
            {
                WriteLine($"{Environment.NewLine}Ping statistics for {destinationIP}:");

                ConsoleColor totalColor = ColorWarn;
                if (countSend == countLost)
                {
                    totalColor = ColorFailed;
                }
                else if (countSend == countReceived)
                {
                    totalColor = ColorOk;
                }

                var consoleGridStatistics = new ConsoleGrid(new[] {
            new ConsoleGrid.Column("Send", ConsoleGrid.TextAlignment.Right),
            new ConsoleGrid.Column("Received", ConsoleGrid.TextAlignment.Right),
            new ConsoleGrid.Column("Lost", ConsoleGrid.TextAlignment.Right),
            new ConsoleGrid.Column("RTT Min.", ConsoleGrid.TextAlignment.Right),
            new ConsoleGrid.Column("RTT Max.", ConsoleGrid.TextAlignment.Right),
            new ConsoleGrid.Column("RTT Ø", ConsoleGrid.TextAlignment.Right)
          });

                consoleGridStatistics.AddRowLine();
                consoleGridStatistics.AddColumnHeader();
                consoleGridStatistics.AddRowLine();

                consoleGridStatistics.AddRowValues(new[] {
                                                new ConsoleGrid.RowColumnValue("Send", countSend.ToString()),
                                                new ConsoleGrid.RowColumnValue("Received", countReceived.ToString()),
                                                new ConsoleGrid.RowColumnValue("Lost", $"{countLost} ({GetPercentageLossText(countSend, countLost)})"),
                                                new ConsoleGrid.RowColumnValue("RTT Min.", $"{(roundTripTimeMin.HasValue ? roundTripTimeMin.Value.ToString() + "ms" : "n/a")}"),
                                                new ConsoleGrid.RowColumnValue("RTT Max.", $"{(roundTripTimeMax.HasValue ? roundTripTimeMax.Value.ToString() + "ms" : "n/a")}"),
                                                new ConsoleGrid.RowColumnValue("RTT Ø", $"{(countReceived > 0 ? Math.Round((double)roundTripTimeSum / countReceived, 2, MidpointRounding.AwayFromZero).ToString() + "ms" : "n/a")}")
                                              }, totalColor);

                consoleGridStatistics.WriteLinesToConsole();

                WriteLine();

                if (pingRanges.Count() > 0)
                {
                    DateTime pingEndTime = DateTime.UtcNow;

                    string dateTimeFormat = TimeFormat;
                    if (pingEndTime.Date != pingStartTime.Date)
                    {
                        dateTimeFormat = DateTimeFormat;
                    }

                    var consoleGridRanges = new ConsoleGrid(new[] {
            new ConsoleGrid.Column("Range", ConsoleGrid.TextAlignment.Right),
            new ConsoleGrid.Column("Start", ConsoleGrid.TextAlignment.Left),
            new ConsoleGrid.Column("Finish", ConsoleGrid.TextAlignment.Left),
            new ConsoleGrid.Column("Duration", ConsoleGrid.TextAlignment.Left),
            new ConsoleGrid.Column("Count", ConsoleGrid.TextAlignment.Right),
            new ConsoleGrid.Column("Status", ConsoleGrid.TextAlignment.Left)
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
                                status = "Success";
                                rangeColor = ColorOk;
                                break;
                            case RangeType.Failed:
                                status = "Failed";
                                rangeColor = totalColor;
                                break;
                            default:
                                throw new Exception($"Invalid value '{pingRange.RangeType.Value}' of '{nameof(pingRange.RangeType)}'");
                        }

                        if (!isFinished && index == pingRanges.Count() - 1)
                        {
                            status += " (Running)";
                        }

                        consoleGridRanges.AddRowValues(new[] {
                                                new ConsoleGrid.RowColumnValue("Range", (index + 1).ToString()),
                                                new ConsoleGrid.RowColumnValue("Start", pingRange.StartDate.ToLocalTime().ToString(dateTimeFormat)),
                                                new ConsoleGrid.RowColumnValue("Finish", pingRange.EndDate.GetValueOrDefault(pingEndTime).ToLocalTime().ToString(dateTimeFormat)),
                                                new ConsoleGrid.RowColumnValue("Duration", GetDurationText(pingRange.EndDate.GetValueOrDefault(pingEndTime).Subtract(pingRange.StartDate))),
                                                new ConsoleGrid.RowColumnValue("Count", pingRange.Count.ToString()),
                                                new ConsoleGrid.RowColumnValue("Status", status)
                                              }, rangeColor);
                    }

                    consoleGridRanges.AddRowLine();
                    consoleGridRanges.AddRowValues(new[] {
                                              new ConsoleGrid.RowColumnValue("Range", "Total"),
                                              new ConsoleGrid.RowColumnValue("Start", pingStartTime.ToLocalTime().ToString(dateTimeFormat)),
                                              new ConsoleGrid.RowColumnValue("Finish", pingEndTime.ToLocalTime().ToString(dateTimeFormat)),
                                              new ConsoleGrid.RowColumnValue("Duration", GetDurationText(pingEndTime.Subtract(pingStartTime))),
                                              new ConsoleGrid.RowColumnValue("Count", pingRanges.TotalCount.ToString())
                                            });

                    consoleGridRanges.WriteLinesToConsole();
                }
            }

            WriteLine();

            if (isFinished)
            {
                WriteLine("Ping finished");
            }
        }

        #region Terminal Sub-Processes

        private static void StartTerminalSubProcesses(IEnumerable<string> hosts, ArgumentCollection args)
        {
            Process currentProcess = Process.GetCurrentProcess();
            ParentProcessType parentProcessType = GetParentConsoleProcess(currentProcess.Id);
            WriteDebug("ParentProcessType: " + parentProcessType.ToString());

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
                        case ArgumentType.TTL:
                            exeArgs.Append($" {ArgTtl} {Convert.ToString(arg.Value)}");
                            break;
                        case ArgumentType.SendBufferSize:
                            exeArgs.Append($" {ArgSendBufferSize} {Convert.ToString(arg.Value)}");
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
                                startInfo.Arguments = $"-w 0 nt -p --remain-on-exit cmd /k \"{exePath} {exeArgs.ToString()}{host}\"";
                                startInfo.UseShellExecute = true;
                                Process.Start(startInfo);
                                WriteDebug("New Tab in Windows Terminal launched");
                                break;
                            }

                        case ParentProcessType.IsCmd:
                            {
                                var startInfo = new ProcessStartInfo();
                                startInfo.FileName = "cmd.exe";
                                startInfo.Arguments = $"/k \"{exePath} {exeArgs.ToString()}{host}\"";
                                startInfo.UseShellExecute = true;
                                Process.Start(startInfo);
                                WriteDebug("Cmd-Instance started");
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
                                WriteDebug("Pingt-Instance started");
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
                    WriteDebug("Pingt-Instance started (Fallback).");
                }
            }
        }

        private static ParentProcessType GetParentConsoleProcess(int pid)
        {
            var parentProcesses = new List<Process>();

            Process parent = GetParentProcess(pid);

            if (parent == null)
            {
                return default(ParentProcessType);
            }

            WriteDebug($"Parent Process: {parent.ProcessName} (PID: {parent.Id})");

            parentProcesses.Add(parent);

            bool isWindowsTerminal = false;

            // While the parent process exists -> get its parent
            Process lastParent = parent;
            do
            {
                Process nextParent = GetParentProcess(lastParent.Id);
                if (nextParent == null)
                {
                    break;
                }

                if (string.Equals(nextParent.ProcessName, "WindowsTerminal", StringComparison.OrdinalIgnoreCase))
                {
                    isWindowsTerminal = true;
                }

                parentProcesses.Add(nextParent);

                WriteDebug($"Parent Process: {nextParent.ProcessName} (PID: {nextParent.Id})");

                lastParent = nextParent;
            }
            while (true);

            ParentProcessType result = ParentProcessType.IsOther;
            bool? isWindows11 = null;

            foreach (Process process in parentProcesses)
            {
                WriteDebug($"objProcess: " + process.ProcessName);

                if (string.Equals(process.ProcessName, "WindowsTerminal", StringComparison.OrdinalIgnoreCase))
                {
                    WriteDebug($"IsWindowsTerminal");
                    return ParentProcessType.IsWindowsTerminal;
                }
                else if (string.Equals(process.ProcessName, "cmd", StringComparison.OrdinalIgnoreCase))
                {
                    if (isWindows11 == null)
                    {
                        isWindows11 = IsWindows11();
                    }

                    if (isWindows11 == true)
                    {
                        return ParentProcessType.IsWindowsTerminal;
                    }
                    else
                    {
                        if (result == ParentProcessType.IsOther)
                        {
                            result = ParentProcessType.IsCmd;
                            WriteDebug($"IsCmd");
                        }
                    }
                }
                else if (string.Equals(process.ProcessName, "explorer", StringComparison.OrdinalIgnoreCase))
                {
                    if (result != ParentProcessType.IsCmd)
                    {
                        result = ParentProcessType.IsExplorer;
                        WriteDebug($"IsExplorer");
                    }
                }
            }

            return result;
        }

        private static Process GetParentProcess(int pid)
        {
            try
            {
                IntPtr snapshotHandle = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);

                if (snapshotHandle == INVALID_HANDLE_VALUE)
                {
                    return null;
                }

                try
                {
                    var processEntry = new ProcessEntry32W();
                    processEntry.dwSize = (uint)Marshal.SizeOf<ProcessEntry32W>();

                    bool hasEntry = Process32FirstW(snapshotHandle, ref processEntry);
                    while (hasEntry)
                    {
                        if (processEntry.th32ProcessID == (uint)pid)
                        {
                            var parentId = (int)processEntry.th32ParentProcessID;

                            return Process.GetProcessById(parentId);
                        }

                        hasEntry = Process32NextW(snapshotHandle, ref processEntry);
                    }
                }
                finally
                {
                    CloseHandle(snapshotHandle);
                }
            }
            catch (Exception)
            {
                // Parent process has already exited
            }

            return null;
        }

        private static bool IsWindows11()
        {
            RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", false);
            string productName = key.GetValue("ProductName").ToString();
            string currentBuild = key.GetValue("CurrentBuildNumber").ToString();

            WriteDebug("ProductName: " + productName);
            WriteDebug("Build: " + currentBuild);

            if (productName.Contains("Windows 11") || int.Parse(currentBuild) >= 22000)
            {
                return true;
                WriteDebug("OS is Windows 11");
            }
            else
            {
                return false;
                WriteDebug("OS is not Windows 11");
            }
        }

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

        private static void WriteDebug(string value)
        {
            if (s_debugMode)
            {
                Console.WriteLine(value);
            }
        }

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

            WriteLineToOutputFile(value);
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
