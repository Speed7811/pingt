using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace pingt
{
  internal static partial class pingt
  {

    private const string APP_NAME = "Pingt";
    private static readonly string APP_VERSION = System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(pingt).Assembly).InformationalVersion;

    private const int MAX_PARALLEL_PING_HOSTS = 10;

    private const string TIME_FORMAT = "HH:mm:ss.fff";
    private const string DATETIME_FORMAT = "dd.MM.yyyy HH:mm:ss.fff";

    private const ConsoleColor COLOR_INFO = ConsoleColor.White;
    private const ConsoleColor COLOR_OK = ConsoleColor.Green;
    private const ConsoleColor COLOR_WARN = ConsoleColor.Yellow;
    private const ConsoleColor COLOR_FAILED = ConsoleColor.Red;

    private const int DEFAULT_RESPONSE_TIMEOUT = 4000;
    private const int DEFAULT_TTL = 128;
    private const int DEFAULT_SENDBUFFER_SIZE = 32;

    private const int TTL_MIN = 1;
    private const int TTL_MAX = int.MaxValue;

    private const int SENDBUFFER_SIZE_MIN = 0;
    private const int SENDBUFFER_SIZE_MAX = 65500;

    private const int ECHO_REQUEST_COUNT_MIN = 1;
    private const int ECHO_REQUEST_COUNT_MAX = int.MaxValue;

    private const int RESPONSE_TIMEOUT_MIN = 1;
    private const int RESPONSE_TIMEOUT_MAX = int.MaxValue;

    private const string ARG_RESOLVE_HOSTNAME = "-a";
    private const string ARG_TTL = "-i";
    private const string ARG_SENDBUFFERSIZE = "-l";
    private const string ARG_ECHOREQUESTCOUNT = "-n";
    private const string ARG_OUTPUTFILE = "-o";
    private const string ARG_RESPONSETIMEOUT = "-w";
    private const string ARG_FORCE_IPV4 = "-4";
    private const string ARG_FORCE_IPV6 = "-6";
    private const string ARG_DEBUG_MODE = "-d";
    private const string ARG_HELP_QUESTIONMARK = "/?";
    private const string ARG_HELP_H = "-h";
    private const string ARG_HELP_HELP = "--help";
    private const string ARG_VERSION = "-v";
    private const string ARG_TARGET_NAME = "target_name";

    private const string ARG_INVALID_OPTION = "Invalid option '{0}'.";
    private const string ARG_INVALID_OPTION_VALUE = "Invalid value for option '{0}'.";
    private const string ARG_INVALID_RANGE = "The valid range is between {0} and {1}.";
    private const string ARG_INVALID_TARGET_NAME = "Invalid target_name. {0}";
    private const string ARG_UNSPECIFIED_FILENAME = "File name must be specified.";
    private const string ARG_OPTION_SPECIFIED_SEVERAL_TIMES = "Option '{0}' is specified more than once.";
    private const string ARG_OPTION_TARGET_NAME_SPECIFIED_SEVERAL_TIMES = "Option 'target_name' ({0}) is specified more than once.";

    private const string RANGE_PATTERN_INVALID = "Range pattern is invalid.";
    private const string COUNT_PATTERN_INVALID = "Count pattern is invalid.";

    private const string RANGE_TOO_LARGE = "Range is too large (max. {0} hosts).";
    private const string COUNT_TOO_LARGE = "Count is too large (max. {0} hosts).";

    private const string RANGE_DELIMITER = "..";
    private const string COUNT_DELIMITER = "+";

    private enum enumArgument : int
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

    private enum enumWaitHandles : byte
    {
      Shutdown = 0,
      PrintStatistics = 1,
      ConsoleTitleTaskShutdown = 2,
      PingReply = 3
    }

    private enum enumParentProcessType : byte
    {
      IsWindowsTerminal = 1,
      IsCmd = 2,
      IsExplorer = 3,
      IsOther = 4
    }

    private static StreamWriter mobjOutputFile;
    private static bool mblnDebugMode = false;

    public static void Main()
    {

      Console.OutputEncoding = Encoding.UTF8;

      using (StreamWriter objBufferOutput = new StreamWriter(Console.OpenStandardOutput(1024)))
      {
        Console.SetOut(objBufferOutput);

        try
        {

          if (Environment.GetCommandLineArgs().Length == 1)
          {
            PrintParameterInfoAndExit();
          }


          // Arguments
          clsArguments objArgs = GetArgs();

          // Debug Mode (-d)
          if (objArgs.IsSet(enumArgument.DebugMode))
          {
            mblnDebugMode = true;
          }

          // TTL (-i)
          int intTTL = DEFAULT_TTL;

          if (objArgs.IsSet(enumArgument.TTL))
          {
            intTTL = (int)objArgs[enumArgument.TTL];
          }

          // Send Buffer (-l)
          int intBytesCount = DEFAULT_SENDBUFFER_SIZE;

          if (objArgs.IsSet(enumArgument.SendBufferSize))
          {
            intBytesCount = (int)objArgs[enumArgument.SendBufferSize];
          }

          // Ping Count (-n)
          int intPingMaxCount = -1;

          if (objArgs.IsSet(enumArgument.EchoRequestCount))
          {
            intPingMaxCount = (int)objArgs[enumArgument.EchoRequestCount];
          }

          // Output Filename (-o)
          if (objArgs.IsSet(enumArgument.OutputFile))
          {

            string strOutputFileName = (string)objArgs[enumArgument.OutputFile];

            try
            {
              FileInfo objOutputFileInfo = new FileInfo(strOutputFileName);
              strOutputFileName = objOutputFileInfo.FullName;

              mobjOutputFile = new StreamWriter(strOutputFileName, false, Encoding.UTF8);
            }
            catch (Exception ex)
            {
              PrintParameterInfoAndExit(string.Format(ARG_INVALID_OPTION_VALUE, "-o") + $"Error: {ex.Message}");
            }

            WriteLineToOutputFile(string.Join(" ", Environment.GetCommandLineArgs()));
          }

          // Timeout (-w)
          int intTimeout = DEFAULT_RESPONSE_TIMEOUT;

          if (objArgs.IsSet(enumArgument.ResponseTimeout))
          {
            intTimeout = (int)objArgs[enumArgument.ResponseTimeout];
          }

          // Destinations
          List<string> objHosts = null;

          try
          {
            objHosts = ExpandHosts((string)objArgs[enumArgument.Destination]);
          }
          catch (clsParameterException ex)
          {
            PrintParameterInfoAndExit(string.Format(ARG_INVALID_TARGET_NAME, ex.Message));
          }


          // Start Terminal Sub-Processes
          if (objHosts.Count > 1)
          {
            StartTerminalSubProcesses(objHosts.Skip(1), objArgs);
          }


          // Name Resolution
          string strDestination = objHosts[0];
          System.Net.IPAddress objDestinationIP = null;
          bool blnHostNameResolved = false;


          if (!System.Net.IPAddress.TryParse(strDestination, out objDestinationIP) ||
            objArgs.IsSet(enumArgument.ResolveHostName) ||
            (objArgs.IsSet(enumArgument.ForceIPv4) && objDestinationIP.AddressFamily != AddressFamily.InterNetwork) ||
            (objArgs.IsSet(enumArgument.ForceIPv6) && objDestinationIP.AddressFamily != AddressFamily.InterNetworkV6))
          {
            try
            {

              IPHostEntry objDNSHostEntry = Dns.GetHostEntry(strDestination, objArgs.IsSet(enumArgument.ForceIPv6));

              if (objArgs.IsSet(enumArgument.ForceIPv4))
              {
                objDestinationIP = objDNSHostEntry.AddressList.Where(objIPAddress => objIPAddress.AddressFamily == global::System.Net.Sockets.AddressFamily.InterNetwork).First();
              }
              else if (objArgs.IsSet(enumArgument.ForceIPv6))
              {
                objDestinationIP = objDNSHostEntry.AddressList.Where(objIPAddress => objIPAddress.AddressFamily == global::System.Net.Sockets.AddressFamily.InterNetworkV6).First();
              }
              else
              {
                objDestinationIP = objDNSHostEntry.AddressList.First();
              }

              strDestination = objDNSHostEntry.HostName; // Because of CNAME-Entries in DNS

              blnHostNameResolved = true;

            }
            catch (Exception)
            {

              if (!objArgs.IsSet(enumArgument.ResolveHostName))
              {
                PrintParameterInfoAndExit($"Pingt request could not find host \"{strDestination}\". Please check the name and try again.");
                return;
              }

            }
          }



          // Ping
          long intCountSend = 0;
          long intCountReceived = 0;
          long intCountLost = 0;
          long? intRoundTripTimeMin = null;
          long? intRoundTripTimeMax = null;
          long intRoundTripTimeSum = 0;
          DateTime dtmPingStartTime = DateTime.UtcNow;
          int intPingCount = 0;
          clsPingRanges objPingRanges = new clsPingRanges(dtmPingStartTime);

          ManualResetEvent objShutdownEvent = new ManualResetEvent(false);
          AutoResetEvent objPrintStatisticsEvent = new AutoResetEvent(false);


          // Cancellation
          Console.CancelKeyPress += (object sender, ConsoleCancelEventArgs e) =>
          {

            if (e.SpecialKey == ConsoleSpecialKey.ControlC)
            {
              objShutdownEvent.Set();
            }
            else
            {
              objPrintStatisticsEvent.Set();
            }

            e.Cancel = true;

          };


          // Console-Title
          Task objConsoleTitleTask = Task.Factory.StartNew(() =>
          {

            long intCurrentCountSend = 0;
            long intCurrentCountReceived = 0;
            long intCurrentCountLost = 0;

            bool blnFinish = false;
            while (!blnFinish)
            {
              try
              {

                intCurrentCountSend = Interlocked.Read(ref intCountSend);
                intCurrentCountReceived = Interlocked.Read(ref intCountReceived);
                intCurrentCountLost = Interlocked.Read(ref intCountLost);

                Console.Title = $"{APP_NAME} {strDestination} - {intCurrentCountSend}/{intCurrentCountReceived}/{intCurrentCountLost} ({GetPercentageLossText(intCurrentCountSend, intCurrentCountLost)}) - {GetDurationText(DateTime.UtcNow.Subtract(dtmPingStartTime), false)}";

              }
              finally
              {
                if (objShutdownEvent.WaitOne(1000))
                {
                  blnFinish = true;
                }
              }

            }

          });


          // Ping
          using (Ping objPing = new Ping())
          {

            // WaitHandles
            WaitHandle[] objPingWaitHandles = new WaitHandle[3];
            objPingWaitHandles[(int)enumWaitHandles.Shutdown] = objShutdownEvent;
            objPingWaitHandles[(int)enumWaitHandles.PrintStatistics] = objPrintStatisticsEvent;
            objPingWaitHandles[(int)enumWaitHandles.ConsoleTitleTaskShutdown] = ((IAsyncResult)objConsoleTitleTask).AsyncWaitHandle;

            WaitHandle[] objPingExecutionWaitHandles = new WaitHandle[4];
            objPingExecutionWaitHandles[(int)enumWaitHandles.Shutdown] = objShutdownEvent;
            objPingExecutionWaitHandles[(int)enumWaitHandles.PrintStatistics] = objPrintStatisticsEvent;
            objPingExecutionWaitHandles[(int)enumWaitHandles.ConsoleTitleTaskShutdown] = ((IAsyncResult)objConsoleTitleTask).AsyncWaitHandle;


            if (blnHostNameResolved)
            {
              WriteLine($"{Environment.NewLine}Pinging {strDestination} [{objDestinationIP}] with {intBytesCount} bytes of data:");
            }
            else
            {
              WriteLine($"{Environment.NewLine}Pinging {objDestinationIP} with {intBytesCount} bytes of data");
            }

            byte objPingDataByte = Encoding.ASCII.GetBytes(".").First();
            byte[] objBuffer = new byte[intBytesCount];
            for (int intIndex = 0; intIndex <= intBytesCount - 1; intIndex++)
            {
              objBuffer[intIndex] = objPingDataByte;
            }

            Stopwatch objStopWatch = new Stopwatch();
            PingOptions objOptions = new PingOptions(intTTL, false);

            while (intPingMaxCount == -1 || intPingCount < intPingMaxCount)
            {


              // Ping Execution
              Task<PingReply> objPingTask = Task.Factory.StartNew<PingReply>(() => // I don't use the SendPingAsync because the cancellation (CTRL+C) is not immediately when SendPingAsync is used.
              {
                return objPing.Send(objDestinationIP.ToString(), intTimeout, objBuffer, objOptions);
              });
              objPingExecutionWaitHandles[(int)enumWaitHandles.PingReply] = ((IAsyncResult)objPingTask).AsyncWaitHandle;


              // Handle Execution Events
              bool blnWaitUntilPingReplyed = true;
              while (blnWaitUntilPingReplyed)
              {

                switch (WaitHandle.WaitAny(objPingExecutionWaitHandles))
                {
                  case (int)enumWaitHandles.Shutdown:

                    PrintStatisticInfo(intCountSend, intCountReceived, intCountLost, intRoundTripTimeMin, intRoundTripTimeMax, intRoundTripTimeSum, objDestinationIP, dtmPingStartTime, objPingRanges, true);
                    Environment.Exit(0);
                    break;

                  case (int)enumWaitHandles.PrintStatistics:

                    PrintStatisticInfo(intCountSend, intCountReceived, intCountLost, intRoundTripTimeMin, intRoundTripTimeMax, intRoundTripTimeSum, objDestinationIP, dtmPingStartTime, objPingRanges, false);
                    blnWaitUntilPingReplyed = true; // Repeat to wait until Ping replyed
                    break;

                  case (int)enumWaitHandles.ConsoleTitleTaskShutdown:

                    if (objConsoleTitleTask.Status == TaskStatus.Faulted)
                    {
                      throw objConsoleTitleTask.Exception;
                    }
                    else
                    {
                      blnWaitUntilPingReplyed = true; // Repeat to wait until Ping replyed
                    }
                    break;

                  case (int)enumWaitHandles.PingReply:

                    blnWaitUntilPingReplyed = false;
                    Interlocked.Add(ref intCountSend, 1);

                    if (objPingTask.Status == TaskStatus.Faulted) // Exception in Ping-Task
                    {

                      if (objPingTask.Exception.InnerException != null && objPingTask.Exception.InnerException.GetType() == typeof(PingException))
                      {

                        Interlocked.Add(ref intCountLost, 1);
                        objPingRanges.IncCount(enumRangeType.Failed);

                        ConsoleColor intConsoleColor = COLOR_WARN;
                        if (intCountLost == intCountSend)
                        {
                          intConsoleColor = COLOR_FAILED;
                        }

                        WriteLineWithColor($"[{DateTime.Now.ToString(DATETIME_FORMAT)}] No reply from {objDestinationIP.ToString()}: seq={intCountSend} - Failed. General failure.", intConsoleColor);

                      }
                      else
                      {
                        throw objPingTask.Exception;
                      }

                    }
                    else
                    {

                      PingReply objPingReply = objPingTask.Result;

                      string strReplyAddress = null;
                      if (blnHostNameResolved && objPingReply.Address != null)
                      {
                        strReplyAddress = $"{objPingReply.Address}";
                      }
                      else
                      {
                        strReplyAddress = $"{objDestinationIP.ToString()}";
                      }


                      if (objPingReply.Status == IPStatus.Success)
                      {

                        Interlocked.Add(ref intCountReceived, 1);
                        objPingRanges.IncCount(enumRangeType.Success);

                        intRoundTripTimeMin = Math.Min(intRoundTripTimeMin.GetValueOrDefault(long.MaxValue), objPingReply.RoundtripTime);
                        intRoundTripTimeMax = Math.Max(intRoundTripTimeMax.GetValueOrDefault(long.MinValue), objPingReply.RoundtripTime);
                        intRoundTripTimeSum += objPingReply.RoundtripTime;

                        StringBuilder objResult = new StringBuilder();
                        objResult.Append($"[{DateTime.Now.ToString(DATETIME_FORMAT)}] Reply from {strReplyAddress}: seq={intCountSend} bytes={objPingReply.Buffer.Length}");


                        if (objPingReply.RoundtripTime < 1)
                        {
                          objResult.Append(" time<1ms");
                        }
                        else
                        {
                          objResult.Append($" time={objPingReply.RoundtripTime}ms");
                        }

                        if (objPingReply.Options != null)
                        {
                          objResult.Append($" TTL={objPingReply.Options.Ttl}");
                        }

                        WriteLineWithColor(objResult.ToString(), COLOR_OK);

                      }
                      else
                      {

                        Interlocked.Add(ref intCountLost, 1);
                        objPingRanges.IncCount(enumRangeType.Failed);

                        ConsoleColor intConsoleColor = COLOR_WARN;
                        if (intCountLost == intCountSend)
                        {
                          intConsoleColor = COLOR_FAILED;
                        }

                        WriteLineWithColor($"[{DateTime.Now.ToString(DATETIME_FORMAT)}] No reply from {strReplyAddress}: seq={intCountSend} - {GetStatusFailedText(objPingReply.Status)}", intConsoleColor);

                      }

                    }
                    break;

                }

              }

              if (intPingMaxCount > -1) // Avoid an overflow
              {
                intPingCount += 1;
              }


              // Pause
              objStopWatch.Start();

              int intMaxPauseTime = 1000;
              int intPauseTime = intMaxPauseTime;
              bool blnWaitForPauseTimeReached = true;

              while (blnWaitForPauseTimeReached)
              {

                switch (WaitHandle.WaitAny(objPingWaitHandles, intPauseTime))
                {
                  case (int)enumWaitHandles.Shutdown:

                    PrintStatisticInfo(intCountSend, intCountReceived, intCountLost, intRoundTripTimeMin, intRoundTripTimeMax, intRoundTripTimeSum, objDestinationIP, dtmPingStartTime, objPingRanges, true);
                    Environment.ExitCode = 2;
                    Process.GetCurrentProcess().Kill();
                    break;

                  case (int)enumWaitHandles.ConsoleTitleTaskShutdown:

                    if (objConsoleTitleTask.Status == TaskStatus.Faulted)
                    {
                      throw objConsoleTitleTask.Exception;
                    }
                    else
                    {
                      intPauseTime = Math.Max(intMaxPauseTime - (int)objStopWatch.ElapsedMilliseconds, 0);
                      blnWaitForPauseTimeReached = true; // Repeat Wait for Pause Time reached
                    }
                    break;

                  case (int)enumWaitHandles.PrintStatistics:

                    PrintStatisticInfo(intCountSend, intCountReceived, intCountLost, intRoundTripTimeMin, intRoundTripTimeMax, intRoundTripTimeSum, objDestinationIP, dtmPingStartTime, objPingRanges, false);

                    intPauseTime = Math.Max(intMaxPauseTime - (int)objStopWatch.ElapsedMilliseconds, 0);
                    blnWaitForPauseTimeReached = true; // Repeat Wait for Pause Time reached
                    break;

                  default:
                    blnWaitForPauseTimeReached = false;
                    break;

                }

              }

              objStopWatch.Reset();

            }

          }


          // Shutdown Console Title task
          objShutdownEvent.Set();
          objConsoleTitleTask.Wait(); // If an exception occurs in the task it will be throwed here


          // Print Statistics at the end
          PrintStatisticInfo(intCountSend, intCountReceived, intCountLost, intRoundTripTimeMin, intRoundTripTimeMax, intRoundTripTimeSum, objDestinationIP, dtmPingStartTime, objPingRanges, true);

        }
        catch (Exception ex)
        {
          PrintFatalExceptionAndExit(ex);
        }
        finally
        {
          if (mobjOutputFile != null)
          {
            mobjOutputFile.Dispose();
            mobjOutputFile = null;
          }
        }

      }

    }


    private static clsArguments GetArgs()
    {

      clsArguments objArgs = new clsArguments();

      string strDestination = null;

      int intArgIndex = 1; // Ersten überspringen

      while (intArgIndex <= Environment.GetCommandLineArgs().Length - 1)
      {

        string strArg = Environment.GetCommandLineArgs()[intArgIndex];

        switch (strArg)
        {
          case ARG_RESOLVE_HOSTNAME:

            if (objArgs.IsSet(enumArgument.ResolveHostName))
            {
              PrintParameterInfoAndExit(string.Format(ARG_OPTION_SPECIFIED_SEVERAL_TIMES, strArg));
            }

            objArgs.Add(enumArgument.ResolveHostName);
            break;

          case ARG_TTL:

            if (objArgs.IsSet(enumArgument.TTL))
            {
              PrintParameterInfoAndExit(string.Format(ARG_OPTION_SPECIFIED_SEVERAL_TIMES, strArg));
            }

            if (intArgIndex + 1 >= Environment.GetCommandLineArgs().Length)
            {
              PrintParameterInfoAndExit($"{string.Format(ARG_INVALID_OPTION_VALUE, strArg)} {string.Format(ARG_INVALID_RANGE, TTL_MIN, TTL_MAX)}");
            }

            int intTTL = 0;

            if (int.TryParse(Environment.GetCommandLineArgs()[intArgIndex + 1], out intTTL) && intTTL >= TTL_MIN && intTTL <= TTL_MAX)
            {
              objArgs.Add(enumArgument.TTL, intTTL);
              intArgIndex += 1;
            }
            else
            {
              PrintParameterInfoAndExit($"{string.Format(ARG_INVALID_OPTION_VALUE, strArg)} {string.Format(ARG_INVALID_RANGE, TTL_MIN, TTL_MAX)}");
            }
            break;

          case ARG_SENDBUFFERSIZE:

            if (objArgs.IsSet(enumArgument.SendBufferSize))
            {
              PrintParameterInfoAndExit(string.Format(ARG_OPTION_SPECIFIED_SEVERAL_TIMES, strArg));
            }

            if (intArgIndex + 1 >= Environment.GetCommandLineArgs().Length)
            {
              PrintParameterInfoAndExit($"{string.Format(ARG_INVALID_OPTION_VALUE, strArg)} {string.Format(ARG_INVALID_RANGE, SENDBUFFER_SIZE_MIN, SENDBUFFER_SIZE_MAX)}");
            }

            int intSendBufferSize = 0;

            if (int.TryParse(Environment.GetCommandLineArgs()[intArgIndex + 1], out intSendBufferSize) && intSendBufferSize >= SENDBUFFER_SIZE_MIN && intSendBufferSize <= SENDBUFFER_SIZE_MAX)
            {
              objArgs.Add(enumArgument.SendBufferSize, intSendBufferSize);
              intArgIndex += 1;
            }
            else
            {
              PrintParameterInfoAndExit($"{string.Format(ARG_INVALID_OPTION_VALUE, strArg)} {string.Format(ARG_INVALID_RANGE, SENDBUFFER_SIZE_MIN, SENDBUFFER_SIZE_MAX)}");
            }
            break;

          case ARG_ECHOREQUESTCOUNT:

            if (objArgs.IsSet(enumArgument.EchoRequestCount))
            {
              PrintParameterInfoAndExit(string.Format(ARG_OPTION_SPECIFIED_SEVERAL_TIMES, strArg));
            }

            if (intArgIndex + 1 >= Environment.GetCommandLineArgs().Length)
            {
              PrintParameterInfoAndExit($"{string.Format(ARG_INVALID_OPTION_VALUE, strArg)} {string.Format(ARG_INVALID_RANGE, ECHO_REQUEST_COUNT_MIN, ECHO_REQUEST_COUNT_MAX)}");
            }

            int intCount = 0;

            if (int.TryParse(Environment.GetCommandLineArgs()[intArgIndex + 1], out intCount) && intCount >= ECHO_REQUEST_COUNT_MIN && intCount <= ECHO_REQUEST_COUNT_MAX)
            {
              objArgs.Add(enumArgument.EchoRequestCount, intCount);
              intArgIndex += 1;
            }
            else
            {
              PrintParameterInfoAndExit($"{string.Format(ARG_INVALID_OPTION_VALUE, strArg)} {string.Format(ARG_INVALID_RANGE, ECHO_REQUEST_COUNT_MIN, ECHO_REQUEST_COUNT_MAX)}");
            }
            break;

          case ARG_OUTPUTFILE:

            if (objArgs.IsSet(enumArgument.OutputFile))
            {
              PrintParameterInfoAndExit(string.Format(ARG_OPTION_SPECIFIED_SEVERAL_TIMES, strArg));
            }

            if (intArgIndex + 1 >= Environment.GetCommandLineArgs().Length)
            {
              PrintParameterInfoAndExit($"{string.Format(ARG_INVALID_OPTION_VALUE, strArg)} {ARG_UNSPECIFIED_FILENAME}");
            }

            string strFileName = Environment.GetCommandLineArgs()[intArgIndex + 1];

            if (strFileName.StartsWith("-"))
            {
              WriteLineWithColor($"Warning: The file name option '{strFileName}' looks like a flag.", COLOR_WARN);
            }

            objArgs.Add(enumArgument.OutputFile, strFileName);
            intArgIndex += 1;
            break;

          case ARG_RESPONSETIMEOUT:

            if (objArgs.IsSet(enumArgument.ResponseTimeout))
            {
              PrintParameterInfoAndExit(string.Format(ARG_OPTION_SPECIFIED_SEVERAL_TIMES, strArg));
            }

            if (intArgIndex + 1 >= Environment.GetCommandLineArgs().Length)
            {
              PrintParameterInfoAndExit($"{string.Format(ARG_INVALID_OPTION_VALUE, strArg)} {string.Format(ARG_INVALID_RANGE, RESPONSE_TIMEOUT_MIN, RESPONSE_TIMEOUT_MAX)}");
            }

            int intTimeout = 0;

            if (int.TryParse(Environment.GetCommandLineArgs()[intArgIndex + 1], out intTimeout) && intTimeout >= RESPONSE_TIMEOUT_MIN && intTimeout <= RESPONSE_TIMEOUT_MAX)
            {
              objArgs.Add(enumArgument.ResponseTimeout, intTimeout);
              intArgIndex += 1;
            }
            else
            {
              PrintParameterInfoAndExit($"{string.Format(ARG_INVALID_OPTION_VALUE, strArg)} {string.Format(ARG_INVALID_RANGE, RESPONSE_TIMEOUT_MIN, RESPONSE_TIMEOUT_MAX)}");
            }
            break;

          case ARG_FORCE_IPV4:

            if (objArgs.IsSet(enumArgument.ForceIPv4))
            {
              PrintParameterInfoAndExit(string.Format(ARG_OPTION_SPECIFIED_SEVERAL_TIMES, strArg));
            }

            if (objArgs.IsSet(enumArgument.ForceIPv6))
            {
              PrintParameterInfoAndExit("The option -4 is only supported for IPv4.");
            }
            else
            {
              objArgs.Add(enumArgument.ForceIPv4);
            }
            break;

          case ARG_FORCE_IPV6:

            if (objArgs.IsSet(enumArgument.ForceIPv6))
            {
              PrintParameterInfoAndExit(string.Format(ARG_OPTION_SPECIFIED_SEVERAL_TIMES, strArg));
            }

            if (objArgs.IsSet(enumArgument.ForceIPv4))
            {
              PrintParameterInfoAndExit("The option -6 is only supported for IPv6.");
            }
            else
            {
              objArgs.Add(enumArgument.ForceIPv6);
            }
            break;

          case ARG_DEBUG_MODE:
            if (!objArgs.IsSet(enumArgument.DebugMode))
            {
              objArgs.Add(enumArgument.DebugMode);
            }
            break;

          case ARG_HELP_QUESTIONMARK:
          case ARG_HELP_H:
          case ARG_HELP_HELP:
            PrintParameterInfoAndExit();
            break;

          case ARG_VERSION:
            PrintVersionInfoAndExit();
            break;

          default:

            if (strArg.StartsWith("-"))
            {
              PrintParameterInfoAndExit(string.Format(ARG_INVALID_OPTION, strArg));
            }
            else if (objArgs.IsSet(enumArgument.Destination))
            {
              PrintParameterInfoAndExit(string.Format(ARG_OPTION_TARGET_NAME_SPECIFIED_SEVERAL_TIMES, (string)objArgs[enumArgument.Destination] + " " + strArg + "..."));
            }
            else
            {
              objArgs.Add(enumArgument.Destination, strArg);
            }
            break;

        }

        intArgIndex += 1;

      }


      if (!objArgs.IsSet(enumArgument.Destination))
      {
        PrintParameterInfoAndExit(string.Format(ARG_INVALID_TARGET_NAME, "IP address or host name must be specified."));
      }


      return objArgs;

    }

    internal static List<string> ExpandHosts(string strRangePattern)
    {

      List<string> objHosts = new List<string>();


      if (strRangePattern.Contains(RANGE_DELIMITER)) // Range
      {

        string[] objParts = strRangePattern.Split(new string[] { RANGE_DELIMITER }, StringSplitOptions.None);
        string strStartPart = objParts[0].Trim();
        string strEndPart = objParts[1].Trim();

        // Check if the start part is an IP
        System.Net.IPAddress objStartIP = null;
        if (System.Net.IPAddress.TryParse(strStartPart, out objStartIP))
        {

          // IP

          byte[] objStartBytes = objStartIP.GetAddressBytes();
          System.Net.IPAddress objEndIP = null;

          // Endpart: Either a full IP or a partial end part
          if (IPAddress.TryParseStrict(strEndPart, ref objEndIP))
          {
            objHosts.AddRange(GenerateIPRange(objStartBytes, objEndIP.GetAddressBytes(), MAX_PARALLEL_PING_HOSTS)); // Full IP
          }
          else
          {

            // Partial end part
            switch (objStartIP.AddressFamily)
            {
              case AddressFamily.InterNetwork:
                {

                  string strPatternEndPart = @"^(\d+)(\.\d+){0,3}$";
                  Match objMatchEndPart = Regex.Match(strEndPart, strPatternEndPart);

                  if (Regex.IsMatch(strEndPart, strPatternEndPart))
                  {

                    MatchCollection objMatches = Regex.Matches(strEndPart, @"\d+");
                    byte[] objEndBytes = (byte[])objStartBytes.Clone();

                    for (int intIndex = objMatches.Count - 1; intIndex >= 0; intIndex--)
                    {
                      if (!byte.TryParse(objMatches[intIndex].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out byte bytValue))
                      {
                        throw new clsParameterException(RANGE_PATTERN_INVALID);
                      }

                      objEndBytes[objEndBytes.Length - objMatches.Count + intIndex] = bytValue;
                    }

                    objHosts.AddRange(GenerateIPRange(objStartBytes, objEndBytes, MAX_PARALLEL_PING_HOSTS));

                  }
                  else
                  {
                    throw new clsParameterException(RANGE_PATTERN_INVALID);
                  }

                  break;
                }

              case AddressFamily.InterNetworkV6:
                {

                  string strPatternEndPart = "^([0-9A-Fa-f]{1,4})(:([0-9A-Fa-f]{1,4})){0,7}$";
                  Match objMatchEndPart = Regex.Match(strEndPart, strPatternEndPart);

                  if (Regex.IsMatch(strEndPart, strPatternEndPart))
                  {

                    // Partial end part: replaces the last blocks of the start address.
                    // The first block of the end part only replaces the given digits, every further block is complete.
                    //
                    //   Input               Start blocks    Mask            End blocks      End address
                    //   FE80::FFFD..FF      FFFD            00FF            FFFF            FE80::FFFF
                    //   FE80::1:FFFE..2:1   0001 : FFFE     000F : FFFF     0002 : 0001     FE80::2:1
                    //
                    // Per block: end = (start AND NOT mask) OR given, the mask has 4 bits per given digit.
                    string[] objBlocks = strEndPart.Split(':');
                    byte[] objEndBytes = (byte[])objStartBytes.Clone();
                    int intFirstBlockIndex = 8 - objBlocks.Length;

                    for (int intIndex = 0; intIndex <= objBlocks.Length - 1; intIndex++)
                    {
                      int intBlockIndex = intFirstBlockIndex + intIndex;
                      int intStartValue = (objEndBytes[intBlockIndex * 2] << 8) | objEndBytes[intBlockIndex * 2 + 1];
                      int intGivenValue = Convert.ToInt32(objBlocks[intIndex], 16);
                      int intGivenDigits = intIndex == 0 ? objBlocks[intIndex].Length : 4;
                      int intGivenMask = (1 << (4 * intGivenDigits)) - 1; // 1 digit -> 000F, 2 digits -> 00FF, complete block -> FFFF
                      int intBlockValue = (intStartValue & ~intGivenMask) | intGivenValue;

                      objEndBytes[intBlockIndex * 2] = (byte)(intBlockValue >> 8);
                      objEndBytes[intBlockIndex * 2 + 1] = (byte)(intBlockValue & 0xFF);
                    }

                    objHosts.AddRange(GenerateIPRange(objStartBytes, objEndBytes, MAX_PARALLEL_PING_HOSTS));

                  }
                  else
                  {
                    throw new clsParameterException(RANGE_PATTERN_INVALID);
                  }

                  break;
                }

            }

          }

        }
        else
        {

          // Hostname

          string strPattern = @"^(.*?)(\d+)\.\.(\d+)$";
          Match objMatch = Regex.Match(strRangePattern, strPattern);

          if (objMatch.Success)
          {

            string strPrefix = objMatch.Groups[1].Value;
            int intStartNum = int.Parse(objMatch.Groups[2].Value);
            int intEndNum = int.Parse(objMatch.Groups[3].Value);
            int intWidth = Math.Max(objMatch.Groups[2].Value.Length, objMatch.Groups[3].Value.Length);

            int intCount = Math.Abs(intEndNum - intStartNum);

            if (intCount > MAX_PARALLEL_PING_HOSTS)
            {
              throw new clsParameterException(string.Format(RANGE_TOO_LARGE, MAX_PARALLEL_PING_HOSTS));
            }

            // Order
            int intStep = 1;
            if (intStartNum > intEndNum)
            {
              intStep = -1;
            }

            for (int intIndex = intStartNum; intStep > 0 ? intIndex <= intEndNum : intIndex >= intEndNum; intIndex += intStep)
            {
              objHosts.Add($"{strPrefix}{intIndex.ToString().PadLeft(intWidth, '0')}");
            }

          }
          else
          {
            throw new clsParameterException(RANGE_PATTERN_INVALID);
          }

        }

      }
      else if (strRangePattern.Contains(COUNT_DELIMITER)) // Count
      {

        string[] objParts = strRangePattern.Split(new string[] { COUNT_DELIMITER }, StringSplitOptions.None);
        string strStartPart = objParts[0].Trim();
        string strEndPart = objParts[1].Trim();

        System.Net.IPAddress objStartIP = null;
        if (System.Net.IPAddress.TryParse(strStartPart, out objStartIP))
        {

          // IP

          string strPattern = @"^\d+$";

          Match objMatch = Regex.Match(strEndPart, strPattern);
          if (objMatch.Success)
          {

            int intCount = Convert.ToInt32(objMatch.Value);

            if (intCount > MAX_PARALLEL_PING_HOSTS)
            {
              throw new clsParameterException(string.Format(COUNT_TOO_LARGE, MAX_PARALLEL_PING_HOSTS));
            }

            objHosts.AddRange(GenerateIPRange(objStartIP.GetAddressBytes(), intCount));

          }
          else
          {
            throw new clsParameterException(COUNT_PATTERN_INVALID);
          }

        }
        else
        {

          // Hostname

          string strPattern = @"^(.*?)(\d+)\+(\d+)$";
          Match objMatch = Regex.Match(strRangePattern, strPattern);

          if (objMatch.Success)
          {

            string strPrefix = objMatch.Groups[1].Value;
            int intStartNum = int.Parse(objMatch.Groups[2].Value);
            int intCount = int.Parse(objMatch.Groups[3].Value);
            int intWidth = objMatch.Groups[2].Value.Length;

            if (intCount > MAX_PARALLEL_PING_HOSTS)
            {
              throw new clsParameterException(string.Format(COUNT_TOO_LARGE, MAX_PARALLEL_PING_HOSTS));
            }

            for (int intIndex = intStartNum; intIndex <= intStartNum + intCount; intIndex++)
            {
              objHosts.Add($"{strPrefix}{intIndex.ToString().PadLeft(intWidth, '0')}");
            }

          }
          else
          {
            throw new clsParameterException(COUNT_PATTERN_INVALID);
          }

        }

      }


      // Fallback: No range pattern detected, just a single host
      if (objHosts.Count == 0)
      {
        objHosts.Add(strRangePattern);
      }


      return objHosts;

    }

    private static List<string> GenerateIPRange(byte[] objStartBytes, byte[] objEndBytes, int intMaxCount)
    {

      List<string> objResult = new List<string>();
      byte[] objCurrent = (byte[])objStartBytes.Clone();

      // Reihenfolge prüfen
      if (CompareBytes(objStartBytes, objEndBytes) > 0)
      {
        byte[] objTmp = objStartBytes;
        objStartBytes = objEndBytes;
        objEndBytes = objTmp;
        objCurrent = (byte[])objStartBytes.Clone();
      }

      do
      {

        if (objResult.Count >= intMaxCount)
        {
          throw new clsParameterException(string.Format(RANGE_TOO_LARGE, intMaxCount));
        }

        objResult.Add(new System.Net.IPAddress(objCurrent).ToString());

      }
      while (IncrementIP(ref objCurrent) && CompareBytes(objCurrent, objEndBytes) <= 0);


      return objResult;

    }

    private static List<string> GenerateIPRange(byte[] objStartBytes, int intCount)
    {

      List<string> objResult = new List<string>();
      byte[] objCurrent = (byte[])objStartBytes.Clone();

      for (int intIndex = 0; intIndex <= intCount - 1; intIndex++)
      {

        objResult.Add(new System.Net.IPAddress(objCurrent).ToString());

        if (!IncrementIP(ref objCurrent))
        {
          return objResult;
        }

      }


      return objResult;

    }

    private static int CompareBytes(byte[] objA, byte[] objB)
    {

      for (int intIndex = 0; intIndex <= objA.Length - 1; intIndex++)
      {
        if (objA[intIndex] < objB[intIndex]) return -1;
        if (objA[intIndex] > objB[intIndex]) return 1;
      }

      return 0;

    }

    private static bool IncrementIP(ref byte[] objBytes)
    {

      int intCarry = 1;

      for (int intIndex = objBytes.Length - 1; intIndex >= 0; intIndex--)
      {

        int intSum = objBytes[intIndex] + intCarry;

        objBytes[intIndex] = (byte)(intSum & 0xFF);

        intCarry = intSum >> 8;

        if (intCarry == 0) return true;

      }

      return intCarry == 0;

    }


    private static string GetReplyIPAddress(PingReply objPingReply)
    {

      if (objPingReply != null && objPingReply.Address != null)
      {
        return objPingReply.Address.ToString();
      }

      return string.Empty;

    }


    private static string GetPercentageLossText(long intCountSend, long intCountLost)
    {

      double dblPercentageLoss = Math.Round((double)(intCountLost * 100) / intCountSend, 2, MidpointRounding.AwayFromZero);

      if (double.IsNaN(dblPercentageLoss))
      {
        dblPercentageLoss = 0;
      }

      string strFormat = null;
      if (dblPercentageLoss == 0)
      {
        if (intCountLost > 0)
        {
          strFormat = "<{0:0.00}%";
        }
        else
        {
          strFormat = "{0:0.##}%";
        }
      }
      else
      {
        strFormat = "{0:0.00}%";
      }

      return string.Format(strFormat, dblPercentageLoss);

    }

    private static string GetStatusFailedText(IPStatus intStatus)
    {

      switch (intStatus)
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
          return $"Failed (Unknown status: {intStatus.ToString()})";

      }

    }

    private static string GetDurationText(TimeSpan tsDuration)
    {
      return GetDurationText(tsDuration, true);
    }

    private static string GetDurationText(TimeSpan tsDuration, bool blnWithMilliseconds)
    {

      string strMsFormatString = null;
      if (blnWithMilliseconds)
      {
        strMsFormatString = @"\.fff";
      }

      string strDuration = null;
      if (tsDuration.TotalHours < 24)
      {
        return tsDuration.ToString($@"hh\:mm\:ss{strMsFormatString}");
      }
      else
      {
        return tsDuration.ToString($@"d\.hh\:mm\:ss{strMsFormatString}");
      }

    }


    private static void PrintFatalExceptionAndExit(Exception ex)
    {

      DateTime dtmNow = DateTime.Now;

      WriteToEventLog($"Application: {APP_NAME}.exe{Environment.NewLine}" +
                      $"Version: {APP_VERSION}{Environment.NewLine}" +
                      $"Command: {string.Join(" ", Environment.GetCommandLineArgs())}{Environment.NewLine}" +
                      $"Date/Time: {dtmNow.ToString(DATETIME_FORMAT)} (UTC: {dtmNow.ToUniversalTime().ToString(DATETIME_FORMAT)}){Environment.NewLine}" +
                      $"{Environment.NewLine}Exception:{Environment.NewLine}" +
                      $"{ex.ToString().Trim()}");

      try
      {
        WriteLineWithColor($"{Environment.NewLine}Oooopppssss... FATAL EXCEPTION OCCURED! Please mail the following information to support@speed-soft.de!{Environment.NewLine}" +
                           $"{Environment.NewLine}-------------------------------------------------------------------------------------------------------{Environment.NewLine}" +
                           $"Date/Time:  {dtmNow.ToString(DATETIME_FORMAT)} (UTC: {dtmNow.ToUniversalTime().ToString(DATETIME_FORMAT)}){Environment.NewLine}" +
                           $"Version:    {APP_VERSION}{Environment.NewLine}" +
                           $"Command:    {string.Join(" ", Environment.GetCommandLineArgs())}{Environment.NewLine}" +
                           $"{Environment.NewLine}Exception:{Environment.NewLine}" +
                           $"{ex.ToString().Trim()}" +
                           $"{Environment.NewLine}-------------------------------------------------------------------------------------------------------", COLOR_FAILED);
        WriteLineWithColor($"{Environment.NewLine}:) Thank you! :)", COLOR_OK);
      }
      catch (IOException) // This can occur when console window will be closing is not accessable (e.g. Shutdown of windows)
      {
        // NOP
      }

      Environment.Exit(1);

    }

    private static void PrintVersionInfoAndExit()
    {

      WriteLine($"v{APP_VERSION}");

      Environment.Exit(0);

    }

    private static void PrintParameterInfoAndExit()
    {
      PrintParameterInfoAndExit(null);
    }

    private static void PrintParameterInfoAndExit(string strMessage)
    {

      if (!string.IsNullOrEmpty(strMessage))
      {
        WriteLineWithColor($"{Environment.NewLine}{strMessage}", COLOR_FAILED);
      }

      WriteLine($"{Environment.NewLine}Usage: pingt [options] {ARG_TARGET_NAME}[{RANGE_DELIMITER}range|{COUNT_DELIMITER}count]");
      WriteLine();
      WriteLine($"Options:");
      WriteWithColor("    -a               ", COLOR_INFO);
      WriteLine("Resolve addresses to hostnames.");


      WriteWithColor($"    -i TTL           ", COLOR_INFO);
      WriteLine($"Time To Live.");
      WriteWithColor($"    -l size          ", COLOR_INFO);
      WriteLine($"Send buffer size.");
      WriteWithColor($"    -n count         ", COLOR_INFO);
      WriteLine($"Number of echo requests to send.");
      WriteWithColor($"    -o <output_file> ", COLOR_INFO);
      WriteLine($"Writes the output to a file. ATTENTION: An existing file will be overwritten without prompting.");
      WriteWithColor($"    -w timeout       ", COLOR_INFO);
      WriteLine($"Timeout in milliseconds to wait for each reply.");
      WriteWithColor($"    -4               ", COLOR_INFO);
      WriteLine($"Force using IPv4.");
      WriteWithColor($"    -6               ", COLOR_INFO);
      WriteLine($"Force using IPv6.");
      WriteWithColor($"    -v               ", COLOR_INFO);
      WriteLine($"Print version and exit.");
      WriteWithColor($"    -h, --help, /?   ", COLOR_INFO);
      WriteLine($"Print help and exit.");
      WriteLine();
      WriteLine($"Target name modifiers (optional, choose one, max. {MAX_PARALLEL_PING_HOSTS} hosts):");
      WriteWithColor($"    {RANGE_DELIMITER}range          ", COLOR_INFO);
      WriteLine("Ping to multiple hosts using ranges. Examples:");
      WriteLine($"                       host01{RANGE_DELIMITER}03     -> host01, host02, host03");
      WriteLine($"                       192.168.1.1{RANGE_DELIMITER}3 -> 192.168.1.1, 192.168.1.2, 192.168.1.3");
      WriteLine($"                       FE80::FFFD{RANGE_DELIMITER}FF -> FE80::FFFD, FE80::FFFE, FE80::FFFF");
      WriteLine();
      WriteWithColor($"    {COUNT_DELIMITER}count           ", COLOR_INFO);
      WriteLine("Ping to multiple hosts using a count. Examples:");
      WriteLine($"                       host01{COUNT_DELIMITER}2       -> host01, host02, host03");
      WriteLine($"                       192.168.1.1{COUNT_DELIMITER}2  -> 192.168.1.1, 192.168.1.2, 192.168.1.3");
      WriteLine($"                       FE80::FFFD{COUNT_DELIMITER}2   -> FE80::FFFD, FE80::FFFE, FE80::FFFF");
      WriteLine();
      WriteLine("Keys:");
      WriteWithColor("    Control-Break     ", COLOR_INFO);
      WriteLine("Shows statistics and continue.");
      WriteWithColor("    Control-C         ", COLOR_INFO);
      WriteLine("Stops pinging.");

      Environment.Exit(0);

    }

    private static void PrintStatisticInfo(long intCountSend, long intCountReceived, long intCountLost, long? intRoundTripTimeMin, long? intRoundTripTimeMax, long intRoundTripTimeSum,
                                           System.Net.IPAddress objDestinationIP, DateTime dtmPingStartTime, clsPingRanges objPingRanges, bool blnIsFinished)
    {

      if (!(intCountSend == 0 && intCountReceived == 0 && intCountLost == 0))
      {

        WriteLine($"{Environment.NewLine}Ping statistics for {objDestinationIP}:");

        ConsoleColor intTotalColor = COLOR_WARN;
        if (intCountSend == intCountLost)
        {
          intTotalColor = COLOR_FAILED;
        }
        else if (intCountSend == intCountReceived)
        {
          intTotalColor = COLOR_OK;
        }



        clsConsoleGrid objConsoleGridStatistics = new clsConsoleGrid(new[] {
            new clsConsoleGrid.clsColumn("Send", clsConsoleGrid.enumTextAlignment.Right),
            new clsConsoleGrid.clsColumn("Received", clsConsoleGrid.enumTextAlignment.Right),
            new clsConsoleGrid.clsColumn("Lost", clsConsoleGrid.enumTextAlignment.Right),
            new clsConsoleGrid.clsColumn("RTT Min.", clsConsoleGrid.enumTextAlignment.Right),
            new clsConsoleGrid.clsColumn("RTT Max.", clsConsoleGrid.enumTextAlignment.Right),
            new clsConsoleGrid.clsColumn("RTT Ø", clsConsoleGrid.enumTextAlignment.Right)
          });

        objConsoleGridStatistics.AddRowLine();
        objConsoleGridStatistics.AddColumnHeader();
        objConsoleGridStatistics.AddRowLine();

        objConsoleGridStatistics.AddRowValues(new[] {
                                                new clsConsoleGrid.clsRowColumnValue("Send", intCountSend.ToString()),
                                                new clsConsoleGrid.clsRowColumnValue("Received", intCountReceived.ToString()),
                                                new clsConsoleGrid.clsRowColumnValue("Lost", $"{intCountLost} ({GetPercentageLossText(intCountSend, intCountLost)})"),
                                                new clsConsoleGrid.clsRowColumnValue("RTT Min.", $"{(intRoundTripTimeMin.HasValue ? intRoundTripTimeMin.Value.ToString() + "ms" : "n/a")}"),
                                                new clsConsoleGrid.clsRowColumnValue("RTT Max.", $"{(intRoundTripTimeMax.HasValue ? intRoundTripTimeMax.Value.ToString() + "ms" : "n/a")}"),
                                                new clsConsoleGrid.clsRowColumnValue("RTT Ø", $"{(intCountReceived > 0 ? Math.Round((double)intRoundTripTimeSum / intCountReceived, 2, MidpointRounding.AwayFromZero).ToString() + "ms" : "n/a")}")
                                              }, intTotalColor);

        objConsoleGridStatistics.WriteLinesToConsole();

        WriteLine();


        if (objPingRanges.Count() > 0)
        {

          DateTime dtmPingEndTime = DateTime.UtcNow;

          string strDateTimeFormat = TIME_FORMAT;
          if (dtmPingEndTime.Date != dtmPingStartTime.Date)
          {
            strDateTimeFormat = DATETIME_FORMAT;
          }


          clsConsoleGrid objConsoleGridRanges = new clsConsoleGrid(new[] {
            new clsConsoleGrid.clsColumn("Range", clsConsoleGrid.enumTextAlignment.Right),
            new clsConsoleGrid.clsColumn("Start", clsConsoleGrid.enumTextAlignment.Left),
            new clsConsoleGrid.clsColumn("Finish", clsConsoleGrid.enumTextAlignment.Left),
            new clsConsoleGrid.clsColumn("Duration", clsConsoleGrid.enumTextAlignment.Left),
            new clsConsoleGrid.clsColumn("Count", clsConsoleGrid.enumTextAlignment.Right),
            new clsConsoleGrid.clsColumn("Status", clsConsoleGrid.enumTextAlignment.Left)
          });

          objConsoleGridRanges.AddRowLine();
          objConsoleGridRanges.AddColumnHeader();
          objConsoleGridRanges.AddRowLine();

          for (int intIndex = 0; intIndex <= objPingRanges.Count() - 1; intIndex++)
          {

            clsPingRange objPingRange = objPingRanges.ElementAtOrDefault(intIndex);

            StringBuilder objRangeText = new StringBuilder();

            ConsoleColor intRangeColor;
            string strStatus = null;
            switch (objPingRange.RangeType.Value) // RangeType must have an value because this code will only be executed when some ping was received
            {
              case enumRangeType.Success:
                strStatus = "Success";
                intRangeColor = COLOR_OK;
                break;
              case enumRangeType.Failed:
                strStatus = "Failed";
                intRangeColor = intTotalColor;
                break;
              default:
                throw new Exception($"Invalid value '{objPingRange.RangeType.Value}' of '{nameof(objPingRange.RangeType)}'");
            }

            if (!blnIsFinished && intIndex == objPingRanges.Count() - 1)
            {
              strStatus += " (Running)";
            }

            objConsoleGridRanges.AddRowValues(new[] {
                                                new clsConsoleGrid.clsRowColumnValue("Range", (intIndex + 1).ToString()),
                                                new clsConsoleGrid.clsRowColumnValue("Start", objPingRange.StartDate.ToLocalTime().ToString(strDateTimeFormat)),
                                                new clsConsoleGrid.clsRowColumnValue("Finish", objPingRange.EndDate.GetValueOrDefault(dtmPingEndTime).ToLocalTime().ToString(strDateTimeFormat)),
                                                new clsConsoleGrid.clsRowColumnValue("Duration", GetDurationText(objPingRange.EndDate.GetValueOrDefault(dtmPingEndTime).Subtract(objPingRange.StartDate))),
                                                new clsConsoleGrid.clsRowColumnValue("Count", objPingRange.Count.ToString()),
                                                new clsConsoleGrid.clsRowColumnValue("Status", strStatus)
                                              }, intRangeColor);

          }

          objConsoleGridRanges.AddRowLine();
          objConsoleGridRanges.AddRowValues(new[] {
                                              new clsConsoleGrid.clsRowColumnValue("Range", "Total"),
                                              new clsConsoleGrid.clsRowColumnValue("Start", dtmPingStartTime.ToLocalTime().ToString(strDateTimeFormat)),
                                              new clsConsoleGrid.clsRowColumnValue("Finish", dtmPingEndTime.ToLocalTime().ToString(strDateTimeFormat)),
                                              new clsConsoleGrid.clsRowColumnValue("Duration", GetDurationText(dtmPingEndTime.Subtract(dtmPingStartTime))),
                                              new clsConsoleGrid.clsRowColumnValue("Count", objPingRanges.TotalCount.ToString())
                                            });

          objConsoleGridRanges.WriteLinesToConsole();

        }

      }

      WriteLine();

      if (blnIsFinished)
      {
        WriteLine("Ping finished");
      }

    }

    #region Terminal Sub-Processes

    private static void StartTerminalSubProcesses(IEnumerable<string> objHosts, clsArguments objArgs)
    {

      Process objCurrentProcess = Process.GetCurrentProcess();
      enumParentProcessType intParentProcessType = GetParentConsoleProcess(objCurrentProcess.Id);
      WriteDebug("ParentProcessType: " + intParentProcessType.ToString());

      foreach (string strHost in objHosts)
      {

        // Executable path
        string strExePath = objCurrentProcess.MainModule.FileName;

        // Build args
        StringBuilder objExeArgs = new StringBuilder();
        foreach (clsArgument objArg in objArgs)
        {
          switch (objArg.ArgumentType)
          {
            case enumArgument.ResolveHostName:
              objExeArgs.Append($" {ARG_RESOLVE_HOSTNAME}");
              break;
            case enumArgument.TTL:
              objExeArgs.Append($" {ARG_TTL} {Convert.ToString(objArg.Value)}");
              break;
            case enumArgument.SendBufferSize:
              objExeArgs.Append($" {ARG_SENDBUFFERSIZE} {Convert.ToString(objArg.Value)}");
              break;
            case enumArgument.EchoRequestCount:
              objExeArgs.Append($" {ARG_ECHOREQUESTCOUNT} {Convert.ToString(objArg.Value)}");
              break;
            case enumArgument.OutputFile:

              FileInfo objOutputFileInfo = new FileInfo((string)objArg.Value);

              // Sanitize filename
              string strFilenameSuffix = strHost;
              foreach (char chrInvalidChar in Path.GetInvalidFileNameChars())
              {
                strFilenameSuffix = strFilenameSuffix.Replace(chrInvalidChar, '_');
              }

              FileInfo objProcessOutputFile = new FileInfo($"{objOutputFileInfo.Directory.FullName}\\{objOutputFileInfo.Name.Substring(0, objOutputFileInfo.Name.Length - objOutputFileInfo.Extension.Length)}_{strFilenameSuffix}{objOutputFileInfo.Extension}");

              objExeArgs.Append($" {ARG_OUTPUTFILE} \"{objProcessOutputFile.FullName}\"");

              break;

            case enumArgument.ResponseTimeout:
              objExeArgs.Append($" {ARG_RESPONSETIMEOUT} {Convert.ToString(objArg.Value)}");
              break;
            case enumArgument.ForceIPv4:
              objExeArgs.Append($" {ARG_FORCE_IPV4}");
              break;
            case enumArgument.ForceIPv6:
              objExeArgs.Append($" {ARG_FORCE_IPV6}");
              break;
            case enumArgument.Destination:
              // NOP - Will be set later
              break;
          }
        }

        if (objExeArgs.Length > 0)
        {
          objExeArgs.Append(" ");
        }

        // Start process
        try
        {

          switch (intParentProcessType)
          {
            case enumParentProcessType.IsWindowsTerminal:
              {
                ProcessStartInfo objStartInfo = new ProcessStartInfo();
                objStartInfo.FileName = "wt.exe";
                objStartInfo.Arguments = $"-w 0 nt -p --remain-on-exit cmd /k \"{strExePath} {objExeArgs.ToString()}{strHost}\"";
                objStartInfo.UseShellExecute = true;
                Process.Start(objStartInfo);
                WriteDebug("New Tab in Windows Terminal launched");
                break;
              }

            case enumParentProcessType.IsCmd:
              {
                ProcessStartInfo objStartInfo = new ProcessStartInfo();
                objStartInfo.FileName = "cmd.exe";
                objStartInfo.Arguments = $"/k \"{strExePath} {objExeArgs.ToString()}{strHost}\"";
                objStartInfo.UseShellExecute = true;
                Process.Start(objStartInfo);
                WriteDebug("Cmd-Instance started");
                break;
              }

            case enumParentProcessType.IsExplorer:
            case enumParentProcessType.IsOther:
              {
                ProcessStartInfo objStartInfo = new ProcessStartInfo();
                objStartInfo.FileName = strExePath;
                objStartInfo.Arguments = $"{objExeArgs.ToString()}{strHost}";
                objStartInfo.UseShellExecute = true;
                Process.Start(objStartInfo);
                WriteDebug("Pingt-Instance started");
                break;
              }

          }

          Thread.Sleep(100);

        }
        catch (Exception)
        {
          // Fallback: Start default instance
          ProcessStartInfo objStartInfo = new ProcessStartInfo();
          objStartInfo.FileName = strExePath;
          objStartInfo.Arguments = $"{objExeArgs.ToString()}{strHost}";
          objStartInfo.UseShellExecute = true;
          Process.Start(objStartInfo);
          WriteDebug("Pingt-Instance started (Fallback).");
        }

      }

    }

    private static enumParentProcessType GetParentConsoleProcess(int intPid)
    {

      List<Process> objParentProcesses = new List<Process>();

      Process objParent = GetParentProcess(intPid);

      if (objParent == null)
      {
        return default(enumParentProcessType);
      }

      WriteDebug($"Parent Process: {objParent.ProcessName} (PID: {objParent.Id})");

      objParentProcesses.Add(objParent);


      bool blnIsWindowsTerminal = false;

      // While the parent process exists -> get its parent
      Process objLastParent = objParent;
      do
      {
        Process objNextParent = GetParentProcess(objLastParent.Id);
        if (objNextParent == null)
        {
          break;
        }

        if (string.Equals(objNextParent.ProcessName, "WindowsTerminal", StringComparison.OrdinalIgnoreCase))
        {
          blnIsWindowsTerminal = true;
        }

        objParentProcesses.Add(objNextParent);

        WriteDebug($"Parent Process: {objNextParent.ProcessName} (PID: {objNextParent.Id})");

        objLastParent = objNextParent;
      }
      while (true);


      enumParentProcessType intResult = enumParentProcessType.IsOther;
      bool? blnIsWindows11 = null;

      foreach (Process objProcess in objParentProcesses)
      {

        WriteDebug($"objProcess: " + objProcess.ProcessName);


        if (string.Equals(objProcess.ProcessName, "WindowsTerminal", StringComparison.OrdinalIgnoreCase))
        {
          WriteDebug($"IsWindowsTerminal");
          return enumParentProcessType.IsWindowsTerminal;


        }
        else if (string.Equals(objProcess.ProcessName, "cmd", StringComparison.OrdinalIgnoreCase))
        {

          if (blnIsWindows11 == null)
          {
            blnIsWindows11 = IsWindows11();
          }

          if (blnIsWindows11 == true)
          {
            return enumParentProcessType.IsWindowsTerminal;
          }
          else
          {

            if (intResult == enumParentProcessType.IsOther)
            {
              intResult = enumParentProcessType.IsCmd;
              WriteDebug($"IsCmd");
            }

          }


        }
        else if (string.Equals(objProcess.ProcessName, "explorer", StringComparison.OrdinalIgnoreCase))
        {

          if (intResult != enumParentProcessType.IsCmd)
          {
            intResult = enumParentProcessType.IsExplorer;
            WriteDebug($"IsExplorer");
          }

        }

      }

      return intResult;

    }

    private static Process GetParentProcess(int intPid)
    {

      try
      {
        IntPtr intSnapshotHandle = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);

        if (intSnapshotHandle == INVALID_HANDLE_VALUE)
        {
          return null;
        }

        try
        {
          PROCESSENTRY32W objProcessEntry = new PROCESSENTRY32W();
          objProcessEntry.dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>();

          bool blnHasEntry = Process32FirstW(intSnapshotHandle, ref objProcessEntry);
          while (blnHasEntry)
          {
            if (objProcessEntry.th32ProcessID == (uint)intPid)
            {
              int intParentId = (int)objProcessEntry.th32ParentProcessID;

              return Process.GetProcessById(intParentId);
            }

            blnHasEntry = Process32NextW(intSnapshotHandle, ref objProcessEntry);
          }
        }
        finally
        {
          CloseHandle(intSnapshotHandle);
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

      RegistryKey objKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", false);
      string strProductName = objKey.GetValue("ProductName").ToString();
      string strCurrentBuild = objKey.GetValue("CurrentBuildNumber").ToString();

      WriteDebug("ProductName: " + strProductName);
      WriteDebug("Build: " + strCurrentBuild);

      if (strProductName.Contains("Windows 11") || int.Parse(strCurrentBuild) >= 22000)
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
    private unsafe struct PROCESSENTRY32W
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
    private static partial bool Process32FirstW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32NextW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr hObject);

    #endregion

    #region Console Output / Grid

    private static void WriteDebug(string strValue)
    {
      if (mblnDebugMode)
      {
        Console.WriteLine(strValue);
      }
    }


    private static void WriteWithColor(string strValue, ConsoleColor? objConsoleColor)
    {

      if (objConsoleColor == null)
      {
        Console.ResetColor();
        Console.Write(strValue);
        Console.Out.Flush();
      }
      else
      {
        Console.ForegroundColor = objConsoleColor.Value;
        Console.Write(strValue);
        Console.Out.Flush();
        Console.ResetColor();
      }

      WriteToOutputFile(strValue);

    }


    private static void WriteLine()
    {
      WriteLine(string.Empty);
    }

    private static void WriteLine(string strValue)
    {
      WriteLineWithColor(strValue, null);
    }

    private static void WriteLineWithColor(string strValue, ConsoleColor? objConsoleColor)
    {

      if (objConsoleColor == null)
      {
        Console.ResetColor();
        Console.WriteLine(strValue);
        Console.Out.Flush();
      }
      else
      {
        Console.ForegroundColor = objConsoleColor.Value;
        Console.WriteLine(strValue);
        Console.Out.Flush();
        Console.ResetColor();
      }

      WriteLineToOutputFile(strValue);

    }


    private static void WriteToOutputFile(string strValue)
    {

      if (mobjOutputFile != null)
      {
        mobjOutputFile.Write(strValue);
        mobjOutputFile.Flush();
      }

    }

    private static void WriteLineToOutputFile(string strValue)
    {

      if (mobjOutputFile != null)
      {
        mobjOutputFile.Write(strValue + Environment.NewLine);
        mobjOutputFile.Flush();
      }

    }


    #region Nested Classes

    private class clsConsoleGrid
    {

      private const int COLUMN_WIDTH_PREFIX = 4;
      private const int COLUMN_WIDTH_DELIMITER = 2;

      private const char LINE_CHAR = '―';

      private List<clsColumn> mobjColumns;
      private List<clsRow> mobjRows;

      public clsConsoleGrid(IEnumerable<clsColumn> objColumns)
      {
        mobjColumns = new List<clsColumn>(objColumns);
        mobjRows = new List<clsRow>();
      }

      public void AddColumnHeader()
      {
        mobjRows.Add(new clsHeaderRow());
      }

      public void AddRowValues(IEnumerable<clsRowColumnValue> objRowColumnValues)
      {
        AddRowValues(objRowColumnValues, null);
      }

      public void AddRowValues(IEnumerable<clsRowColumnValue> objRowColumnValues, ConsoleColor? intRowColor)
      {

        clsTextRow objTextRow = new clsTextRow(intRowColor);
        foreach (clsRowColumnValue objRowColumnValue in objRowColumnValues)
        {
          objTextRow.Values.Add(objRowColumnValue.ColumnName, objRowColumnValue.Value);
        }

        mobjRows.Add(objTextRow);

      }

      public void AddRowLine()
      {
        mobjRows.Add(new clsLineRow());
      }

      public void WriteLinesToConsole()
      {

        // Measure max row length
        Dictionary<string, int> objColumnWidths = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, clsColumn> objColumns = new Dictionary<string, clsColumn>();

        foreach (clsColumn objColumn in mobjColumns)
        {
          objColumnWidths.Add(objColumn.Name, 0);
          objColumns.Add(objColumn.Name, objColumn);
        }


        int intMaxRowLength = 0;

        foreach (clsRow objRow in mobjRows)
        {

          if (objRow.GetType() == typeof(clsHeaderRow))
          {

            int intCurrentRowWidth = COLUMN_WIDTH_PREFIX + (COLUMN_WIDTH_DELIMITER * mobjColumns.Count - 1);

            foreach (clsColumn objColumn in mobjColumns)
            {
              objColumnWidths[objColumn.Name] = Math.Max(objColumnWidths[objColumn.Name], objColumn.Name.Length);
              intCurrentRowWidth += objColumnWidths[objColumn.Name];
            }

            intMaxRowLength = Math.Max(intMaxRowLength, intCurrentRowWidth);

          }
          else if (objRow.GetType() == typeof(clsTextRow))
          {

            int intCurrentRowWidth = COLUMN_WIDTH_PREFIX + (COLUMN_WIDTH_DELIMITER * mobjColumns.Count - 1);

            foreach (KeyValuePair<string, string> objRowColumnValue in ((clsTextRow)objRow).Values)
            {
              objColumnWidths[objRowColumnValue.Key] = Math.Max(objColumnWidths[objRowColumnValue.Key], objRowColumnValue.Value.Length);
              intCurrentRowWidth += objColumnWidths[objRowColumnValue.Key];
            }

            intMaxRowLength = Math.Max(intMaxRowLength, intCurrentRowWidth);

          }
          else if (objRow.GetType() == typeof(clsLineRow))
          {
            // NOP

          }
          else
          {
            throw new Exception($"Invalid row type: {typeof(clsLineRow)}");

          }

        }


        // Output
        foreach (clsRow objRow in mobjRows)
        {

          if (objRow.GetType() == typeof(clsHeaderRow))
          {

            StringBuilder objStringBuilder = new StringBuilder();

            foreach (clsColumn objColumn in mobjColumns)
            {

              if (objStringBuilder.Length > 0)
              {
                objStringBuilder.Append(new string(' ', COLUMN_WIDTH_DELIMITER));
              }

              switch (objColumn.TextAlignment)
              {
                case enumTextAlignment.Left:
                  objStringBuilder.Append(objColumn.Name.PadRight(objColumnWidths[objColumn.Name]));
                  break;
                case enumTextAlignment.Right:
                  objStringBuilder.Append(objColumn.Name.PadLeft(objColumnWidths[objColumn.Name]));
                  break;
                default:
                  throw new Exception($"Invalid text alignment: {objColumn.TextAlignment}");
              }

            }

            objStringBuilder.Insert(0, new string(' ', COLUMN_WIDTH_PREFIX));

            WriteLine(objStringBuilder.ToString());

          }
          else if (objRow.GetType() == typeof(clsTextRow))
          {

            clsTextRow objTextRow = (clsTextRow)objRow;

            StringBuilder objStringBuilder = new StringBuilder();

            foreach (clsColumn objColumn in mobjColumns)
            {

              if (objStringBuilder.Length > 0)
              {
                objStringBuilder.Append(new string(' ', COLUMN_WIDTH_DELIMITER));
              }


              string strValue = null;
              if (!objTextRow.Values.TryGetValue(objColumn.Name, out strValue))
              {
                strValue = string.Empty;
              }

              switch (objColumn.TextAlignment)
              {
                case enumTextAlignment.Left:
                  objStringBuilder.Append(strValue.PadRight(objColumnWidths[objColumn.Name]));
                  break;
                case enumTextAlignment.Right:
                  objStringBuilder.Append(strValue.PadLeft(objColumnWidths[objColumn.Name]));
                  break;
                default:
                  throw new Exception($"Invalid text alignment: {objColumn.TextAlignment}");
              }

            }

            objStringBuilder.Insert(0, new string(' ', COLUMN_WIDTH_PREFIX));

            if (objTextRow.Color == null)
            {
              WriteLine(objStringBuilder.ToString());
            }
            else
            {
              WriteLineWithColor(objStringBuilder.ToString(), objTextRow.Color);
            }

          }
          else if (objRow.GetType() == typeof(clsLineRow))
          {
            WriteLine($"{"".PadRight(COLUMN_WIDTH_PREFIX)}{new string(LINE_CHAR, intMaxRowLength - COLUMN_WIDTH_PREFIX - 1)}");

          }
          else
          {
            throw new Exception($"Invalid row type: {typeof(clsLineRow)}");

          }

        }

      }

      #region Nested Classes

      public enum enumTextAlignment : byte
      {
        Left = 0,
        Right = 1
      }

      public class clsColumn
      {

        public clsColumn(string strName, enumTextAlignment intTextAlignment)
        {
          Name = strName;
          TextAlignment = intTextAlignment;
        }

        public string Name { get; }
        public enumTextAlignment TextAlignment { get; }

      }

      public class clsRowColumnValue
      {

        public clsRowColumnValue(string strColumnName, string strValue)
        {
          ColumnName = strColumnName;
          Value = strValue;
        }

        public string ColumnName { get; }
        public string Value { get; }

      }


      private abstract class clsRow
      {

      }

      private class clsTextRow : clsRow
      {

        public clsTextRow(ConsoleColor? intColor)
        {
          Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
          Color = intColor;
        }

        public Dictionary<string, string> Values { get; } // ColumnName, Value
        public ConsoleColor? Color { get; }

      }

      private class clsLineRow : clsRow
      {

      }

      private class clsHeaderRow : clsRow
      {

      }

      #endregion

    }

    #endregion

    #endregion

    #region Event Log

    private static void WriteToEventLog(string strMessage)
    {

      const int mintMaxEventLogText = 31389;
      const string mstrDotSuffix = "...";

      using (EventLog objEventLog = new EventLog("Application"))
      {

        if (strMessage.Length > mintMaxEventLogText)
        {
          strMessage = strMessage.Substring(0, mintMaxEventLogText - mstrDotSuffix.Length) + mstrDotSuffix;
        }

        objEventLog.Source = ".NET Runtime";
        objEventLog.WriteEntry(strMessage, EventLogEntryType.Error, 1026);

      }

    }

    #endregion

    #region Nested Classes

    private class clsArguments : IEnumerable<clsArgument>
    {

      private List<clsArgument> mobjArgumentList;
      private Dictionary<enumArgument, clsArgument> mobjArgumentDictionary = new Dictionary<enumArgument, clsArgument>();

      public clsArguments()
      {
        mobjArgumentList = new List<clsArgument>();
        mobjArgumentDictionary = new Dictionary<enumArgument, clsArgument>();
      }

      public void Add(enumArgument intArgumentType)
      {
        Add(intArgumentType, null);
      }

      public void Add(enumArgument intArgumentType, object objValue)
      {
        clsArgument objArgument = new clsArgument(intArgumentType, objValue);
        mobjArgumentList.Add(objArgument);
        mobjArgumentDictionary.Add(intArgumentType, objArgument);
      }

      public bool IsSet(enumArgument intArgumentType)
      {
        return mobjArgumentDictionary.ContainsKey(intArgumentType);
      }

      public object this[enumArgument intArgumentType]
      {
        get
        {
          return mobjArgumentDictionary[intArgumentType].Value;
        }
      }

      public IEnumerator<clsArgument> GetEnumerator()
      {
        return mobjArgumentList.GetEnumerator();
      }

      IEnumerator IEnumerable.GetEnumerator()
      {
        return mobjArgumentList.GetEnumerator();
      }

    }

    private class clsArgument
    {

      public clsArgument(enumArgument intArgumentType, object objValue)
      {
        ArgumentType = intArgumentType;
        Value = objValue;
      }

      public enumArgument ArgumentType { get; }
      public object Value { get; }

    }

    #endregion

  }
}
