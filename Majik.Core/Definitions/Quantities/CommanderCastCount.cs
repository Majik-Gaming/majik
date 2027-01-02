using Majik.Core.CardText;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The controller's actual casts from the command zone, including casts of other commanders (CR 601.2i, 903.8).</summary>
    internal sealed record CommanderCastCount : QuantityDef
    {
        internal const string Words = "time you've cast a commander from the command zone this game";

        internal override string? CountedNoun(bool plural) => plural ? null : Words;

        internal override int Evaluate(EffectContext context) => For(context.Controller);

        internal override bool CanReadForPlayer => true;

        internal override int For(Player you) => you.Game?.Commanders is { } order
            ? order.Commanders.Sum(commander => order.CastsFromCommandZone(commander.Card, you.Id)) : 0;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.CommanderCastCount()";
    }
}
