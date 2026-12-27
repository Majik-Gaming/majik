using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Reveal the top of each library, then each player draws. The source deals the greatest
/// revealed mana value to one random opponent (CR 101.4, 115.10a, 121.2c, 608.2h, 701.20).</summary>
internal static class RevealTopRandomDamageInstruction
{
    private const string Draw = ", then draws a card. ";
    internal const string Damage = " deals X damage to a random opponent, where X is the greatest mana value among cards revealed this way";

    internal static EffectDef? Read(Phrase phrase)
    {
        var text = phrase.Text.AsSpan();
        var revealLength = EffectDef.RevealTopBatch.Words.Length;
        if (text.Length <= revealLength + Draw.Length + Damage.Length
            || !text[revealLength..].StartsWith(Draw, StringComparison.Ordinal)
            || !text.EndsWith(Damage, StringComparison.Ordinal)) return null;

        var self = text[(revealLength + Draw.Length)..^Damage.Length].ToString();
        if (!SelfReference.IsWholeReference(self, phrase.Card)) return null;

        var draw = new EffectDef.PlayersDraw(new Drawers.Each(DamagedPlayers.Each), QuantityDef.Of(1));
        var damage = new EffectDef.DealDamage(new Affected.ChosenPlayer(), new QuantityDef.RevealedTopMaxManaValue())
        {
            PrintedSource = self,
        };
        return EffectDef.RevealTopBatch.Read(text[..revealLength],
            new EffectDef.Sequence(Seq.Of<EffectDef>(draw, new EffectDef.ChooseRandomOpponent(damage))));
    }

    internal static string? Print(EffectDef effect) => SourceWords(effect) is { } self
        ? EffectDef.RevealTopBatch.Words + Draw + self + Damage
        : null;

    internal static string? SourceWords(EffectDef effect) => effect is EffectDef.RevealTopBatch
    {
        Then: EffectDef.Sequence
        {
            Steps:
            [
                EffectDef.PlayersDraw { Who: Drawers.Each { Group: DamagedPlayers.Each }, Count: QuantityDef.Fixed { Value: 1 }, CountedByDrawer: false },
                EffectDef.ChooseRandomOpponent
                {
                    Among: null, Otherwise: null,
                    Then: EffectDef.DealDamage
                    {
                        Recipient: Affected.ChosenPlayer, Amount: QuantityDef.RevealedTopMaxManaValue,
                        Dealer: null, Players: DamagedPlayers.None, TrampleExcessToController: false, PrintedSource: { Length: > 0 } self,
                    },
                },
            ],
        } sequence,
    } && sequence.GetType() == typeof(EffectDef.Sequence)
        ? self
        : null;
}
