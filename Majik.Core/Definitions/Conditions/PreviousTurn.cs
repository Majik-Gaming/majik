using Majik.Core.Abilities;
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

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() => firing =>
            firing.Controller.Game?.Services.TurnState is { } turn && Fact switch
            {
                PreviousTurnFact.OnePlayerCastSpells => turn.MostSpellsCastLastTurn >= Minimum,
                PreviousTurnFact.ControllerLostLife => turn.LostLifeLastTurn(firing.Controller, opponent: false),
                PreviousTurnFact.OpponentLostLife => turn.LostLifeLastTurn(firing.Controller, opponent: true),
                PreviousTurnFact.AnotherCreatureEntered => turn.AnotherCreatureEnteredLastTurn(firing.Controller, firing.SourceObject),
                _ => false,
            };
    }
}
