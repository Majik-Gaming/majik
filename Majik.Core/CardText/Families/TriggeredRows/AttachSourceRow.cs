using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 115.1, 603.5, 603.6a, 701.3. The source goes to one announced target or to the permanent named by the entry.</summary>
internal sealed class AttachSourceRow : TriggerInstructionRow
{
    private const string Attach = "attach ";
    private const string To = " to ";
    private const string ToToken = " to it";

    private static readonly (string Before, Affected.TokenAttachWording Wording)[] TokenJoins =
    [
        (" and ", Affected.TokenAttachWording.And),
        (", then ", Affected.TokenAttachWording.Then),
        (". You may ", Affected.TokenAttachWording.Optional),
    ];

    internal const string Partition = "attach-source";

    internal override string Id => Partition;

    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.AttachSource),
        InstructionHost.Trigger | InstructionHost.Activation, [Attach], RequiredText: To);

    internal override bool Records(EffectDef effect) => effect is EffectDef.AttachSource;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.AttachSource
    {
        Bearer: Affected.Target { Distributive: false, JoinedSource: null }
            or Affected.TriggeringPermanent { PrintedReference: "it" or "that creature" },
    };

    internal override int? TargetSlot(EffectDef effect) => (((EffectDef.AttachSource)effect).Bearer as Affected.Target)?.Slot;

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) => TargetSlot(effect) is null
        ? targets.Count == 0
        : One(targets, ZoneType.Battlefield) && targets[0] is { CountIsX: false, MaximumQuantity: null, EachOpponent: false };

    internal override TriggerOffer Needs(EffectDef effect)
    {
        var attach = (EffectDef.AttachSource)effect;
        return Named(attach.PrintedSource, TriggerOffer.SourcePermanent)
            | (attach.Bearer is Affected.TriggeringPermanent ? TriggerOffer.Object : TriggerOffer.None);
    }

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        OffersBearer(trigger, (EffectDef.AttachSource)effect);

    internal static bool OffersBearer(TriggerDef trigger, EffectDef.AttachSource attach) =>
        attach.Bearer is not Affected.TriggeringPermanent
        || trigger is TriggerDef.ObjectEnters { OneOrMore: false, OrSelf: false, What: var filter }
            && NamesCreatures(filter);

    // A subtype without "creature" can also name a kindred permanent. It still supplies one entrant;
    // the attach rule checks whether that object can bear the attachment at resolution (CR 301.5c).
    private static bool NamesCreatures(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasCardType { Type: CardType.Creature } => true,
        ObjectFilter.HasCardSubtype { Subtype: var subtype } => CreatureTypes.IsCreatureType(subtype),
        ObjectFilter.And(var left, var right) => NamesCreatures(left) || NamesCreatures(right),
        _ => false,
    };

    internal override bool MayBeOptional(EffectDef effect) => ((EffectDef.AttachSource)effect).Bearer is Affected.TriggeringPermanent;
    internal override bool Joins(EffectDef effect) => false;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => ReadMove(phrase, session);

    internal static EffectDef.AttachSource? ReadMove(Phrase phrase, IGrammar session, Affected.TokenAttachWording? created = null)
    {
        var text = phrase.Text;
        if (!text.StartsWith(Attach, StringComparison.OrdinalIgnoreCase)) return null;
        var split = text.IndexOf(To, Attach.Length, StringComparison.Ordinal);
        if (split < 0) return null;

        var source = text[Attach.Length..split];
        var namesSource = source == "it" ? phrase.Referent == Referent.Source
            : (!source.StartsWith("this ", StringComparison.Ordinal) || source is "this Equipment" or "this Aura")
                && session.Read<Affected.ThisObject>(NodeKind.Filter, phrase with { Text = source }) is not null;
        if (!namesSource) return null;
        var destination = text[(split + To.Length)..].TrimEnd('.');
        Affected? bearer = destination switch
        {
            "it" when created is { } wording => new Affected.CreatedToken(wording),
            "it" or "that creature" when phrase.Referent == Referent.TriggeringPermanent => new Affected.TriggeringPermanent(destination),
            _ => created is null ? session.Read<Affected.Target>(NodeKind.Filter, phrase with { Text = destination }) : null,
        };
        return bearer is null ? null : new EffectDef.AttachSource(source, bearer);
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.AttachSource { Bearer: not Affected.CreatedToken } attach ? RenderMove(attach, renderer) : null;

    internal static string RenderMove(EffectDef.AttachSource attach, IRenderer renderer) =>
        Attach + attach.PrintedSource + To + (attach.Bearer is Affected.TriggeringPermanent entrant
            ? entrant.PrintedReference : attach.Bearer is Affected.CreatedToken ? "it" : renderer.Render(NodeKind.Filter, attach.Bearer));

    internal static EffectDef.AttachSource? ReadTokenMove(ref string text, Phrase phrase, IGrammar grammar)
    {
        if (!text.EndsWith(ToToken, StringComparison.Ordinal)) return null;
        var attachAt = text.LastIndexOf(Attach, StringComparison.Ordinal);
        if (attachAt < 0) return null;
        foreach (var (before, wording) in TokenJoins)
        {
            if (!text.AsSpan(0, attachAt).EndsWith(before, StringComparison.Ordinal)) continue;
            var attach = ReadMove(phrase with { Text = text[attachAt..] }, grammar, wording);
            if (attach is not { PrintedSource: "this Equipment", Bearer: Affected.CreatedToken }) return null;
            text = text[..(attachAt - before.Length)];
            return attach;
        }
        return null;
    }

    internal static string RenderTokenMove(EffectDef.AttachSource attach, IRenderer renderer) =>
        attach.Bearer is Affected.CreatedToken token
            ? TokenJoins.Single(join => join.Wording == token.Wording).Before + RenderMove(attach, renderer)
            : throw new InvalidOperationException("A creation can attach only to one of its own entrants.");
}
