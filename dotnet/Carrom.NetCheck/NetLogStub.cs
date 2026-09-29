using System;
namespace Carrom.Game.Net
{
    static class NetLog
    {
        public static bool Verbose = Environment.GetEnvironmentVariable("NETCHECK_VERBOSE") == "1";
        public static int Warnings;
        public static void Info(string m) { if (Verbose) Console.WriteLine("[net] " + m); }
        public static void Warn(string m) { Warnings++; Console.WriteLine("[net WARN] " + m); }
    }
}
