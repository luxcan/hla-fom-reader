using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace HLAFomReader.Core.Tests;

/// <summary>
/// Finds the real FOM files an opt-in test exercises the readers against, when a machine has them.
/// </summary>
/// <remarks>
/// <para>
/// Real object models can be vendor-supplied, customer-specific or export-controlled, so neither the
/// files nor their names or locations belong in the source.
/// </para>
/// <para>
/// The location comes from the environment. Set <c>HLAFOMREADER_REAL_FOMS</c> to a folder
/// holding real FOMs and the test runs against whatever is in it; leave it unset and it
/// reports that and passes.
/// </para>
/// </remarks>
internal static class RealFomFiles {
    /// <summary>The environment variable naming a folder of real FOM files.</summary>
    public const string Variable = "HLAFOMREADER_REAL_FOMS";

    /// <summary>Said in the test log when the folder is not configured, so a skip is never silent.</summary>
    public const string NotConfigured =
        "No real FOM folder on this machine: set " + Variable + " to run this. Skipped.";

    /// <summary>The configured folder, or null when it is unset or does not exist.</summary>
    private static string? Folder {
        get {
            var folder = Environment.GetEnvironmentVariable(Variable);
            return string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder) ? null : folder;
        }
    }

    /// <summary>
    /// Every file under the configured folder with one of <paramref name="extensions"/>, or none.
    /// </summary>
    /// <remarks>
    /// Searched rather than listed, so adding a FOM to that folder widens the test's coverage without
    /// anything being written down in the repository.
    /// </remarks>
    public static IReadOnlyList<string> WithExtensions(params string[] extensions) =>
        Folder is not { } folder
            ? Array.Empty<string>()
            : Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                .Where(path => extensions.Any(extension =>
                    path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToList();
}
