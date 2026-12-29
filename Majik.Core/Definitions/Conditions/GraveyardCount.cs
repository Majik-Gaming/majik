using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    public enum GraveyardWording { There, Contracted, YouHave, CardsFirst, AnOpponentHas }

    /// <summary>A comparison of a graveyard quantity at the moment it is asked (CR 109.5, 207.2c, 603.4, 611.3a).</summary>
    public sealed record GraveyardCount(Quantity Measure, CountComparison Comparison, int Count,
        GraveyardWording Wording = GraveyardWording.There, bool AndOr = false, bool Total = false) : ConditionDef
    {
        public Quantity Measure { get; } = CardsOf(Measure) is { } cards && IsCardGroup(cards.Filter)
            && (Wording != GraveyardWording.AnOpponentHas || cards.Filter is ObjectFilter.OwnedByTheController
                or ObjectFilter.And(ObjectFilter.OwnedByTheController, _))
            ? Measure : throw new ArgumentException("A graveyard count needs a group of cards described by owner and type.", nameof(Measure));

        internal ZoneSelector Cards => CardsOf(Measure)!;

        internal static ZoneSelector? CardsOf(Quantity? measure) => measure switch
        {
            Quantity.CountOf { Selector: ZoneSelector { Zone: ZoneType.Graveyard } zone } => zone,
            Quantity.CardTypesOf { Selector: ZoneSelector { Zone: ZoneType.Graveyard } zone } => zone,
            Quantity.ManaValuesOf { Selector: ZoneSelector { Zone: ZoneType.Graveyard } zone } => zone,
            _ => null,
        };

        // Restrict the measure to immutable selector data, with no callbacks or live game objects.
        private static bool IsCardGroup(ObjectFilter filter) => filter switch
        {
            ObjectFilter.AnyObject or ObjectFilter.OwnedByTheController => true,
            ObjectFilter.And { A: ObjectFilter.OwnedByTheController } owned => ZoneSelector.IsCardNoun(owned.B),
            _ => ZoneSelector.IsCardNoun(filter),
        };

        internal override bool AsksOnlyPlayers => true;

        internal override ObjectFilter AsFilter() => new ObjectFilter.GraveyardQuantity(this);

        internal bool ReadsAnOpponent => Wording == GraveyardWording.AnOpponentHas;

        internal bool Meets(in LiveScope scope)
        {
            if (scope.You is not { } controller) return false;
            if (!ReadsAnOpponent) return Matches(LiveDefinition.EvaluateInPass(Measure, scope));

            // CR 102.2, 109.5: each opposing player's graveyard is measured separately.
            if (controller.Game?.Players is not { } players) return false;
            for (var i = 0; i < players.Count; i++)
            {
                var opponent = players[i];
                if (opponent.IsInGame && ContextOpponents.AreOpposed(controller, opponent)
                    && Matches(LiveDefinition.EvaluateInPass(Measure, scope with { You = opponent }))) return true;
            }
            return false;
        }

        internal bool Meets(EffectScope scope, ObjectRef affected)
        {
            if (!ReadsAnOpponent) return Matches(Measure.Evaluate(scope, affected));

            foreach (var player in scope.View.Board.Players)
                if (scope.View.Board.IsOpposingController(scope.You, player.Ref)
                    && Matches(Measure.Evaluate(scope with { You = player.Ref }, affected))) return true;
            return false;
        }

        internal override bool Holds(EffectContext context) => Meets(context.Scope);

        internal bool Matches(int current) => CompareCount(Comparison, Count, current);

        internal string? SourceIn(DefinitionSourceWriter writer) =>
            QuantitySource.Write(Measure, writer) is { } measure
                ? writer.Using("Majik.Core.Layers", $"new ConditionDef.GraveyardCount({measure}, ConditionDef.CountComparison.{Comparison}, "
                    + DefinitionLiterals.Number(Count)
                    + (Wording != GraveyardWording.There ? $", ConditionDef.GraveyardWording.{Wording}" : "")
                    + (AndOr ? ", AndOr: true" : "")
                    + (Total ? ", Total: true)" : ")"))
                : null;
    }
}
