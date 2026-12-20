using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class ChooseColorEntryInAGameTests
{
    private const string Temple = "Temple of the Dragon Queen";
    private const string Citadel = "Sunken Citadel";

    public static TheoryData<string> ImplementedEntries()
    {
        var data = new TheoryData<string>();
        foreach (var row in EmbeddedCardRepository.Shared.Search(q: null, implementedOnly: true, limit: int.MaxValue))
            if (row.OracleText is { } oracle && Regex.IsMatch(oracle, @"(?:^|\. |\n)As [^,\r\n]+ enters, choose a color\."))
                data.Add(row.Name);
        return data;
    }

    [Theory]
    [MemberData(nameof(ImplementedEntries))]
    public async Task EveryImplementedPermanentWithThePrintedChoiceAsksExactlyOnceAsItEnters(string name)
    {
        using var game = new TestGame(new(Deck: [name]));
        var permanent = DeckCardInHand(game, game.Alice, name);
        var asks = 0;
        QueueColor(game, game.Alice, ManaColor.Blue, () => asks++);
        QueueColor(game, game.Alice, ManaColor.Blue, () => asks++);
        if (CurrentTypes.HasType(permanent, CardType.Land))
            await Play(game, game.Alice, permanent);
        else
        {
            var forest = game.Place(game.Alice, "Forest");
            game.AddMana(game.Alice, "5G");
            var cast = CurrentTypes.HasSubtype(permanent, CardSubtype.Aura)
                ? await game.CastAsync(game.Alice, permanent, forest)
                : await game.CastAsync(game.Alice, permanent);
            cast.Should().BeTrue();
            asks.Should().Be(0);
            await game.ResolveAsync();
        }
        permanent.Zone.Should().Be(ZoneType.Battlefield);
        asks.Should().Be(1);
        ColorChoice.Of(permanent)!.Chosen.Should().Be(ManaColor.Blue);
    }

    [Theory]
    [InlineData(Temple, ManaColor.Green, "G")]
    [InlineData(Citadel, ManaColor.Red, "R")]
    public async Task ADeckBuiltLandChoosesANonwhiteColorAndCanSpendItsSingleMana(string name, ManaColor color, string mana)
    {
        var creature = color == ManaColor.Green ? "Llanowar Elves" : "Monastery Swiftspear";
        using var game = new TestGame(new(Deck: [name, creature]));
        var land = DeckCardInHand(game, game.Alice, name);
        var spell = DeckCardInHand(game, game.Alice, creature);
        var asks = 0;
        QueueColor(game, game.Alice, color, () => asks++);

        await Play(game, game.Alice, land);

        asks.Should().Be(1);
        land.IsTapped.Should().BeTrue();
        var ability = ManaAbilityOf(land, 1);
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(land, ability))).Should().BeFalse();
        Fx.Untap(land).Should().BeTrue();
        ability.ManaGenerated.Should().Be(ManaCost.Parse(mana));
        await Tap(game, game.Alice, land, ability, mana);
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();
        spell.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.ManaPool.Total.Should().Be(0);
    }

    [Theory]
    [InlineData(null, false, false, true, 0)]
    [InlineData("Glorybringer", false, false, true, 0)]
    [InlineData("Glorybringer", true, false, false, 0)]
    [InlineData("Glorybringer", true, false, false, 1)]
    [InlineData("Universal Automaton", true, false, false, 0)]
    [InlineData(null, false, true, false, 0)]
    [InlineData("Glorybringer", false, true, false, 1)]
    [Validates(Temple, 1)]
    public async Task TempleSeparatelyOffersADragonRevealAndChecksItsControllersBattlefield(
        string? handName, bool reveal, bool control, bool tapped, int order)
    {
        using var game = new TestGame(new(Deck: [Temple]), carol: new());
        var land = DeckCardInHand(game, game.Alice, Temple);
        game.Place(game.Carol, "Glorybringer");
        if (control) game.Place(game.Alice, "Glorybringer");
        // A card with Dragon in its name and a Dragon controlled by another
        // seat cannot satisfy either half of the printed entry replacement.
        game.Place(game.Alice, Temple, ZoneType.Hand);
        var candidate = handName is null ? null : game.Place(game.Alice, handName, ZoneType.Hand);
        var reveals = game.Record<CardRevealedEvent>();
        game.Script(game.Alice).QueueYesNo(reveal);
        game.Script(game.Alice).QueueReplacementOrder(order);
        QueueColor(game, game.Alice, ManaColor.Blue);

        await Play(game, game.Alice, land);

        land.IsTapped.Should().Be(tapped);
        ColorChoice.Of(land)!.Chosen.Should().Be(ManaColor.Blue);
        if (reveal)
        {
            var seen = reveals.Should().ContainSingle().Which;
            seen.Card.Should().BeSameAs(candidate);
            seen.Player.Should().BeSameAs(game.Alice);
            seen.Viewers.Should().BeNull();
            seen.From.Should().Be(ZoneType.Hand);
            candidate!.Zone.Should().Be(ZoneType.Hand);
        }
        else reveals.Should().BeEmpty();
    }

    [Fact]
    [Validates(Temple, 2)]
    [Validates(Temple, 3)]
    public async Task TempleUsesTheNewControllersNewChoiceOnReentry()
    {
        using var game = new TestGame(new(Deck: [Temple]), carol: new());
        var land = DeckCardInHand(game, game.Alice, Temple);
        game.Place(game.Alice, "Glorybringer", ZoneType.Hand);
        var reveals = game.Record<CardRevealedEvent>();
        game.Script(game.Alice).QueueYesNo(true);
        QueueColor(game, game.Alice, ManaColor.Green);

        await Play(game, game.Alice, land);
        land.IsTapped.Should().BeFalse();
        await Tap(game, game.Alice, land, ManaAbilityOf(land, 1), "G");
        var old = land.Ref;
        game.Leave(land, ZoneType.Exile);
        var carolChoices = 0;
        var bobChoices = 0;
        QueueColor(game, game.Carol, ManaColor.Red, () => carolChoices++);
        QueueColor(game, game.Bob, ManaColor.Black, () => bobChoices++);
        var ctx = ResolutionContext.For(game.Bob, game.Script(game.Bob), game.Context(game.Bob), chosenTargets: null);

        await game.Services.Zones.MoveCardAsync(land, ZoneType.Exile, ZoneType.Battlefield, ctx, game.Carol);

        land.Ref.Should().NotBe(old);
        land.Owner.Should().BeSameAs(game.Alice);
        land.Controller.Should().BeSameAs(game.Carol);
        land.IsTapped.Should().BeTrue();
        reveals.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Alice);
        carolChoices.Should().Be(1);
        bobChoices.Should().Be(0);
        Fx.Untap(land).Should().BeTrue();
        game.SetTurn(game.Carol);
        await Tap(game, game.Carol, land, ManaAbilityOf(land, 1), "R");

        var current = land.Ref;
        game.Services.Effects.Register(ControlEffects.Gain(land, game.Bob));
        land.Ref.Should().Be(current);
        land.Controller.Should().BeSameAs(game.Bob);
        Fx.Untap(land).Should().BeTrue();
        game.SetTurn(game.Bob);
        await Tap(game, game.Bob, land, ManaAbilityOf(land, 1), "R");
        bobChoices.Should().Be(0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TempleIsAdmittedInStrictCommander(int seats)
    {
        var repo = EmbeddedCardRepository.Shared;
        DeckListEntry[] deck = [new("Eshki, Temur's Roar", 1, IsCommander: true), new(Temple, 1), new("Mountain", 98)];
        CardPlayability.RefusedIn([Temple], repo, seats).Should().BeEmpty();
        DeckCheck.Problems(deck, [], GameFormat.Commander, repo, seats).Should().BeEmpty();
    }

    [Fact]
    public async Task CitadelsTwoChosenPipsPayALandAbilityButCannotPayASpell()
    {
        using var game = new TestGame(new(Deck: [Citadel, "Monastery Swiftspear"]));
        var land = DeckCardInHand(game, game.Alice, Citadel);
        var spell = DeckCardInHand(game, game.Alice, "Monastery Swiftspear");
        var nexus = (Permanent)game.Place(game.Alice, "Blinkmoth Nexus");
        QueueColor(game, game.Alice, ManaColor.Red);

        await Play(game, game.Alice, land);
        land.IsTapped.Should().BeTrue();
        Fx.Untap(land).Should().BeTrue();
        await Tap(game, game.Alice, land, ManaAbilityOf(land, 2), "RR");

        (await game.CastAsync(game.Alice, spell)).Should().BeFalse();
        spell.Zone.Should().Be(ZoneType.Hand);
        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("RR")));

        var animate = nexus.Abilities.OfType<ActivatedAbility>().First();
        (await game.ActivateAsync(game.Alice, animate)).Should().BeTrue();
        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("R")));
        await game.ResolveAsync();
        nexus.IsEffectivelyCreature().Should().BeTrue();
    }

    private static Permanent DeckCardInHand(TestGame game, Player seat, string name)
    {
        var permanent = (Permanent)seat.Zones.Library.CardsView.Single(card => card.Name == name);
        return game.Place(seat, permanent, ZoneType.Hand);
    }

    private static void QueueColor(TestGame game, Player seat, ManaColor answer, Action? observed = null) =>
        game.Script(seat).QueueChoice(candidates =>
        {
            observed?.Invoke();
            candidates.OfType<ManaColor>().Should().BeEquivalentTo(ColorChoice.ChoosableColors);
            return [answer];
        });

    private static async Task Play(TestGame game, Player seat, Permanent land)
    {
        (await game.ActAsync(seat, new PriorityAction.PlayLand(land))).Should().BeTrue();
        land.Zone.Should().Be(ZoneType.Battlefield);
    }

    private static ManaAbility ManaAbilityOf(Permanent land, int quantity) =>
        land.Abilities.OfType<ManaAbility>().Single(ability => ability.ManaGenerated.TotalValue == quantity);

    private static async Task Tap(TestGame game, Player seat, Permanent land, ManaAbility ability, string expected)
    {
        (await game.ActAsync(seat, new PriorityAction.ActivateManaAbility(land, ability))).Should().BeTrue();
        seat.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse(expected)));
    }
}
