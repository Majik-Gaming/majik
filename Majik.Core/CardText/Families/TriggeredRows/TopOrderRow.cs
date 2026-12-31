using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using static Majik.Core.Definitions.EffectDef.LookDestination;
using static Majik.Core.Definitions.EffectDef.LookRemainder;

namespace Majik.Core.CardText.Families;

/// <summary>The private look and order clause in spells and abilities (CR 401.4, 701.20e, 701.24a).</summary>
internal sealed class TopOrderRow : TriggerInstructionRow
{
    private const InstructionHost Hosts = InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation;

    internal override string Id => "reorder-library-top";
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.ReorderLibraryTop), Hosts, [TopOrderPhrase.Start]);
    internal override InstructionHost JoinedHosts => InstructionHost.Spell | InstructionHost.Trigger;
    internal override IReadOnlyList<string> JoinedWords => Exposure.Prefixes;
    internal override bool UsesOnlyController => true;
    internal override bool Records(EffectDef effect) => effect is EffectDef.ReorderLibraryTop;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.ReorderLibraryTop look && TopOrderPhrase.Valid(look);
    internal override bool Joins(EffectDef effect) => Matches(effect);
    internal override bool MayBeOptional(EffectDef effect) => effect is EffectDef.ReorderLibraryTop { MayShuffle: false };
    internal override int? TargetSlot(EffectDef effect) => effect is EffectDef.ReorderLibraryTop { Owner: Drawers.Target target } ? target.Slot : null;

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        TargetSlot(effect) is null ? targets.Count == 0
            : targets is [var spec] && (spec == TargetSpec.Player() || spec == TargetSpec.Opponent());

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => TopOrderPhrase.Read(phrase.Text, session);

    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        TopOrderPhrase.Read(phrase.Text, grammar);

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.ReorderLibraryTop look ? TopOrderPhrase.Print(look, renderer) : null;
}

internal static class TopOrderPhrase
{
    internal const string Start = "look at the top ";
    private const string Library = " library";
    private const string Order = ", then put them back in any order";
    private const string ShuffleOwn = ". You may shuffle";
    private const string ShuffleTarget = ". You may have that player shuffle";
    private const string Where = ", where X is ";
    private const string ThenShuffleTarget = ". You may then have that player shuffle that library";

    internal static EffectDef.ReorderLibraryTop? Read(string words, IGrammar grammar)
    {
        if (!words.StartsWith(Start, StringComparison.OrdinalIgnoreCase)) return null;
        var at = words.IndexOf(" of ", Start.Length, StringComparison.Ordinal);
        var end = at < 0 ? -1 : words.IndexOf(Library, at + 4, StringComparison.Ordinal);
        if (end < 0) return null;
        var counted = words.AsSpan(Start.Length, at - Start.Length) is "X cards";
        var count = counted ? 0 : ReadCount(words.AsSpan(Start.Length, at - Start.Length));
        if (count is null) return null;

        var owner = words.AsSpan(at + 4, end - at - 4);
        var tail = words.AsSpan(end + Library.Length);
        QuantityDef? amount = null;
        if (counted)
        {
            amount = QuantityDef.AnnouncedX;
            if (tail.StartsWith(Where, StringComparison.Ordinal))
            {
                var endWhere = tail.IndexOf(Order, StringComparison.Ordinal);
                if (endWhere < 0) endWhere = tail.IndexOf(". ", StringComparison.Ordinal);
                if (endWhere < Where.Length) return null;
                amount = grammar.Read<QuantityDef>(NodeKind.Quantity, new Phrase(tail[Where.Length..endWhere].ToString()));
                if (amount is null || !CountQuantityFamily.IsCounted(amount)) return null;
                tail = tail[endWhere..];
            }
        }
        TargetSpec? target = owner switch
        {
            "target player's" => TargetSpec.Player(),
            "target opponent's" => TargetSpec.Opponent(),
            _ => null,
        };
        if (target is null && owner is not ("your" or "each player's")) return null;

        var leaves = !tail.StartsWith(Order, StringComparison.Ordinal);
        if (!leaves) tail = tail[Order.Length..];
        var pick = leaves ? PickOf(tail) : null;
        if (pick is not null) tail = default;
        var shuffle = !tail.IsEmpty;
        if (shuffle && (target is not null
                ? leaves ? tail is not ThenShuffleTarget : tail is not ShuffleTarget
                : owner is not "your" || leaves || tail is not ShuffleOwn)) return null;

        Drawers? who = owner is "each player's" ? new Drawers.Each(DamagedPlayers.Each)
            : target is null ? null : new Drawers.Target(grammar.Targets.Count);
        var effect = new EffectDef.ReorderLibraryTop(count.Value, shuffle)
            { Owner = who, LeaveOrder = leaves && pick is null, Pick = pick, Amount = amount };
        if (!Valid(effect)) return null;
        if (target is not null) grammar.DeclareTarget(target);
        return effect;
    }

