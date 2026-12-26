using System;

namespace HLAFomReader.App.Infrastructure;

/// <summary>What the "Technical details" of a message say about an exception.</summary>
public static class ErrorDetails {
    /// <summary>
    /// The exception's type and message, past the layers a faulted task adds, with its cause on a line
    /// of its own when that says something more.
    /// </summary>
    public static string Of(Exception exception) {
        ArgumentNullException.ThrowIfNull(exception);

        var root = exception;
        while (root is AggregateException { InnerExceptions.Count: 1 } aggregate)
            root = aggregate.InnerExceptions[0];

        var text = $"{root.GetType().Name}: {root.Message}";

        return root.InnerException is { } inner && !root.Message.Contains(inner.Message, StringComparison.Ordinal)
            ? $"{text}\n{inner.GetType().Name}: {inner.Message}"
            : text;
    }
}
