using System.Globalization;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Whenever [source] enters or attacks, exile the top X cards of your library, where X is the number of [group]. You may
/// play those cards until your next end step. At the beginning of your next end step, [source] deals N damage to each
/// opponent for each of those cards that are still exiled." (CR 107.3c, 603.7, 603.7c, 608.2h, 611.2a). It owns any frame
/// with a follow-up about the cards still exiled, so that none of them falls through to a broader proof.
/// </summary>
internal sealed class SelfEntryOrAttackExileCountPartition : TriggeredLinePartition
{
    internal const string Name = "self-entry-or-attack-exile-count-still-exiled";

    private const string ExileHead = "exile the top X cards of your library";
    private const string WhereX = ", where X is the number of ";
    private const string Marker = ", " + ExileHead + WhereX;
    private const string Later = ". At the beginning of your next end step, ";
    private const string Deals = " deals ";
    private const string Tail = " damage to each opponent for each of those cards that are still exiled";

    internal override string Id => Name;

    internal override bool RequiresCreature => true;

    internal override bool Owns(TriggeredAbilityDef frame) => frame.Effect is
        EffectDef.ExileTopForPlay { StillExiled: not null }
        or EffectDef.WhereX { Then: EffectDef.ExileTopForPlay { StillExiled: not null } };

    internal override bool Accepts(TriggeredAbilityDef frame) => Shape(frame) is not null;

    internal static TriggeredAbilityDef? Read(Phrase phrase, string body, IGrammar grammar)
    {
        var split = body.IndexOf(Marker, StringComparison.Ordinal);
        if (split < 0) return null;
        var rest = body[(split + Marker.Length)..];
        var later = rest.IndexOf(Later, StringComparison.Ordinal);
        var permission = rest.IndexOf(". ", StringComparison.Ordinal);
        if (later < 0 || permission >= later) return null;

        var session = Grammar.Engine.Start(phrase.Card);
        if (session.Read<TriggerDef>(NodeKind.Trigger, phrase with { Text = body[..split] })
                is not TriggerDef.EntersOrAttacksSelf { PrintedReference: { Length: > 0 } self } trigger
            || AffectedGroupFamily.ReadSweepGroup("all " + rest[..permission]) is not { ManaValue: null } group
            || ExileTopForPlayPhrase.Read(ExileHead + ". " + rest[(permission + 2)..later]) is not { } exile
            || DamagePerCard(rest[(later + Later.Length)..], self) is not { } perCard)
            return null;

        var frame = new TriggeredAbilityDef(trigger, new EffectDef.WhereX(new QuantityDef.CountOf(group),
            exile with { StillExiled = new StillExiledDef.DamageEachOpponent(perCard) }));
        return RenderBody(frame) is { } rendered && body == body[..split] + ", " + rendered ? frame : null;
    }

    private static int? DamagePerCard(string sentence, string self) =>
        sentence.StartsWith(self + Deals, StringComparison.Ordinal) && sentence.EndsWith(Tail, StringComparison.Ordinal)
        && sentence.Length > self.Length + Deals.Length + Tail.Length
        && int.TryParse(sentence.AsSpan(self.Length + Deals.Length, sentence.Length - self.Length - Deals.Length - Tail.Length),
            NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0
            ? number : null;

    internal static string? RenderBody(TriggeredAbilityDef frame)
    {
        if (Shape(frame) is not { } shape
            || AffectedGroupFamily.PrintSweepGroup(shape.Group) is not { } group
            || !group.StartsWith("all ", StringComparison.Ordinal)
            || ExileTopForPlayPhrase.Print(shape.Exile with { StillExiled = null }) is not { } phrase
            || !phrase.StartsWith(ExileHead + ". ", StringComparison.Ordinal))
            return null;
        return ExileHead + WhereX + group["all ".Length..] + ". " + phrase[(ExileHead.Length + 2)..]
            + Later + shape.Self + Deals + shape.PerCard.ToString(CultureInfo.InvariantCulture) + Tail;
    }

    private static (Affected.Each Group, EffectDef.ExileTopForPlay Exile, string Self, int PerCard)? Shape(
        TriggeredAbilityDef frame)
    {
        if (frame is not
            {
                When: TriggerDef.EntersOrAttacksSelf { PrintedReference: { Length: > 0 } self },
                Effect: EffectDef.WhereX
                {
                    Amount: QuantityDef.CountOf { Group: { ManaValue: null, SourceReference: null } group },
                    Then: EffectDef.ExileTopForPlay
                    {
                        Expiry: ExilePlayExpiry.UntilYourNextEndStep,
                        StillExiled: StillExiledDef.DamageEachOpponent { PerCard: > 0 and var perCard },
                    } exile,
                },
                Targets.Count: 0, Optional: false, If: null, Word: null, RequiredAnchor: null,
                FunctionsIn: ZoneType.Battlefield, EachModeOncePerTurn: false,
            } || exile.Count != QuantityDef.AnnouncedX) return null;
        return (group, exile, self, perCard);
    }
}
