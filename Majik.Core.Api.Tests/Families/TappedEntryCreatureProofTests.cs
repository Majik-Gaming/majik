using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class TappedEntryCreatureProofTests
{
    private const string Icehide = "Icehide Golem";
    private static readonly string[] TappedCreatures =
    [
        "Crooked Custodian", "Diregraf Ghoul", "Forgotten Sentinel", "Rotting Legion",
        "Rusted Sentinel", "Scarwood Treefolk", "Shambling Ghoul", "Unhallowed Phalanx",
    ];

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheDeckBuiltCreaturesCastAndAreTappedDuringTheirEntryMove(int seats)
    {
        var repository = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn(TappedCreatures, repository, seats).Should().BeEmpty();
        var deck = new TestSeat(Deck: TappedCreatures);
        using var game = new TestGame(alice: deck, carol: seats == 4 ? new() : null,
            dave: seats == 4 ? deck : null, playersGame: true);
        var player = seats == 4 ? game.Players[^1] : game.Alice;
        game.SetTurn(player);

        foreach (var name in TappedCreatures)
        {
            var card = MoveFromLibrary(game, player, name, ZoneType.Hand);
            var tappedOnArrival = false;
            game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
            {
                if (ReferenceEquals(move.Card, card) && move.ToZone == ZoneType.Battlefield)
                    tappedOnArrival = card.IsTapped;
            });
            var cost = repository.GetByName(name)!.ManaCost!.Replace("{", "").Replace("}", "");
            game.AddMana(player, cost);
            (await game.CastAsync(player, card)).Should().BeTrue($"{name} has a complete current proof");
            await game.ResolveAsync();

            card.Zone.Should().Be(ZoneType.Battlefield);
            tappedOnArrival.Should().BeTrue($"{name} is tapped during its entry move (CR 614.1c, 614.12)");
            CardRecords.All[name].Lines.Should().HaveCount(2).And.OnlyContain(line => line.IsProved);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheReminderOnlyGolemCastsWithOneActualSnowUnit(int seats)
    {
        var repository = EmbeddedCardRepository.Shared;
        PrintedLines.Of(repository.GetByName(Icehide)!).Should().ContainSingle().Which.Number.Should().Be(0);
        CardRecords.All[Icehide].Lines.Should().ContainSingle().Which.IsProved.Should().BeTrue();
        CardPlayability.RefusedIn([Icehide], repository, seats).Should().BeEmpty();
        var deck = new TestSeat(Deck: [Icehide, "Island", "Snow-Covered Island"]);
        using var game = new TestGame(alice: deck, carol: seats == 4 ? new() : null,
            dave: seats == 4 ? deck : null, playersGame: true);
        var player = seats == 4 ? game.Players[^1] : game.Alice;
        game.SetTurn(player);
        var golem = MoveFromLibrary(game, player, Icehide, ZoneType.Hand);
        var ordinary = MoveFromLibrary(game, player, "Island", ZoneType.Battlefield);

        (await game.ActAsync(player, new PriorityAction.ActivateManaAbility(ordinary,
            Assert.Single(ordinary.Abilities.OfType<IManaAbility>())))).Should().BeTrue();
        player.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.OneOf(ManaColor.Blue)));
        // CR 107.4h. A nonsnow unit of the same color cannot satisfy {S}.
        (await game.CastAsync(player, golem)).Should().BeFalse();
        golem.Zone.Should().Be(ZoneType.Hand);

        var snow = MoveFromLibrary(game, player, "Snow-Covered Island", ZoneType.Battlefield);
        (await game.ActAsync(player, new PriorityAction.ActivateManaAbility(snow,
            Assert.Single(snow.Abilities.OfType<IManaAbility>())))).Should().BeTrue();
        (await game.CastAsync(player, golem)).Should().BeTrue();
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        spell.ManaSpent.Units.Should().ContainSingle().Which
            .Should().Be(new SpentMana(ManaColor.Blue, ManaUnit.SourceOf(snow), Snow: true));
        player.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.OneOf(ManaColor.Blue)));
        await game.ResolveAsync();

        golem.Zone.Should().Be(ZoneType.Battlefield);
        golem.IsTapped.Should().BeFalse();
        golem.HasSupertype(CardSupertype.Snow).Should().BeTrue();
        golem.HasType(CardType.Creature).Should().BeTrue();
        golem.HasType(CardType.Artifact).Should().BeTrue();
        ObjectViews.CreatureBodyOf(golem, golem.Ref).Should().Be((2, 2));
    }

    private static Permanent MoveFromLibrary(TestGame game, Player player, string name, ZoneType destination)
    {
        var card = Assert.IsAssignableFrom<Permanent>(player.Zones.Library.CardsView.Single(card => card.Name == name));
        game.Services.Zones.MoveCard(card, ZoneType.Library, destination, player);
        return card;
    }
}
