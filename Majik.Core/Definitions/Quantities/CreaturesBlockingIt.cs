using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>CR 608.2h, 509.1h. Count creatures still blocking the named attacker as the ability resolves.</summary>
    internal sealed record CreaturesBlockingIt(bool FromEvent) : QuantityDef
    {
        internal const string EachWords = "1 for each creature blocking it";

        internal static QuantityDef? Read(string words, Referent referent) =>
            words == EachWords && referent is Referent.Source or Referent.TriggeringPermanent
                ? new Scaled(new CreaturesBlockingIt(referent == Referent.TriggeringPermanent), 1)
                : null;

        internal override string CountedNoun(bool plural) => plural ? "creatures blocking it" : "creature blocking it";

        internal override int Evaluate(EffectContext context)
        {
            var who = FromEvent ? (Affected)new Affected.TriggeringPermanent() : new Affected.ThisObject("it");
            return who.Resolve(context) is [Permanent attacker]
                ? CombatStatus.Of(attacker)?.BlockersOf(attacker).Count ?? 0
                : 0;
        }

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new QuantityDef.CreaturesBlockingIt(FromEvent: {(FromEvent ? "true" : "false")})";
    }
}
