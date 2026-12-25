using System.Runtime.CompilerServices;

namespace SekoBot.Tests;

/// <summary>
/// Enough pool threads from the start: on the build server (few cores) tests that wait for something kept all of them
/// busy, and work another test was waiting for began only after its time was up (2026-12-25, two different tests).
/// </summary>
internal static class TestThreads
{
    [ModuleInitializer]
    internal static void Enough()
    {
        ThreadPool.GetMinThreads(out int workers, out int io);
        ThreadPool.SetMinThreads(Math.Max(workers, 64), Math.Max(io, 64));
    }
}
