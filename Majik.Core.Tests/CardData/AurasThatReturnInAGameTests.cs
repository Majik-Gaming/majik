using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>What the Auras that return to their owner's hand do while they are attached, played with the enchanted creature
/// and the Aura under different players where that matters (CR 109.5, 303.4e).</summary>
public sealed class AurasThatReturnInAGameTests
{
    private static TestSeat Seat() => new(Deck: Enumerable.Repeat("Wastes", 12).ToArray());

    private static Permanent Attached(TestGame game, Player controller, string name, Permanent host)
    {
        var aura = (Permanent)game.Place(controller, name);
        using var scope = game.Game.EnterScope();
        aura.AttachTo(host);
        return aura;
    }

    private static Permanent[] Roles(TestGame game) =>
        [.. game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards()).OfType<Permanent>()
            .Where(permanent => permanent.IsToken && permanent.HasSubtype(CardSubtype.Role))];

    /// <summary>The quoted ability is the creature's (CR 113.7, 613.1f): its controller chooses and controls the Role, and
    /// a second Role of that player on one creature replaces the first (CR 303.7a, 704.5y).</summary>
    [Fact]
    public async Task GiantInheritance_TheAttackersControllerPutsTheRoleOnAnAttacker_AndTheNewerRoleStays()
    {
        using var game = new TestGame(Seat(), Seat(), Seat());
        var bearer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var other = (Permanent)game.Place(game.Alice, "Hill Giant");
        var home = (Permanent)game.Place(game.Alice, "Runeclaw Bear");
        Attached(game, game.Bob, "Giant Inheritance", bearer);
        Assert.Equal((7, 7), (bearer.GetEffectivePower(), bearer.GetEffectiveToughness()));
        var script = game.Script(game.Alice);
        CombatPlan Both() => new([new AttackerDeclaration(bearer, game.Carol), new AttackerDeclaration(other, game.Carol)]);

        script.QueueAttackers(Both());
        script.QueueTargets([other]);
        await game.RunTurnAsync(game.Alice, turn: 2);

        var request = Assert.Single(script.TargetRequestsSeen);
        Assert.Equal((0, 1), (request.MinTargets, request.MaxTargets));
        Assert.Equal(new[] { bearer, other }.ToHashSet<object>(), request.LegalCandidates.ToHashSet());
        Assert.DoesNotContain(home, request.LegalCandidates);
        var first = Assert.Single(Roles(game));
        Assert.Same(other, first.AttachedTo);
        Assert.Same(game.Alice, first.Controller);
        Assert.Equal((4, 4), (other.GetEffectivePower(), other.GetEffectiveToughness()));
        Assert.True(CombatAbilities.HasTrample(other));

        script.QueueAttackers(Both());
        script.QueueTargets([other]);
        await game.RunTurnAsync(game.Alice, turn: 5);
        var second = Assert.Single(Roles(game));
        Assert.NotSame(first, second);
        Assert.Equal(4, other.GetEffectivePower());

        script.QueueAttackers(Both());
        script.QueueTargets([]);
        await game.RunTurnAsync(game.Alice, turn: 8);
        Assert.Same(second, Assert.Single(Roles(game)));
    }

    /// <summary>The Aura's controller activates it, whoever controls the creature, and the creature it was attached to is
    /// still the enchanted one once the Aura is gone (CR 303.4e, 602.2, 608.2h). The Aura goes to its owner's hand.</summary>
    [Fact]
    public async Task FieryMantle_ItsControllerPumpsAnotherPlayersCreature_AlsoAfterTheAuraHasLeft()
    {
        using var game = new TestGame(Seat(), Seat(), Seat());
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var aura = Attached(game, game.Alice, "Fiery Mantle", bears);
        var pump = Assert.Single(aura.Abilities.OfType<ActivatedAbility>());
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "R");
        Assert.False(await game.ActivateAsync(game.Bob, pump));
        game.AddMana(game.Alice, "R");
        Assert.True(await game.ActivateAsync(game.Alice, pump));
        await game.ResolveAsync();
        Assert.Equal((3, 2), (bears.GetEffectivePower(), bears.GetEffectiveToughness()));

        game.AddMana(game.Alice, "R");
        Assert.True(await game.ActivateAsync(game.Alice, pump));
        game.Leave(aura, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal((4, 2), (bears.GetEffectivePower(), bears.GetEffectiveToughness()));
        Assert.Contains(aura, game.Alice.Zones.Hand.GetCards());
    }

    [Fact]
    public void UndyingRage_TheCreatureGrowsAndMayAttackButNotBlock()
    {
        using var game = new TestGame();
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var free = (Permanent)game.Place(game.Bob, "Runeclaw Bear");
        var attacker = (Permanent)game.Place(game.Alice, "Hill Giant");
        Attached(game, game.Alice, "Undying Rage", host);

        Assert.Equal((4, 4), (host.GetEffectivePower(), host.GetEffectiveToughness()));
        Assert.False(BlockLegality.CanBlock(host, attacker, out _));
        Assert.True(BlockLegality.CanBlock(free, attacker, out _));
        Assert.True(BlockLegality.CanAttack(host, out _));
    }

    /// <summary>The owner leaves the game while the return waits under another player (CR 800.4a): the card is gone and the
    /// others play on.</summary>
    [Fact]
    public async Task Rancor_ItsOwnerLeavesBeforeTheReturnResolves_TheOthersPlayOn()
    {
        using var game = new TestGame(Seat(), Seat(), Seat());
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var aura = Attached(game, game.Alice, "Rancor", bears);
        game.SetTurn(game.Bob);
        using (game.Game.EnterScope())
        {
            aura.ChangeController(game.Bob);
            game.Services.Zones.MoveCard(aura, ZoneType.Battlefield, ZoneType.Graveyard);
            game.Services.Triggers.PutPendingTriggersOnStack(game.Bob);
        }
        Assert.Same(game.Bob, Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Stack.GetAll())).Controller);
        var conceded = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();
        await conceded;

        Assert.True(game.Alice.HasLost);
        Assert.Empty(game.Services.Stack.GetAll());
        Assert.DoesNotContain(aura, game.Players.SelectMany(seat => seat.Zones.Hand.GetCards()));
        Assert.False(game.Bob.HasLost);
    }
}
