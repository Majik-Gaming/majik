using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>"Creature and enchantment spells you control can't be countered." is a static ability: it applies while
/// its source has it and for whoever controls the source as something would counter the spell (CR 604.1, 611.3a,
/// 101.2), not as the spell was cast (project item 356472793).</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class DestinySpinnerCounterInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ItsControllersCreatureSpellStaysWhileItIsOnTheBattlefield(bool fourSeats)
    {
        using var game = AtSeats(fourSeats);
        var opponent = game.Players.Last();
        game.Place(game.Alice, "Destiny Spinner");
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var countered = game.Record<SpellCounteredEvent>();
        await CastBearsAndCounter(game, opponent, bears);

        await game.ResolveAsync();

        countered.Should().BeEmpty();
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ItsProtectionEndsWhenItLeavesInResponse(bool fourSeats)
    {
        using var game = AtSeats(fourSeats);
        var opponent = game.Players.Last();
        var spinner = game.Place(game.Alice, "Destiny Spinner");
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var murder = game.Place(opponent, "Murder", ZoneType.Hand);
        var countered = game.Record<SpellCounteredEvent>();
        await CastBearsAndCounter(game, opponent, bears);
        game.AddMana(opponent, "1BB");
        (await game.CastAsync(opponent, murder, spinner)).Should().BeTrue();

        await game.ResolveAsync();

        spinner.Zone.Should().Be(ZoneType.Graveyard);
        countered.Should().ContainSingle();
        bears.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ItProtectsASpellThatWasAlreadyOnTheStackWhenItEntered(bool fourSeats)
    {
        using var game = AtSeats(fourSeats);
        var opponent = game.Players.Last();
        game.Place(game.Alice, "Yeva, Nature's Herald");
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var spinner = game.Place(game.Alice, "Destiny Spinner", ZoneType.Hand);
        var countered = game.Record<SpellCounteredEvent>();
        await CastBearsAndCounter(game, opponent, bears);
        game.AddMana(game.Alice, "1G");
        (await game.CastAsync(game.Alice, spinner)).Should().BeTrue();

        await game.ResolveAsync();

        countered.Should().BeEmpty();
        spinner.Zone.Should().Be(ZoneType.Battlefield);
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ItsProtectionEndsWhenItLosesItsAbilities(bool fourSeats)
    {
        using var game = AtSeats(fourSeats);
        var opponent = game.Players.Last();
        var spinner = game.Place(game.Alice, "Destiny Spinner");
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var countered = game.Record<SpellCounteredEvent>();
        await CastBearsAndCounter(game, opponent, bears);
        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(CardType.Enchantment)),
                new LayerPart.Abilities(new AbilityChange.RemoveAllAbilities())),
            Layer.Abilities, (Permanent)game.Place(opponent, "Grizzly Bears")));

        await game.ResolveAsync();

        spinner.Zone.Should().Be(ZoneType.Battlefield);
        countered.Should().ContainSingle();
        bears.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ItsProtectionGoesToWhoeverControlsIt(bool fourSeats)
    {
        using var game = AtSeats(fourSeats);
        // At four seats a third player takes it and a fourth counters.
        var thief = game.Players[fourSeats ? 2 : 1];
        var opponent = game.Players.Last();
        var spinner = game.Place(game.Alice, "Destiny Spinner");
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var viper = game.Place(thief, "Ambush Viper", ZoneType.Hand);
        var countered = game.Record<SpellCounteredEvent>();
        await CastBearsAndCounter(game, opponent, bears);
        game.Services.Effects.Register(ControlEffects.Gain((Permanent)spinner, thief));

        await game.ResolveAsync();

        countered.Should().ContainSingle();
        bears.Zone.Should().Be(ZoneType.Graveyard);

        var second = game.Place(game.Alice, "Counterspell", ZoneType.Hand);
        game.AddMana(thief, "1G");
        game.AddMana(game.Alice, "UU");
        (await game.CastAsync(thief, viper)).Should().BeTrue();
        (await game.CastAsync(game.Alice, second, Assert.IsType<Spell>(game.Services.Stack.Top))).Should().BeTrue();

        await game.ResolveAsync();

        countered.Should().ContainSingle("the thief now controls the source");
        viper.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 707.10, 109.5: a copy is a spell, and it is its own controller's.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyIsProtectedByItsOwnControllersSource(bool fourSeats)
    {
        using var game = AtSeats(fourSeats);
        var opponent = game.Players.Last();
        game.Place(game.Alice, "Destiny Spinner");
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        (await game.CastAsync(game.Alice, bears)).Should().BeTrue();
        var stack = game.Services.Stack;
        var original = Assert.IsType<Spell>(stack.Top);

        SpellCopier.PushCopyOfTopSpell(stack, original, game.Alice);
        var mine = Assert.IsType<Spell>(stack.Top);
        SpellCopier.PushCopyOfTopSpell(stack, original, opponent);
        var theirs = Assert.IsType<Spell>(stack.Top);

        TargetPoolDefaults.IsCounterable(mine).Should().BeFalse("the bots ask the same judge");
        TargetPoolDefaults.IsCounterable(theirs).Should().BeTrue();
    }

    // The source gone, the bots' judge says the spell can be countered; present, it can't.
    [Fact]
    public async Task TheBotsJudgeFollowsTheSource()
    {
        using var game = AtSeats(false);
        var spinner = game.Place(game.Alice, "Destiny Spinner");
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        (await game.CastAsync(game.Alice, bears)).Should().BeTrue();
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);

        TargetPoolDefaults.IsCounterable(spell).Should().BeFalse();
        game.Leave(spinner, ZoneType.Graveyard);
        TargetPoolDefaults.IsCounterable(spell).Should().BeTrue();
    }

    // A fork asks its own permanents about its own copy of the spell.
    [Fact]
    public async Task AForkWithTheSpellOnTheStackStillProtectsIt()
    {
        using var game = AtSeats(false);
        game.Place(game.Alice, "Destiny Spinner");
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        (await game.CastAsync(game.Alice, bears)).Should().BeTrue();

        var copy = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var forked = Assert.IsType<Spell>(Assert.Single(copy.State.Stack!.GetAll()));

        forked.Should().NotBeSameAs(game.Services.Stack.Top);
        Majik.Core.Rules.CounterRules.CanBeCountered(forked).Should().BeFalse();
    }

    // CR 611.2c: Domri's "this turn" is an effect about the cast, not about Domri or any permanent.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATurnLongEffectStaysWhenItsSourceHasLeft(bool fourSeats)
    {
        using var game = AtSeats(fourSeats);
        var opponent = game.Players.Last();
        var domri = (Permanent)game.Place(game.Alice, "Domri, Anarch of Bolas");
        var plusOne = domri.EffectiveAbilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == 1);
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateLoyaltyAbility(plusOne, []))).Should().BeTrue();
        await game.ResolveAsync();
        game.Leave(domri, ZoneType.Graveyard);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var countered = game.Record<SpellCounteredEvent>();
        await CastBearsAndCounter(game, opponent, bears);

        await game.ResolveAsync();

        countered.Should().BeEmpty();
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    private static async Task<Spell> CastBearsAndCounter(TestGame game, Majik.Core.Players.Player opponent, Majik.Core.Cards.ICard bears)
    {
        var counterspell = game.Place(opponent, "Counterspell", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        game.AddMana(opponent, "UU");
        (await game.CastAsync(game.Alice, bears)).Should().BeTrue();
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        (await game.CastAsync(opponent, counterspell, spell)).Should().BeTrue();
        return spell;
    }

    private static TestGame AtSeats(bool fourSeats) => new(alice: new(Deck: ["Forest"]),
        carol: fourSeats ? new() : null, dave: fourSeats ? new() : null);
}
