using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"... doesn't untap during its controller's next untap step", with or without "tap it" first (CR 701.26a, 502.3,
/// 603.3d): the permanents the words name are held for their controller's next untap step, and no other is.</summary>
internal sealed class HoldUntapInstructionGame : TriggerInstructionGame
{
    // More than any event game triggers.
    private const int Spares = 4;

    private readonly PerGame<Permanent[]> _victims = new();
    // A watched entry names its entrant, even when the entrant is the source itself (CR 603.2, 603.6a).
    private readonly PerGame<bool> _sourcePronouns = new();

    internal const string HoldIt = "it doesn't untap during its controller's next untap step";

    internal override string Id => "hold-untap";

    internal override string? Excludes(TriggerEventGame at, string head, string words)
    {
        if (at is SelfMeetsCreatureInCombatEventGame or ObjectAttackEventGame or AttachedAttackEventGame
            || at is ActionCompletedEventGame && ActionCompletedEventGame.NamesCreature(head)
            || at is WatchedDamageEventGame && WatchedDamageEventGame.NamesCreature(head)) return null;
        if (at is BlockChangeEventGame && (words == HoldIt
            || words.StartsWith("that creature", StringComparison.Ordinal) && BlockChangeEventGame.NamesOtherCreature(head))) return null;
        if (words.StartsWith("it ", StringComparison.Ordinal))
            return at is WatchedEntryEventGame ? null
                : !at.ItNamesSource ? "CR 603.2: 'it' needs an event that refers to the source or entrant." : at.CannotChangeSource;
        return words.StartsWith("that creature", StringComparison.Ordinal) && at is not WatchedEntryEventGame
            ? "CR 603.2, 608.2h: 'that creature' needs a single creature from the event." : null;
    }

    internal override IReadOnlyList<string> Words =>
    [
        "tap target creature an opponent controls. That creature doesn't untap during its controller's next untap step",
        "tap target creature. It doesn't untap during its controller's next untap step",
        "tap up to two target creatures. Those creatures don't untap during their controller's next untap step",
        "tap target land an opponent controls. That land doesn't untap during its controller's next untap step",
        "target creature an opponent controls doesn't untap during its controller's next untap step",
        HoldIt,
        "that creature doesn't untap during its controller's next untap step",
    ];

    // The words of the targets, as a tap would name them; null where the words name no target.
    private static string? Chosen(string words) => words.StartsWith("tap ", StringComparison.Ordinal)
        ? words[..words.IndexOf('.', StringComparison.Ordinal)]
        : words.StartsWith("target ", StringComparison.Ordinal)
            ? "tap " + words[..words.IndexOf(" doesn't", StringComparison.Ordinal)] : null;

    internal override void ArrangeFor(TriggerEventGame at, TestGame game, Player you, Permanent source, string head, string words)
    {
        if (words == HoldIt && at.ItNamesSource) _sourcePronouns[game] = true;
        if (Chosen(words) is { } chosen) _victims[game] = TapVictims.Arrange(game, you, head, chosen, Spares);
    }

    private static bool Held(Permanent permanent) =>
        UntapStepRestrictions.ShouldSkipUntap(permanent, permanent.Controller!);

    private static IEnumerable<Permanent> Board(TestGame game) =>
        game.Players.SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>();

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words)
    {
        if (Chosen(words) is not null) return Watch(game, you, source, words);
        if (at is BlockChangeEventGame)
        {
            var namedByBlock = BlockChangeEventGame.PronounSubjects(game, source, head, words);
            var tapped = Board(game).ToDictionary(permanent => permanent, permanent => permanent.IsTapped);
            return times =>
            {
                Assert.Equal(times == 0 ? 0 : namedByBlock.Count, Board(game).Count(Held));
                foreach (var (permanent, wasTappedByBlock) in tapped)
                {
                    Assert.Equal(wasTappedByBlock, permanent.IsTapped);
                    Assert.Equal(times != 0 && namedByBlock.Contains(permanent), Held(permanent));
                }
            };
        }
        var named = at switch
        {
            SelfMeetsCreatureInCombatEventGame => SelfMeetsCreatureInCombatEventGame.NamedCreature(game, source),
            AttachedAttackEventGame => AttachedAttackEventGame.NamedCreature(source),
            ObjectAttackEventGame => ObjectAttackEventGame.MatchingAttacker(game, you, head),
            ActionCompletedEventGame completed when ActionCompletedEventGame.NamesCreature(head) => completed.Subject(game),
            WatchedDamageEventGame when WatchedDamageEventGame.NamesCreature(head) => WatchedDamageEventGame.NamedCreature(game, source),
            _ => null,
        };
        if (named is null) return Watch(game, you, source, words);
        var wasTapped = named.IsTapped;
        return times =>
        {
            Assert.Equal(1, times);
            Assert.Equal(wasTapped, named.IsTapped);
            Assert.Same(named, Assert.Single(Board(game), Held));
        };
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        if (_sourcePronouns.GetValueOrDefault(game))
            return times => Assert.Equal(times > 0, Held(source));
        if (Chosen(words) is not { } chosen)
        {
            var before = Board(game).ToHashSet();
            return times =>
            {
                var held = Board(game).Where(Held).ToArray();
                Assert.Equal(times, held.Length);
                Assert.All(held, permanent => Assert.DoesNotContain(permanent, before));
            };
        }

        var read = TapWordsRead.Of(chosen);
        var victims = _victims[game];
        var taps = words.StartsWith("tap ", StringComparison.Ordinal);
        return times =>
        {
            var changed = times * read.Count;
            Assert.All(victims.Take(changed), victim =>
            {
                Assert.True(Held(victim));
                Assert.Equal(taps, victim.IsTapped);
            });
            Assert.All(victims.Skip(changed), victim =>
            {
                Assert.False(Held(victim));
                Assert.False(victim.IsTapped);
            });
        };
    }
}
