using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Layers;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of Soulshift generation over a folder of its own")]
public sealed class SoulshiftKeywordWriterTests
{
    [Theory]
    [InlineData("Kami of Empty Graves", "KamiOfEmptyGraves.cs", 3, 1)]
    [InlineData("Forked-Branch Garami", "ForkedBranchGarami.cs", 4, 2)]
    public void ASoulshiftLine_WritesOneAbilityPerOccurrence(string name, string file, int value, int count)
    {
        using var folder = new GeneratedFolder();

        var first = folder.Run("--card", name);
        first.Exit.Should().Be(0, first.Output);
        first.Output.Should().Contain("1 written");
        var abilities = Written(Pool(name)).Definition.Faces[0].Abilities;
        abilities.Should().Equal(Enumerable.Repeat<AbilityDef>(new AbilityDef.Keyword("Soulshift") { Value = value }, count));
        foreach (var ability in abilities)
            AbilitySource.Writers.Should().ContainSingle(writer => writer.Writer.TryWriteAbility(ability, name) != null)
                .Which.Type.Should().Be(typeof(BushidoKeywordFamily));

        var path = Path.Combine(folder.Path, file);
        var bytes = File.ReadAllBytes(path);
        var source = folder.Read(file);
        source.Split($".WithKeyword(\"Soulshift\", {value})").Should().HaveCount(count + 1);
        source.Should().NotContain($"Soulshift {value}");

        var again = folder.Run("--card", name);
        again.Exit.Should().Be(0, again.Output);
        again.Output.Should().Contain("1 unchanged");
        File.ReadAllBytes(path).Should().Equal(bytes);
    }

    [Fact]
    public void ASoulshiftCardWithAnUnreadSiblingLine_RemainsRefused()
    {
        using var folder = new GeneratedFolder();

        var run = folder.Run("--card", "Scuttling Death");

        run.Exit.Should().Be(0, run.Output);
        run.Output.Should().Contain("1 refused").And.Contain("line 1 is not read whole by any family")
            .And.NotContain("line 2 is not read whole");
        Directory.GetFiles(folder.Path).Should().BeEmpty();
    }
}
