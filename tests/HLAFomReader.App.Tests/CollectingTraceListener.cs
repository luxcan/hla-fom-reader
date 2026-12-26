using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace HLAFomReader.App.Tests;

/// <summary>Collects WPF data-binding trace output so a broken binding fails the test.</summary>
internal sealed class CollectingTraceListener : TraceListener {
    private readonly List<string> _messages = new();
    private string _pending = "";

    public IReadOnlyList<string> Messages => _messages;

    public override void Write(string? message) => _pending += message;

    public override void WriteLine(string? message) {
        var full = (_pending + message).Trim();
        _pending = "";

        if (full.Length == 0) return;

        // Path errors and missing sources are real defects. Everything else WPF logs at
        // warning level here is noise (e.g. "resolved using implicit DataContext").
        if (full.Contains("path error", StringComparison.OrdinalIgnoreCase)
            || full.Contains("Cannot find source", StringComparison.OrdinalIgnoreCase)
            || full.Contains("Cannot find governing", StringComparison.OrdinalIgnoreCase)
            || full.Contains("Cannot convert", StringComparison.OrdinalIgnoreCase)) {
            _messages.Add(full);
        }
    }
}
