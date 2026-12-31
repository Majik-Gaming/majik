using FluentAssertions;
using Majik.Bot.Combat;
using Majik.Bot.Evaluation;
using Majik.Bot.Heuristic;
using Majik.Bot.Tests.BotPlay;
using Majik.Core.Players.Agents;
using Majik.Core.Api;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>
/// What a permanent does is worth something to the bot, not only its power and toughness: a
/// creature of power 0 and toughness 1 was never cast (Birds of Paradise, Noble Hierarch).
/// </summary>
public class BotValuesWhatAPermanentDoesTests
{
    [Theory]
    [InlineData("Birds of Paradise", "Forest")] // a mana ability
    [InlineData("Noble Hierarch", "Forest")]
    [InlineData("Ferocious Pup", "Forest")] // an enters effect
    [InlineData("Signal Pest", "Forest")] // a combat trigger (battle cry)
    [InlineData("Steppe Lynx", "Plains")]
    public async Task ABotSeat_CastsAPowerlessCreatureThatDoesSomething(string card, string land)
    {
        using var game = new TestGame(
            alice: new(Deck: Enumerable.Repeat(land, 10).ToArray()),
            bob: new(Deck: Enumerable.Repeat(land, 10).ToArray()));
        var creature = game.Place(game.Alice, card, ZoneType.Hand);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, land);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Default", 1));

        await game.RunTurnAsync(game.Alice);

        creature.Zone.Should().Be(ZoneType.Battlefield, $"{card} does something");
    }

    [Fact]
    public async Task ABotSeat_PlaysItsLandBeforeWhatOnlyItsAbilitiesPutAhead()
    {
        using var game = new TestGame(
            alice: new(Deck: Enumerable.Repeat("Forest", 10).ToArray()),
            bob: new(Deck: Enumerable.Repeat("Forest", 10).ToArray()));
        var chalice = game.Place(game.Alice, "Chalice of the Void", ZoneType.Hand);
        var land = game.Place(game.Alice, "Forest", ZoneType.Hand);
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Forest");
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Default", 1));
        var casts = game.Record<SpellCastEvent>();

        await game.RunTurnAsync(game.Alice);

        casts.Should().ContainSingle();
        land.Zone.Should().Be(ZoneType.Battlefield);
        chalice.Zone.Should().Be(ZoneType.Battlefield);
        ((Permanent)chalice).Counters.Count(CounterType.Charge).Should().Be(1, "three lands pay X = 1");
    }

    [Fact]
    public void APermanentWhoseCopyDoesNothingYet_IsWorthNothingForIt()
    {
        using var game = new TestGame();

        PermanentWorth.Of(game.Place(game.Alice, "Isochron Scepter", ZoneType.Hand), game.Alice).Should().Be(0);
    }

    [Fact]
    public void AManaAbility_IsWorthMoreWhileItsControllerWantsTheMana()
    {
        using var game = new TestGame();
        var birds = game.Place(game.Alice, "Birds of Paradise", ZoneType.Hand);
        var idle = PermanentWorth.Of(birds, game.Alice);
        game.Place(game.Alice, "Craterhoof Behemoth", ZoneType.Hand);

        PermanentWorth.Of(birds, game.Alice).Should().BeGreaterThan(idle);
    }

    [Fact]
    public void WhatAnOpponentHoldsHidden_DoesNotChangeTheScore()
    {
        // CR 402.3 — only its owner looks at a hand.
        (double Board, double Removal) Score(string held)
        {
            using var game = new TestGame();
            var birds = game.Place(game.Bob, "Birds of Paradise");
            game.Place(game.Bob, held, ZoneType.Hand);
            return (BoardEval.Score(game.Context(game.Alice), game.Alice, ArchetypeWeights.Default),
                TargetPolicy.ScoreForEffect(birds, game.Alice, new TargetEffect(TargetPolarity.Harmful)));
        }

        Score("Craterhoof Behemoth").Should().Be(Score("Forest"));
    }

    [Theory]
    [InlineData("Terravore")] // 0 toughness with empty graveyards: it dies at once (CR 704.5f)
    [InlineData("Isamaru, Hound of Konda")] // the second one is put into the graveyard (CR 704.5j)
    public void ACreatureThatWouldNotStay_IsWorthNothingForWhatItDoes(string card)
    {
        using var game = new TestGame();
        if (card.StartsWith("Isamaru", StringComparison.Ordinal)) game.Place(game.Alice, card);
        var cast = game.Place(game.Alice, card, ZoneType.Hand);

        PermanentWorth.Of(cast, game.Alice).Should().Be(0);
    }

    [Fact]
    public void TheBoardScore_CountsWhatAPermanentDoes()
    {
        using var game = new TestGame();
        var before = BoardEval.Score(game.Context(game.Alice), game.Alice, ArchetypeWeights.Default);

        game.Place(game.Alice, "Birds of Paradise");

        // Held, it was worth a card of hand; on the battlefield it is worth no less.
        var after = BoardEval.Score(game.Context(game.Alice), game.Alice, ArchetypeWeights.Default);
        (after - before).Should().BeGreaterThan(ArchetypeWeights.Default.HandSize);
    }

    [Fact]
    public void AnEntersAbilityThatHasHappened_IsNotCountedAgain()
    {
        using var game = new TestGame();
        var held = game.Place(game.Alice, "Elvish Visionary", ZoneType.Hand);
        var onBattlefield = game.Place(game.Alice, "Elvish Visionary");

        PermanentWorth.Of(held, game.Alice).Should().BePositive();
        PermanentWorth.Of(onBattlefield, game.Alice).Should().Be(0, "it has drawn its card");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACreatureWhoseEntersAbilityIsSpent_StillTradesWithABiggerCard(bool attacking)
    {
        using var game = new TestGame();
        var visionary = (Permanent)game.Place(game.Alice, "Elvish Visionary");
        var lions = (Permanent)game.Place(game.Bob, "Savannah Lions");
        ((Creature)visionary).HasSummoningSickness = false;
        var policy = new CombatPolicy(ArchetypeWeights.Default);

        if (attacking)
        {
            policy.PickAttackers(game.Context(game.Alice), game.Alice, [visionary])
                .Attackers.Should().ContainSingle();
        }
        else
        {
            BlockCombatEval.PickBest(BlockCombatEval.EnumeratePlans([lions], [visionary]), [lions], 20,
                ArchetypeWeights.Default).Blockers.Should().ContainSingle();
        }
    }

    [Fact]
    public void Removal_PrefersTheCreatureThatDoesSomething()
    {
        using var game = new TestGame();
        var vanilla = game.Place(game.Bob, "Kobolds of Kher Keep");
        var hierarch = game.Place(game.Bob, "Noble Hierarch");
        var effect = new TargetEffect(TargetPolarity.Harmful);

        TargetPolicy.ScoreForEffect(hierarch, game.Alice, effect)
            .Should().BeGreaterThan(TargetPolicy.ScoreForEffect(vanilla, game.Alice, effect));
    }
}

