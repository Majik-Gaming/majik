using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The resolving controller sacrifices the source permanent. A source that left and returned
/// or is now controlled by someone else cannot be sacrificed by this ability (CR 400.7, 701.21a).</summary>
internal sealed class SacrificeSourceRow : TriggerInstructionRow
{
    private const string Sacrifice = "sacrifice ";

    internal override string Id => "sacrifice-source";
    internal override InstructionExposure Exposure { get; } =
        new(typeof(EffectDef.SacrificeSource), InstructionHost.Trigger, [Sacrifice]);

    internal override bool Records(EffectDef effect) => effect is EffectDef.SacrificeSource;
    internal override bool Matches(EffectDef effect) => Records(effect);
    internal override TriggerOffer Needs(EffectDef effect) => Changes(((EffectDef.SacrificeSource)effect).Object);
    internal override bool MayBeOptional(EffectDef effect) => true;
    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        effect is not EffectDef.SacrificeSource { AtEndOfCombat: true }
        || trigger is TriggerDef.AttacksSelf or TriggerDef.AttacksOrBlocksSelf;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (!phrase.Text.StartsWith(Sacrifice, StringComparison.Ordinal)) return null;
        var subject = phrase.Text[Sacrifice.Length..];
        if (subject == "it" + TokenFate.EndOfCombat && phrase.Referent == Referent.Source)
            return new EffectDef.SacrificeSource(new Affected.ThisObject("it")) { AtEndOfCombat = true };
        if (subject == "it" ? phrase.Referent != Referent.Source : !SelfReference.IsWholeReference(subject, phrase.Card))
            return null;
        return new EffectDef.SacrificeSource(new Affected.ThisObject(subject));
    }

    internal override string Render(EffectDef effect, IRenderer renderer) => Sacrifice + effect.SelfWords
        + (effect is EffectDef.SacrificeSource { AtEndOfCombat: true } ? TokenFate.EndOfCombat : "");
}
