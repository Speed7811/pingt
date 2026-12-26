using System;
using System.Runtime.InteropServices;

namespace Pingt
{
    internal static partial class BrokenPipe
    {
        private const int SignalBrokenPipe = 13;
        private const nint SignalActionDefault = 0;

        public static void ExitWhenOutputIsClosed()
        {
            if (OperatingSystem.IsLinux() && Console.IsOutputRedirected)
            {
                SetSignalAction(SignalBrokenPipe, SignalActionDefault);
            }
        }

        [LibraryImport("libc", EntryPoint = "signal")]
        private static partial nint SetSignalAction(int signal, nint action);
    }
}
