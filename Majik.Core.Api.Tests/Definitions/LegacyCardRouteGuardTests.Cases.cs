using Majik.Core.CardData;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

public sealed partial class LegacyCardRouteGuardTests
{
    private const string FixtureName = "Zz Route Fixture";
    private const string FixtureItem = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348925325";

    [Theory]
    [InlineData("factory", Factories + "/Fixture.cs", """[CardName("Zz Route Fixture", "Plains", "Island")] class Fixture { }""")]
    [InlineData("legacy JSON", Cards + "/fixture.json", """{"name": "Zz Route Fixture", "faces": [{"name":"Other"}]}""")]
    [InlineData("inline factory", ImplementedNames, """class Fixture { string[] InlineFallbackNames = ["Zz Route Fixture"]; }""")]
    [InlineData("inline factory", NamedFactory, """class Fixture { object Build(string name) => name switch { "Zz Route Fixture" => new object(), _ => default! }; }""")]
    [InlineData("card name in binder", CardData + "/FixtureBinder.cs", """class Fixture { bool Bind(Card card) => card.Name == "Zz Route Fixture"; }""")]
    [InlineData("card name in spell template", CardData + "/SpellTemplates/Fixture.cs", """class Fixture { bool CanBind(Context ctx) => ctx.Entity.Name.Equals("Zz Route Fixture"); }""")]
    [InlineData("named Saga binder", SagaBodies, """class Fixture { object LegacyBodies = new Dictionary<string, object> { ["Zz Route Fixture"] = new() }; }""")]
    [InlineData("partial spell template", PartialList, """class Fixture { string[] Unimplemented = ["Zz Route Fixture"]; }""")]
    public void ANewNameOnAnOldRouteFails(string route, string path, string code)
    {
        var current = SourceRoutes(new SourceFixture(new() { [path] = code }));
        var problem = Assert.Single(Rises(current.Where(entry => entry.Route == route).ToHashSet(), [], []));
        Assert.Contains($"{route}: {FixtureName}", problem, StringComparison.Ordinal);
        Assert.Contains("add or extend a line family", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void FactoryNamesIgnoreCommentsAndPayloadAndReadConstants()
    {
        var routes = SourceRoutes(new SourceFixture(new()
        {
            [Factories + "/Fixture.cs"] = """
                // [CardName("Comment")]
                [CardNameAttribute(Prefix + " Fixture", "Plains", "Island")]
                class Fixture { const string Prefix = "Zz Route"; }
                """,
        }));
        Assert.Equal(new Entry(Factory, FixtureName), Assert.Single(routes));
    }

    [Fact]
    public void RemovingANameDoesNotMakeRoomForAnother()
    {
        var old = new Entry(Factory, "Zz Removed Fixture");
        var added = new Entry(Factory, FixtureName);
        Assert.Empty(Rises([], [old], []));
        Assert.Contains(FixtureName, Assert.Single(Rises([added], [old], [])), StringComparison.Ordinal);
    }

    [Fact]
    public void RemovingAFactoryThatHadJsonLeavesANewJsonOnlyRoute()
    {
        var json = new KeyValuePair<string, string>(Cards + "/fixture.json", """{"name": "Zz Route Fixture"}""");
        var old = SourceRoutes(new SourceFixture(new()
        {
            [json.Key] = json.Value,
            [Factories + "/Fixture.cs"] = """[CardName("Zz Route Fixture")] class Fixture { }""",
        }));
        var current = SourceRoutes(new SourceFixture(new() { [json.Key] = json.Value }));
        Assert.Contains(JsonOnly, Assert.Single(Rises(current, old, [])), StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnchangedOldRegistrationFailsWhenTheGameAdmitsTheCard()
    {
        var unchanged = new Entry(Factory, FixtureName);
        Assert.Empty(Rises([unchanged], [unchanged], []));
        Assert.Empty(AdmissionProblems(FixtureName, "text binder", admitted: false, [unchanged]));
        var problem = Assert.Single(AdmissionProblems(FixtureName, "text binder", admitted: true, [unchanged]));
        Assert.Contains(FixtureName, problem, StringComparison.Ordinal);
        Assert.Contains("give it its generated definition or hold it with a reason", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void AnExceptionExpiresWhenTheActualDefinitionReadersReadItsText()
    {
        var entry = new Entry(Factory, FixtureName);
        static CardEntity Card(string text) => new()
        {
            Name = FixtureName, Layout = "normal", TypeLine = "Creature — Bird",
            ManaCost = "{W}", Power = "1", Toughness = "1", OracleText = text,
        };
        var exception = new ExceptionRow(entry, "Flying", FixtureItem);

        Assert.Contains("never printed", ExceptionProblem(exception, Card("Vigilance"))!,
            StringComparison.Ordinal);
        Assert.Contains("is now read", ExceptionProblem(exception, Card("Flying"))!, StringComparison.Ordinal);
        Assert.Null(ExceptionProblem(exception with { Text = "This creature can use the fixture switch." },
            Card("This creature can use the fixture switch.")));
    }

    [Fact]
    public void AnExceptionAlsoExpiresWhenALayoutReaderReadsTheText()
    {
        var card = new CardEntity
        {
            Name = FixtureName, TypeLine = "Creature — Elf", Layout = "leveler",
            ManaCost = "{G}", Power = "1", Toughness = "1",
            OracleText = "Level up {1}{G}\nLEVEL 1-4\n2/2\nFlying\nLEVEL 5+\n4/4\nFlying",
        };
        var exception = new ExceptionRow(new(Factory, FixtureName), "LEVEL 1-4", FixtureItem);

        Assert.Contains("is now read", ExceptionProblem(exception, card)!, StringComparison.Ordinal);
    }

    private sealed class SourceFixture(Dictionary<string, string> files) : Ratchet.ITree
    {
        public string? Read(string path) => files.GetValueOrDefault(path);
        public byte[] ReadBytes(string path) => throw new NotSupportedException();
        public IReadOnlyList<string> Files(string folder) =>
            [.. files.Keys.Where(path => path.StartsWith(folder + "/", StringComparison.Ordinal))];
    }
}
