using System.Collections.Frozen;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// CR 602.2b, 608.2c, 608.2g, 702.75a, 607.2a — every claimed line "{cost}, {T}: You may play the exiled card without paying its
/// mana cost if &lt;condition&gt;." is played on its card: the costs are paid as it is activated, the condition is asked as it
/// resolves, and the card the permanent hid is played only when the condition holds. One game for each partition of the condition
/// (total power, damage dealt to an opponent, attackers declared, hands, libraries); the other lines of those cards are the
/// hideaway, enters-tapped and mana families' own.
/// </summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[CatalogOwner(typeof(PlayExiledCardActivationFamily))]
[PlaysFamily("play-exiled-card-activation")]
public sealed partial class PlayExiledCardActivationLinesInAGameTests
{
    private static WholeLineFamily Family => FamilyRegistry.LineFamily("play-exiled-card-activation");
    public static readonly IReadOnlyDictionary<string, string> NotYet = FrozenDictionary<string, string>.Empty;

    public static TheoryData<string> Cards() => Family.Cards();

    private static string Partition(string name) => PlayExiledCardActivationFamily.PartitionOf(Family.LinesOf(name).Single().Reading);

    private static string[] Deck(string hidden, int others) => [hidden, .. Enumerable.Repeat("Forest", others)];

    private static async Task Burn(TestGame game, string spell)
    {
        var card = game.Place(game.Alice, spell, ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        (await game.CastAsync(game.Alice, card, game.Bob)).Should().BeTrue();
        await game.ResolveAsync();
    }

    /// <summary>The card on its land, its controller's turn, with the condition true or false.</summary>
    private static async Task<(TestGame Game, Card Hidden, Permanent Land, ActivatedAbility Access)> Arrange(string name, bool holds)
    {
        var partition = Partition(name);
        var many = partition == PlayExiledCardActivationFamily.LibrarySize && !holds ? 25 : 6;
        var game = new TestGame(alice: new TestSeat(Deck: Deck("Grizzly Bears", many)), bob: new TestSeat(Deck: Deck("Forest", many)));
        switch (partition)
        {
            case PlayExiledCardActivationFamily.OpponentDamage when holds:
                await Burn(game, "Lightning Bolt");
                await Burn(game, "Shock");
                await Burn(game, "Shock");
                break;
            case PlayExiledCardActivationFamily.OpponentDamage:
                await Burn(game, "Shock");
                break;
            case PlayExiledCardActivationFamily.NoCardsInHand when !holds:
                game.Place(game.Bob, "Forest", ZoneType.Hand);
                break;
        }

        var hidden = (Card)game.Alice.Zones.Library.GetCards().First();
        game.Script(game.Alice).QueueFromRevealed(hidden);
        var land = (Permanent)game.Enter(game.Alice, name);
        await game.ResolveAsync();
        land.Untap();

        var creatures = partition == PlayExiledCardActivationFamily.TotalPower
            ? (holds ? 4 : 1)
            : partition == PlayExiledCardActivationFamily.Attacked ? 3 : 0;
        var giants = Enumerable.Range(0, creatures).Select(_ => (Permanent)game.Place(game.Alice, "Hill Giant")).ToArray();
        if (partition == PlayExiledCardActivationFamily.Attacked)
        {
            var attackers = holds ? giants : giants[..2];
            LiveAttack.Announce(LiveAttack.Declare(game.Alice, game.Bob, attackers));
            LiveAttack.End(game.Alice);
        }

        game.AddMana(game.Alice, "{W}{U}{B}{R}{G}{2}");
        game.Script(game.Alice).QueueYesNo(true);
        var access = land.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility);
        return (game, hidden, land, access);
    }

    // An ability the reading adds beside the printed one is as wrong as one it lacks.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public void TheReadingIsTheOneAbilityAndNothingElse(string name)
    {
        var reading = Family.LinesOf(name).Single().Reading;
        var defined = Family.Define(reading)!.Value;
        defined.Should().ContainSingle().Which.Should().Be(PlayExiledCardActivationFamily.FrameOf(reading.Parameters));
        var frame = defined.Single().Should().BeOfType<ActivatedAbilityDef>().Subject;
        frame.Effect.Should().BeOfType<EffectDef.PlayExiledCard>().Which.If.Should().NotBeNull();
        frame.Costs.Should().HaveCount(2).And.Contain(cost => cost is CostDef.TapSelf);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task TheCardIsPlayedWhenTheConditionHolds_AndTheCostIsPaid(string name)
    {
        var (game, hidden, land, access) = await Arrange(name, holds: true);
        using var _ = game;

        (await game.ActivateAsync(game.Alice, access)).Should().BeTrue();
        land.IsTapped.Should().BeTrue("{T} is a cost of the activation (CR 602.2b)");
        await game.ResolveAsync();

        hidden.Zone.Should().Be(ZoneType.Battlefield, "cast without paying its mana cost, with the mana of the cost only");
        hidden.IsExiledFaceDown.Should().BeFalse();
        land.ExiledBy(land.Ref).Should().BeEmpty();
        game.Script(game.Alice).YesNoAsked.Should().ContainSingle().Which.Should().Contain("Grizzly Bears");
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task NothingIsPlayedWhenTheConditionFails_ButTheCostWasPaid(string name)
    {
        var (game, hidden, land, access) = await Arrange(name, holds: false);
        using var _ = game;

        (await game.ActivateAsync(game.Alice, access)).Should().BeTrue("the condition is not looked at until it resolves");
        await game.ResolveAsync();

        land.IsTapped.Should().BeTrue();
        hidden.Zone.Should().Be(ZoneType.Exile);
        hidden.IsExiledFaceDown.Should().BeTrue();
        land.ExiledBy(land.Ref).Should().ContainSingle().Which.Should().BeSameAs(hidden);
        game.Script(game.Alice).YesNoAsked.Should().BeEmpty("a failed condition offers nothing and tells no one what is exiled");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CompletedCardsPassTheDeckGate(int seats)
    {
        var cards = Family.PlayedCards();
        cards.Should().Contain("Mosswort Bridge");
        CardPlayability.RefusedIn(cards, EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
    }
}
