using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(FixedCreatureTokenSpellFamily.FamilyName)]
public sealed class FixedCreatureTokenSpellInAGameTests
{
    private static readonly IReadOnlyDictionary<string, string> Costs = new Dictionary<string, string>
    {
        ["Call of the Conclave"] = "GW",
        ["Dragon Fodder"] = "1R",
        ["Krenko's Command"] = "1R",
        ["Midnight Haunting"] = "2W",
        ["Raise the Alarm"] = "1W",
        ["Sprout"] = "G",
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
        var printed = Assert.Single(PrintedLines.Of(row).Skip(1));
        var family = new FixedCreatureTokenSpellFamily();
        var reading = Assert.IsType<LineReading>(family.Read(row, printed));
        family.TryRender(reading).Should().Be(printed.RecordText);
        family.Uncite(family.Cite(reading), row).Should().Be(reading);
        NamedCardFactory.DefinitionOf(name)!.Faces[0].Spell.Should().Be(family.DefineSpell(reading));

        using var game = new TestGame();
        var spell = await ScenarioKit.Cast(game, game.Alice, name, Costs[name]);
        Tokens(game).Should().BeEmpty();
        await game.ResolveAsync();

        var expected = PrintedTokens(printed.RecordText);
        expected.Compare(game.Alice, Tokens(game), expected.Count);
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task CopiesHaveTheirOwnControllerAndReplacementAwareEntryBatch()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var copier = game.Players[^1];
        await ScenarioKit.PutReplacement(game, copier, "Doubling Season");
        var batches = game.Record<CardsMovedTogetherEvent>();
        var casts = game.Record<SpellCastEvent>();

        await ScenarioKit.CastAndCopy(game, game.Alice, copier, "Raise the Alarm", "1W");

        var tokens = Tokens(game);
        var expected = PrintedTokens("Create two 1/1 white Soldier creature tokens.");
        expected.Compare(game.Alice, tokens.Where(token => token.Controller == game.Alice), 2);
        expected.Compare(copier, tokens.Where(token => token.Controller == copier), 4);
        tokens.Should().HaveCount(6);
        batches.Select(batch => batch.Moves.Moves.Count(move => move.ToZone == ZoneType.Battlefield
            && move.ArrivedCard is Permanent { IsToken: true })).Where(count => count > 0).Should().Equal(4, 2);
        casts.Count(e => e.Spell.Card.Name == "Raise the Alarm").Should().Be(1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AllSevenCompleteRecordsPassProductionAdmission(int seats) =>
        CardPlayability.RefusedIn(Costs.Keys, EmbeddedCardRepository.Shared, seats).Should().BeEmpty();

    private static TriggeredCreatureToken PrintedTokens(string text) =>
        Assert.IsType<TriggeredCreatureToken>(TriggeredCreatureToken.Read("c" + text[1..^1]));

    private static Permanent[] Tokens(TestGame game) => game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards())
        .OfType<Permanent>().Where(permanent => permanent.IsToken).ToArray();
}
