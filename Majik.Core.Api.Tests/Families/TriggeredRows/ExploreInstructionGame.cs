using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ExploreInstructionGame : TriggerInstructionGame
{
    private const string Entrant = "that creature explores";
    private const string Source = "this creature explores";
    private const string Target = "target creature you control explores";

    internal override string Id => "explore";
    internal override IReadOnlyList<string> Words => ["it explores", "it explores, then it explores again", Target, Entrant, Source];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        words == Entrant && at is BecomesTappedEventGame
            ? "CR 603.2: the self-tap event names the source and supplies no separate permanent as 'that creature'."
        : (words == Entrant ? at is WatchedEntryEventGame && head.StartsWith("Whenever this creature or another creature you control", StringComparison.Ordinal)
            : at is BecomesTappedEventGame || at is SelfDeathEventGame && words == Target
                || at is SacrificeEventGame && words == Source
                || at is SelfEntryEventGame or SelfEntryOrDeathEventGame or SelfCombatDamageEventGame or SelfDeathEventGame && words != Target) ? null
            : "CR 603.2, 701.44: the instruction needs its source, a named event permanent, or a legal target.";

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (words == Target)
        {
            var target = TriggerEventGame.Creature(game, you);
            game.Script(you).OtherTargets = _ => [target];
        }
        game.Place(you, "Forest", ZoneType.Library);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var events = game.Record<CreatureExploredEvent>();
        return times =>
        {
            Assert.Equal(words.EndsWith("again", StringComparison.Ordinal) ? 2 * times : times, events.Count);
            Assert.All(events, e =>
            {
                Assert.Same(you, e.Controller);
                if (words == Target) Assert.NotSame(source, e.Creature);
                else if (words != Entrant) Assert.Same(source, e.Creature);
            });
        };
    }
}
