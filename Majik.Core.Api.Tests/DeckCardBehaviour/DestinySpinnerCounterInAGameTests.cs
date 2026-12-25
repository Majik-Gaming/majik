using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Layers;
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
        var spell = await CastBearsAndCounter(game, opponent, bears);

        await game.ResolveAsync();

        countered.Should().BeEmpty();
        bears.Zone.Should().Be(ZoneType.Battlefield);
        spell.Should().NotBeNull();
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
