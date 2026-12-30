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

    internal override string Id => "create-role";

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
        var words = SliceInfo.Lower(phrase.Text);
        if (!words.StartsWith(Lead, StringComparison.Ordinal)) return null;
        var joint = words.IndexOf(Joint, StringComparison.Ordinal);
        if (joint < 0 || PredefinedToken.Find(phrase.Text[Lead.Length..joint] + " Role") is not { IsAura: true } role)
            return null;
        var host = phrase.Text[(joint + Joint.Length)..];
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

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.CreateRole create && Matches(create)
            ? Lead + create.Role.Name[..^" Role".Length] + Joint + create.Host.InstructionWords(renderer)
            : null;
}
