using System.Runtime.CompilerServices;
using FluentAssertions;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

/// <summary>A game builds a card one way. <c>GameOptions.DefinitionOverrides</c> is the comparison's way to build it
/// the other way, and no code of the engine sets it.</summary>
[Trait("Category", "Guard")]
public sealed class DefinitionOverrideGuardTests
{
    private static readonly string[] Allowed =
    [
        "Majik.Core/Game/GameSetup.cs", "Majik.Core/CardData/DeckCardBuilder.cs", "Majik.TestSupport/TestGame.cs",
    ];

    private static IEnumerable<string> Setters(IEnumerable<(string Path, string Text)> files) =>
        files.Where(f => f.Text.Contains("DefinitionOverrides", StringComparison.Ordinal) && !Allowed.Contains(f.Path)
                && !f.Path.Split('/')[0].EndsWith(".Tests", StringComparison.Ordinal))
            .Select(f => f.Path);

    [Fact]
    public void OnlyTestsAndTheToolNameTheOverride()
    {
        var root = Path.GetFullPath(Path.Combine(Folder(), "..", ".."));
        var files = Directory.GetDirectories(root, "Majik.*")
            .SelectMany(d => Directory.GetFiles(d, "*.cs", SearchOption.AllDirectories))
            .Select(f => (Path: Path.GetRelativePath(root, f).Replace('\\', '/'), Full: f))
            .Where(f => !f.Path.Contains("/obj/", StringComparison.Ordinal) && !f.Path.Contains("/bin/", StringComparison.Ordinal))
            .Select(f => (f.Path, File.ReadAllText(f.Full)))
            .ToList();

        files.Select(f => f.Path).Should().Contain(Allowed, "a guard over no file proves nothing");
        Setters(files).Should().BeEmpty();
    }

    [Fact]
    public void ASetterInTheEngine_Fails() =>
        Setters([("Majik.Core/Game/Other.cs", "new GameOptions { DefinitionOverrides = x }")]).Should().ContainSingle();

    private static string Folder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
}
