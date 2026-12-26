using System;
using System.IO;

namespace HLAFomReader.Tests;

/// <summary>
/// The made-up FOM files in <c>tests/TestData</c>, which both test projects load.
/// </summary>
/// <remarks>
/// Every file there is invented for the tests: an imaginary harbour, Kestrel Bay, written in each
/// format the reader handles. <c>tests/TestData/README.md</c> lists the exact names and counts in
/// each file and every difference between the two 2010 versions, so a test can state exact values.
/// The files are checked in, unlike the user's own <c>samples</c> folder, so every clone has them.
/// </remarks>
internal static class TestData {
    /// <summary>Version 1 of the IEEE 1516-2010 model; the richest file.</summary>
    public const string Ieee2010 = "Harbour-1516-2010.xml";

    /// <summary>Version 2 of the IEEE 1516-2010 model, with the changes README.md lists.</summary>
    public const string Ieee2010V2 = "Harbour-1516-2010-v2.xml";

    /// <summary>Version 1 of the model in the IEEE 1516-2000 layout.</summary>
    public const string Ieee2000 = "Harbour-1516-2000.xml";

    /// <summary>The model as an HLA 1.3 FED, which has routing spaces but no datatypes.</summary>
    public const string Hla13Fed = "Harbour-1.3.fed";

    /// <summary>The OMT companion of <see cref="Hla13Fed"/>, which supplies its datatypes.</summary>
    public const string Hla13Omt = "Harbour-1.3.omt";

    /// <summary>The full path of the <c>tests/TestData</c> folder.</summary>
    public static string Folder { get; } = Locate();

    /// <summary>The full path of <paramref name="fileName"/> in <see cref="Folder"/>.</summary>
    public static string PathOf(string fileName) => Path.Combine(Folder, fileName);

    /// <summary>Walks up from the test assembly to the repository folder that holds <c>tests/TestData</c>.</summary>
    /// <exception cref="DirectoryNotFoundException">No folder above the test assembly holds it.</exception>
    private static string Locate() {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent) {
            var candidate = Path.Combine(directory.FullName, "tests", "TestData");
            if (Directory.Exists(candidate))
                return candidate;
        }

        throw new DirectoryNotFoundException(
            $"No tests{Path.DirectorySeparatorChar}TestData folder was found above '{AppContext.BaseDirectory}'.");
    }
}
