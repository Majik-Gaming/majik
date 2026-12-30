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
    [InlineData("named Saga binder", SagaBodies, """class Fixture { object LegacyBodies = new Dictionary<string, object> { ["Zz Route Fixture"] = new() }; }""")]
    [InlineData("partial spell template", PartialList, """class Fixture { string[] Unimplemented = ["Zz Route Fixture"]; }""")]
    public void ANewNameOnAnOldRouteFails(string route, string path, string code)
    {
        var current = SourceRoutes(new SourceFixture(new() { [path] = code }));
        var problem = Assert.Single(Rises(current.Where(entry => entry.Route == route).ToHashSet(), [], []));
        Assert.Contains($"{route}: {FixtureName}", problem, StringComparison.Ordinal);
        Assert.Contains("add or extend a line family", problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(CardData + "/FixtureBinder.cs", """class Fixture { bool Bind(Card card) => card.Name == "Grizzly Bears"; }""", "Grizzly Bears")]
    [InlineData("Majik.Core/CardText/Families/Fixture.cs", """class Fixture { string[] Names = ["Grizzly Bears"]; bool Reads(Row any) => Names.Contains(any.Name); }""", "Grizzly Bears")]
    [InlineData("Majik.Core/Game/Fixture.cs", """class Fixture { const string Bears = "Grizzly Bears"; bool Is(ICard it) => it.PrintedName is Bears; }""", "Grizzly Bears")]
    [InlineData(CardData + "/SpellTemplates/Fixture.cs", """class Fixture { bool CanBind(Context c) => c.Row.Name.Equals("grizzly bears", IgnoreCase); }""", "grizzly bears")]
    [InlineData("Majik.Core/Effects/Fixture.cs", """class Fixture { bool Is(ICard it) => it.Name == "Ornithopter"; }""", "Ornithopter")]
    public void ACardNamedInTheEngineCodeFailsHoweverItIsAskedFor(string path, string code, string name)
    {
        var current = SourceRoutes(new SourceFixture(new() { [path] = code }));
        Assert.Equal(new Entry(NamedCode, name), Assert.Single(current));
        Assert.False(OtherCardsPrint(name));
        Assert.Contains("may not single out a card", Assert.Single(Rises(current, [], [])), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Majik.Core/Game/Fixture.cs", """class Fixture { /* "Grizzly Bears" */ } // "Grizzly Bears" is an example.""")]
    [InlineData("Majik.Core/Game/Fixture.cs", """class Fixture { string Word = "index"; }""")]
    [InlineData(CardData + "/UnsupportedSpells.cs", """class Fixture { string[] Names = ["Grizzly Bears"]; }""")]
    public void ACommentAWordAndARefusalNameNoCard(string path, string code) =>
        Assert.Empty(SourceRoutes(new SourceFixture(new() { [path] = code })));

    [Fact]
    public void AKeywordThatIsAlsoACardsNameIsAKeyword()
    {
        Assert.Contains("Level up", PoolNames.Value.AnyCase);
        Assert.True(OtherCardsPrint("Level up"));
    }

    [Fact]
    public void ACardThatBecomesPlayableThroughTheTextBindersFails()
    {
        const string record = Records + "/zz-route-fixture.tsv";
        static string[] New(string? then, string[] changed, params Entry[] before) =>
            [.. NewFromText([FixtureName], changed, [.. before], new SourceFixture(then is null ? [] : new() { [record] = then }))];
        static string Record(string proof) => CardRecords.Format(new(FixtureName, "0", [new(1, proof.Length == 0 ? [] : [proof], "Flying")]));

        Assert.Contains(FixtureName, Assert.Single(New(null, [record])), StringComparison.Ordinal);
        Assert.Single(New(Record(""), [record]));
        Assert.Single(New(Record("family:flying()"), [], new Entry(Partial, FixtureName)));
        // Another proof for a card that was playable, and a card this change leaves alone.
        Assert.Empty(New(Record("family:flying()"), [record]));
        Assert.Empty(New(Record("family:flying()"), []));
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
        var problem = Assert.Single(Rises(current, old, []));
        Assert.Contains(JsonOnly, problem, StringComparison.Ordinal);
        Assert.Contains("Delete that file together with a removed factory", problem, StringComparison.Ordinal);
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

    // The chapter reader leaves a Saga with a named body to that body, whatever the chapter says.
    [Fact]
    public void AnExceptionExpiresThoughAReaderLeavesTheNameToItsOldRoute()
    {
        var name = SagaBinder.LegacyBodyNames.First();
        var card = new CardEntity
        {
            Name = name, TypeLine = "Enchantment — Saga", Layout = "saga", ManaCost = "{1}{W}", OracleText = "I, II — Create a 1/1 white Soldier creature token.",
        };
        Assert.Contains("is now read", ExceptionProblem(new(new(Saga, name), "I, II — Create a 1/1 white Soldier creature token.", FixtureItem), card)!,
            StringComparison.Ordinal);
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
