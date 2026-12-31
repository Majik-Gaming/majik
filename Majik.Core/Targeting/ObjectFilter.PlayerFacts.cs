using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Layers;
using static Majik.Core.Definitions.QuantityDef.TurnFact;

namespace Majik.Core.Targeting;

public abstract partial record ObjectFilter
{
    internal bool ReadsOnlyPlayerFacts => this switch
    {
        PlayerCount { Condition.AsksTheEventObject: false } or TurnCountAtLeast { CanProject: true }
            or NoSpellCastByYouThisTurn or YouHoldTheBlessing or YouHoldTheCrown or YouHavePoison
            or YouCompletedDungeon or YouHoldInitiative => true,
        And(var left, var right) => left.ReadsOnlyPlayerFacts && right.ReadsOnlyPlayerFacts,
        Or(var left, var right) => left.ReadsOnlyPlayerFacts && right.ReadsOnlyPlayerFacts,
        Not(var inner) => inner.ReadsOnlyPlayerFacts,
        _ => false,
    };

    /// <summary>A public total relative to the controller of the effect (CR 109.5, 119.1, 122.1f, 402.3).</summary>
    internal sealed record PlayerCount(ConditionDef.PlayerCount Condition) : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now) =>
            Condition.Meets(scope.View.Board, scope.You);

        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    /// <summary>A bound on turn history. Only indexed player totals are available in a layer pass (CR 121.1, 601.2i).</summary>
    internal sealed record TurnCountAtLeast(QuantityDef.TurnCount Count, int Minimum) : ObjectFilter
    {
        internal bool CanProject => Count is
            { OtherColor: SpellColors.None, Fact: CardsDrawn or SpellsCast or InstantOrSorcerySpellsCast or NoncreatureSpellsCast or CreatureSpellsCast or HistoricSpellsCast };

        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now)
        {
            if (!CanProject) throw new NotSupportedException("This turn count reads the live game.");
            if (scope.View.Board.Find(scope.You) is not { IsInGame: true } player) return false;
            var current = Count.Fact switch
            {
                CardsDrawn => player.CardsDrawnThisTurn,
                SpellsCast => player.SpellsCastThisTurn,
                InstantOrSorcerySpellsCast => player.InstantOrSorcerySpellsCastThisTurn,
                NoncreatureSpellsCast => player.NoncreatureSpellsCastThisTurn,
                CreatureSpellsCast => player.SpellsCastThisTurn - player.NoncreatureSpellsCastThisTurn,
                HistoricSpellsCast => player.HistoricSpellsCastThisTurn,
                _ => throw new ArgumentOutOfRangeException(nameof(Count)),
            };
            return current >= Minimum;
        }

        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }
}
