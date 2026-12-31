using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>CR 608.2h, 509.1h. Count the named creature's current combat opponents.</summary>
    internal sealed record CreaturesBlockingIt(bool FromEvent, bool OtherAttackers = false, bool BeyondFirst = false) : QuantityDef
    {
        internal const string EachWords = "1 for each creature blocking it";

        private const string EachAttacker = "1 for each creature it's blocking";
        private const string BeyondFirstWords = " beyond the first";
        private const string EachAfterFirst = EachWords + BeyondFirstWords;

        internal static QuantityDef? Read(string words, Referent referent) =>
            words is EachWords or EachAttacker or EachAfterFirst
                && referent is Referent.Source or Referent.TriggeringPermanent
                ? new Scaled(new CreaturesBlockingIt(referent == Referent.TriggeringPermanent,
                    OtherAttackers: words == EachAttacker, BeyondFirst: words == EachAfterFirst), 1)
                : null;

        internal override string CountedNoun(bool plural) =>
            (plural ? "creatures" : "creature") + (OtherAttackers ? " it's blocking" : " blocking it")
            + (BeyondFirst ? BeyondFirstWords : "");

        internal int AmountFor(int combatants) => BeyondFirst ? Math.Max(0, combatants - 1) : combatants;

        internal override int Evaluate(EffectContext context)
        {
            var who = FromEvent ? (Affected)new Affected.TriggeringPermanent() : new Affected.ThisObject("it");
            if (who.Resolve(context) is not [Permanent subject] || CombatStatus.Of(subject) is not { } combat) return 0;
            return AmountFor(OtherAttackers ? combat.AttackersBlockedBy(subject).Count : combat.BlockersOf(subject).Count);
        }

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new QuantityDef.CreaturesBlockingIt(FromEvent: {(FromEvent ? "true" : "false")}"
            + (OtherAttackers ? ", OtherAttackers: true" : "") + (BeyondFirst ? ", BeyondFirst: true" : "") + ")";
    }
}
