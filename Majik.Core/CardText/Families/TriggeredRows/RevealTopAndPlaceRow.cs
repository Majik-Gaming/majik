using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>Reveal the top card and put it where its kind says, after a trigger (CR 701.20a, 608.2c): "If it's a land
/// card, put it onto the battlefield. Otherwise, put that card into your hand", with the choice of "you may put that
/// card onto the battlefield if it's ...", or the defending player's own card.</summary>
internal sealed class RevealTopAndPlaceRow : TriggerInstructionRow
{
    private const string PutInHand = "reveal the top card of your library and put that card into your hand. ";
    private const string EqualTo = " equal to ";
    private const string Yours = "reveal the top card of your library. ";
    private const string Defenders = "defending player reveals the top card of their library. ";
    private const string May = "You may put that card onto the battlefield if it's ";
    private const string ManaValue = " card with mana value ";
    private const string OrLess = " or less. Otherwise, put that card into your hand";
    private const string IfKind = "f it's ";

    internal override string Id => "reveal-top-and-place";

    internal override bool UsesControllerAlone(EffectDef effect) =>
        effect is EffectDef.RevealTopAndPlace { Who: Drawers.You, Matched: ZoneType.Hand, Then: not null };

    internal override bool Records(EffectDef effect) => effect is EffectDef.RevealTopAndPlace;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.RevealTopAndPlace reveal && Print(reveal) is not null;
    internal override bool Joins(EffectDef effect) => false;

    // A card put onto the battlefield can be one that would cause another player's or permanent's event again, so that
    // is played after the source's own events only.
    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        effect is not EffectDef.RevealTopAndPlace { Matched: ZoneType.Battlefield }
        || trigger is TriggerDef.EntersSelf or TriggerDef.DiesSelf or TriggerDef.AttacksSelf { While: null };

    internal override TriggerOffer Needs(EffectDef effect) =>
        effect is EffectDef.RevealTopAndPlace { Who: Drawers.DefendingPlayer } ? TriggerOffer.DefendingPlayer : TriggerOffer.None;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => Parse(phrase.Text);

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.RevealTopAndPlace reveal ? Print(reveal) : null;

    private static string? Print(EffectDef.RevealTopAndPlace reveal)
    {
        if (reveal.Then is not null)
            return reveal is { Who: Drawers.You, What: CostSpellFilter.Any, Matched: ZoneType.Hand,
                Otherwise: null, MayPut: false, MaximumManaValue: null } && LifeWords(reveal.Then) is { } life
                ? PutInHand + life + EqualTo + AmountWords(reveal.ManaValueWording) : null;
        if (reveal.What is CostSpellFilter.Any || reveal.ManaValueWording != EffectDef.TopManaValueWording.Its) return null;
        var kind = CardKindPhrase.Print(reveal.What);
        if (reveal.Who is Drawers.DefendingPlayer)
            return reveal is { MayPut: false, MaximumManaValue: null, Matched: ZoneType.Hand, Otherwise: null }
                ? $"{Defenders}If it's {kind} card, that player puts it into their hand"
                : null;
        if (reveal.Who is not Drawers.You) return null;
        if (reveal.MayPut)
            return reveal is { MaximumManaValue: >= 0 and var most, Matched: ZoneType.Battlefield, Otherwise: ZoneType.Hand }
                ? $"{Yours}{May}{kind}{ManaValue}{DefinitionLiterals.Number(most)}{OrLess}"
                : null;
        return reveal is { MaximumManaValue: null, Matched: ZoneType.Battlefield or ZoneType.Hand }
            && reveal.Otherwise != reveal.Matched && Otherwise(reveal) is { } rest
                ? $"{Yours}If it's {kind} card, put it {Place(reveal.Matched)}{rest}"
                : null;
    }

    private static string Place(ZoneType zone) => zone == ZoneType.Battlefield ? "onto the battlefield" : $"into your {Name(zone)}";

    private static string Name(ZoneType zone) => zone == ZoneType.Hand ? "hand" : "graveyard";

