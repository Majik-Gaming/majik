using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What several modes with their own targets do to each other in one spell (CR 601.2c, 608.2b, 608.2c, 707.10).</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class ModalSeveralRulesInAGameTests
{
    private static TestGame Table(int seats)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        var game = new TestGame(deck, deck, seats > 2 ? deck : null, dave: seats > 3 ? deck : null);
        game.SetTurn(game.Alice);
        return game;
    }

    private static async Task<Spell> Cast(TestGame game, string name, string mana, int[] modes, params object[][] targets)
    {
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        game.Script(game.Alice).QueueModes(modes);
        foreach (var slot in targets) game.Script(game.Alice).QueueTargets(slot);
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        return game.Services.Stack.Top.Should().BeOfType<Spell>().Subject;
    }

    // CR 601.2c, 704.3: one creature is the target of both modes, and is looked at only when both are done.
    [Theory]
    [InlineData("Subtle Strike", 2)]
    [InlineData("Azula Always Lies", 4)]
    public async Task ACreatureThatTheFirstModeWouldKillLivesWithTheSecondModesCounter(string name, int seats)
    {
        using var game = Table(seats);
        var elves = (Permanent)game.Place(game.Players[^1], "Llanowar Elves");

        await Cast(game, name, "1B", [1, 0], [elves], [elves]);
        await game.ResolveAsync();

        elves.Zone.Should().Be(ZoneType.Battlefield);
        (elves.GetEffectivePower(), elves.GetEffectiveToughness()).Should().Be((1, 1));
        elves.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
    }

    // CR 400.7, 608.2c: a card both modes name moves once. The second finds a new object.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACardInTheGraveyardNamedByBothModesReturnsOnce(int seats)
    {
        using var game = Table(seats);
        var myr = game.Place(game.Alice, "Ornithopter", ZoneType.Graveyard);
        var moved = game.Record<CardMovedEvent>();

        await Cast(game, "Fortuitous Find", "2B", [0, 1], [myr], [myr]);
        moved.Clear();
        await game.ResolveAsync();

        myr.Zone.Should().Be(ZoneType.Hand);
        moved.Count(move => ReferenceEquals(move.Card, myr)).Should().Be(1);
    }

    // CR 601.2b: one X for the whole spell, and each mode deals that much.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ClanDefianceDealsTheOneAnnouncedXInEveryMode(int seats)
    {
        using var game = Table(seats);
        var flier = (Permanent)game.Place(game.Bob, "Shivan Dragon");
        var walker = (Permanent)game.Place(game.Players[^1], "Craw Wurm");
        game.Script(game.Alice).QueueX(3);

        var spell = await Cast(game, "Clan Defiance", "3RG", [2, 0, 1], [flier], [walker], [game.Players[^1]]);
        spell.ChosenX.Should().Be(3);
        await game.ResolveAsync();

        (flier.MarkedDamage, walker.MarkedDamage, game.Players[^1].LifeTotal).Should().Be((3, 3, 17));
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    // CR 608.2b: a mode with several targets keeps its own when another mode's target, or one of its own, is illegal.
    [Theory]
    [InlineData(2, true, false)]
    [InlineData(4, false, true)]
    [InlineData(2, false, false)]
    [InlineData(4, true, true)]
    public async Task AmazingAcrobaticsDoesWhatItsLegalTargetsAllow(int seats, bool spellGone, bool creatureGone)
    {
        using var game = Table(seats);
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Players[^1], "Hill Giant");
        game.SetTurn(game.Bob);
        var shock = game.Place(game.Bob, "Shock", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        (await game.CastAsync(game.Bob, shock, game.Alice)).Should().BeTrue();
        var target = game.Services.Stack.Top!;

        await Cast(game, "Amazing Acrobatics", "1UU", [1, 0], [target], [first, second]);
        if (spellGone)
        {
            using var scope = game.Game.EnterScope();
            game.Services.Stack.Remove(target);
        }
        if (creatureGone) game.Leave(first, ZoneType.Hand);
        await game.ResolveAsync();

        second.IsTapped.Should().BeTrue();
        if (!creatureGone) first.IsTapped.Should().BeTrue();
        game.Alice.LifeTotal.Should().Be(20, "the Shock is countered or gone");
    }

    // CR 700.2g, 707.10c: a copy has the modes of the original, and each may get a new target of that mode's kind.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyMayTakeNewTargetsForEachOfItsModes(int seats)
    {
        using var game = Table(seats);
        var artifact = game.Place(game.Bob, "Sol Ring");
        var enchantment = game.Place(game.Bob, "Glorious Anthem");
        var otherArtifact = game.Place(game.Players[^1], "Mind Stone");
        var otherEnchantment = game.Place(game.Players[^1], "Ghostly Prison");
        var original = await Cast(game, "Crush Contraband", "3W", [0, 1], [artifact], [enchantment]);
        var copies = game.Record<SpellCopiedEvent>();
        var copier = game.Place(game.Bob, ScenarioKit.SpellCopier, ZoneType.Hand);
        game.AddMana(game.Bob, "RR");
        (await game.CastAsync(game.Bob, copier, original)).Should().BeTrue();
        game.Script(game.Bob).QueueTargets([otherArtifact]);
        game.Script(game.Bob).QueueTargets([otherEnchantment]);

        await game.ResolveAsync();

        copies.Should().ContainSingle();
        new[] { artifact, enchantment, otherArtifact, otherEnchantment }.Should().OnlyContain(card => card.Zone == ZoneType.Exile);
    }

    // CR 700.2d: without words that allow it, one mode is not chosen twice.
    [Fact]
    [ExpectsContainedFault]
    public async Task TheSameModeIsNeverTakenTwice()
    {
        using var game = Table(2);
        var refused = new List<string>();
        game.Services.Decisions.Refused += answer => refused.Add(answer.ToString());
        var ring = game.Place(game.Bob, "Sol Ring");
        game.Place(game.Bob, "Glorious Anthem");
        var card = game.Place(game.Alice, "Crush Contraband", ZoneType.Hand);
        game.AddMana(game.Alice, "3W");
        game.Script(game.Alice).QueueModes(0, 0);
        game.Script(game.Alice).QueueTargets([ring]);
        game.Script(game.Alice).QueueTargets([ring]);

        await game.CastAsync(game.Alice, card);

        refused.Should().ContainSingle().Which.Should().Contain("chosen twice");
        game.Services.Stack.Top.Should().BeOfType<Spell>().Which.Program!.Modes.Should().Equal(0);
    }
}
