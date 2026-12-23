using FluentAssertions;
using Majik.Bot.Evaluation;
using Majik.Bot.Heuristic;
using Majik.Bot.Tests.Helpers;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>What a bot gives up for a fixed number of cards or life (CR 701.21a): never a permanent worth more, whatever
/// kinds the cost takes, and still a token worth less.</summary>
[Trait("Category", "Guard")]
public sealed class SacrificeForAFixedGainTests
{
    // One permanent worth keeping of every kind a printed cost of the pool takes.
    private static readonly string[] WorthKeeping =
    [
        "Forest", "Wurmcoil Engine", "Grizzly Bears", "Serra Angel", "Thragtusk", "Wall of Omens", "Birds of Paradise",
        "Phyrexian Arena", "Karn Liberated",
    ];

    private static readonly ArchetypeWeights[] Weights =
    [
        ArchetypeWeights.Default, ArchetypeWeights.Burn, ArchetypeWeights.Prowess, ArchetypeWeights.BorosEnergy,
        ArchetypeWeights.AzoriusControl,
    ];

    // The opponent's end step (CR 513): the only time the bot takes a card for mana.
    private static GameContext EndStep(BotTestScenario s) => new(s.Self, [s.Self, s.Opponent], s.Opponent, turnNumber: 3,
        currentPhase: StepStateType.End, stack: s.Stack);

    private static bool IsFixedGain(ActivatedAbility ability) =>
        ability.Definition is ActivatedAbilityDef { Effect: EffectDef.Draw { Count: QuantityDef.Fixed }
            or EffectDef.GainLife { Amount: QuantityDef.Fixed } }
        && ability.Costs.OfType<ISacrificeChoiceCost>().Any();

    private static BotTestScenario Scenario() => new(deck: Enumerable.Repeat("Island", 20).ToArray());

    [Fact]
    public void NoCardOfThePoolTakesAPermanentWorthMoreThanItGives()
    {
        var played = new List<string>();
        var given = new List<string>();
        foreach (var name in EmbeddedCardRepository.Shared.Search(null, implementedOnly: true, limit: int.MaxValue)
                     .Where(card => card.OracleText?.Contains("acrifice a", StringComparison.Ordinal) == true
                         && (card.OracleText.Contains(": Draw ", StringComparison.Ordinal)
                             || card.OracleText.Contains(": You gain ", StringComparison.Ordinal)))
                     .Select(card => card.Name))
        {
            var s = Scenario();
            var source = s.Game.Place(s.Self, name);
            foreach (var other in WorthKeeping) s.Game.Place(s.Self, other);
            foreach (var ability in source.Abilities.OfType<ActivatedAbility>().Where(IsFixedGain))
            {
                // "A token" finds nothing here: its own test gives it one.
                if (!ability.Costs.OfType<ISacrificeChoiceCost>().All(cost => cost.EligiblePermanents(s.Self).Count > 0)) continue;
                played.Add(name);
                given.AddRange(Weights.Where(weights =>
                        ActivatedAbilityPolicy.ProjectActivateDelta(ability, EndStep(s), s.Self, weights) > 0)
                    .Select(_ => name));
            }
        }

        played.Should().Contain(["Marwyn, the Clearcutter", "Cephalid Scout", "Ahriman", "Sage of Lat-Nam", "Zuran Orb",
            "High Market", "Ravenous Baloth", "Wall of Mulch", "Seaside Haven", "Ice Cream Kitty"]);
        given.Distinct().Should().BeEmpty();
    }

    [Theory]
    [InlineData("Marwyn, the Clearcutter")]
    [InlineData("Thraxodemon")]
    [InlineData("Hardened Tactician")]
    [InlineData("Ice Cream Kitty")]
    public void ATokenWorthLessThanACardIsStillGivenUp(string name)
    {
        var s = Scenario();
        var source = s.Game.Place(s.Self, name);
        using (s.Game.Game.EnterScope()) TokenFactory.CreateFood(s.Self, s.Game.Services.Zones);
        s.Game.Place(s.Self, "Forest");
        s.Game.Place(s.Self, "Wurmcoil Engine");
        var ability = source.Abilities.OfType<ActivatedAbility>().First(IsFixedGain);

        Majik.Core.Players.Agents.CreatureSacrificeActivationPolicy.Fodder(ability, s.Self)!.IsToken.Should().BeTrue();
        foreach (var weights in Weights)
            ActivatedAbilityPolicy.ProjectActivateDelta(ability, EndStep(s), s.Self, weights).Should().BePositive();
    }

    /// <summary>CR 704.5b: a card from an empty library loses the game, whatever it costs.</summary>
    [Fact]
    public void NoCardIsBoughtFromAnEmptyLibrary()
    {
        var s = new BotTestScenario();
        s.Self.Zones.Library.Count.Should().Be(0);
        var source = s.Game.Place(s.Self, "Marwyn, the Clearcutter");
        using (s.Game.Game.EnterScope()) TokenFactory.CreateFood(s.Self, s.Game.Services.Zones);

        ActivatedAbilityPolicy.ProjectActivateDelta(source.Abilities.OfType<ActivatedAbility>().Single(), EndStep(s), s.Self,
            ArchetypeWeights.Default).Should().BeNegative();
    }
}
