using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DrawDiscardReflexiveInstructionGame : TriggerInstructionGame
{
    internal override string Id => DrawDiscardReflexiveRow.Key;

    internal override IReadOnlyList<string> Words => [DrawDiscardReflexiveEffectGame.ExampleWords];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        DrawDiscardReflexiveEffectGame.ArrangeRound(game, you);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var target = DrawDiscardReflexiveEffectGame.Target(game, you);
        var counters = target.Counters.Count(CounterType.PlusOnePlusOne);
        var discards = game.Record<DiscardedEvent>();
        var library = you.Zones.Library.Count;
        return times =>
        {
            Assert.Equal(times, discards.Count(e => e.Player == you && e.Card.Name == "Shock"));
            Assert.Equal(library - times, you.Zones.Library.Count);
            var unresolved = game.Services.Stack.GetAll().OfType<TriggeredAbility>()
                .Concat(game.Services.Triggers.QueuedSince(0).OfType<TriggeredAbility>())
                .Count(trigger => trigger.IsReflexive && ReferenceEquals(trigger.Source, source) && trigger.Controller == you);
            Assert.Equal(times, target.Counters.Count(CounterType.PlusOnePlusOne) - counters + unresolved);
        };
    }

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is PlayerDrawsEventGame ? PlayerDrawsEventGame.DrawAgain(head) : null;
}
