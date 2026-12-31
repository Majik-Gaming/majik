using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class LookAssignmentsEffectGame : TriggeredEffectGame
{
    private readonly ConditionalWeakTable<TestGame, LookAssignmentsObserver> _observations = new();

    internal override string Id => LookAssignmentsInstructionGame.Key;
    internal override (string Trigger, string Effect) Example => ("When ~ enters", LookAssignmentsInstructionGame.Example);

    [GeneratedRegex(@"\. You lose (?<life>\d+) life$")]
    private static partial Regex LifeAfterLook();

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        if (!LookAssignmentsObserver.Reads(effect)) return null;
        var loss = LifeAfterLook().Match(effect);
        return new(trigger, "~", 0, 0, [], null, 0, [])
        {
            Own = this,
            OwnWords = loss.Success ? effect[..loss.Index] : effect,
            YouLose = loss.Success ? int.Parse(loss.Groups["life"].Value, System.Globalization.CultureInfo.InvariantCulture) : 0,
            Optional = effect.StartsWith("you may look ", StringComparison.Ordinal),
        };
    }

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var text = words.OwnWords!;
        LookAssignmentsObserver.Stock(game, you, text);
        var hits = text.Contains("that many", StringComparison.Ordinal) ? game.Record<CombatDamageDealtEvent>() : null;
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(entry =>
        {
            if (entry.StackObject is not TriggeredAbility ability || ability.Controller != you
                || source() is { } permanent && !ReferenceEquals(permanent, ability.Source)) return;
            var damage = hits?.LastOrDefault(hit => hit.TargetIsPlayer && ReferenceEquals(hit.Source, ability.Source))?.Amount;
            var observer = new LookAssignmentsObserver(game, you, text, count: damage);
            _observations.AddOrUpdate(game, observer);
            observer.Queue();
        });
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        if (_observations.TryGetValue(game, out var observer)) observer.Check(firings);
        else Assert.Equal(0, firings);
        for (var seat = 0; seat < game.Players.Count; seat++)
            Assert.Equal(was[seat].Life - (game.Players[seat] == you ? words.YouLose * firings : 0), now[seat].Life);
    }
}
