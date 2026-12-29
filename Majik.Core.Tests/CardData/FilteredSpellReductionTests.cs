using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public class FilteredSpellReductionTests
{
    [Theory]
    [Trait("Category", "Guard")]
    [InlineData("Artifact spells you cast cost {1} less to cast.", true)]
    [InlineData("Instant and sorcery spells you cast cost {1} less to cast.", true)]
    [InlineData("Colorless Eldrazi spells you cast cost {2} less to cast.", true)]
    [InlineData("Nonartifact creature spells you cast cost {1} less to cast.", true)]
    [InlineData("Each spell you cast that's red or green costs {1} less to cast.", true)]
    [InlineData("Artifact spells you cast cost {1} less to cast. Draw a card.", false)]
    [InlineData("Artifact spells you cast cost {1} less to cast.\n", false)]
    [InlineData("Artifact spells you cast cost {U} less to cast.", false)]
    [InlineData("Artifact or enchantment creature spells you cast cost {1} less to cast.", false)]
    [InlineData("Each spell you cast that's red and green costs {1} less to cast.", false)]
    [InlineData("Spells of the chosen type you cast cost {1} less to cast.", false)]
    [InlineData("During your turn, artifact spells you cast cost {1} less to cast.", false)]
    public void GrammarConsumesTheWholeClauseOrDeclinesIt(string clause, bool supported)
    {
        var grammar = Grammar.Engine.Start();
        var frame = grammar.Read<CostModifierDef>(NodeKind.Ability, new Phrase(clause));
        if (supported) grammar.Render(NodeKind.Ability, frame!).Should().Be(clause);
        else frame.Should().BeNull();
    }

    // CR 109.5, 601.2f, 702.41, 707.2. Ownership is independent of the current
    // controller, and each copied permanent has its own reduction.
    [Fact]
    public async Task AffinityAndTax_RepriceAcrossControlChangesAndSimultaneousRemoval()
    {
        using var game = new TestGame(carol: new());
        var alice = game.Alice;
        game.SetTurn(alice);
        var first = (Permanent)game.Place(alice, "Darksteel Ingot");
        var second = (Permanent)game.Place(alice, "Darksteel Ingot");
        var frog = game.Place(alice, "Frogmite", ZoneType.Hand);
        var sculptor = (Permanent)game.Place(game.Bob, "Etherium Sculptor");
        Price().Should().Be("{2}");

        game.Place(game.Carol, "Sphere of Resistance");
        Price().Should().Be("{3}");
        var fork = SandboxGame.From(game.Players, new GameRandom(19), _ => new ScriptedAgent { PlainAnswers = true },
            liveTurnState: game.Services.TurnState);
        string ForkPrice() => CostReduction.GetEffectiveCost(fork.State.CardMap[frog.InstanceId], fork.State.PlayerFor(alice)).ToBraceString();
        ForkPrice().Should().Be("{3}");
        game.Services.Effects.Register(ControlEffects.Gain(sculptor, alice));
        sculptor.Owner.Should().BeSameAs(game.Bob);
        Price().Should().Be("{1}");  // Three artifacts and one Sculptor against the tax.
        ForkPrice().Should().Be("{3}");

        CopyEffects.RegisterCopy(game.Services.Effects, first, sculptor);
        Price().Should().Be("{0}");
        using (game.Game.EnterScope())
        {
            var resolution = new ResolutionContext(alice, null, game.Context(alice), []);
            await Fx.MoveToExileAsync([first, second], resolution);
        }
        Price().Should().Be("{3}");
        game.Leave(sculptor, ZoneType.Exile);
        Price().Should().Be("{5}");
        game.AddMana(alice, "GGGG");
        new OfferDryRun(game.Context(alice), game.Services.Effects).WhyNotCast(frog, null, null).Should().NotBeNull();
        alice.ManaPool.Total.Should().Be(4);
        game.AddMana(alice, "G");
        (await game.CastAsync(alice, frog)).Should().BeTrue();
        alice.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();
        frog.Zone.Should().Be(ZoneType.Battlefield);

        string Price() => CastOptions.Candidates(alice, game.Context(alice)).Single().ManaCost.ToBraceString();
    }

    [Fact]
    public async Task RedAndGreenSpellMatchesOneUnionAndKeepsBothColoredPips()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var source = game.Place(alice, "Goblin Anarchomancer");
        var rampager = game.Place(alice, "Ghor-Clan Rampager", ZoneType.Hand);
        game.SetTurn(alice);
        var context = game.Context(alice);
        CastOptions.Candidates(alice, context).Single().ManaCost.ToBraceString().Should().Be("{1}{R}{G}");
        game.AddMana(alice, "RG");
        new OfferDryRun(context, game.Services.Effects).WhyNotCast(rampager, null, null).Should().NotBeNull();
        game.AddMana(alice, "G");
        (await game.CastAsync(alice, rampager)).Should().BeTrue();
        alice.ManaPool.Total.Should().Be(0);
        game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();
        alice.ManaPool.Total.Should().Be(0);
        rampager.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task GenericReductionStillRequiresColorlessMana()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        game.Place(alice, "Heartless Summoning");
        var reshaper = game.Place(alice, "Matter Reshaper", ZoneType.Hand);
        game.SetTurn(alice);
        var context = game.Context(alice);
        CastOptions.Candidates(alice, context).Single().ManaCost.ToBraceString().Should().Be("{C}");
        game.AddMana(alice, "G");
        new OfferDryRun(context, game.Services.Effects).WhyNotCast(reshaper, null, null).Should().NotBeNull();
        game.AddMana(alice, "C");
        (await game.CastAsync(alice, reshaper)).Should().BeTrue();
        alice.ManaPool.Units.Should().ContainSingle().Which.Color.Should().Be(Majik.Core.ValueObjects.ManaColor.Green);
        await game.ResolveAsync();
        reshaper.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData("Affinity for artifacts", true)]
    [InlineData("Affinity for artifact creatures", true)]
    [InlineData("Affinity for Swamps", true)]
    [InlineData("This spell costs {2} less to cast for each artifact creature you control.", true)]
    [InlineData("Affinity for artifacts and draw two cards", false)]
    [InlineData("This spell costs {2} less to cast for each creature you control. Draw a card.", false)]
    [InlineData("This spell costs {G} less to cast for each green creature you control.", true)]
    public void BattlefieldReductionGrammarReadsTheWholeClause(string clause, bool supported) =>
        GrammarConsumesTheWholeClauseOrDeclinesIt(clause, supported);

    [Fact]
    public async Task BattlefieldReductionCountsEachMatchingOccurrenceAndPreservesSpecialPips()
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "Blightsteel Colossus", ZoneType.Hand);
        var clause = "This spell costs {2} less to cast for each artifact Frog you control.";
        AffinityBinder.Bind(spell, new() { OracleText = $"{clause}\n{clause}" }).Should().BeTrue();
        game.Place(game.Alice, "Bonesplitter");
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Memnite");
        game.Place(game.Alice, "Frogmite");
        game.Place(game.Bob, "Frogmite");
        var price = CostReduction.GetEffectiveCost(spell, game.Alice, game.Players,
            Majik.Core.ValueObjects.ManaCost.Parse("{5}{C}{S}{G}"));
        price.ToBraceString().Should().Be("{1}{C}{S}{G}");
        game.AddMana(game.Alice, "GGGGGGG");
        (await game.CastAsync(game.Alice, spell)).Should().BeFalse();
        game.AddMana(game.Alice, "G");
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();
        spell.Zone.Should().Be(ZoneType.Battlefield);
    }

    public static TheoryData<int, int, int, string, string> ScaleCases()
    {
        var rows = new TheoryData<int, int, int, string, string>();
        foreach (var seats in new[] { 2, 5 })
        foreach (var irrelevant in new[] { 0, 10, 100 })
        {
            rows.Add(seats, irrelevant, 0, "{12}", "{12}");
            rows.Add(seats, irrelevant, 1, "{11}", "{12}");
            rows.Add(seats, irrelevant, 10, "{2}", "{3}");
        }
        return rows;
    }

    [Theory]
    [MemberData(nameof(ScaleCases))]
    public void RepeatedOffersReadTheCurrentSources(int seats, int irrelevant, int count, string before, string after)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new(), erin: new());
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Blightsteel Colossus", ZoneType.Hand);
        foreach (var seat in game.Players)
            for (int i = 0; i < irrelevant; ++i) game.Place(seat, "Forest");
        Card? source = null;
        for (int i = 0; i < count; ++i) source = game.Place(game.Alice, "Foundry Inspector");
        var context = game.Context();
        string Price() => CastOptions.Candidates(game.Alice, context).Single().ManaCost.ToBraceString();
        for (int quote = 0; quote < 1_000; ++quote) Assert.Equal(before, Price());
        game.Leave(source ?? game.Place(game.Bob, "Forest"), ZoneType.Exile);
        Assert.Equal(after, Price());
    }

    public static TheoryData<int, int, int, string> BattlefieldScaleCases()
    {
        var rows = new TheoryData<int, int, int, string>();
        foreach (var seats in new[] { 2, 5 })
        foreach (var irrelevant in new[] { 0, 10, 100 })
        {
            rows.Add(seats, irrelevant, 0, "{12}");
            rows.Add(seats, irrelevant, 1, "{11}");
            rows.Add(seats, irrelevant, 10, "{2}");
        }
        return rows;
    }

    [Theory]
    [MemberData(nameof(BattlefieldScaleCases))]
    public void RepeatedOffersReadEachBattlefieldAggregateOnce(int seats, int irrelevant, int count, string expected)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new(), erin: new());
        var spell = game.Place(game.Alice, "Blightsteel Colossus", ZoneType.Hand);
        foreach (var seat in game.Players)
            for (var i = 0; i < irrelevant; ++i) game.Place(seat, "Forest");
        var artifact = game.Place(game.Alice, "Memnite");
        if (count > 0)
            AffinityBinder.Bind(spell, new() { OracleText = string.Join('\n', Enumerable.Repeat(
                "This spell costs {1} less to cast for each artifact you control.", count)) });
        var context = game.Context();
        string Price() => CastOptions.Candidates(game.Alice, context).Single().ManaCost.ToBraceString();
        for (var quote = 0; quote < 1_000; ++quote) Assert.Equal(expected, Price());
        game.Leave(artifact, ZoneType.Exile);
        Price().Should().Be("{12}");
    }
}
