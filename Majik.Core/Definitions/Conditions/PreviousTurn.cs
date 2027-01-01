using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    public enum PreviousTurnFact
    {
        OnePlayerCastSpells,
        ControllerLostLife,
        OpponentLostLife,
        AnotherCreatureEntered,
    }

    /// <summary>Facts from the entire previous turn, regardless of who took it (CR 500.1, 608.2i, 800.4i).</summary>
    public sealed record PreviousTurn(PreviousTurnFact Fact, int Minimum = 1) : ConditionDef
    {
        internal override bool AsksTheSource => Fact == PreviousTurnFact.AnotherCreatureEntered;
        internal override ObjectFilter AsFilter() => throw new NotSupportedException("Previous-turn history is queried by the firing.");

        // A preview asks the permanent as it is, before any firing. Both questions have one answer (CR 603.4).
        internal override bool Holds(Permanent source, Player you) => Happened(you, source.Ref);

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() => firing => Happened(firing.Controller, firing.SourceObject);

        private bool Happened(Player you, ObjectRef? source) =>
            you.Game?.Services.TurnState is { } turn && Fact switch
            {
                PreviousTurnFact.OnePlayerCastSpells => turn.MostSpellsCastLastTurn >= Minimum,
                PreviousTurnFact.ControllerLostLife => turn.LostLifeLastTurn(you, opponent: false),
                PreviousTurnFact.OpponentLostLife => turn.LostLifeLastTurn(you, opponent: true),
                PreviousTurnFact.AnotherCreatureEntered => turn.AnotherCreatureEnteredLastTurn(you, source),
                _ => false,
            };
    }
}
