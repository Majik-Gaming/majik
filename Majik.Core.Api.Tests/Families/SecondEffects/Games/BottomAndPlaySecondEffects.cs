using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Definitions.EffectDef.LookDestination;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class BottomAndPlaySecondEffects : ISecondEffectGames
{
    private const string Reader = "spell-instruction";
    private const string Start = "family:spell-instruction(look-and-distribute;look at the top ";

    public IEnumerable<SecondEffectGame> Games =>
    [
        BottomGame("Anticipate", count: 3, random: false),
        BottomGame("Shimmer of Possibility", count: 4, random: true),
        new(new(Reader, "operand/play permission", "cast cost", ReadTime.Offer), "Expressive Iteration",
            Start + "three cards of your library. Put one of them into your hand%2C put one of them on the bottom of your library%2C and exile one of them. You may play the exiled card this turn)",
            "spell.Effect", new EffectDef.LookAndDistribute(3, Seq.Of(Hand, Bottom, ExileForPlay)),
            typeof(BottomAndPlayInAGameTests), nameof(BottomAndPlayInAGameTests.IterationPaysTheCostIncreasedBySphere),
            [2], ["Sphere of Resistance", "Shock"]),
    ];

    private static SecondEffectGame BottomGame(string card, int count, bool random) =>
        new(new(Reader, "operand/private library look", random ? "random bottom order" : "chosen bottom order", ReadTime.Resolve),
            card, Start + (count == 3 ? "three" : "four") + " cards of your library. Put one of them into your hand and the rest on the bottom of your library "
                + (random ? "in a random order)" : "in any order)"),
            "spell.Effect", new EffectDef.LookAndDistribute(count, Seq.Of(Hand))
            {
                Remainder = random ? EffectDef.LookRemainder.RandomBottom : EffectDef.LookRemainder.ChosenBottom,
            },
            typeof(BottomAndPlayInAGameTests), nameof(BottomAndPlayInAGameTests.WholeCardAfterALibrarySearch),
            [card, 2, count, random], ["Evolving Wilds"]);
}

[OwnCardRows("an intervening search changes the looked-at cards and the remaining cards follow the printed order")]
public sealed class BottomAndPlayInAGameTests
{
    private const int Seed = 4173;

    [ReleaseCardTheory, SecondEffectCase]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Anticipate", 2, 3, false)]
    [InlineData("Anticipate", 4, 3, false)]
    [InlineData("Impulse", 2, 4, false)]
    [InlineData("Impulse", 4, 4, false)]
    [InlineData("Shimmer of Possibility", 2, 4, true)]
    [InlineData("Shimmer of Possibility", 4, 4, true)]
    public async Task WholeCardAfterALibrarySearch(string name, int seats, int count, bool random)
    {
        using var game = new TestGame(new(Deck: ["Mountain", "Island", "Swamp", "Forest", "Plains", "Wastes"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null, seed: Seed);
        var player = game.Alice;
        var wilds = game.Place(player, "Evolving Wilds");
        var shuffles = game.Record<LibraryShuffledEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var original = player.Zones.Library.CardsView.ToArray();
        var searched = original.First(card => card.Name == "Mountain");
        var afterSearch = original.Where(card => card != searched).ToList();
        var expectedRandom = new GameRandom(Seed);
        expectedRandom.Shuffle(afterSearch);
        var picked = afterSearch[count - 1];
        var tail = afterSearch.Take(count - 1).ToList();
        if (random) expectedRandom.Shuffle(tail);
        else tail.Reverse();
        var asked = false;
        var script = game.Script(player);
        script.QueueLibraryPick(_ => searched);
        script.QueueLibraryPick(options =>
        {
            options.Should().Equal(afterSearch.Take(count));
            return picked;
        });
        script.QueueChoice(options =>
        {
            asked = true;
            options.Should().Equal(afterSearch.Take(count - 1));
            return options.Reverse().ToArray();
        });

        await ScenarioKit.Cast(game, player, name, "1U");
        (await game.ActivateAsync(player, wilds.Abilities.OfType<IActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        asked.Should().Be(!random);
        shuffles.Should().ContainSingle("only the library search shuffles the library");
        draws.Should().BeEmpty();
        searched.Zone.Should().Be(ZoneType.Battlefield);
        player.Zones.Hand.CardsView.Should().Equal(picked);
        player.Zones.Library.CardsView.Should().Equal(afterSearch.Skip(count).Concat(tail));
    }

    [Theory, SecondEffectCase]
    [InlineData(2)]
    [InlineData(4)]
    public async Task IterationPaysTheCostIncreasedBySphere(int seats)
    {
        using var game = new TestGame(new(Deck: ["Forest", "Swamp", "Shock", "Plains"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var player = game.Alice;
        await ScenarioKit.PutReplacement(game, game.Players[^1], "Sphere of Resistance");
        var shown = player.Zones.Library.CardsView.ToArray();

        var spell = await ScenarioKit.Cast(game, player, "Expressive Iteration", "1UR");
        await game.ResolveAsync();

        spell.Zone.Should().Be(ZoneType.Graveyard);
        player.Zones.Hand.CardsView.Should().Equal(shown[0]);
        player.Zones.Library.CardsView.Should().Equal(shown[3], shown[1]);
        player.Zones.Exile.CardsView.Should().Equal(shown[2]);
        game.AddMana(player, "R");
        PriorityLegalActions.Build(game.Context()).CastableCardIds.Should().NotContain(shown[2].InstanceId);
        game.AddMana(player, "1");
        var offer = PriorityLegalActions.BuildWithOptions(game.Context()).CastOptions.Should().ContainSingle(option => option.Card == shown[2]).Subject;
        game.Script(player).QueueTargets([game.Bob]);
        (await game.ActAsync(player, new PriorityAction.CastSpell(offer.Card, [], AlternativeCost: offer.Alternative))).Should().BeTrue();
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(18);
    }
}
