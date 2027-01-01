using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 701.44. The permanent named by the instruction explores, with its last known identity where needed.</summary>
internal sealed class ExploreRow : TriggerInstructionRow
{
    private const string Verb = " explores";
    private const string Repeat = ", then it explores again";
    internal override string Id => "explore";
    internal override InstructionHost JoinedHosts => InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords => [Verb];
    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        grammar is Grammar.Session session && phrase.Text.EndsWith(Verb, StringComparison.Ordinal)
            ? Read(phrase, session) : null;
    internal override bool Records(EffectDef effect) => effect is EffectDef.ExploreTriggeringPermanent;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.ExploreTriggeringPermanent
        { Count: 1, Who: Affected.ThisObject or Affected.TriggeringPermanent or Affected.Target { Slot: 0, JoinedSource: null } }
        or EffectDef.ExploreTriggeringPermanent { Count: 2, Who: Affected.ThisObject };

    internal override bool MatchesJoined(EffectDef effect) =>
        effect is EffectDef.ExploreTriggeringPermanent { Count: 1, Who: Affected.ThisObject };

    // CR 603.2: the controlled-creature entry pair keeps its own proof.
    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) => condition is null
        && (trigger is TriggerDef.BecomesTapped
            || trigger is TriggerDef.Sacrifices && effect is EffectDef.ExploreTriggeringPermanent { Count: 1, Who: Affected.ThisObject }
            || trigger is TriggerDef.ObjectEnters { OrSelf: true, OneOrMore: false, Whose: TriggerPlayer.You,
                What: ObjectFilter.HasCardType { Type: CardType.Creature } }
                && effect is EffectDef.ExploreTriggeringPermanent { Who: Affected.TriggeringPermanent { PrintedReference: "that creature" } }
            || trigger is TriggerDef.EntersSelf or TriggerDef.EntersOrDiesSelf or TriggerDef.CombatDamageSelf or TriggerDef.DiesSelf
                or TriggerDef.WatchedDamage { Receiving: false, Frequency: DamageFrequency.Recipient, To.Kind: DamageSubjectKind.Player }
                && effect is EffectDef.ExploreTriggeringPermanent { Who: Affected.ThisObject }
            || trigger is TriggerDef.DiesSelf
                && effect is EffectDef.ExploreTriggeringPermanent { Who: Affected.Target });

    internal override TriggerOffer Needs(EffectDef effect) => effect is EffectDef.ExploreTriggeringPermanent { Who: { } who }
        ? who.AsAntecedent switch
        {
            Referent.Source when who.SelfWords is "it" or "he" or "she" or "they" => TriggerOffer.Source | TriggerOffer.It,
            Referent.Source => TriggerOffer.Source,
            Referent.TriggeringPermanent => TriggerOffer.Object,
            _ => TriggerOffer.None,
        } : TriggerOffer.None;

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.ExploreTriggeringPermanent { Who: Affected.Target } ? targets.Count == 1 : targets.Count == 0;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var repeat = phrase.Text.EndsWith(Repeat, StringComparison.Ordinal);
        var text = repeat ? phrase.Text[..^Repeat.Length] : phrase.Text;
        var verb = text.EndsWith(" explore", StringComparison.Ordinal) ? " explore" : Verb;
        if (!text.EndsWith(verb, StringComparison.Ordinal)) return null;
        var subject = text[..^verb.Length];
        if ((subject == "they") != (verb != Verb)) return null;

        Affected? who = subject switch
        {
            "it" or "he" or "she" or "they" when phrase.Referent is Referent.Source or Referent.DepartedSource => new Affected.ThisObject(subject),
            "it" or "that creature" when phrase.Referent == Referent.TriggeringPermanent => new Affected.TriggeringPermanent(subject),
            "target creature you control" => session.Read<Affected.Target>(NodeKind.Filter, phrase with { Text = subject }),
            _ when subject != WholeLineFamily.OwnName && SelfReference.IsWholeReference(subject, phrase.Card) =>
                new Affected.ThisObject(subject),
            _ => null,
        };
        return who is null ? null : new EffectDef.ExploreTriggeringPermanent(who, repeat ? 2 : 1);
    }

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        if (effect is not EffectDef.ExploreTriggeringPermanent { Who: { } who } explore) return null;
        if (who.SelfWords is { } self)
            return self + (self == "they" ? " explore" : Verb) + (explore.Count == 2 ? Repeat : "");
        if (who is Affected.TriggeringPermanent { PrintedReference: { } named }) return named + Verb;
        return who is Affected.Target target ? renderer.Render(NodeKind.Filter, target) + Verb : null;
    }
}
