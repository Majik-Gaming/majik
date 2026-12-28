using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

internal abstract partial class ChapterEffectProof
{
    private sealed class DelayedReturn(Scene scene) : ChapterEffectProof
    {
        private readonly List<(Card Card, ObjectRef Before)> _chosen = [];
        private readonly List<CardMovedEvent> _moves = scene.Game.Record<CardMovedEvent>();

        internal override void BeforeChapter()
        {
            var card = scene.Game.Place(scene.You, "Forest");
            _chosen.Add((card, card.Ref));
            scene.Game.Script(scene.You).QueueTargets([card]);
        }

        internal override int EachTime(EffectDef expected) => 1;

        internal override int Done() => _moves.Count(move => move is { FromZone: ZoneType.Battlefield, ToZone: ZoneType.Exile }
            && _chosen.Exists(pick => pick.Card == move.Card));

        internal override Task FinishChapter() => scene.Game.BeginStepAsync(StepStateType.End);

        internal override void Check(EffectDef expected, int turns)
        {
            foreach (var (card, before) in _chosen)
            {
                card.IsPresentOnBattlefield.Should().BeTrue();
                card.Ref.Should().NotBe(before, "the delayed ability returned a new object");
                card.Controller.Should().BeSameAs(card.Owner);
                _moves.Should().ContainSingle(move => move.Card == card && move.FromZone == ZoneType.Exile
                    && move.ToZone == ZoneType.Battlefield);
            }
        }
    }
}
