using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What the bots expect an aim to set off (CR 603.2): every instruction that stands after "becomes the target" either
/// has a price or is named here with the reason it needs none.</summary>
[Trait("Category", "Guard")]
public sealed class BecomesTargetPriceGuardTests
{
    private static readonly Dictionary<string, string> NeedsNoPrice = new(StringComparer.Ordinal)
    {
        ["SacrificeSource"] = "a creature that sacrifices itself has its own check (SacrificeOnTarget); an Aura loses only itself",
        ["Tap"] = "a bonus to the watcher's own aim, never a cost of it",
        ["GainControl"] = "Willbreaker rewards its controller for aiming at an opposing creature, so an opponent's aim costs nothing",
        ["Mill"] = "a few cards off its controller's library decide nothing the bot counts",
    };

    [Fact]
    public void EveryInstructionAfterBecomesTheTarget_IsPriced_OrSaysWhyNot()
    {
        var repository = EmbeddedCardRepository.Shared;
        using var game = new TestGame();
        var seen = new Dictionary<Type, string>();
        foreach (var name in ImplementedCardNames.All.Concat(CardRecords.All.Keys).Distinct(StringComparer.Ordinal))
        {
            if (repository.GetByName(name)?.OracleText?.Contains("becomes the target", StringComparison.Ordinal) != true
                || CardPlayability.RefusedIn([name], repository, 2).Count != 0) continue;
            if (game.Place(game.Alice, name, Majik.Core.Zones.ZoneType.Library) is not Card card) continue;
            foreach (var ability in card.Abilities.OfType<TriggeredAbility>())
                if (ability.Definition is { When: TriggerDef.BecomesTarget } words)
                    seen.TryAdd(words.Effect.GetType(), name);
        }

        var unpriced = seen.Where(effect => effect.Key.GetMethod("PriceOfAim",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.DeclaringType == typeof(EffectDef))
            .ToDictionary(effect => effect.Key.Name, effect => effect.Value);
        seen.Should().NotBeEmpty();
        unpriced.Where(effect => !NeedsNoPrice.ContainsKey(effect.Key)).Should()
            .BeEmpty("override EffectDef.PriceOfAim, or list the instruction with the reason the bot needs no price");
        NeedsNoPrice.Keys.Except(unpriced.Keys).Should().BeEmpty("a listed instruction that is gone or priced comes off the list");
    }

    [Fact]
    public void AimingAtACreatureThatReturnsItself_LosesIt()
    {
        using var game = new TestGame();
        var mirozel = (Permanent)game.Place(game.Alice, "Mirozel");
        using var scope = game.Game.EnterScope();

        new AimForecast(game.Context(game.Alice), spell: null).Of(mirozel).Loses.Should().BeTrue();
    }

    // CR 613.4c: only a boost of what was aimed at saves it from damage. No card prints the watcher's boost of itself here.
    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 0)]
    public void OnlyABoostOfTheAimedCreatureRaisesItsToughness(bool atTheWatcher, int toughness)
    {
        using var game = new TestGame();
        var words = new TriggeredAbilityDef(
            new TriggerDef.BecomesTarget(ObjectFilter.Is(Majik.Core.Cards.Types.CardType.Creature)),
            new EffectDef.ModifyPt(new Affected.ThisObject(), new QuantityDef.Fixed(0), new QuantityDef.Fixed(2),
                DurationDef.UntilEndOfTurn));
        var watcher = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Watcher", "", 2, 2).WithAbility(words).Build(), game.Alice));
        var other = game.Place(game.Alice, "Grizzly Bears");
        using var scope = game.Game.EnterScope();

        new AimForecast(game.Context(game.Bob), spell: null).Of(atTheWatcher ? watcher : other).Toughness.Should().Be(toughness);
    }
}
