using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

internal static partial class OrderedSteps
{
    private const string Them = "them";
    private const string They = "they";
    private const string ThoseCreatures = "those creatures";
    private const string TheirCreatures = "all creatures you control and all creatures target opponent controls";
    private const string Trade = " each gain control of all creatures the other controls" + TurnEnd;
    private const string TradeTarget = "you and target opponent" + Trade;
    private const string TradeNamed = "you and that opponent" + Trade;
    private static readonly Affected.Each ControlledCreatures =
        new(Selector.Permanents(ObjectFilter.Is(Cards.Types.CardType.Creature) & ObjectFilter.YouControl));

    private static bool IsGroupRider(EffectDef.StepSubject subject) =>
        subject is EffectDef.StepSubject.Them or EffectDef.StepSubject.They or EffectDef.StepSubject.ThoseCreatures
            or EffectDef.StepSubject.TheOtherControls;

    private static bool HasGroupRider(string words) =>
        words.Contains(" them", StringComparison.OrdinalIgnoreCase)
        || words.Contains("they gain ", StringComparison.OrdinalIgnoreCase)
        || words.Contains(ThoseCreatures, StringComparison.OrdinalIgnoreCase) || words == TradeNamed;

    private static Affected? GroupOf(Affected? subject) =>
        subject is Affected.Each or Affected.Target { Distributive: true, NoEach: true }
            or Affected.ControlledByTarget { AlsoYou: true } ? subject : null;

    private static Affected.ControlledByTarget BothControllers(IGrammar grammar) =>
        new(ControlledCreatures, grammar.DeclareTarget(TargetSpec.Opponent())) { AlsoYou = true };

    private static EffectDef.GainControl TradeControl(Affected who) => new(who)
        { Duration = Layers.DurationDef.UntilEndOfTurn };

    private static EffectDef? ReadGroupOpening(Phrase phrase, IGrammar grammar)
    {
        if (phrase.Text == TradeTarget) return TradeControl(BothControllers(grammar));
        if (phrase.Text == UntapVerb + TheirCreatures) return new EffectDef.Untap(BothControllers(grammar));
        return phrase.Text.StartsWith(UntapVerb + "all ", StringComparison.Ordinal)
            && AffectedGroupFamily.ReadSweepGroup(phrase.Text[UntapVerb.Length..], phrase.Card) is { } group
            ? new EffectDef.Untap(group) : null;
    }

    private static (EffectDef, EffectDef.StepSubject)? ReadGroupRider(Phrase phrase, IStepReader reader, Affected who)
    {
        var words = phrase.Text;
        if (words == TradeNamed && who is Affected.ControlledByTarget { AlsoYou: true })
            return (TradeControl(who), EffectDef.StepSubject.TheOtherControls);
        if (words == UntapVerb + Them) return (new EffectDef.Untap(who), EffectDef.StepSubject.Them);
        if (words == UntapVerb + ThoseCreatures && IsCreatureGroup(who))
            return (new EffectDef.Untap(who), EffectDef.StepSubject.ThoseCreatures);
        var apart = Grammar.Engine.Start(phrase.Card);
        if (words.StartsWith(GainControlRow.Prefix + Them, StringComparison.Ordinal))
            return GainControlRow.ReadControl(phrase, apart, who, Them) is { } control
                ? (control, EffectDef.StepSubject.Them) : null;
        var subject = words.StartsWith(They + " gain ", StringComparison.Ordinal) ? They
            : words.StartsWith(ThoseCreatures + " gain ", StringComparison.Ordinal) && IsCreatureGroup(who) ? ThoseCreatures : null;
        if (subject is null) return null;
        var singular = phrase with { Text = TargetCreature + " gains " + words[(subject.Length + " gain ".Length)..], AsStep = true };
        return reader.ReadChange(singular, apart) is EffectDef.GrantKeywords grant && apart.Targets.Count == 1
            ? (grant.ChangeAbout(who), subject == They ? EffectDef.StepSubject.They : EffectDef.StepSubject.ThoseCreatures) : null;
    }

    private static bool IsCreatureGroup(Affected who) =>
        who is Affected.Target { Distributive: true } or Affected.ControlledByTarget { AlsoYou: true }
        || who is Affected.Each { Filter: ZoneSelector { Filter: var filter } } && HasType(filter, Cards.Types.CardType.Creature);

    private static string? RenderGroupStep(EffectDef step, IRenderer renderer, EffectDef.StepSubject subject) =>
        (step, subject) switch
        {
            (EffectDef.Untap, EffectDef.StepSubject.Them) => UntapVerb + Them,
            (EffectDef.Untap, EffectDef.StepSubject.ThoseCreatures) => UntapVerb + ThoseCreatures,
            (EffectDef.Untap { Who: Affected.ControlledByTarget { AlsoYou: true } }, EffectDef.StepSubject.Usual) =>
                UntapVerb + TheirCreatures,
            (EffectDef.Untap { Who: Affected.Each group }, EffectDef.StepSubject.Usual)
                when AffectedGroupFamily.PrintSweepGroup(group) is { } words => UntapVerb + words,
            (EffectDef.GainControl control, EffectDef.StepSubject.Them) => GainControlRow.Print(control, Them, renderer),
            (EffectDef.GainControl { Who: Affected.ControlledByTarget { AlsoYou: true } }, EffectDef.StepSubject.Usual) =>
                TradeTarget,
            (EffectDef.GainControl { Who: Affected.ControlledByTarget { AlsoYou: true } }, EffectDef.StepSubject.TheOtherControls) =>
                TradeNamed,
            (EffectDef.GrantKeywords grant, EffectDef.StepSubject.They or EffectDef.StepSubject.ThoseCreatures)
                when TurnChangeRows.Of(grant.ChangeAbout(new Affected.Target(0))) is { } change =>
                (subject == EffectDef.StepSubject.They ? They : ThoseCreatures) + " gain "
                    + string.Join(" and ", change.Keywords).ToLowerInvariant() + TurnEnd,
            _ => null,
        };

    private static bool GroupLayoutFits(EffectDef.Instructions joined, IReadOnlyList<TargetSpec> targets,
        Func<EffectDef, bool> joins)
    {
        Affected? last = null;
        var slots = 0;
        for (var i = 0; i < joined.Steps.Count; i++)
        {
            var step = joined.Steps[i];
            var subject = joined.Subjects[i];
            var group = GroupOf(ChangedPermanent(step));
            if (IsGroupRider(subject))
            {
                if (group is null || group != last) return false;
                if (subject == EffectDef.StepSubject.ThoseCreatures && group is Affected.Target { Slot: var named }
                    && ((uint)named >= (uint)targets.Count || targets[named].Filter is not ZoneSelector { Filter: var filter }
                        || !HasType(filter, Cards.Types.CardType.Creature))) return false;
                continue;
            }
            if (group is null)
            {
                if (!PreservesPermanent(step) || !joins(step)) return false;
                continue;
            }
            if (step is not (EffectDef.GainControl or EffectDef.Untap)) return false;
            if (group is Affected.Target { Slot: var slot })
            {
                if (slot != slots || (uint)slot >= (uint)targets.Count || !GainControlRow.GroupTarget(targets[slot])) return false;
                slots++;
            }
            else if (group is Affected.ControlledByTarget { AlsoYou: true, Slot: var opponent })
            {
                if (opponent != slots || (uint)opponent >= (uint)targets.Count || targets[opponent] != TargetSpec.Opponent()) return false;
                slots++;
            }
            last = group;
        }
        return slots == targets.Count;
    }
}
