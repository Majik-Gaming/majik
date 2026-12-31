using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "~ deals N damage to each [group] (and each player / opponent)" as an ability's effect (CR 120.1, 120.4, 608.2c): the
/// source of the ability deals N to every permanent of the group and every player named, as one damage event. The source
/// words are the self-reference mark, so the frame that reads the line normalises its own names first. Only
/// <see cref="TriggeredDamageEffectFamily"/> reads and writes <see cref="EffectDef.DealDamage"/> as an effect, so that
/// family calls this.
/// </summary>
internal static class GroupDamageEffect
{
    internal static EffectDef.DealDamage? Read(string text) =>
        SourceDamagePhrase.Read(text) is (SelfReference.Mark, QuantityDef.Fixed { Value: > 0 } amount, var words)
        && GroupDamagePhrase.Read(words) is var (recipients, players)
            ? new(recipients, amount) { Players = players, PrintedSource = SelfReference.Mark }
            : null;

    /// <summary>The words of an effect this reads, or null.</summary>
    internal static string? Print(EffectDef.DealDamage node)
    {
        return node is { Recipient: Affected.Each group, Dealer: null, Amount: QuantityDef.Fixed { Value: > 0 } amount,
            PrintedSource: SelfReference.Mark, TrampleExcessToController: false }
            && GroupDamagePhrase.Print(group, node.Players) is { } words
                ? SourceDamagePhrase.Print(SelfReference.Mark, amount, words)
                : null;
    }
}
