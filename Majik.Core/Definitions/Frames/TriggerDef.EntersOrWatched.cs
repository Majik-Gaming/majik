using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>"When this creature enters and whenever [a player draws a card ..., you cast a spell ...]": one ability with two events
    /// (CR 603.2), which triggers once for each event of either kind. It hands an instruction only what both events
    /// supply.</summary>
    public sealed record EntersOrWatched : TriggerDef
    {
        public EntersOrWatched(TriggerDef watched, string? printedReference = null)
        {
            // The events whose games play the joined form.
            if (watched is not (PlayerDraws or SpellCast { Who: TriggerPlayer.You }))
                throw new ArgumentException("The joined form watches draws and your casts.", nameof(watched));
            Watched = watched;
            PrintedReference = printedReference;
        }

        public TriggerDef Watched { get; }

        public string? PrintedReference { get; }

        internal override string Words => "enters and whenever " + Watched.Words;

        internal override Referent Referent => Referent.Source;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EntryOrCondition(Watched.Bind(source, builtFor));
    }

    /// <summary>The source's own entry (CR 603.6a), or the other event. It holds no game object, so a copy of the game
    /// carries it.</summary>
    private sealed class EntryOrCondition(ITriggerCondition watched) : ICopiableRulesTrigger
    {
        public Type EventType => typeof(GameEvent);

        ZoneTriggerTiming ITriggerCondition.ZoneTiming => ZoneTriggerTiming.Ordinary;

        ZoneTriggerTiming ITriggerCondition.TimingFor(GameEvent e) =>
            e is CardMovedEvent { ToZone: ZoneType.Battlefield } || watched.EventType.IsInstanceOfType(e)
                ? ZoneTriggerTiming.Ordinary : ZoneTriggerTiming.Inapplicable;

        public bool Matches(GameEvent e, ITriggeredAbility ability) =>
            e is CardMovedEvent { ToZone: ZoneType.Battlefield } move && ReferenceEquals(move.ArrivedCard, ability.Source)
                || watched.EventType.IsInstanceOfType(e) && watched.Matches(e, ability);
    }
}
