using System.Text;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Majik.Core.Cards.Types;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Tests.Definitions;

public sealed class DefinitionTextTests
{
    private const string Header = """{"version":1,"classKey":"TestCard","name":"Test Card","definition":""";
    private const string Body = """
        {"layout":"Normal","faces":[{"printed":{"manaCost":"","types":[],"subtypes":[],"supertypes":[]},"abilities":[]}]}
        """;

    [Theory]
    [InlineData("""{"layout":"Normal","faces":[{"printed":{"types":[],"manaCost":"","power":2147483648}}]}""", "faces[0].printed.power")]
    [InlineData("""{"layout":"Normal","faces":[null]}""", "faces[0]")]
    [InlineData("""{"layout":"Normal","faces":[],"extra":1}""", "extra")]
    [InlineData("""{"layout":"Normal","layout":"Normal","faces":[]}""", "layout")]
    [InlineData("""{"layout":"Normal","faces":false}""", "faces")]
    [InlineData("""{"layout":"Normal"}""", "faces")]
    [InlineData("""{"layout":"not-a-layout","faces":[]}""", "layout")]
    [InlineData("""{"layout":1,"faces":[]}""", "layout")]
    [InlineData("""{"layout":null,"faces":[]}""", "layout")]
    [InlineData("""{"layout":"Normal","faces":[{"abilities":["Typo"]}]}""", "faces[0].abilities[0]")]
    [InlineData("""{"layout":"Normal","faces":[{"abilities":["EffectDef.Draw"]}]}""", "faces[0].abilities[0]")]
    public void ReportsTheMemberOfBadInput(string body, string path) => Refuses(Header + body + "}", path);

    [Fact]
    public void RefusesBadFraming()
    {
        Refuses(Header, "definition");
        Refuses(Header + """{"layout":"Normal","faces":[""", "faces[0]");
        Refuses(Header + Body, "definition");
        Refuses(Header + Body + "}true", "definition");
        Refuses(Header.Replace(":1,", ":2,", StringComparison.Ordinal) + Body + "}", "version");
        Refuses(Header.Replace("TestCard", "OtherCard", StringComparison.Ordinal) + Body + "}", "classKey");
        Refuses(Header.Replace("Test Card", "Other Card", StringComparison.Ordinal) + Body + "}", "name");
        Refuses(Header + """{"layout":"Normal",/* comment */"faces":[]}""" + "}", "definition");
        Refuses(Header + """{"layout":"Normal","faces":[],}""" + "}", "definition");
    }

