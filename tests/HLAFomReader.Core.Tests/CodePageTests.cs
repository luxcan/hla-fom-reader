using System.Text;
using Xunit;

namespace HLAFomReader.Core.Tests;

/// <summary>
/// The code-page encodings a FOM may be declared in. .NET ships only ASCII, Latin-1 and the
/// Unicode encodings, so these resolve only once the provider is registered: by the app at startup,
/// and in this assembly by <see cref="CodePages"/>.
/// </summary>
public sealed class CodePageTests {
    [Fact]
    public void Windows1252Resolves() {
        var encoding = Encoding.GetEncoding("windows-1252");

        Assert.Equal(1252, encoding.CodePage);
    }
}
