using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Shouldly;
using Xunit;

namespace Kebechet.Blazor.HtmlToImage.Tests;

/// <summary>
/// The package ships html-to-image exactly as published on npm. A hand-edited bundle matches no upstream
/// version anyone can trace, and the edit is lost silently with the next upgrade.
/// </summary>
public class VendoredBundleTests
{
    /// <summary>
    /// Resolved from this file's compile-time path rather than the test assembly's location: an RCL's
    /// <c>wwwroot</c> is not copied into a referencing project's output, and these assertions are about
    /// repository content, not build output.
    /// </summary>
    private static string _repositoryRoot => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(GetThisFilePath())!, "..", ".."));

    [Fact]
    public void VendoredBundle_ShippedFile_HasTheHashStatedInTheReadme()
    {
        // Arrange
        var bundle = File.ReadAllBytes(Path.Combine(_repositoryRoot, "src", "Blazor.HtmlToImage", "wwwroot", "html-to-image.js"));
        var readme = File.ReadAllText(Path.Combine(_repositoryRoot, "README.md"));

        // Act
        var hash = Convert.ToHexString(SHA256.HashData(bundle)).ToLowerInvariant();

        // Assert
        readme.ShouldContain(hash);
    }

    private static string GetThisFilePath([CallerFilePath] string path = "")
    {
        return path;
    }
}
