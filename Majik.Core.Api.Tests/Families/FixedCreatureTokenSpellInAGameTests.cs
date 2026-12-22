using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(FixedCreatureTokenSpellFamily.FamilyName)]
public sealed class FixedCreatureTokenSpellInAGameTests
{
    private static readonly IReadOnlyDictionary<string, string> Costs = new Dictionary<string, string>
    {
        ["Brightcap Badger // Fungus Frolic"] = "2G",
        ["Call of the Conclave"] = "GW",
        ["Captain's Call"] = "3W",
        ["Dragon Fodder"] = "1R",
        ["Goblin Rally"] = "3RR",
        ["Hop to It"] = "2W",
        ["Hordeling Outburst"] = "1RR",
        ["Icatian Town"] = "5W",
        ["Krenko's Command"] = "1R",
        ["Midnight Haunting"] = "2W",
        ["Raise the Alarm"] = "1W",
        ["Release the Dogs"] = "3W",
        ["Spectral Procession"] = "WWW",
        ["Spore Swarm"] = "3G",
        ["Sprout"] = "G",
        ["Take Up Arms"] = "4W",
        ["Talrand's Invocation"] = "2UU",
    };

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => Costs.ContainsKey(card.Name);

    public static TheoryData<string> Names() => new(Costs.Keys);

    [Theory]
    [MemberData(nameof(Names))]
    public async Task EachCompiledSpellCreatesThePrintedTokenCohort(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var family = new FixedCreatureTokenSpellFamily();
        var printed = Assert.Single(PrintedLines.Of(row).Skip(1), line => family.Read(row, line) is not null);
        var face = FaceCast.Printing(row, printed);
        var reading = Assert.IsType<LineReading>(family.Read(row, printed));
        LineText.Prints(family.TryRender(reading)!, printed.RecordText, row).Should().BeTrue();
        family.Uncite(family.Cite(reading), row).Should().Be(reading);
        NamedCardFactory.DefinitionOf(name)!.Faces[face.IsInset ? 1 : 0].Spell.Should().Be(family.DefineSpell(reading));

        using var game = new TestGame();
        var spell = (Card)game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, Costs[name]);
        (await game.ActAsync(game.Alice, face.Cast(spell))).Should().BeTrue();
        Tokens(game).Should().BeEmpty();
        await game.ResolveAsync();

        var expected = PrintedTokens(LineText.Bare(printed.Text));
        expected.Compare(game.Alice, Tokens(game), expected.Count);
        // CR 715.3d: a resolved Adventure is exiled.
        spell.Zone.Should().Be(face.IsInset ? ZoneType.Exile : ZoneType.Graveyard);
    }

    [Theory]
    [InlineData("Raise the Alarm")]
    [InlineData("Spectral Procession")]
    [InlineData("Release the Dogs")]
    public async Task CopiesHaveTheirOwnControllerAndReplacementAwareEntryBatch(string name)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var copier = game.Players[^1];
        await ScenarioKit.PutReplacement(game, copier, "Doubling Season");
        var batches = game.Record<CardsMovedTogetherEvent>();
        var casts = game.Record<SpellCastEvent>();

        await ScenarioKit.CastAndCopy(game, game.Alice, copier, name, Costs[name]);

        var tokens = Tokens(game);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var expected = PrintedTokens(Assert.Single(PrintedLines.Of(row).Skip(1)).RecordText);
        expected.Compare(game.Alice, tokens.Where(token => token.Controller == game.Alice), expected.Count);
        expected.Compare(copier, tokens.Where(token => token.Controller == copier), 2 * expected.Count);
        tokens.Should().HaveCount(3 * expected.Count);
        batches.Select(batch => batch.Moves.Moves.Count(move => move.ToZone == ZoneType.Battlefield
            && move.ArrivedCard is Permanent { IsToken: true })).Where(count => count > 0)
            .Should().Equal(2 * expected.Count, expected.Count);
        casts.Count(e => e.Spell.Card.Name == name).Should().Be(1);
    }

    [Theory]
    [InlineData("WWW", 3, 0)]
    [InlineData("2WW", 2, 2)]
    [InlineData("4W", 1, 4)]
    [InlineData("6", 0, 6)]
    public async Task SpectralProcessionSpendsTheActualAnnouncedHybridAlternatives(string mana, int white, int colorless)
    {
        using var game = new TestGame();
        const string name = "Spectral Procession";
        var card = await ScenarioKit.Cast(game, game.Alice, name, mana);
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Same(card, spell.Card);
        Assert.Equal(6, card.ManaCostValue.TotalValue);
        Assert.Equal(white + colorless, spell.ManaSpent.Units.Count);
        Assert.Equal(white, spell.ManaSpent.Units.Count(unit => unit.Color == ManaColor.White));
        Assert.Equal(colorless, spell.ManaSpent.Units.Count(unit => unit.Color == ManaColor.Colorless));
        Assert.Empty(game.Alice.ManaPool.Units);
        await game.ResolveAsync();
        PrintedTokens("Create three 1/1 white Spirit creature tokens with flying.").Compare(game.Alice, Tokens(game), 3);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AllCompleteRecordsPassProductionAdmission(int seats) =>
        CardPlayability.RefusedIn(Costs.Keys, EmbeddedCardRepository.Shared, seats).Should().BeEmpty();

    private static TriggeredCreatureToken PrintedTokens(string text) =>
        Assert.IsType<TriggeredCreatureToken>(TriggeredCreatureToken.Read("c" + text[1..^1]));

    private static Permanent[] Tokens(TestGame game) => game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards())
        .OfType<Permanent>().Where(permanent => permanent.IsToken).ToArray();
}
