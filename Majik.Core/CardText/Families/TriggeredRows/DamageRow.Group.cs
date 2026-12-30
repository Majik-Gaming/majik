using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal sealed partial class DamageRow
{
    private static bool IsExposedDamageText(ReadOnlySpan<char> text) =>
        IsCountedDamageText(text) || IsGroupDamageText(text);

    private static bool IsGroupDamageText(ReadOnlySpan<char> text) =>
        text.Contains(" damage to each ", StringComparison.Ordinal)
        && text.Contains(Deals, StringComparison.Ordinal);

    // CR 113.7a, 120.4, 608.2h: the source can be gone. Pick the whole group when damage is dealt.
    private static bool IsFixedGroup(EffectDef effect) => effect is EffectDef.DealDamage
    {
        Amount: QuantityDef.Fixed { Value: > 0 }, PrintedSource.Length: > 0, Dealer: null,
        TrampleExcessToController: false, Recipient: Affected.Each group,
        Players: DamagedPlayers.None or DamagedPlayers.Each or DamagedPlayers.Opponents,
    } damage && damage.PrintedSource != SelfReference.Mark
        && GroupDamagePhrase.Print(group, damage.Players, splitTypes: true) is not null;

    private static EffectDef.DealDamage? ReadGroup(string source, QuantityDef amount, string recipient) =>
        recipient.StartsWith("each ", StringComparison.Ordinal)
        && GroupDamagePhrase.Read(recipient) is var (group, players)
            ? new(group, amount) { Players = players, PrintedSource = source }
            : null;
}
