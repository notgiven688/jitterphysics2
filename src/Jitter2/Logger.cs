/*
 * Jitter2 Physics Library
 * (c) Thorben Linneweber and contributors
 * SPDX-License-Identifier: MIT
 */

using System;

namespace Jitter2;

/// <summary>Identifies a diagnostic event reported by the engine.</summary>
public enum LogEvent
{
    /// <summary>A world is being created.</summary>
    WorldCreation,

    /// <summary>The broad phase is resizing its set of potential collision pairs.</summary>
    PairHashSetResize,

    /// <summary>The dynamic tree grew its node array.</summary>
    DynamicTreeResize,

    /// <summary>EPA reached its iteration limit without converging.</summary>
    EpaIterationLimitReached,

    /// <summary>Aligned allocation failed. The buffer will use unaligned memory.</summary>
    UnalignedMemoryFallback,

    /// <summary>
    /// A single-axis cone limit starts at zero tilt, below the specified minimum.
    /// Use the two-axis overload to specify a nonzero initial angle.
    /// </summary>
    ConeLimitInitialAngleBelowMinimum,

    /// <summary>Performance tracing is enabled in this build.</summary>
    ProfilingEnabled
}

/// <summary>Reports diagnostic events from all worlds.</summary>
public static class Logger
{
    /// <summary>Gets or sets the listener for engine events.</summary>
    /// <remarks>The listener runs on the reporting thread and may be called concurrently.</remarks>
    public static Action<LogEvent>? Listener { get; set; }

    internal static void Log(LogEvent logEvent) => Listener?.Invoke(logEvent);
}