    [Fact]
    public void RefusesBrokenUtf8()
    {
        var input = Header + Body + "}";
        var bytes = Encoding.UTF8.GetBytes(input);
        bytes[input.IndexOf("Test Card", StringComparison.Ordinal)] = 0xFF;
        var error = Assert.Throws<FormatException>(() => DefinitionText.Read(bytes, "TestCard", "Test Card"));
        Assert.Contains("name", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RefusesExcessiveDepth()
    {
        const string prefix = """{"layout":"Normal","faces":[{"spell":{"effect":{"$type":"Destroy","who":{"$type":"Each","filter":{"$type":"ZoneSelector","zone":"Battlefield","filter":""";
        const string nested = """{"$type":"Not","a":""";
        var input = Encoding.UTF8.GetBytes(Header + prefix + string.Concat(Enumerable.Repeat(nested, 70))
            + """ "AnyObject" """ + new string('}', 74) + "]} }");
        var error = Assert.Throws<FormatException>(() => DefinitionText.Read(input, "TestCard", "Test Card"));
        Assert.Contains("depth", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("faces[0].spell.effect.who.filter", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadsExplicitDefaultsAndNormalizesConditionFirst()
    {
        var body = Body.Replace(""" "abilities":[] """.Trim(), """ "abilities":[],"spell":null """.Trim(), StringComparison.Ordinal);
        var input = Encoding.UTF8.GetBytes(Header + body + "}");
        var value = DefinitionText.Read(input, "TestCard", "Test Card");
        var rewritten = Encoding.UTF8.GetString(DefinitionText.Write("TestCard", value));
        Assert.DoesNotContain("spell", rewritten, StringComparison.Ordinal);
        var timing = DefinitionText.ReadValue("""{"window":"AnyTime","limit":"None","conditionFirst":true}"""u8, typeof(TimingDef));
        Assert.Equal(TimingDef.AnyTime, timing);
        Assert.DoesNotContain("conditionFirst", Encoding.UTF8.GetString(DefinitionText.WriteValue(typeof(TimingDef), timing)),
            StringComparison.Ordinal);
    }

    private sealed record Planted(int Number, string Caption) : IDefinitionData;

    [Fact]
    public void ReadsAnOrdinaryNewRecordAndKeepsPrintableUnicode()
    {
        var schema = new DefinitionSchema([typeof(Planted)]);
        var original = new Planted(7, "Élan — 🦊");
        var bytes = DefinitionText.WriteValue(typeof(IDefinitionData), original, schema);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains(original.Caption, text, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u", text, StringComparison.Ordinal);
        Assert.EndsWith("\n", text, StringComparison.Ordinal);
        Assert.Equal(original, DefinitionText.ReadValue(bytes, typeof(IDefinitionData), schema));
    }

    [Fact]
    public void ReadsTwoCardsConcurrently()
    {
        CardDefinition[] samples = [CardDefinition.Creature("One", "{W}", 1, 2), CardDefinition.Creature("Two", "{R}", 2, 1)];
        Parallel.ForEach(samples, sample =>
        {
            var key = sample.Name;
            Assert.Equal(sample, DefinitionText.Read(DefinitionText.Write(key, sample), key, sample.Name));
        });
    }

    [Fact]
    public void PreservesTheOperandsAndAssociationOfLogicalFilters()
    {
        var a = ObjectFilter.Is(CardType.Artifact);
        var b = ObjectFilter.Is(CardType.Creature);
        var c = ObjectFilter.Is(CardType.Enchantment);
        Distinct<ObjectFilter>((a & b) & c, a & (b & c), copy =>
        {
            var both = Assert.IsType<ObjectFilter.And>(copy);
            Assert.IsType<ObjectFilter.And>(both.A);
            Assert.Equal(c, both.B);
        });
        Distinct<ObjectFilter>((a | b) | c, a | (b | c), copy =>
        {
            var either = Assert.IsType<ObjectFilter.Or>(copy);
            Assert.IsType<ObjectFilter.Or>(either.A);
            Assert.Equal(c, either.B);
        });
        foreach (var tag in new[] { "And", "Or" })
        {
            var invalid = Encoding.UTF8.GetBytes($$"""{"$type":"{{tag}}","operands":[]}""");
            Assert.Contains("operands", Assert.Throws<FormatException>(() =>
                DefinitionText.ReadValue(invalid, typeof(ObjectFilter))).Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void PreservesTheStoredTargetFilterAndRules()
    {
        var described = TargetSpec.Target("another target creature");
        var typed = described with { Filter = Selector.Permanents(ObjectFilter.Is(CardType.Creature)) };
        Distinct(described, typed, copy => Assert.Equal(described.Filter, copy.Filter));
        Distinct(described, described with { Rules = TargetRules.None }, copy => Assert.Equal(described.Rules, copy.Rules));
        var unlabelled = new TargetSpec(typed.Filter, 1, 1, TargetRules.None);
        Distinct(unlabelled, unlabelled with { Filter = Selector.Permanents(ObjectFilter.Is(CardType.Artifact)) },
            copy => Assert.Equal(unlabelled.Filter, copy.Filter));
    }

    [Fact]
    public void PreservesEachInstructionWithItsJoinAndSubject()
    {
        var original = (EffectDef.Instructions)Majik.Core.Tests.Definitions.Cases.DefinitionCases.All[typeof(EffectDef.Instructions)].Example();
        var changed = original with { Subjects = Seq.Of(EffectDef.StepSubject.Named, EffectDef.StepSubject.Shared) };
        Distinct<EffectDef>(changed, original, value =>
        {
            var copy = Assert.IsType<EffectDef.Instructions>(value);
            Assert.Equal(changed.Steps, copy.Steps);
            Assert.Equal(changed.Joins, copy.Joins);
            Assert.Equal(changed.Subjects, copy.Subjects);
        });
    }

    private static void Distinct<T>(T original, T different, Action<T> check)
    {
        var text = DefinitionText.WriteValue(typeof(T), original);
        Assert.False(text.AsSpan().SequenceEqual(DefinitionText.WriteValue(typeof(T), different)));
        var copy = Assert.IsAssignableFrom<T>(DefinitionText.ReadValue(text, typeof(T)));
        Assert.Equal(original, copy);
        check(copy);
    }

    private static void Refuses(string text, string path)
    {
        var error = Assert.Throws<FormatException>(() =>
            DefinitionText.Read(Encoding.UTF8.GetBytes(text), "TestCard", "Test Card"));
        Assert.Contains("Test Card", error.Message, StringComparison.Ordinal);
        Assert.Contains(path, error.Message, StringComparison.Ordinal);
        Assert.Matches(@"byte [0-9]+", error.Message);
    }
}
