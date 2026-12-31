using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>
/// #3895 — the client's bot does not equip (or otherwise attach) an Equipment
/// onto the creature already wearing it: nothing happens (CR 701.3b) and the
/// cost is paid. The bot activates an ability at most once a turn, so each game
/// plays three of its turns with the mana for both equip abilities.
/// </summary>
public sealed class BotEquipsOnceTests
{
    private const string Bears = "Grizzly Bears";

    private static TestGame Table(string land)
    {
        var library = Enumerable.Repeat("Wastes", 10).ToArray();
        // Bob does not block and must outlive three turns of attacks.
        var game = new TestGame(new(Deck: library), new(Deck: library, Life: 200));
        for (var i = 0; i < 8; i++) game.Place(game.Alice, land);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Default", 1));
        return game;
    }

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    /// <summary>Plays turns 2 to 6, three of them the bot's; how many times it
    /// activated an ability that attaches <paramref name="equipment"/>.</summary>
    private static async Task<int> AttachActivations(TestGame game, Permanent equipment)
    {
        var activations = 0;
        game.Services.EventBus.Subscribe<AbilityActivatedEvent>(e =>
        {
            if (ReferenceEquals(e.Ability.Source, equipment)
                && e.Ability is ActivatedAbility ability
                && ability.Effects.Any(x => x is Effect { Description: var d }
                    && d.Contains("attach", StringComparison.OrdinalIgnoreCase)))
                activations++;
        });
        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 6);
        return activations;
    }

    [Theory]
    [InlineData("Umezawa's Jitte", "Mountain")]
    [InlineData("Shadowspear", "Mountain")]
    [InlineData("Cori-Steel Cutter", "Mountain")]
    // Equip {1} and the hand-written "{B}{B}: Attach".
    [InlineData("Cranial Plating", "Swamp")]
    public async Task TheBot_EquipsItsOnlyCreature_Once(string name, string land)
    {
        using var game = Table(land);
        var bears = Put(game, game.Alice, Bears);
        var equipment = Put(game, game.Alice, name);

        var activations = await AttachActivations(game, equipment);

        activations.Should().Be(1);
        equipment.AttachedTo.Should().BeSameAs(bears);
    }

    /// <summary>With a second creature the bot's own target choice still names
    /// the bearer, so the engine's legal pool holding another creature is not
    /// enough to activate.</summary>
    [Fact]
    public async Task TheBot_WithTwoCreatures_DoesNotEquipTheBearerAgain()
    {
        using var game = Table("Mountain");
        Put(game, game.Alice, Bears);
        Put(game, game.Alice, Bears);
        var cutter = Put(game, game.Alice, "Cori-Steel Cutter");

        (await AttachActivations(game, cutter)).Should().Be(1);
    }

    /// <summary>A move the bot's target choice asks for is still made, once.</summary>
    [Fact]
    public async Task TheBot_MovesAnEquipmentToTheCreatureItAimsAt_Once()
    {
        using var game = Table("Mountain");
        var first = Put(game, game.Alice, "Hill Giant");
        var second = Put(game, game.Alice, Bears);
        var cutter = Put(game, game.Alice, "Cori-Steel Cutter");
        cutter.AttachTo(second);

        (await AttachActivations(game, cutter)).Should().Be(1);
        cutter.AttachedTo.Should().BeSameAs(first);
    }

    [Fact]
    public async Task TheBotKeepsTheCurrentBearerWhenTheOtherCreatureIsEqual()
    {
        using var game = Table("Mountain");
        Put(game, game.Alice, Bears);
        var bearer = Put(game, game.Alice, Bears);
        var cutter = Put(game, game.Alice, "Cori-Steel Cutter");
        cutter.AttachTo(bearer);

        (await AttachActivations(game, cutter)).Should().Be(0);
        cutter.AttachedTo.Should().BeSameAs(bearer);
    }

    /// <summary>"Equip—Remove a charge counter": the same attach, with a cost
    /// that would take the creature's own bonus away.</summary>
    [Fact]
    public async Task TheBot_DoesNotSpendSigilOfDistinctionsCountersOnItsBearer()
    {
        using var game = Table("Mountain");
        var bears = Put(game, game.Alice, Bears);
        var sigil = Put(game, game.Alice, "Sigil of Distinction");
        sigil.Counters.Add(CounterType.Charge, 4);

        (await AttachActivations(game, sigil)).Should().Be(1);

        sigil.AttachedTo.Should().BeSameAs(bears);
        sigil.Counters.Count(CounterType.Charge).Should().Be(3);
    }
}
