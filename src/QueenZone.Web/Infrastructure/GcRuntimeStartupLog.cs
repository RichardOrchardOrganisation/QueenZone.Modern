using System.Runtime;

namespace QueenZone.Web;

internal static class GcRuntimeStartupLog
{
    internal static readonly string LogCategory = typeof(GcRuntimeStartupLog).FullName!;

    public static void Write(ILoggerFactory loggerFactory) =>
        Write(loggerFactory.CreateLogger(LogCategory));

    internal static void Write(ILogger logger)
    {
        logger.LogInformation(
            "GC runtime: IsServerGC={IsServerGC}, ProcessorCount={ProcessorCount}, TotalAvailableMemoryBytes={TotalAvailableMemoryBytes}",
            GCSettings.IsServerGC,
            Environment.ProcessorCount,
            GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);
    }
}