    // "That card" after a card that was put onto the battlefield in the sentence before, "it" otherwise.
    private static string? Otherwise(EffectDef.RevealTopAndPlace reveal) => reveal.Otherwise switch
    {
        null => "",
        ZoneType.Hand or ZoneType.Graveyard =>
            $". Otherwise, put {(reveal.Matched == ZoneType.Battlefield ? "that card" : "it")} {Place(reveal.Otherwise.Value)}",
        _ => null,
    };

    private static string? LifeWords(EffectDef life) => life switch
    {
        EffectDef.LoseLife { Amount: QuantityDef.RevealedTopMaxManaValue, Who: LifeLosers.You } => "You lose life",
        EffectDef.LoseLife { Amount: QuantityDef.RevealedTopMaxManaValue, Who: LifeLosers.EachOpponent } =>
            "Each opponent loses life",
        EffectDef.GainLife { Amount: QuantityDef.RevealedTopMaxManaValue, Who: null } => "You gain life",
        _ => null,
    };

    private static string AmountWords(EffectDef.TopManaValueWording wording) => wording switch
    {
        EffectDef.TopManaValueWording.TheCards => "the card's mana value",
        EffectDef.TopManaValueWording.ThatCards => "that card's mana value",
        _ => "its mana value",
    };

    private static EffectDef.RevealTopAndPlace? Parse(string text)
    {
        if (text.StartsWith(PutInHand, StringComparison.Ordinal)) return ReadLife(text[PutInHand.Length..]);

        var defenders = text.StartsWith(Defenders, StringComparison.Ordinal);
        if (!defenders && !text.StartsWith(Yours, StringComparison.Ordinal)) return null;
        var from = text.IndexOf(IfKind, StringComparison.Ordinal) + IfKind.Length;
        if (from < IfKind.Length) return null;
        var end = text.IndexOf(" card", from, StringComparison.Ordinal);
        if (end < 0 || CardKindPhrase.Read(text[from..end]) is not { } what) return null;
        foreach (var candidate in Candidates(text, what, defenders))
            if (Print(candidate) == text) return candidate;
        return null;
    }

    private static EffectDef.RevealTopAndPlace? ReadLife(string words)
    {
        var end = words.IndexOf(EqualTo, StringComparison.Ordinal);
        if (end < 0) return null;
        var amount = new QuantityDef.RevealedTopMaxManaValue();
        EffectDef? life = words[..end] switch
        {
            "You lose life" => new EffectDef.LoseLife(LifeLosers.You, amount),
            "Each opponent loses life" => new EffectDef.LoseLife(LifeLosers.EachOpponent, amount),
            "You gain life" => new EffectDef.GainLife(amount),
            _ => null,
        };
        if (life is null) return null;
        foreach (var wording in Enum.GetValues<EffectDef.TopManaValueWording>())
            if (words.AsSpan(end + EqualTo.Length).SequenceEqual(AmountWords(wording)))
                return new(new Drawers.You(), new CostSpellFilter.Any(), ZoneType.Hand)
                    { Then = life, ManaValueWording = wording };
        return null;
    }

    private static IEnumerable<EffectDef.RevealTopAndPlace> Candidates(string text, CostSpellFilter what, bool defenders)
    {
        if (defenders)
        {
            yield return new(new Drawers.DefendingPlayer(), what, ZoneType.Hand);
            yield break;
        }

        var at = text.IndexOf(ManaValue, StringComparison.Ordinal);
        var least = at < 0 ? -1 : text.IndexOf(OrLess, at, StringComparison.Ordinal);
        if (least > at && int.TryParse(text.AsSpan(at + ManaValue.Length, least - at - ManaValue.Length), out var most))
            yield return new(new Drawers.You(), what, ZoneType.Battlefield, ZoneType.Hand)
            {
                MayPut = true,
                MaximumManaValue = most,
            };
        foreach (var matched in (ZoneType[])[ZoneType.Battlefield, ZoneType.Hand])
        {
            yield return new(new Drawers.You(), what, matched);
            yield return new(new Drawers.You(), what, matched, ZoneType.Hand);
            yield return new(new Drawers.You(), what, matched, ZoneType.Graveyard);
        }
    }
}
