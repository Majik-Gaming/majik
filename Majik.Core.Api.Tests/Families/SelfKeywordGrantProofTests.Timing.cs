using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>When the grant arrives decides which damage has deathtouch (CR 510.4, 702.2b, 704.5h), and whose turn ends it
/// (CR 514.2).</summary>
public sealed partial class SelfKeywordGrantProofTests
{
    private const string Hateblade = "Mardu Hateblade"; // 1/1
    private const string Spider = "Giant Spider";       // 2/4

    /// <summary>CR 510.4, 702.2b, 704.5h: activated between the two combat damage steps, the ability counts for the second
    /// step only. Damage the creature dealt in the first step, before it had deathtouch, destroys nothing.</summary>
    [Theory]
    [InlineData(false)] // another attacker makes the first-strike step; the Hateblade deals its damage in the second
    [InlineData(true)]  // the Hateblade has double strike and deals damage in both
    public async Task ActivatedInTheFirstStrikeDamageStepItCountsForTheNextDamageOnly(bool dealtEarlier)
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Hateblade, "Fencing Ace", "Swamp"]), new Seat(Battlefield: [Spider]));
        using var facade = table.Facade;
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Hateblade);
        var ace = table.In(table.Alice, ZoneType.Battlefield, "Fencing Ace");
        var blocker = (Permanent)table.In(table.Bob, ZoneType.Battlefield, Spider);
        if (dealtEarlier)
        {
            using var scope = facade.Game.EnterScope();
            facade.Game.Services.Effects.Register(AbilityEffects.Grant(source, "Double strike"));
        }
        table.Attack.AddRange([source.InstanceId, ace.InstanceId]);
        table.Blocks.Add((blocker.InstanceId, source.InstanceId));
        var hits = new List<(bool Early, bool Deathtouch)>();
        facade.EventBus.Subscribe<CombatDamageDealtEvent>(hit =>
        {
            if (ReferenceEquals(hit.Source, source)) hits.Add((hit.IsFirstStrike, CombatAbilities.HasDeathtouch(source)));
        });
        var blockerStoodAfterTheGrant = false;
        table.Observe = prompt =>
        {
            if (facade.CurrentPhase == StepStateType.CombatDamage && table.StackCount == 0
                && CombatAbilities.HasDeathtouch(source) && hits.All(hit => hit.Early))
                blockerStoodAfterTheGrant |= blocker.Zone == ZoneType.Battlefield;
        };

        await table.RunAsync(table.InStep(StepStateType.CombatDamage,
            () => new ActivateAbilityCommand(source.InstanceId, Ability(source, Reading(Hateblade)).Id)));

        table.Problems.Should().BeEmpty();
        blockerStoodAfterTheGrant.Should().BeTrue("damage dealt before the grant was not dealt by a source with deathtouch");
        hits.Should().Equal(dealtEarlier ? [(true, false), (false, true)] : [(false, true)]);
        blocker.Zone.Should().Be(ZoneType.Graveyard, "one damage from a source with deathtouch destroys it");
    }

    /// <summary>CR 117.1b, 608.2: in response to a removal spell the grant resolves first; the spell still destroys the
    /// creature, and the object that returns is a new one (CR 400.7).</summary>
    [Fact]
    public async Task ActivatedInResponseToRemovalItResolvesFirstAndEndsWithTheObject()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Hateblade);
        await ScenarioKit.Cast(game, game.Bob, "Murder", "1BB", source);
        await Activate(game, game.Alice, source, Reading(Hateblade));
        game.Services.Stack.Count.Should().Be(2);
        var seen = new List<(ZoneType Zone, bool Deathtouch)>();
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(_ => seen.Add((source.Zone, CombatAbilities.HasDeathtouch(source))));

        await game.ResolveAsync();

        seen.Should().HaveCount(2);
        seen[0].Should().Be((ZoneType.Battlefield, true));
        source.Zone.Should().Be(ZoneType.Graveyard);
        game.Services.Zones.MoveCard(source, ZoneType.Graveyard, ZoneType.Battlefield);
        CombatAbilities.HasDeathtouch(source).Should().BeFalse();
        game.Services.Effects.RegisteredEffects.Should().BeEmpty();
    }

    /// <summary>CR 102.3, 514.2, 611.2c: at a table of four, the fourth seat activates on the third seat's turn. Its blocker kills
    /// the attacker, nobody else's copy has deathtouch, and the grant ends with that turn, not with its controller's.</summary>
    [Fact]
    public async Task AtATableOfFourItLastsForTheActivePlayersTurnOnTheOneObject()
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seat, dave: seat);
        var dave = game.Players[3];
        var all = game.Players.Select(player => (Permanent)game.Place(player, "Twilight Panther")).ToArray(); // 1/2
        var source = all[3];
        var attacker = (Permanent)game.Place(game.Carol, "Horned Turtle"); // 1/4
        attacker.ClearSummoningSickness();
        game.SetTurn(game.Carol);
        await Activate(game, dave, source, Reading(source.Name));
        await game.ResolveAsync();
        all.Select(CombatAbilities.HasDeathtouch).Should().Equal(false, false, false, true);
        game.Script(game.Carol).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, dave)]));
        game.Script(dave).QueueBlockers(new BlockPlan([new BlockerDeclaration(source, attacker)]));
        var damage = game.Record<CombatDamageDealtEvent>();

        await game.RunTurnAsync(game.Carol);

        damage.Select(hit => (hit.Source, hit.Amount)).Should().BeEquivalentTo([((ICard)attacker, 1), (source, 1)]);
        attacker.Zone.Should().Be(ZoneType.Graveyard);
        source.Zone.Should().Be(ZoneType.Battlefield);
        CombatAbilities.HasDeathtouch(source).Should().BeFalse("the active player's cleanup step ended it");
        game.Services.Effects.RegisteredEffects.Should().BeEmpty();
        game.Players.Should().OnlyContain(player => player.LifeTotal == 20);
    }

    /// <summary>Both build routes give one activation for the printed line, and the stack describes it by that line (CR 602.2a):
    /// a generated definition (Battlefly Swarm) and a card built from its text (Poison Dart Frog, Slaughter Drone).</summary>
    [Theory]
    [InlineData(Swarm)]
    [InlineData("Poison Dart Frog")]
    [InlineData("Slaughter Drone")]
    public async Task EveryBuildRouteMakesOneActivationThatTheStackDescribesByItsLine(string name)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, name);
        var reading = Reading(name);
        source.Abilities.OfType<ActivatedAbility>().Should().ContainSingle("the line is bound once");
        await Activate(game, game.Alice, source, reading);
        StateSnapshotter.BuildActivatedAbilityDescription((IActivatedAbility)game.Services.Stack.Top!, game.Alice)
            .Should().Be($"{name}: {Family.TryRender(reading)}");
    }
}
