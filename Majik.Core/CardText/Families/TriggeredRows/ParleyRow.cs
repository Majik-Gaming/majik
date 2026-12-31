using Majik.Core.Definitions;
using Majik.Core.Tokens;

namespace Majik.Core.CardText.Families;

/// <summary>CR 101.4, 121.2c, 608.2h, 701.20. The payoff uses the simultaneous reveal before the draws.</summary>
internal sealed class ParleyRow : TriggerInstructionRow
{
    private const string Label = "parley — ";
    private const string Count = ". For each nonland card revealed this way, ";
    private const string Draw = ". Then each player draws a card";
    internal const string LifeAndHand = "each player reveals the top card of their library, loses life equal to that card's mana value, then puts it into their hand";

    private static readonly QuantityDef.RevealedTopCount Nonland = new(RevealedTopFilter.Nonland);
    private static readonly EffectDef.PlayersDraw DrawEach = new(new Drawers.Each(DamagedPlayers.Each), QuantityDef.Of(1));

    internal override string Id => "parley";
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.RevealTopBatch),
        InstructionHost.Spell, ["parley — each player reveals the top card of their library", "each player reveals the top card of their library"]);
    internal override bool Records(EffectDef effect) => effect is EffectDef.RevealTopBatch;
    internal override bool UsesOnlyController => true;
    internal override bool Joins(EffectDef effect) => false;

    // CR 104.4b, 603.6a: the same controller can reveal a nonland card and create another watched entrant.
    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        effect is not EffectDef.RevealTopBatch reveal || Reward(reveal) is not EffectDef.CreateCreatureTokens
        || trigger is not (TriggerDef.ObjectEnters or TriggerDef.WatchedEntersOrDies)
        || (TriggerProduct.OffersOf(trigger) & (TriggerOffer.NewToken | TriggerOffer.NoLandToken)) != 0;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.RevealTopBatch { ParleySpell: false } && Recognized(effect);
    internal override bool MatchesExposed(EffectDef effect) => effect is EffectDef.RevealTopBatch reveal && Reward(reveal) is not null;

    internal static bool IsSpell(string words) =>
        words.StartsWith(Label + EffectDef.RevealTopBatch.Words, StringComparison.OrdinalIgnoreCase)
        || words.StartsWith(EffectDef.RevealTopBatch.Words + Count, StringComparison.OrdinalIgnoreCase);

    private static bool Recognized(EffectDef effect) => effect is EffectDef.RevealTopBatch reveal
        && (LifeAndTake(reveal) || Reward(reveal) is not null);

    private static bool LifeAndTake(EffectDef.RevealTopBatch effect) => effect is
        { TakeAfter: true, ParleySpell: false, Then: EffectDef.LoseLife
            { Who: LifeLosers.EachPlayer, Amount: QuantityDef.RevealedTopMaxManaValue { ForController: true } } };

    internal static EffectDef? Reward(EffectDef.RevealTopBatch effect) =>
        effect is { TakeAfter: false, Then: EffectDef.Sequence { Steps: [var reward, EffectDef.PlayersDraw draw] } }
        && draw == DrawEach && reward is (EffectDef.CreatePredefinedTokens { Count: QuantityDef.RevealedTopCount { Filter: RevealedTopFilter.Nonland } }
            or EffectDef.CreateCreatureTokens { Count: QuantityDef.RevealedTopCount { Filter: RevealedTopFilter.Nonland } })
            ? reward : null;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text;
        if (text == LifeAndHand)
            return new EffectDef.RevealTopBatch(new EffectDef.LoseLife(LifeLosers.EachPlayer,
                new QuantityDef.RevealedTopMaxManaValue(ForController: true))) { TakeAfter = true };

        var spell = text.StartsWith(Label, StringComparison.OrdinalIgnoreCase);
        if (spell) text = text[Label.Length..];
        var head = EffectDef.RevealTopBatch.Words + Count;
        if (!text.StartsWith(head, StringComparison.OrdinalIgnoreCase) || !text.EndsWith(Draw, StringComparison.Ordinal)) return null;
        var payoff = phrase with { Text = text[head.Length..^Draw.Length], AsStep = true };
        EffectDef? reward = payoff.Text switch
        {
            "you investigate" => new EffectDef.CreatePredefinedTokens(Nonland, PredefinedToken.Clue, Investigate: true),
            _ when payoff.Text.StartsWith("you create ", StringComparison.Ordinal) => ReadToken(payoff with { Text = payoff.Text[4..] }, session),
            _ => null,
        };
        return reward is null ? null : new EffectDef.RevealTopBatch(new EffectDef.Sequence(Seq.Of(reward, DrawEach)))
            { ParleySpell = spell };
    }

    private static EffectDef? ReadToken(Phrase payoff, Grammar.Session session)
    {
        if (session.Read<EffectDef.CreatePredefinedTokens>(NodeKind.Effect, payoff) is
            { Count: QuantityDef.Fixed { Value: 1 }, Creator: null } predefined) return predefined with { Count = Nonland };
        return session.Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, payoff) is
            { Count: QuantityDef.Fixed { Value: 1 }, EachPlayer: false, Attachment: null } creature
            ? creature with { Count = Nonland } : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        if (effect is not EffectDef.RevealTopBatch reveal) return null;
        if (LifeAndTake(reveal)) return LifeAndHand;
        var payoff = Reward(reveal) switch
        {
            EffectDef.CreatePredefinedTokens { Investigate: true } => "you investigate",
            EffectDef.CreatePredefinedTokens token => TokenWords(token with { Count = QuantityDef.Of(1) }, renderer),
            EffectDef.CreateCreatureTokens token => TokenWords(token with { Count = QuantityDef.Of(1) }, renderer),
            _ => null,
        };
        var prefix = reveal.ParleySpell ? Label + EffectDef.RevealTopBatch.Words : SliceInfo.Lower(EffectDef.RevealTopBatch.Words);
        return payoff is null ? null : prefix + Count + payoff + Draw;
    }

    private static string? TokenWords(EffectDef one, IRenderer renderer) =>
        renderer.Render(NodeKind.Effect, one) is { } words ? "you " + SliceInfo.Lower(words) : null;
}
