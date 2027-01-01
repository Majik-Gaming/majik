using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

[Trait("NotAGuard", "Replays the printed combat lines in games at two and four seats.")]
[OwnCardRows("Exercises the printed block qualification and its near misses at two and four seats.")]
public sealed class BlockChangeInAGameTests
{
    [Fact]
    public async Task AnEffectCanMakeAnUnblockedAttackerBlockedWithoutNamingAPair()
    {
        using var game = Seats(2);
        var attacker = (Permanent)game.Place(game.Alice, "Deeproot Warrior");
        var byCreature = (Permanent)game.Place(game.Alice, "Cave Tiger");
        await Declare(game, game.Alice, (attacker, game.Bob), (byCreature, game.Bob));
        var combat = game.Game.Combat!;
        combat.DeclareBlockers([]);
        combat.MakeBlocked(attacker);
        combat.MakeBlocked(attacker);
        combat.MakeBlocked(byCreature);
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        await game.ResolveAsync();
        Assert.True(combat.IsBlocked(attacker));
        Assert.Empty(combat.BlockersOf(attacker));
        Assert.Equal(3, attacker.GetEffectivePower());
        Assert.Equal(2, byCreature.GetEffectivePower());
    }

    [Fact]
    public async Task FourSeatsPutSimultaneousBlockTriggersOnTheStackInTurnOrder()
    {
        using var game = Seats(4);
        var castFirst = (Permanent)game.Place(game.Alice, "Battle Strain");
        var castLast = (Permanent)game.Place(game.Players[^1], "Heat of Battle");
        var first = Bear(game, game.Alice);
        var second = Bear(game, game.Alice);
        var firstBlocker = Bear(game, game.Bob);
        var lastBlocker = Bear(game, game.Players[^1]);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(first, game.Bob), new(second, game.Players[^1])]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(firstBlocker, first)]));
        game.Script(game.Players[^1]).QueueBlockers(new BlockPlan([new(lastBlocker, second)]));
        var resolved = game.Record<StackObjectResolvedEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Equal([castLast, castLast, castFirst, castFirst],
            resolved.Select(e => e.StackObject).OfType<TriggeredAbility>().Select(a => a.Source));
        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(18, game.Players[^1].LifeTotal);
        Assert.Equal(20, game.Carol.LifeTotal);
    }

    [Fact]
    public async Task ThePumpCountsOnlyCreaturesStillBlockingWhenItResolves()
    {
        using var game = Seats(2);
        var attacker = (Permanent)game.Place(game.Alice, "Elvish Berserker");
        var stays = Bear(game, game.Bob);
        var leavesCombat = Bear(game, game.Bob);
        await Declare(game, game.Alice, (attacker, game.Bob));
        var power = attacker.GetEffectivePower();
        var combat = game.Game.Combat!;
        combat.DeclareBlockers([new(stays, attacker), new(leavesCombat, attacker)]);
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        using var scope = game.Game.EnterScope();
        combat.RemoveFromCombat(leavesCombat);
        await game.ResolveAsync();

        Assert.Equal(power + 1, attacker.GetEffectivePower());
        Assert.Same(stays, Assert.Single(combat.BlockersOf(attacker)));
    }

    public static IEnumerable<object[]> Cards() =>
        from name in NamedCardFactory.PackedNames.Order(StringComparer.Ordinal)
        where NamedCardFactory.DeclaredDefinitionOf(name)?.Faces is [var face]
            && face.Abilities.OfType<TriggeredAbilityDef>().Any(frame => frame.When is TriggerDef.BlockChange)
        select new object[] { name };

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task ThePrintedBlockLineMatchesAtTwoAndFourSeats(string card)
    {
        var family = new TriggeredLineFamily();
        var lines = family.LinesOf(card);
        var watched = lines.Where(line => TriggeredLineFamily.Frame(line.Reading)?.When is TriggerDef.BlockChange).ToArray();
        Assert.NotEmpty(watched);
        foreach (var line in watched)
        foreach (var seats in new[] { 2, 4 })
        foreach (var asAttacker in Directions(line))
        {
            using var game = Seats(seats);
            TriggeredLineProofTests.IsolatePrintedTrigger(game, line, lines);
            var source = (Permanent)game.Place(game.Alice, card);
            var printed = TriggeredLineProof.Line(line.Reading);
            if (TriggeredLineFamily.Frame(line.Reading)?.Effect is EffectDef.DelayedObjectAction)
                await DelayedCombatPrintedGame.PlayLine(game, game.Alice, source, printed, asAttacker);
            else
                await BlockChangePrintedGame.Play(game, source, printed, asAttacker: asAttacker);
        }
    }

    private static bool[] Directions(FoundLine line) => TriggeredLineFamily.Frame(line.Reading)?.When
        is TriggerDef.BlockChange { Kind: TriggerDef.BlockEventKind.Either } ? [false, true] : [false];

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Battle Strain", 1)]
    public async Task OneCreatureBlockingTwoAttackersCostsOneLife(int seats)
    {
        using var game = Seats(seats);
        var defender = game.Players[^1];
        game.Place(game.Alice, "Battle Strain");
        var blocker = (Permanent)game.Place(defender, "Palace Guard");
        var first = Bear(game, game.Alice);
        var second = Bear(game, game.Alice);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(first, defender), new(second, defender)]));
        game.Script(defender).QueueBlockers(new BlockPlan([new(blocker, first), new(blocker, second)]));
        var life = new List<int>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            Assert.True(game.Game.Combat!.IsBlocked(first));
            Assert.True(game.Game.Combat.IsBlocked(second));
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            life.Add(defender.LifeTotal);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal([19], life);
    }
}
