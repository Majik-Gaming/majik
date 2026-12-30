using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText;

public sealed partial class ZoneAbilityFamily
{
    private const string Channel = "Channel";

    internal static EffectDef.ThenForTargetController? ChannelSearchEffect(string text, IGrammar grammar) =>
        text.EndsWith('.') && TargetControllerSpellFamily.ReadJoined(new Phrase(SliceInfo.Lower(text[..^1])), grammar)
            is { Noun: TargetNoun.ThatPlayer, First: EffectDef.Destroy, Rider: EffectDef.SearchForLands { May: true } } effect
            ? effect : null;

    private static ActivatedAbilityDef? ChannelSearchFrame(string text)
    {
        if (ReadAbility(text) is not { Label: Channel, Zone: ZoneType.Hand, Riders.Count: 0 } line
            || line.Cost.Split(", ") is not [var mana, DiscardSource] || !IsMana(mana)) return null;
        var words = line.Effect;
        if (!ActivatedFrameFamily.ReadReduction(ref words, out var reduction)) return null;
        var grammar = Grammar.Engine.Start();
        return ChannelSearchEffect(words, grammar) is { } effect
            && grammar.Targets is [{ Min: 1, Max: 1 }] && ActivationCostRows.Accepts(new CostDef.Mana(mana))
            ? new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana(mana), new CostDef.DiscardSelf()),
                new Seq<TargetSpec>(grammar.Targets), effect, TimingDef.AnyTime, Channel)
                { ActivatedFrom = ZoneType.Hand, CostsLess = reduction }
            : null;
    }

    private static string? ChannelSearchText(ActivatedAbilityDef frame)
    {
        if (frame is not
            {
                ActivatedFrom: ZoneType.Hand, FlavorWord: Channel, Costs: [CostDef.Mana mana, CostDef.DiscardSelf],
                Timing: var timing, Targets: [{ Min: 1, Max: 1 }],
                Effect: EffectDef.ThenForTargetController { Noun: TargetNoun.ThatPlayer, First: EffectDef.Destroy } then,
            } || timing != TimingDef.AnyTime) return null;
        var grammar = Grammar.Engine.Start();
        grammar.UseTargets(frame.Targets);
        return TargetControllerSpellFamily.RenderJoined(then, "", grammar) is { } words
            ? $"{Channel} — {mana.Cost}, {DiscardSource}: {SliceInfo.Sentence(words)}."
                + (frame.CostsLess is { } reduction ? ActivatedFrameFamily.PrintReduction(reduction) : "")
            : null;
    }
}