/// <summary>The class, over the whole pool: no playable creature that does something is worth
/// less cast than kept, under any weight profile.</summary>
[Trait("Category", "Guard")]
public class BotCastsEveryCreatureThatDoesSomethingGuardTests
{
    private static readonly (string Name, ArchetypeWeights Weights)[] Profiles =
    [
        ("Default", ArchetypeWeights.Default), ("Burn", ArchetypeWeights.Burn), ("Prowess", ArchetypeWeights.Prowess),
        ("BorosEnergy", ArchetypeWeights.BorosEnergy), ("AzoriusControl", ArchetypeWeights.AzoriusControl),
    ];

    // Unkicked, or cast at sorcery speed, these are only their size.
    private static readonly string[] OnlyHowTheyAreCast = ["Arctic Merfolk", "Cetavolver", "Duskwalker", "Faerie Squadron", "Zealous Guardian"];

    [Fact]
    public void NoPlayableCreatureThatDoesSomething_IsWorthLessCastThanKept()
    {
        var repo = new EmbeddedCardRepository();
        var names = DeckGenerator.PlayablePool(repo)
            .Where(c => (c.TypeLine ?? "").Split("//")[0].Contains("Creature", StringComparison.Ordinal)
                && !(c.TypeLine ?? "").Contains("Token", StringComparison.Ordinal))
            .Select(c => c.Name).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
        var atOrBelowPassing = Profiles.ToDictionary(p => p.Name, _ => new List<string>());

        foreach (var chunk in names.Chunk(100))
        {
            var list = chunk.Select(n => new DeckListEntry(n, 1)).ToArray();
            var facade = GameFacade.Create(new GameSetup(
                [SeatSetup.FromDeckList("a", list, repo), SeatSetup.FromDeckList("b", list, repo)], repo, new GameOptions()));
            var seat = facade.Seats[0];
            // Give an entry that counts a death (such as Bloodcrazed Paladin's) a turn in which it can do something.
            seat.Game!.Services.TurnState.RecordCreatureDied(seat);
            foreach (var creature in seat.Zones.Library.GetCards().Concat(seat.Zones.Hand.GetCards()).OfType<Creature>())
            {
                if (creature.Abilities.Count == 0 || creature.Toughness <= 0
                    || OnlyHowTheyAreCast.Contains(creature.Name)) continue;
                foreach (var (profile, weights) in Profiles)
                    if (new Projection(weights).Of(creature) <= 0) atOrBelowPassing[profile].Add(creature.Name);
            }
        }

        foreach (var (profile, _) in Profiles)
            atOrBelowPassing[profile].Should().BeEmpty($"under the {profile} weights each does something");
    }

    /// <summary>Rule 702.62a: a suspended card is cast with no mana, so what suspending it cost adds no counters to it.</summary>
    [Fact]
    public void ASuspendedCreatureThatCountsTheManaSpent_EntersWithNone()
    {
        using var game = new TestGame();
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Forest");
        var card = game.Place(game.Alice, "Kurbis, Harvest Celebrant", ZoneType.Hand);
        var projection = new Projection(ArchetypeWeights.Default);
        double For(string cost) => projection.Suspended(card, new SuspendAlternativeCost(3, ManaCost.Parse(cost)));

        For("{4}{G}").Should().Be(For("{G}"));
        For("{G}").Should().BeLessThan(projection.Of(card, x: 4), "a paid cast has its counters");
    }

    private sealed class Projection(ArchetypeWeights weights) : PriorityPolicy(weights)
    {
        public double Of(ICard card, int x) => ProjectCastDelta(card, card.Owner!, x);
        public double Suspended(ICard card, SuspendAlternativeCost suspend) => ProjectSuspendDelta(card, suspend, card.Owner!);
        public double Of(ICard card) => ProjectCastDelta(card, card.Owner!);
    }
}
