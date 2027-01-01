using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

// Fixed damage to a group, in the same words as a whole spell. The resolving instruction selects the current
// members and deals one batch with the players it names. "Other" leaves out only the source object. If someone
// concedes while replacements are ordered, their hits are dropped, or all of them when the resolving spell or
// ability leaves with its controller (CR 120.4, 400.7, 608.2h, 616.1, 800.4a).
internal sealed partial class DamageRow
{
    private static bool IsExposedDamageText(ReadOnlySpan<char> text) =>
        IsCountedDamageText(text) || IsGroupDamageText(text);

    private const string ThatPlayersCreatures = "each creature that player controls";
    private const string DefendersGroup = " defending player controls";

    private static Affected.Each ThatPlayers() =>
        new(new Targeting.TriggeringPlayerPermanentSelector(Cards.Types.CardType.Creature));

    private static bool IsGroupDamageText(ReadOnlySpan<char> text) =>
        text.Contains(" damage to each ", StringComparison.Ordinal)
        && text.Contains(Deals, StringComparison.Ordinal);

    // CR 113.7a, 120.4, 608.2h: the source can be gone. Pick the whole group when damage is dealt.
    private static bool IsFixedGroup(EffectDef effect) => effect is EffectDef.DealDamage
    {
        Amount: QuantityDef.Fixed { Value: > 0 }, PrintedSource.Length: > 0, Dealer: null,
        TrampleExcessToController: false, Recipient: Affected.Each group, PerAttached: null,
        Players: DamagedPlayers.None or DamagedPlayers.Each or DamagedPlayers.Opponents,
    } damage && damage.PrintedSource != SelfReference.Mark
        && GroupWords(group, damage) is not null;

    // An activation that pays {X}: the X announced for it is dealt to the whole group (CR 107.3a, 602.2b).
    private static bool IsAnnouncedGroup(EffectDef effect) => effect is EffectDef.DealDamage
    {
        PrintedSource.Length: > 0, Dealer: null, TrampleExcessToController: false,
        Recipient: Affected.Each { OfDefendingPlayer: false } group,
    } damage && damage.Amount == QuantityDef.AnnouncedX && damage.PrintedSource != SelfReference.Mark
        && GroupWords(group, damage) is not null;

    private const string ForEachAura = " for each Aura attached to that creature";

    // "... to each creature for each Aura attached to that creature": the number is dealt once per Aura.
    private static bool IsPerAttached(EffectDef effect) => effect is EffectDef.DealDamage
    {
        Amount: QuantityDef.Fixed { Value: > 0 }, PrintedSource.Length: > 0, Dealer: null,
        TrampleExcessToController: false, Players: DamagedPlayers.None,
        PerAttached: Cards.Types.CardSubtype.Aura,
        Recipient: Affected.Each { OfDefendingPlayer: false, Filter: Targeting.ZoneSelector { Filter: var filter } },
    } && filter == Targeting.ObjectFilter.Is(Cards.Types.CardType.Creature);

    private static EffectDef.DealDamage? ReadPerAttached(Phrase phrase, Grammar.Session session)
    {
        if (!phrase.Text.EndsWith(ForEachAura, StringComparison.Ordinal)
            || ReadDamage(phrase with { Text = phrase.Text[..^ForEachAura.Length] }, session) is not { } damage) return null;
        var read = damage with { PerAttached = Cards.Types.CardSubtype.Aura };
        return IsPerAttached(read) ? read : null;
    }

    // The printed words of the group and its players, in the order the line says them.
    internal static string? GroupWords(Affected.Each group, EffectDef.DealDamage damage, bool splitTypes = true)
    {
        if (group.OfDefendingPlayer)
            return damage is { Players: DamagedPlayers.None, Wording: GroupWording.Usual }
                && GroupDamagePhrase.Print(new(group.Filter, group.Distributive), DamagedPlayers.None, splitTypes) is { } theirs
                    ? theirs + DefendersGroup : null;
        return GroupDamagePhrase.Print(group, damage.Players, splitTypes, damage.Wording,
            (damage.Amount as QuantityDef.Fixed)?.Value);
    }

    private static EffectDef.DealDamage? ReadGroup(string source, QuantityDef amount, string recipient)
    {
        if (!recipient.StartsWith("each ", StringComparison.Ordinal)) return null;
        // CR 508.5: the group of the player the creature attacks.
        if (recipient.EndsWith(DefendersGroup, StringComparison.Ordinal))
            return GroupDamagePhrase.Read(recipient[..^DefendersGroup.Length]) is var (theirs, others)
                && others == DamagedPlayers.None
                    ? new(new Affected.Each(theirs.Filter, theirs.Distributive) { OfDefendingPlayer = true }, amount)
                        { PrintedSource = source }
                    : null;
        return GroupDamagePhrase.ReadWorded(recipient, (amount as QuantityDef.Fixed)?.Value) is var (group, players, wording)
            ? new(group, amount) { Players = players, PrintedSource = source, Wording = wording }
            : null;
    }

    // A step after another sentence (CR 608.2c). The split lowered the card's own name; "this Spacecraft" and "it"
    // keep their spelling.
    private EffectDef? ReadJoinedGroup(Phrase phrase, Grammar.Session session, InstructionHost host)
    {
        var text = phrase.Text;
        if (!IsGroupDamageText(text)) return null;
        if (!text.StartsWith("this ", StringComparison.Ordinal) && !text.StartsWith("it ", StringComparison.Ordinal))
            text = SliceInfo.Sentence(text);
        var step = phrase with { Text = text };
        var read = IsCountedDamageText(text) ? ReadCounted(step, session) : ReadDamage(step, session);
        return read is not null && MatchesJoined(read, host) ? read : null;
    }
}
