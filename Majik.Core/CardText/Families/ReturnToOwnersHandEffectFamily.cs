using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>
/// Reads permanent returns to their owners' hands, whether the effect names targets, a group, or an attached host
/// (CR 115.1, 400.3, 608.2b, 608.2c). The destination wording records how the owners are named.
/// </summary>
public sealed class ReturnToOwnersHandEffectFamily : INodeFamily<EffectDef.ReturnToOwnersHand>
{
    private const string Verb = "return ";
    private const string One = " to its owner's hand";
    private const string Many = " to their owners' hands";
    private const string SharedOwner = " to their owner's hand";
    private const string Yours = " to your hand";
    private const string FromBattlefield = " from the battlefield";
    private const string AndTarget = " and target ";
    private const string PlayerControls = " target player controls";
    private const string YouControl = " you control";
    private const string AndAll = " and all ";
    private const string AttachedToTarget = " attached to it";
    private const string AttachedToHost = " attached to that creature";
    private static readonly ObjectFilter Auras = ObjectFilter.Is(CardSubtype.Aura);
    private static readonly ObjectFilter WhiteAurasYouOwn = Auras & ObjectFilter.Is(ManaColor.White) & ObjectFilter.OwnedByYou;

    internal static bool HasReturnWords(string text) =>
        text.StartsWith("Return ", StringComparison.Ordinal)
        && (text.EndsWith(One + ".", StringComparison.Ordinal) || text.EndsWith(Many + ".", StringComparison.Ordinal)
            || text.EndsWith(SharedOwner + ".", StringComparison.Ordinal) || text.EndsWith(Yours + ".", StringComparison.Ordinal));

