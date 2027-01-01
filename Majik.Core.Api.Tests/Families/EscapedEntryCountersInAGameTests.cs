using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(EscapedEntryCountersFamily.FamilyName)]
[Trait("Category", "Guard")]
public sealed class EscapedEntryCountersInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity row) => NamedCardFactory.DeclaredDefinitionOf(row.Name)?.Faces[0].Abilities
        .Any(frame => frame is EscapedEntryCountersDef) == true;

    public static TheoryData<string> Cards() => FamilyRegistry.LineFamily(EscapedEntryCountersFamily.FamilyName).Cards();

    public static IPlaysLine LineGame => CardLineGame.OfCard(Play);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryCreatureGetsItsPrintedCountersOnEntry(string name) => Play(name);

    // CR 702.138b, 707.10: a copy isn't cast, so it didn't escape. The spell behind it on the stack did.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfAnEscapedSpellDidNotEscape(int seats)
    {
        using var game = Table.New(atLeast: seats);
        var you = game.Alice;
        var card = game.Place(you, "Voracious Typhon", ZoneType.Graveyard);
        game.SetTurn(you);
        game.AddMana(you, "{5}{G}{G}");
        for (var i = 0; i < 4; i++) game.Place(you, "Forest", ZoneType.Graveyard);
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(card, [],
            AlternativeCost: new EscapeAlternativeCost(Majik.Core.ValueObjects.ManaCost.Parse("{5}{G}{G}"), 4))));
        await SpellCopier.PushCopyOfTopSpellAsync(game.Services.Stack, game.Services.Stack.Top!,
            game.Services.Decisions, game.Context(game.Bob), game.Bob);
        await game.ResolveAsync();
        var copy = Assert.Single(game.Bob.Zones.Battlefield.CardsView.OfType<Permanent>(), p => p.IsToken);
        Assert.Equal(0, copy.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(ZoneType.Battlefield, card.Zone);
        Assert.Equal(3, Assert.IsAssignableFrom<Permanent>(card).Counters.Count(CounterType.PlusOnePlusOne));
    }

    private static async Task Play(string name)
    {
        await CheckEntry(name, chooseFirst: false);
        if (name == "Tizerus Charger") await CheckEntry(name, chooseFirst: true);
    }

    private static async Task CheckEntry(string name, bool chooseFirst)
    {
        using var game = Table.New(deck: ["Island", "Forest", "Swamp", "Mountain", "Plains", "Island", "Forest"]);
        var you = game.Alice;
        game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(you);
        var card = Assert.IsAssignableFrom<Permanent>(game.Place(you, name, ZoneType.Hand));
        var text = EmbeddedCardRepository.Shared.GetByName(name)!.OracleText!;
        var expectedCount = text.Contains("with three +1/+1", StringComparison.Ordinal) ? 3
            : text.Contains("with two +1/+1", StringComparison.Ordinal) ? 2 : 1;
        var choiceExpected = text.Contains("your choice", StringComparison.Ordinal);
        var selected = choiceExpected && !chooseFirst ? CounterType.Flying : CounterType.PlusOnePlusOne;
        var unselected = selected == CounterType.Flying ? CounterType.PlusOnePlusOne : CounterType.Flying;
        game.AddMana(you, card.ManaCostValue.ToBraceString());
        Assert.True(await game.CastAsync(you, card));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, card.Zone);
        Assert.Equal(0, card.Counters.Count(selected));
        Assert.Equal(0, card.Counters.Count(unselected));

        game.Leave(card, ZoneType.Graveyard);
        var escape = card.PrintedEscape!;
        game.AddMana(you, escape.ManaCost.ToBraceString());
        for (var i = 0; i < escape.ExileCount; i++) game.Place(you, "Island", ZoneType.Graveyard);
        var observed = -1;
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Battlefield && ReferenceEquals(move.ArrivedCard, card))
                observed = card.Counters.Count(selected);
        });

        var choices = 0;
        game.Script(you).OtherDeclarativeYesNoAnswer = _ =>
        {
            choices++;
            return chooseFirst;
        };
        var context = game.Context();
        var dry = new OfferDryRun(context, game.Services.Effects);
        var offer = Assert.Single(CastOptions.Candidates(you, context).Where(way =>
            ReferenceEquals(way.Card, card) && way.Alternative is EscapeAlternativeCost)
            .Select(dry.Offer).OfType<CastOption>());
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(card, [], AlternativeCost: offer.Alternative)));
        Assert.Equal(0, choices);
        await game.ResolveAsync();
        Assert.Equal(expectedCount, observed);
        Assert.Equal(expectedCount, card.Counters.Count(selected));
        Assert.Equal(choiceExpected ? 1 : 0, choices);
        Assert.Equal(0, card.Counters.Count(unselected));
    }
}
