using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"create a [name] Role token attached to [a creature]" (CR 111.10j to 111.10r, 303.7): attached to the source
/// ("it"), to the creature the event named, or to a target creature, "another" or "up to one" as printed.</summary>
internal sealed class CreateRoleRow : TriggerInstructionRow
{
    private const string Lead = "create a ";
    private const string Joint = " Role token attached to ";
    private const string Each = "for each of those creatures, ";

    internal override string Id => "create-role";
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.CreateRole),
        InstructionHost.Spell | InstructionHost.Activation, [Lead], RequiredText: Joint);
    internal override InstructionHost JoinedHosts => InstructionHost.Spell | InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } = [Lead];

    internal override bool AcceptsHost(EffectDef effect, InstructionHost host, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.CreateRole { Host: Affected.Target };

    internal override bool MatchesJoined(EffectDef effect) => Matches(effect);
    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        InstructionRows.Starts(phrase.Text, Lead) && phrase.Text.Contains(Joint, StringComparison.Ordinal)
            ? InstructionRows.Read(phrase, grammar, host, TriggerOffer.Source) : null;

    internal override bool Records(EffectDef effect) => effect is EffectDef.CreateRole;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.CreateRole
    {
        Host: Affected.ThisObject { PrintedReference: not null } or Affected.TriggeringPermanent { PrintedReference: not null }
            or Affected.Target { Distributive: false, JoinedSource: null },
    };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.CreateRole { Host: Affected.Target }
            ? One(targets, ZoneType.Battlefield) && targets[0].Description.Contains("creature", StringComparison.Ordinal)
            : targets.Count == 0;

    internal override int? TargetSlot(EffectDef effect) =>
        effect is EffectDef.CreateRole { Host: Affected.Target target } ? target.Slot : null;

    internal override TriggerOffer Needs(EffectDef effect) =>
        effect is not EffectDef.CreateRole create ? TriggerOffer.None
        : create.Host is Affected.ThisObject who ? Changes(who)
        : create.Host is Affected.TriggeringPermanent ? TriggerOffer.Object : TriggerOffer.None;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (!Split(phrase.Text, out var role, out var host)) return null;
        Affected? who = host switch
        {
            "it" when phrase.Referent is Referent.Source or Referent.DepartedSource => new Affected.ThisObject(host),
            "it" when phrase.Referent == Referent.TriggeringPermanent => new Affected.TriggeringPermanent(host),
            _ when host.Contains("target ", StringComparison.Ordinal) =>
                session.Read<Affected.Target>(NodeKind.Filter, phrase with { Text = host }),
            _ => null,
        };
        return who is null ? null : new EffectDef.CreateRole(role, who);
    }

    private static bool Split(string words, out PredefinedToken role, out string host)
    {
        role = null!;
        host = "";
        if (!InstructionRows.Starts(words, Lead)) return false;
        var joint = words.IndexOf(Joint, StringComparison.Ordinal);
        if (joint < Lead.Length || PredefinedToken.Find(words[Lead.Length..joint] + " Role") is not { IsAura: true } found)
            return false;
        role = found;
        host = words[(joint + Joint.Length)..];
        return true;
    }

    internal static EffectDef.StepSubject? EarlierHost(string words)
    {
        if (words.StartsWith(Each + Lead, StringComparison.Ordinal) && words.EndsWith(Joint + "it", StringComparison.Ordinal))
            return EffectDef.StepSubject.EachOfThoseCreatures;
        if (!InstructionRows.Starts(words, Lead) || !words.Contains(Joint, StringComparison.Ordinal)) return null;
        return words.EndsWith(" to it", StringComparison.Ordinal) ? EffectDef.StepSubject.It
            : words.EndsWith(" to that creature", StringComparison.Ordinal) ? EffectDef.StepSubject.ThatCreature : null;
    }

    internal static EffectDef.CreateRole? OnEarlierHost(string words, string pronoun, Affected who)
    {
        if (pronoun == "each of those creatures")
        {
            if (!words.StartsWith(Each, StringComparison.Ordinal) || who is not Affected.Target target) return null;
            return OnEarlierHost(words[Each.Length..], "it", target with { Distributive = true });
        }
        return Split(words, out var role, out var host) && host == pronoun ? new(role, who) : null;
    }

    internal static string Print(PredefinedToken role, string host) =>
        host == "each of those creatures" ? Each + Print(role, "it")
            : Lead + role.Name[..^" Role".Length] + Joint + host;

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.CreateRole create && Matches(create)
            ? Print(create.Role, create.Host.InstructionWords(renderer))
            : null;
}
