using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class FamilyRegistrationGuardTests
{
    [Fact]
    public void SharedGuardsHaveNoHandWrittenReaderLists()
    {
        var tests = Directory.GetParent(SourceFolder())!.FullName;
        var shared = Directory.GetFiles(SourceFolder(), "*GuardTests.cs")
            .Concat(Directory.GetFiles(Path.Combine(tests, "Catalog"), "*GuardTests.cs"))
            .Concat([Path.Combine(SourceFolder(), "FamilyRegistry.cs"), Path.Combine(SourceFolder(), "FamilyLines.cs"),
                Path.Combine(tests, "Catalog", "AbilityCatalog.cs")]);
        shared.Where(path => HasHandList(File.ReadAllText(path))).Select(Path.GetFileName)
            .Should().BeEmpty("a reader registers in its own file and a game class declares the families it plays");
    }

    [Theory]
    [InlineData("""IReadOnlyList<string> inventory = ["sample"];""", true)]
    [InlineData("""IReadOnlyList<WholeLineFamily> inventory = [.. new[] { "sample" }.Select(FamilyRegistry.LineFamily)];""", true)]
    [InlineData("""var exceptions = new[] { "line.sample" };""", true)]
    [InlineData("""var exceptions = new HashSet<string>(StringComparer.Ordinal) { "line.sample" };""", true)]
    [InlineData("""var readers = new[] { typeof(SampleFamily) };""", true)]
    [InlineData("""readers.Select(f => f.Name).Should().NotContain(["sample"]);""", true)]
    [InlineData("""[PlaysFamily("sample")] public class MyGame;""", false)]
    [InlineData("""[InlineData("sample")] public void Here(string family) {}""", false)]
    [InlineData("""var reader = FamilyRegistry.LineFamily("sample");""", false)]
    [InlineData("""Check([hit, hit with { Family = FamilyRegistry.LineFamily("sample") }]);""", false)]
    [InlineData("""var readers = FamilyRegistry.LineFamilies;""", false)]
    public void TheSourceGuardRecognisesListsWithoutProhibitingExamples(string source, bool handList) =>
        HasHandList(source, ["sample", "line.sample"], ["SampleFamily"]).Should().Be(handList);

    private static bool HasHandList(string source) => HasHandList(source,
        FamilyRegistry.LineFamilies.SelectMany(f => f.CitationNames.Append(f.Id).Append(f.Name)).ToHashSet(StringComparer.Ordinal),
        FamilyRegistry.LineFamilies.Select(f => f.GetType().Name).ToHashSet(StringComparer.Ordinal));

    private static bool HasHandList(string source, IReadOnlyCollection<string> names, IReadOnlyCollection<string> types) =>
        // Look ahead so an outer collection expression cannot hide an inner array initializer.
        Regex.Matches(source, """(?=(?:[=(>]\s*\[|\bnew\s*[\w<>, ?.]*(?:\[\])?\s*(?:\([^()\r\n]*\)\s*)?\{)([^}\]]*))""")
            .Any(list => Regex.Matches(list.Groups[1].Value, """(?:^|,)\s*(?:"([^"\r\n]+)"|typeof\(\s*(?:[\w.]+\.)?(\w+)\s*\))""")
                .Any(entry => names.Contains(entry.Groups[1].Value) || types.Contains(entry.Groups[2].Value)));

    private static string SourceFolder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
}
