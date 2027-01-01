using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>"When you play another land", "Whenever an opponent plays a nonbasic land": the special action of playing a
    /// land (CR 305.1). A land put onto the battlefield was not played (CR 305.4).</summary>
    public sealed record LandPlayed(TriggerPlayer Who) : TriggerDef
    {
        /// <summary>"Another land": not the source itself.</summary>
        public bool Another { get; init; }

        /// <summary>"A nonbasic land": one without the basic supertype (CR 205.4c).</summary>
        public bool Nonbasic { get; init; }

        public bool SaysWhen { get; init; }

        internal override string Words => (Who switch
        {
            TriggerPlayer.AnOpponent => "an opponent plays ",
            TriggerPlayer.APlayer => "a player plays ",
            _ => "you play ",
        }) + (Another ? "another land" : Nonbasic ? "a nonbasic land" : "a land");

        // CR 603.2: "that player" is the one who played it.
        internal override Referent Referent => Who == TriggerPlayer.You ? Referent.None : Referent.TriggeringPlayer;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<LandPlayedEvent>((played, ability) =>
            {
                if (Another && ReferenceEquals(source, played.Land)) return false;
                // CR 102.3: a teammate is neither you nor an opponent.
                var you = Triggers.You(ability, builtFor);
                if (Who == TriggerPlayer.You && played.Player != you
                    || Who == TriggerPlayer.AnOpponent && !ContextOpponents.AreOpposed(you, played.Player)) return false;
                if (Nonbasic && CurrentCharacteristics.HasSupertype(played.Land, CardSupertype.Basic)) return false;
                if (Who != TriggerPlayer.You && ability is TriggeredAbility firing) firing.SetTriggeringPlayer(played.Player);
                return true;
            });
    }
}

internal sealed class LandPlayedEvent(Player player, ICard land) : GameEvent
{
    internal Player Player => player;
    internal ICard Land => land;
}
