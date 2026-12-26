using System.Collections.Frozen;
using System.Globalization;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// CR 702.75a — every claimed "Hideaway N" line is played: the permanent enters, its controller looks at the top N cards, one is
/// exiled face down and linked to it, the rest go to the bottom, and a control change lets the new controller look. The
/// access lines of the other hideaway cards are their own lines and keep those cards outside the claim.
/// </summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[CatalogOwner(typeof(HideawayKeywordFamily))]
[PlaysFamily("hideaway")]
public sealed partial class HideawayLinesInAGameTests
{
    private static WholeLineFamily Family => FamilyRegistry.LineFamily("hideaway");
    public static readonly IReadOnlyDictionary<string, string> NotYet = FrozenDictionary<string, string>.Empty;

    public static TheoryData<string> Cards() => Family.Cards();

    private static readonly string[] Lands = ["Forest", "Island", "Swamp", "Mountain", "Plains", "Wastes", "Forest", "Island"];

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EachNamedCardHidesItsCardsAndLinksThem(string name)
    {
        var values = Family.LinesOf(name).Select(line => line.Reading.Parameters.Split(';').Select(
            value => int.Parse(value, CultureInfo.InvariantCulture)).ToArray()).Single();
        using var game = new TestGame(alice: new TestSeat(Deck: Lands));
        var looks = new List<int>();
        game.Script(game.Alice).QueueFromRevealed((revealed, _) => { looks.Add(revealed.Count); return revealed[^1]; });
        if (values.Length > 1) game.Script(game.Alice).QueueFromRevealed((revealed, _) => { looks.Add(revealed.Count); return revealed[^1]; });

        var bearer = game.Enter(game.Alice, name);
        await game.ResolveAsync();

        looks.Should().Equal(values.Select(value => Math.Min(value, Lands.Length)));
        var exiled = game.Alice.Zones.Exile.GetCards().ToList();
        exiled.Should().HaveCount(values.Length).And.OnlyContain(card => ((Card)card).IsExiledFaceDown);
        bearer.ExiledBy(bearer.Ref).Should().BeEquivalentTo(exiled);
        game.Alice.Zones.Library.Count.Should().Be(Lands.Length - values.Length);
        foreach (var card in exiled.Cast<Card>())
        {
            card.MayLookAtFaceDownExile(game.Alice).Should().BeTrue();
            card.MayLookAtFaceDownExile(game.Bob).Should().BeFalse();
        }
    }

    // Every line of the pool, the fourteen cards whose other lines are not read yet included. An ability the reading adds
    // beside the printed ones is as wrong as one it lacks.
    [Fact]
    public void EachReadingOfThePoolIsThePrintedKeywordsAndNothingElse()
    {
        var readings = FamilyCards.PoolLines().SelectMany(row => row.Lines
            .Select(line => Family.Read(row.Card, line.RecordText))).OfType<LineReading>().ToList();
        readings.Should().HaveCount(15);
        foreach (var reading in readings)
            Family.Define(reading)!.Value.Should().Equal(reading.Parameters.Split(';').Select(value =>
                (AbilityDef)new AbilityDef.Keyword("Hideaway") { Value = int.Parse(value, CultureInfo.InvariantCulture) }));
    }

    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.BinderTrigger, "Mosswort Bridge", "Hideaway")]
    public async Task TheTriggerIsTheKeywordsOwnAndStaysItsPrintedControllers()
    {
        using var game = new TestGame(alice: new TestSeat(Deck: Lands));
        var asked = new[] { 0, 0 };
        game.Script(game.Alice).QueueFromRevealed((revealed, _) => { asked[0]++; return revealed[0]; });
        game.Script(game.Bob).QueueFromRevealed((revealed, _) => { asked[1]++; return revealed[0]; });
        var bearer = (Permanent)game.Enter(game.Alice, "Mosswort Bridge");
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Services.Stack.GetAll().OfType<Majik.Core.Abilities.TriggeredAbility>()
                .Where(trigger => trigger.KeywordName == "Hideaway").Should().ContainSingle().Which.KeywordValue.Should().Be(4);
            bearer.ChangeController(game.Bob);
            return PriorityAction.Pass;
        });

        await game.ResolveAsync();

        asked.Should().Equal([1, 0], "the trigger is Alice's: she is asked, once, though Bob controls the land when it resolves");
        var hidden = (Card)game.Alice.Zones.Exile.GetCards().Single();
        hidden.MayLookAtFaceDownExile(game.Alice).Should().BeTrue();
        hidden.MayLookAtFaceDownExile(game.Bob).Should().BeTrue("Bob controls the permanent that hid it");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CompletedCardsPassTheDeckGate(int seats)
    {
        var cards = Family.PlayedCards();
        cards.Should().Contain("Watcher for Tomorrow");
        CardPlayability.RefusedIn(cards, EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
    }
}
