using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class RestrictCombatGame : TriggerInstructionGame
{
    internal override string Id => "restrict-combat";

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        words.StartsWith("this creature", StringComparison.Ordinal) ? at.CannotChangeSource
        : words.StartsWith("that creature", StringComparison.Ordinal) && at is not (WatchedEntryEventGame or SelfMeetsCreatureInCombatEventGame or ObjectAttackEventGame or AttachedAttackEventGame)
            && !(at is BlockChangeEventGame && BlockChangeEventGame.NamesOtherCreature(head))
            && !(at is ActionCompletedEventGame && ActionCompletedEventGame.NamesCreature(head))
            && !(at is WatchedDamageEventGame && WatchedDamageEventGame.NamesCreature(head))
            ? "CR 603.2, 608.2h: 'that creature' needs a single creature from the event." : null;

    internal override IReadOnlyList<string> Words =>
    [
        "this creature can't be blocked this turn",
        "this creature can't block this turn",
        "this creature gets +1/+2 until end of turn and can't be blocked this turn",
        "target creature an opponent controls can't block this turn",
        "up to two target creatures can't attack or block this turn",
        "that creature can't block this turn",
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (!words.Contains("target", StringComparison.Ordinal)) return;
        var targets = Enumerable.Range(0, Number(words))
            .Select(_ => TurnChangeWords.Put(game, Opponents(game, you)[^1])).ToArray();
        for (var i = 0; i < 4; i++) game.Script(you).QueueTargets([.. targets]);
    }

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words)
    {
        IReadOnlyList<Permanent>? named = null;
        if (words.StartsWith("that creature", StringComparison.Ordinal))
            named = at switch
            {
                SelfMeetsCreatureInCombatEventGame => [SelfMeetsCreatureInCombatEventGame.NamedCreature(game, source)],
                AttachedAttackEventGame => [AttachedAttackEventGame.NamedCreature(source)],
                ObjectAttackEventGame => [ObjectAttackEventGame.MatchingAttacker(game, you, head)],
                ActionCompletedEventGame completed => [completed.Subject(game)],
                BlockChangeEventGame => BlockChangeEventGame.NamedCreatures(game, source, head),
                WatchedDamageEventGame when WatchedDamageEventGame.NamesCreature(head) => [WatchedDamageEventGame.NamedCreature(game, source)],
                _ => null,
            };
        return Watch(game, you, source, words, named);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        Watch(game, you, source, words, null);

    private static Action<int> Watch(TestGame game, Player you, Permanent source, string words, IReadOnlyList<Permanent>? named)
    {
        var change = TurnChangeWords.Of(words).Watch(source);
        IEnumerable<Permanent> Board() => game.Players.SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>();
        var before = Board().ToHashSet();
        var effects = game.Services.Effects;
        return times =>
        {
            if (words.StartsWith("this creature", StringComparison.Ordinal))
            {
                // CR 400.7, 608.2h: a source that left can't receive the change or restriction.
                var applied = times > 0 && source.IsPresentOnBattlefield;
                change(applied ? times : 0);
                var evades = words.Contains("be blocked", StringComparison.Ordinal);
                Assert.Equal(applied && evades, effects.HasRestriction(source, CombatRestriction.CannotBeBlocked));
                Assert.Equal(applied && !evades, effects.HasRestriction(source, CombatRestriction.CannotBlock));
                return;
            }
            var blocked = Board().Where(p => effects.HasRestriction(p, CombatRestriction.CannotBlock)).ToArray();
            var entrant = words.StartsWith("that creature", StringComparison.Ordinal);
            Assert.Equal(entrant ? times : Number(words), blocked.Length);
            Assert.All(blocked, card =>
            {
                if (named is not null) Assert.Contains(card, named);
                else if (entrant) Assert.DoesNotContain(card, before);
                else Assert.Same(Opponents(game, you)[^1], card.Controller);
                Assert.Equal(words.Contains("attack", StringComparison.Ordinal), effects.HasRestriction(card, CombatRestriction.CannotAttack));
            });
        };
    }
}