    internal static bool Valid(EffectDef.ReorderLibraryTop look) =>
        (look.Amount is not null ? look.Count == 0 && look.Owner is null
            && (look.Amount == QuantityDef.AnnouncedX || CountQuantityFamily.IsCounted(look.Amount))
            : CountWords(look.Count) is not null)
        && (look.Pick is null ? look.LeaveOrder || look.Count >= 2 || look.Amount is not null
            : !look.LeaveOrder && !look.MayShuffle && PickWords(look) is not null)
        && look.Owner switch
        {
            null => !look.MayShuffle || !look.LeaveOrder,
            Drawers.Target => true,
            Drawers.Each { Group: DamagedPlayers.Each } => look.LeaveOrder && !look.MayShuffle,
            _ => false,
        };

    internal static string? Print(EffectDef.ReorderLibraryTop look, IRenderer renderer)
    {
        if (!Valid(look)) return null;
        var owner = look.Owner switch
        {
            null => "your",
            Drawers.Target target when renderer.Target(target.Slot) == TargetSpec.Player() => "target player's",
            Drawers.Target target when renderer.Target(target.Slot) == TargetSpec.Opponent() => "target opponent's",
            Drawers.Each => "each player's",
            _ => null,
        };
        var amount = look.Amount is null || look.Amount == QuantityDef.AnnouncedX ? "" : Where + CountQuantityFamily.CountedWords(look.Amount);
        return owner is null ? null
            : Start + (look.Amount is null ? CountWords(look.Count) : "X cards") + " of " + owner + Library + amount
                + (look.Pick is not null ? PickWords(look) : look.LeaveOrder ? "" : Order)
                + (!look.MayShuffle ? "" : look.Owner is null ? ShuffleOwn : look.LeaveOrder ? ThenShuffleTarget : ShuffleTarget);
    }

    // The sentence says whose library it was ("your", else the target's) and whether one card was looked at.
    private static bool Fits(string words, EffectDef.ReorderLibraryTop look) =>
        look.Owner is null == words.Contains(" your ", StringComparison.Ordinal)
        && look.Count == 1 == words.Contains("that card", StringComparison.Ordinal)
        && look.Owner is null or Drawers.Target;

    private static string? PickWords(EffectDef.ReorderLibraryTop look)
    {
        foreach (var (pick, words) in Picks)
            if (pick == look.Pick) return Fits(words, look) ? words : null;
        return null;
    }

    private static EffectDef.TopPick? PickOf(ReadOnlySpan<char> tail)
    {
        foreach (var (pick, words) in Picks)
            if (tail.SequenceEqual(words)) return pick;
        return null;
    }

    // One row for each printed sentence.
    private static readonly (EffectDef.TopPick Pick, string Words)[] Picks =
    [
        (new(Graveyard, May: true), ". You may put that card into their graveyard"),
        (new(Graveyard, May: true) { SaysThatPlayers = true }, ". You may put that card into that player's graveyard"),
        (new(Graveyard), ". Put one of them into their graveyard"),
        (new(Graveyard, ChosenTop), ". Put one of those cards into that player's graveyard and the rest on top of their library in any order"),
        (new(EffectDef.LookDestination.Exile), ", then exile one of them"),
        (new(Hand, ChosenTop), ". Put one of them into your hand and the rest on top of your library in any order"),
        (new(Bottom, May: true), ". If you do, you may put that card on the bottom of that player's library"),
        (new(Top, ToGraveyard, May: true), ". You may put one of those cards back on top of your library. Put the rest into your graveyard"),
        (new(Top, RandomBottom, May: true), ". You may put one of those cards on top of your library. Put the rest on the bottom of your library in a random order"),
        (new(Top, EffectDef.LookRemainder.Exile, May: true), ". You may put one of those cards back on top of your library. Exile the rest"),
    ];

    private static int? ReadCount(ReadOnlySpan<char> words) =>
        words is "card" ? 1 : CardCount.Read(words, extended: true);

    private static string? CountWords(int count) => count == 1 ? "card" : CardCount.Words(count, extended: true);
}
