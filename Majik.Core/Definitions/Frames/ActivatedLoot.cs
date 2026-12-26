using Majik.Core.CardText.Families;

namespace Majik.Core.Definitions;

/// <summary>Fixed mana and/or tap costs (CR 602.2), followed by one draw instruction and a mandatory
/// discard by the resolving controller, even if no card was drawn (CR 109.5, 121.2, 121.6, 608.2c–d, 609.3, 701.9).</summary>
internal sealed record ActivatedLoot
{
    private const string TapSymbol = "{T}";
    private const string TapSuffix = ", " + TapSymbol;
    private const string DrawOne = ": Draw a card, then discard a card.";
    private const string DrawTwo = ": Draw two cards, then discard a card.";

    private ActivatedLoot(string? mana, bool tap, int draws)
    {
        Mana = mana;
        Tap = tap;
        Draws = draws;
    }

    internal string? Mana { get; }
    internal bool Tap { get; }
    internal int Draws { get; }

    internal static ActivatedLoot? Create(string? mana, bool tap, int draws) =>
        draws is 1 or 2 && (mana is null ? tap : IsFixedMana(mana)) ? new ActivatedLoot(mana, tap, draws) : null;

    internal ActivatedAbilityDef Definition()
    {
        CostDef[] costs = (Mana, Tap) switch
        {
            (null, _) => [new CostDef.TapSelf()],
            ({ } mana, true) => [new CostDef.Mana(mana), new CostDef.TapSelf()],
            ({ } mana, false) => [new CostDef.Mana(mana)],
        };
        var steps = Seq.Of<EffectDef>(new EffectDef.Draw(QuantityDef.Of(Draws)), new EffectDef.Discard(1));
        return new ActivatedAbilityDef(new Seq<CostDef>(costs), default, new EffectDef.Sequence(steps), TimingDef.AnyTime);
    }

    /// <summary>Read the whole, unprefixed line after removal of reminder text (CR 207.2a).</summary>
    internal static ActivatedLoot? Read(string text)
    {
        var draws = DrawCount(text);
        if (draws == 0 || !text.StartsWith('{')) return null;
        var cost = text.AsSpan(0, text.Length - (draws == 1 ? DrawOne.Length : DrawTwo.Length));
        if (cost.SequenceEqual(TapSymbol)) return new ActivatedLoot(null, true, draws);
        var tap = cost.EndsWith(TapSuffix, StringComparison.Ordinal);
        var mana = (tap ? cost[..^TapSuffix.Length] : cost).ToString();
        return Create(mana, tap, draws);
    }

    internal static int DrawCount(string text) => text.EndsWith(DrawOne, StringComparison.Ordinal) ? 1
        : text.EndsWith(DrawTwo, StringComparison.Ordinal) ? 2 : 0;

    internal static ActivatedLoot? Of(ActivatedAbilityDef frame)
    {
        if (frame is not
            {
                Effect: EffectDef.Sequence { Steps: [EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 or 2 } count },
                    EffectDef.Discard { Count: 1 }] },
                Targets: [], FlavorWord: null, ActivatedFrom: null, Boast: false, MaxSpeed: false, CostsLess: null,
            } || frame.Timing != TimingDef.AnyTime)
            return null;

        return frame.Costs switch
        {
            [CostDef.Mana mana, CostDef.TapSelf] => Create(mana.Cost, true, count.Value),
            [CostDef.Mana mana] => Create(mana.Cost, false, count.Value),
            [CostDef.TapSelf] => new ActivatedLoot(null, true, count.Value),
            _ => null,
        };
    }

    internal string Render() => (Mana is null ? TapSymbol : Tap ? Mana + TapSuffix : Mana) + (Draws == 1 ? DrawOne : DrawTwo);

    private static bool IsFixedMana(string mana)
    {
        try
        {
            return PayAndTapTargetFamily.IsManaCost(mana);
        }
        catch (Exception ex) when (ex is OverflowException or FormatException)
        {
            return false;
        }
    }
}
