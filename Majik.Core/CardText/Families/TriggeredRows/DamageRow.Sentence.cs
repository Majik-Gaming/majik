using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

// The group of a player the sentence targets, and the second amount of one sentence. Only the player is a target, and
// the group is read as the spell or ability resolves (CR 115.1, 608.2h). Both amounts are one damage event
// (CR 608.2f).
internal sealed partial class DamageRow
{
    private const string Controls = " controls";
    private const string ThatPlayerControls = " that player controls";
    private const string ThatControllerControls = " that player or that planeswalker's controller controls";
    private const string YouAnd = "you and ";

    [GeneratedRegex(@"^(?<first>.+? deals .+?) and (?<an>an additional )?(?<amount>X|[1-9][0-9]?) (?<more>additional )?damage to (?<to>[^.]+)$",
        RegexOptions.CultureInvariant)]
    private static partial Regex SecondAmount();

    private static bool IsTargetedGroup(EffectDef effect) => effect is EffectDef.DealDamage
    {
        Amount: QuantityDef.Fixed { Value: > 0 }, PrintedSource.Length: > 0, Dealer: null,
        TrampleExcessToController: false, Players: DamagedPlayers.None,
        Recipient: Affected.ControlledByTarget { Group: { OfDefendingPlayer: false } group },
    } && GroupDamagePhrase.PrintHeld(group) is not null;

    private static bool IsTwoAmounts(EffectDef effect) => effect is EffectDef.DealDamageTogether
    {
        First: { Dealer: null, PrintedSource.Length: > 0, TrampleExcessToController: false,
            Players: DamagedPlayers.None } first,
        Second: { Dealer: null, PrintedSource: null, TrampleExcessToController: false } second,
    } && IsAmount(first.Amount) && IsAmount(second.Amount)
        && first.Recipient is Affected.Target { JoinedSource: null, Distributive: false } or Affected.Each
        && second.Recipient is Affected.Each or Affected.ControlledByTarget;

    private static bool IsAmount(QuantityDef amount) =>
        amount is QuantityDef.Fixed { Value: > 0 } || amount == QuantityDef.AnnouncedX;

    // "each creature target opponent controls": the group, and the player as the target.
    private static EffectDef.DealDamage? ReadTargetedGroup(Phrase phrase, Grammar.Session session)
    {
        if (SourceDamagePhrase.Read(phrase.Text) is not (var source, QuantityDef.Fixed amount, var recipient)
            || !SelfReference.IsWholeReference(source, phrase.Card)
            || TargetedGroup(recipient, session) is not { } group) return null;
        return new EffectDef.DealDamage(group, amount) { PrintedSource = source };
    }

    private static Affected.ControlledByTarget? TargetedGroup(string words, Grammar.Session session)
    {
        if (!words.EndsWith(Controls, StringComparison.Ordinal)) return null;
        words = words[..^Controls.Length];
        foreach (var spec in (ReadOnlySpan<TargetSpec>)[TargetSpec.Player(), TargetSpec.Opponent()])
            if (words.EndsWith(" " + spec.Description, StringComparison.Ordinal))
                return GroupDamagePhrase.ReadHeld(words[..^(spec.Description.Length + 1)]) is { } group
                    ? new(group, session.DeclareTarget(spec)) : null;
        return null;
    }

    private EffectDef.DealDamageTogether? ReadTwoAmounts(Phrase phrase, Grammar.Session session)
    {
        var match = SecondAmount().Match(phrase.Text);
        if (!match.Success || match.Groups["an"].Success && match.Groups["more"].Success) return null;
        var head = match.Groups["first"].Value;
        if (ReadDamage(phrase with { Text = head }, session) is not { } first) return null;
        QuantityDef amount = match.Groups["amount"].Value == "X"
            ? QuantityDef.AnnouncedX : CountQuantityFamily.Printing(match.Groups["amount"].Value)!;

        var words = match.Groups["to"].Value;
        var players = DamagedPlayers.None;
        if (words.StartsWith(YouAnd, StringComparison.Ordinal))
            (players, words) = (DamagedPlayers.You, words[YouAnd.Length..]);
        Affected? recipient = null;
        if (first.Recipient is Affected.Target { Slot: var slot } && BackReference(session.Targets[slot]) is { } reference)
        {
            if (words.EndsWith(reference, StringComparison.Ordinal))
                recipient = GroupDamagePhrase.ReadHeld(words[..^reference.Length]) is { } theirs
                    ? new Affected.ControlledByTarget(theirs, slot) : null;
        }
        recipient ??= TargetedGroup(words, session)
            ?? (Affected?)(GroupDamagePhrase.Read(words) is var (group, named) && named == DamagedPlayers.None
                ? group : null);
        if (recipient is null || players == DamagedPlayers.You && recipient is not Affected.Each) return null;
        var result = new EffectDef.DealDamageTogether(first, new(recipient, amount) { Players = players })
        {
            Joining = match.Groups["an"].Success ? DamageJoining.AnAdditional
                : match.Groups["more"].Success ? DamageJoining.Additional : DamageJoining.And,
        };
        return IsTwoAmounts(result) ? result : null;
    }

