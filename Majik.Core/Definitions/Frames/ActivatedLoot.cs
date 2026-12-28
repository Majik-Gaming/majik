using Majik.Core.CardText.Families;

namespace Majik.Core.Definitions;

/// <summary>Fixed mana and/or tap costs (CR 602.2), followed by one draw instruction and a mandatory
/// discard by the resolving controller, even if no card was drawn (CR 109.5, 121.2, 121.6, 608.2c–d, 609.3, 701.9).
/// The discard can create a separate reflexive ability with its own targets (CR 603.12).</summary>
internal sealed record ActivatedLoot
{
    private const string TapSymbol = "{T}";
    private const string TapSuffix = ", " + TapSymbol;
    private const string DrawOne = ": Draw a card, then discard a card.";
    private const string DrawTwo = ": Draw two cards, then discard a card.";
    private const string Dash = " — ";

    private ActivatedLoot(string? mana, bool tap, int draws)
    {
        Mana = mana;
        Tap = tap;
        Draws = draws;
    }

    internal string? Mana { get; }
    internal bool Tap { get; }
    internal int Draws { get; }
    internal string? Flavor { get; private init; }
    internal EffectDef.WhenYouDo? Reflexive { get; private init; }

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
        var discard = (EffectDef?)Reflexive ?? new EffectDef.Discard(1);
        var steps = Seq.Of<EffectDef>(new EffectDef.Draw(QuantityDef.Of(Draws)), discard);
        return new ActivatedAbilityDef(new Seq<CostDef>(costs), default, new EffectDef.Sequence(steps), TimingDef.AnyTime, Flavor);
    }

    /// <summary>Read the whole line after removal of reminder text (CR 207.2a).</summary>
    internal static ActivatedLoot? Read(string text)
    {
        var trigger = text.IndexOf(" " + DiscardReflexiveRow.Start, StringComparison.Ordinal);
        var head = trigger < 0 ? text : text[..trigger];
        var draws = DrawCount(head);
        if (draws == 0) return null;

        string? flavor = null;
        if (!head.StartsWith('{'))
        {
            var dash = head.IndexOf(Dash, StringComparison.Ordinal);
            if (dash <= 0 || head[dash + Dash.Length] != '{') return null;
            flavor = head[..dash];
            head = head[(dash + Dash.Length)..];
        }
        // The existing unprefixed shape keeps its citations. A flavor word on this combined line is carried in its frame.
        if (trigger < 0 && flavor is not null) return null;
        var cost = head.AsSpan(0, head.Length - (draws == 1 ? DrawOne.Length : DrawTwo.Length));
        var tap = cost.SequenceEqual(TapSymbol) || cost.EndsWith(TapSuffix, StringComparison.Ordinal);
        var mana = cost.SequenceEqual(TapSymbol) ? null : (tap ? cost[..^TapSuffix.Length] : cost).ToString();
        if (Create(mana, tap, draws) is not { } loot) return null;

        if (trigger < 0) return loot;
        return DiscardReflexiveRow.Read(text[(trigger + 1)..], new EffectDef.Discard(1)) is { } reflexive
            ? loot with { Flavor = flavor, Reflexive = reflexive } : null;
    }

    internal static int DrawCount(string text) => text.EndsWith(DrawOne, StringComparison.Ordinal) ? 1
        : text.EndsWith(DrawTwo, StringComparison.Ordinal) ? 2 : 0;

    internal static ActivatedLoot? Of(ActivatedAbilityDef frame)
    {
        if (frame is not
            {
                Effect: EffectDef.Sequence { Steps: [EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 or 2 } count },
                    var discard] },
                Targets: [], ActivatedFrom: null, Boast: false, MaxSpeed: false, CostsLess: null,
            } || frame.Timing != TimingDef.AnyTime)
            return null;
        var loot = frame.Costs switch
        {
            [CostDef.Mana mana, CostDef.TapSelf] => Create(mana.Cost, true, count.Value),
            [CostDef.Mana mana] => Create(mana.Cost, false, count.Value),
            [CostDef.TapSelf] => new ActivatedLoot(null, true, count.Value),
            _ => null,
        };
        if (loot is null) return null;
        if (discard is EffectDef.Discard { Count: 1, UnlessKind: null, UpTo: false } && frame.FlavorWord is null) return loot;
        if (discard is not EffectDef.WhenYouDo reflexive || DiscardReflexiveRow.Print(reflexive) is null) return null;
        loot = loot with { Flavor = frame.FlavorWord, Reflexive = reflexive };
        return frame == loot.Definition() && Read(loot.Render()) == loot ? loot : null;
    }

    internal string Render()
    {
        var head = (Flavor is null ? "" : Flavor + Dash)
            + (Mana is null ? TapSymbol : Tap ? Mana + TapSuffix : Mana) + (Draws == 1 ? DrawOne : DrawTwo);
        return Reflexive is null ? head : head + " " + DiscardReflexiveRow.Print(Reflexive);
    }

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
