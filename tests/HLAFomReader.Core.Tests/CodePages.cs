using System.Runtime.CompilerServices;
using System.Text;

namespace HLAFomReader.Core.Tests;

/// <summary>
/// Registers the code-page encodings before any test runs, as the app does at startup, so a FOM
/// declared in a code page such as windows-1252 reads here as it does in the app.
/// </summary>
internal static class CodePages {
    [ModuleInitializer]
    internal static void Register() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
}
