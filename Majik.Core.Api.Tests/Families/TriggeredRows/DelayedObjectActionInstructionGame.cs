using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DelayedObjectActionInstructionGame : TriggerInstructionGame
{
    private const string DestroyIt = "destroy it at end of combat";
    private const string BouncePartner = "return that creature to its owner's hand at end of combat";
    private const string Top = "put it on top of its owner's library at end of combat";
    private const string SacrificeEquipment = "sacrifice this Equipment at end of combat";
    private const string BounceBoth = "return it and this Aura to their owners' hands at end of combat";
    private readonly PerGame<Observation> _watching = new();

    internal override string Id => DelayedObjectActionRow.Partition;
    internal override IReadOnlyList<string> Words => [DestroyIt, BouncePartner, Top, BounceBoth, SacrificeEquipment];

    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) => (at, words) switch
    {
        (SelfCombatDeclarationEventGame, DestroyIt or Top) => at.Heads,
        (SelfBlocksCreatureEventGame, BouncePartner) => at.Heads,
        (BlockChangeEventGame, BouncePartner) => at.Heads.Where(head => head.EndsWith(" by a creature", StringComparison.Ordinal)),
        (AttachedAttackEventGame, BounceBoth) => [AttachedAttackEventGame.Enchanted],
        (AttachedAttackEventGame, SacrificeEquipment) => [AttachedAttackEventGame.Equipped],
        _ => [],
    };

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        Observe(game, source, words, [source]);

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words) => Observe(game, source, words, at switch
        {
            SelfBlocksCreatureEventGame => [SelfMeetsCreatureInCombatEventGame.NamedCreature(game, source)],
            BlockChangeEventGame => BlockChangeEventGame.NamedCreatures(game, source, head),
            AttachedAttackEventGame when words == BounceBoth => [AttachedAttackEventGame.NamedCreature(source), source],
            _ => [source],
        });

    private Action<int> Observe(TestGame game, Permanent source, string words, IReadOnlyList<Permanent> named)
    {
        var destination = words == Top ? ZoneType.Library : words is BouncePartner or BounceBoth ? ZoneType.Hand : ZoneType.Graveyard;
        var moves = new List<(ICard Card, StepStateType? Step)>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.FromZone == ZoneType.Battlefield && move.ToZone == destination)
                moves.Add((move.Card, game.Game.CurrentStep));
        });
        _watching[game] = new(named, destination, moves);
        return times =>
        {
            var delays = game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>()
                .Where(delay => delay.Source == source).ToArray();
            Assert.Equal(times, delays.Length);
            Assert.All(named, permanent =>
            {
                Assert.True(permanent.IsPresentOnBattlefield);
                Assert.Contains(delays, delayed => delayed.About.Names(permanent));
            });
        };
    }

    internal override async Task Finish(TestGame game, Player you)
    {
        var observed = _watching[game];
        if (observed.Moves.Count == 0) await game.BeginStepAsync(StepStateType.EndOfCombat);
        foreach (var permanent in observed.Named)
        {
            Assert.Equal(observed.Destination, permanent.Zone);
            Assert.Contains((permanent, StepStateType.EndOfCombat), observed.Moves);
        }
    }

    private sealed record Observation(IReadOnlyList<Permanent> Named, ZoneType Destination,
        List<(ICard Card, StepStateType? Step)> Moves);
}