    public string Id => "effect.return-to-owners-hand";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.ReturnToOwnersHand);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 115.1", "CR 400.3", "CR 608.2b", "CR 608.2c"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352984824",
        // The enclosing whole-line family's games prove it.
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.ReturnToOwnersHand? Read(Phrase phrase, IGrammar grammar)
    {
        var text = SliceInfo.Lower(phrase.Text);
        if (!text.StartsWith(Verb, StringComparison.Ordinal)) return null;
        if (text == ReturnHostRow.Together && AffectedAttachedFamily.Offers(phrase.Card, Attachment.Enchanted))
            return new EffectDef.ReturnToOwnersHand(ReturnHostRow.HostAndAura);
        if (text.EndsWith(Yours, StringComparison.Ordinal) && text.Length > Verb.Length + Yours.Length)
            return ReadOwned(phrase, grammar, text);
        // "Their owner's hand" is printed where the targets are yours, and is read only there.
        var shared = text.EndsWith(SharedOwner, StringComparison.Ordinal);
        var several = shared || text.EndsWith(Many, StringComparison.Ordinal);
        var suffix = shared ? SharedOwner : several ? Many : One;
        if (!text.EndsWith(suffix, StringComparison.Ordinal) || text.Length <= Verb.Length + suffix.Length) return null;
        var subject = text[Verb.Length..^suffix.Length];
        if (RemovalPhrase.NamesAGroup(subject)) return ReadGroup(phrase, grammar, subject, suffix);
        if (suffix == Many && subject.IndexOf(AndAll, StringComparison.Ordinal) is >= 0 and var attachments)
            return ReadWithAuras(phrase, grammar, subject[..attachments], subject[(attachments + AndAll.Length)..]);
        if (!several && AffectedAttachedFamily.ReadForSource(grammar, phrase, subject) is { } host)
            return new EffectDef.ReturnToOwnersHand(host);
        if (several && subject.IndexOf(AndTarget, StringComparison.Ordinal) is >= 0 and var join)
            return ReadPair(phrase, grammar, subject, join, shared);
        if (shared && !subject.EndsWith(" you control", StringComparison.Ordinal)
            || RemovalPhrase.ReadTarget(phrase, subject, grammar, exactX: phrase.ExactX) is not { } spec
            || spec.Max > 1 != several) return null;
        return new EffectDef.ReturnToOwnersHand(RemovalPhrase.Declare(grammar, spec)) { OneOwner = shared };
    }

    internal static bool ReturnsHostAndAttachments(EffectDef effect) => effect is EffectDef.ReturnToOwnersHand
        { Who: Affected.AttachedHost, WithAuras: not null };

    private static EffectDef.ReturnToOwnersHand? ReadWithAuras(Phrase phrase, IGrammar grammar, string host, string tail)
    {
        if (tail == "Auras" + AttachedToHost && AffectedAttachedFamily.ReadForSource(grammar, phrase, host)
            is { Attachment: Attachment.Enchanted, AnyPermanent: false } attached)
            return new(attached) { WithAuras = Auras };
        if (host != "target creature" || tail is not ("Auras" + AttachedToTarget or "white Auras you own" + AttachedToTarget)
            || RemovalPhrase.ReadTarget(phrase, host, grammar) is not { Min: 1, Max: 1 } target) return null;
        return new(RemovalPhrase.Declare(grammar, target))
            { WithAuras = tail.StartsWith("white ", StringComparison.Ordinal) ? WhiteAurasYouOwn : Auras };
    }

    private static EffectDef.ReturnToOwnersHand? ReadGroup(Phrase phrase, IGrammar grammar, string subject, string suffix)
    {
        if (suffix == SharedOwner && subject.EndsWith(PlayerControls, StringComparison.Ordinal)
            && AffectedGroupFamily.ReadSweepGroup(subject[..^PlayerControls.Length] + YouControl, phrase.Card)
                is { Distributive: false } controlled)
            return new(new Affected.ControlledByTarget(controlled, grammar.DeclareTarget(TargetSpec.Player()))) { OneOwner = true };
        return AffectedGroupFamily.ReadSweepGroup(subject, phrase.Card) is { } group
            && suffix == SweepDestination(group, subject) ? new(group) : null;
    }

    // Preserve the spelling in already-generated sweeps. Each card still moves to its own owner (CR 400.3).
    private static string SweepDestination(Affected.Each group, string words) =>
        group.Distributive ? One : words == "all attacking creatures" || words.EndsWith(YouControl, StringComparison.Ordinal)
            ? SharedOwner : Many;

    internal static string? GroupWords(Affected who, Func<int, TargetSpec?> targetOf)
    {
        if (who is Affected.Each each && AffectedGroupFamily.PrintSweepGroup(each) is { } words)
            return Verb + words + SweepDestination(each, words);
        return who is Affected.ControlledByTarget { Group: { Distributive: false } group, Slot: var slot }
            && targetOf(slot) == TargetSpec.Player()
            && AffectedGroupFamily.PrintSweepGroup(group) is { } controlled
            && controlled.EndsWith(YouControl, StringComparison.Ordinal)
                ? Verb + controlled[..^YouControl.Length] + PlayerControls + SharedOwner : null;
    }

    private static EffectDef.ReturnToOwnersHand? ReadPair(Phrase phrase, IGrammar grammar, string subject, int join, bool shared)
    {
        var right = subject[(join + " and ".Length)..];
        var left = subject[..join];
        if (RemovalPhrase.ReadTarget(phrase, right, grammar) is not { Min: 1, Max: 1 } second) return null;
        // CR 115.3: two occurrences of "target" get distinct slots, but may choose the same legal object.
        if (!shared && RemovalPhrase.ReadTarget(phrase, left, grammar) is { Min: 1, Max: 1 } first)
            return new(new Affected.TargetGroup(Seq.Of(grammar.DeclareTarget(first), grammar.DeclareTarget(second))));
        return shared && left == "this creature" && right.EndsWith(" you control", StringComparison.Ordinal)
            && grammar.Read<Affected.ThisObject>(NodeKind.Filter, phrase with { Text = left }) is { } source
                ? new(new Affected.Target(grammar.DeclareTarget(second), JoinedSource: source)) { OneOwner = true } : null;
    }

    private static EffectDef.ReturnToOwnersHand? ReadOwned(Phrase phrase, IGrammar grammar, string text)
    {
        var subject = text[Verb.Length..^Yours.Length];
        var fromBattlefield = subject.EndsWith(FromBattlefield, StringComparison.Ordinal);
        if (fromBattlefield) subject = subject[..^FromBattlefield.Length];
        if (RemovalPhrase.ReadTarget(phrase, subject, grammar) is not
            { Max: 1, Filter: ZoneSelector { Filter: var filter } } spec || !TargetPhraseFamily.RequiresYourOwnership(filter))
            return null;
        return new EffectDef.ReturnToOwnersHand(RemovalPhrase.Declare(grammar, spec))
            { YourHand = true, FromBattlefield = fromBattlefield };
    }

    public string Render(EffectDef.ReturnToOwnersHand node, IRenderer renderer)
    {
        if (node.WithAuras is { } filter)
        {
            var auras = filter == Auras ? "Auras" : filter == WhiteAurasYouOwn ? "white Auras you own"
                : throw new InvalidOperationException($"No return wording for the Aura filter {filter}.");
            return node.Who is Affected.AttachedHost attached
                ? Verb + renderer.Render(NodeKind.Filter, attached) + AndAll + auras + AttachedToHost + Many
                : Verb + RemovalPhrase.Write(node.Who, renderer).Text + AndAll + auras + AttachedToTarget + Many;
        }
        if (node.Who is Affected.AttachedHost host) return Verb + renderer.Render(NodeKind.Filter, host) + One;
        if (ReturnHostRow.IncludesAura(node.Who)) return ReturnHostRow.Together;
        if (GroupWords(node.Who, slot => renderer.Target(slot)) is { } groupWords) return groupWords;
        if (node.Who is Affected.TargetGroup group)
            return Verb + string.Join(" and ", group.Slots.Select(slot => renderer.Render(NodeKind.Filter, renderer.Target(slot))))
                + Many;
        if (node.Who is Affected.Target { JoinedSource: { } source } joined)
            return Verb + renderer.Render(NodeKind.Filter, source) + " and "
                + renderer.Render(NodeKind.Filter, renderer.Target(joined.Slot)) + HandWords(node, several: true);
        var (targets, several) = RemovalPhrase.Write(node.Who, renderer);
        return Verb + targets + (node.FromBattlefield ? FromBattlefield : "")
            + HandWords(node, several);
    }

    internal static string HandWords(EffectDef.ReturnToOwnersHand node, bool several) =>
        node.YourHand ? Yours : !several ? One : node.OneOwner ? SharedOwner : Many;
}
