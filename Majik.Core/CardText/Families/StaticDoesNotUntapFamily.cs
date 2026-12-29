using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 502.3, 604.1, 611.3a. A source, its current host or a live group skips its
/// normal untap, optionally unless the host's controller is monarch. Requires a whole static
/// paragraph with the matching player's step. No durations, next-step effects or joined actions.</summary>
public sealed class StaticDoesNotUntapFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "static-does-not-untap";
    private const string SelfStep = " doesn't untap during your untap step.";
    private const string HostStep = " doesn't untap during its controller's untap step";
    private const string GroupStep = " don't untap during their controllers' untap steps.";
    private const string Monarch = " unless that player is the monarch";

    public StaticDoesNotUntapFamily() : base(FamilyName, "CR 502.3", "CR 604.1", "CR 611.3a", "CR 613.11", "CR 726")
    {
        Info = Info with
        {
            Form = ProofForm.Scenarios,
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352985884",
            Exclusions = [new(Scenario.Replacement, "CR 502.3, 614.1: this determines the untap set before the event")],
        };
    }

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !text.Contains("n't untap during ", StringComparison.Ordinal)
            || card.Faces.Count != 0 || !LineText.HasOneFace(card)
            || !TypeLineParser.Parse(card.TypeLine).Types.Any(type => type is CardType.Artifact or CardType.Creature
                or CardType.Enchantment or CardType.Land or CardType.Battle or CardType.Planeswalker)) return null;
        var line = LineText.Bare(text);
        if (line.EndsWith(SelfStep, StringComparison.Ordinal))
            return SelfReference.IsWholeReference(line[..^SelfStep.Length], card) ? new(Name, OwnName) : null;
        if (line.EndsWith(GroupStep, StringComparison.Ordinal))
        {
            var group = line[..^GroupStep.Length];
            return group.Length > 0 && StaticRuleSubject.Group(group, modifiers: true) is not null ? new(Name, group) : null;
        }

        var split = line.IndexOf(HostStep, StringComparison.Ordinal);
        if (split <= 0) return null;
        var subject = line[..split];
        if (StaticRuleSubject.Host(subject) is null || !StaticRuleSubject.HasAttachmentType(card, subject)) return null;
        var reading = new LineReading(Name, subject + (line.EndsWith(Monarch + ".", StringComparison.Ordinal) ? Monarch : ""));
        return PrintLine(reading) == line ? reading : null;
    }

    private static (string Text, Selector Affects, ObjectFilter? Unless)? Parse(LineReading reading)
    {
        if (reading is not { Family: FamilyName, Self: null, Rest: null }) return null;
        var subject = reading.Parameters;
        if (subject == OwnName) return (OwnName + SelfStep, Selector.Source, null);
        if (subject == "Enchanted creature" + Monarch)
            return ("Enchanted creature" + HostStep + Monarch + ".", StaticRuleSubject.Host("Enchanted creature")!, ObjectFilter.YouAreTheMonarch);
        if (StaticRuleSubject.Host(subject) is { } host) return (subject + HostStep + ".", host, null);
        return subject.Length > 0 && StaticRuleSubject.Group(subject, modifiers: true) is { } group
            ? (subject + GroupStep, group, null) : null;
    }

    protected override string? PrintLine(LineReading reading) => Parse(reading)?.Text;

    public override Seq<AbilityDef>? Define(LineReading reading) => Parse(reading) is { } parsed
        ? Seq.Of<AbilityDef>(RuleEffects.StaticDoesNotUntap(parsed.Affects, parsed.Unless)) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not RuleEffects.StaticCombatRule { Changes.Count: 1, Characteristics.Count: 0 } frame
            || frame.Changes[0] is not RuleChange.CantUntapDuringStep rule) return null;
        var selector = frame.Affects == Selector.Source ? "Selector.Source" : StaticRuleSubject.Write(frame.Affects, modifiers: true);
        if (selector is null) return null;
        var exception = rule.When switch
        {
            null => "",
            ObjectFilter.Not { A: ObjectFilter.YouHoldTheCrown } when frame.Affects == StaticRuleSubject.Host("Enchanted creature")
                => ", ObjectFilter.YouAreTheMonarch",
            _ => null,
        };
        return exception is null ? null : AbilitySourceCall.Needing($"WithAbility(RuleEffects.StaticDoesNotUntap({selector}{exception}))",
            "Majik.Core.Cards.Types", "Majik.Core.Counters", "Majik.Core.Effects", "Majik.Core.Targeting", "Majik.Core.ValueObjects");
    }

    internal static void Bind(ICard card, CardEntity entity, ContinuousEffectsService? effects)
    {
        if (effects is null || card is not Permanent permanent || entity.OracleText is not { } text
            || !text.Contains("n't untap during ", StringComparison.Ordinal)) return;
        var family = new StaticDoesNotUntapFamily();
        foreach (var line in PrintedLines.Of(entity).Skip(1))
        {
            if (family.Read(entity, line) is not { } reading || Parse(reading) is not { } parsed) continue;
            RuleEffects.StaticDoesNotUntap(parsed.Affects, parsed.Unless).Materialize(new FrameBuildContext(permanent, 0, effects)
            {
                SourceParagraph = new FaceParagraph(line.Number, line.Text),
            });
        }
    }
}