    // "that player" after a targeted player, and the longer words where the target may be a planeswalker.
    private static string? BackReference(TargetSpec spec) =>
        spec == TargetSpec.Player() || spec == TargetSpec.Opponent() ? ThatPlayerControls
            : spec == TargetSpec.PlayerOrPlaneswalker() ? ThatControllerControls : null;

    // The words of a targeted player's group, or of a group named back to the first amount's target.
    private static string? ControlledWords(Affected.ControlledByTarget controlled, IRenderer renderer, int? named)
    {
        if (GroupDamagePhrase.PrintHeld(controlled.Group) is not { } words) return null;
        var spec = renderer.Target(controlled.Slot);
        return controlled.Slot == named
            ? BackReference(spec) is { } reference ? words + reference : null
            : words + " " + spec.Description + Controls;
    }

    private static string? RenderTwoAmounts(EffectDef.DealDamageTogether both, IRenderer renderer)
    {
        var (first, second) = (both.First, both.Second);
        var named = first.Recipient is Affected.Target { Slot: var slot } ? slot : (int?)null;
        var head = RecipientWords(first, renderer);
        var tail = second.Recipient is Affected.ControlledByTarget controlled ? ControlledWords(controlled, renderer, named)
            : second.Recipient is Affected.Each group && GroupDamagePhrase.Print(group, DamagedPlayers.None) is { } words
                ? (second.Players == DamagedPlayers.You ? YouAnd : "") + words : null;
        if (head is null || tail is null) return null;
        var amount = second.Amount is QuantityDef.Fixed { Value: var number }
            ? DefinitionLiterals.Number(number) : SourceDamagePhrase.AnnouncedX;
        return SourceDamagePhrase.Print(first.PrintedSource!, first.Amount, head) + " and "
            + (both.Joining == DamageJoining.AnAdditional ? "an additional " : "") + amount
            + (both.Joining == DamageJoining.Additional ? " additional" : "") + SourceDamagePhrase.To + tail;
    }

    private static bool TakesSentence(EffectDef effect, IReadOnlyList<TargetSpec> targets)
    {
        if (effect is EffectDef.DealDamage { Recipient: Affected.ControlledByTarget { Slot: 0 } })
            return targets is [var player] && (player == TargetSpec.Player() || player == TargetSpec.Opponent());
        var both = (EffectDef.DealDamageTogether)effect;
        var first = both.First.Recipient is Affected.Target { Slot: var slot } ? slot : (int?)null;
        var group = both.Second.Recipient is Affected.ControlledByTarget controlled ? controlled.Slot : (int?)null;
        var count = first is null ? group is null ? 0 : 1 : group is { } other && other != first ? 2 : 1;
        if (targets.Count != count || first is not (null or 0)) return false;
        if (first is { } aimed && !SourceDamagePhrase.IsDamageable(targets[aimed], upToOne: false)) return false;
        return group is not { } chosen
            || chosen == first && BackReference(targets[chosen]) is not null
            || chosen != first && (targets[chosen] == TargetSpec.Player() || targets[chosen] == TargetSpec.Opponent());
    }

    private static int? SentenceSlot(EffectDef effect) => effect switch
    {
        EffectDef.DealDamage { Recipient: Affected.ControlledByTarget controlled } => controlled.Slot,
        EffectDef.DealDamageTogether both => (both.First.Recipient as Affected.Target)?.Slot
            ?? (both.Second.Recipient as Affected.ControlledByTarget)?.Slot,
        _ => null,
    };
}
