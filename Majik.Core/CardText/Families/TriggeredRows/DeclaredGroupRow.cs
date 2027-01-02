using Majik.Core.Definitions;
using Majik.Core.Targeting;
using static Majik.Core.Definitions.TriggerDef.DeclaredGroupForm;

namespace Majik.Core.CardText.Families;

/// <summary>The group of declared attackers, without an arbitrary singular creature or defender (CR 508.3b–e).</summary>
internal sealed class DeclaredGroupRow : WatchedTriggerEventRow<TriggerDef.DeclaredGroup>
{
    internal override string Id => "declared-attack-group";

    internal override IEnumerable<TriggerDef> Examples => [new TriggerDef.DeclaredGroup(YouAttackPlayer)];

    internal override string? PrintedReference(TriggerDef trigger) => ((TriggerDef.DeclaredGroup)trigger).PrintedReference;

    internal override TriggerOffer Offers(TriggerDef trigger)
    {
        var group = (TriggerDef.DeclaredGroup)trigger;
        return TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once | TriggerOffer.NewToken
            | TriggerOffer.AttackDeclaration
            | (group.NamesPlayer ? TriggerOffer.Player : TriggerOffer.None)
            | (group.ByYou ? TriggerOffer.ControllerAttacks : TriggerOffer.None)
            | (group.IsCompanionGroup ? TriggerOffer.None : TriggerOffer.AttackersAmount);
    }

    protected override string? SourceIn(TriggerDef.DeclaredGroup trigger, DefinitionSourceWriter writer)
    {
        var filter = trigger.With is { } with ? writer.Filter(with) : "null";
        if (filter is null) return null;
        var source = $"new TriggerDef.DeclaredGroup(TriggerDef.DeclaredGroupForm.{trigger.Form}, {filter}, {trigger.AtLeast})";
        var properties = new List<string>();
        if (trigger.PrintedReference is { } reference) properties.Add($"PrintedReference = {writer.Self(reference)}");
        if (trigger.SaysWhen) properties.Add("SaysWhen = true");
        return properties.Count == 0 ? source : $"{source} {{ {string.Join(", ", properties)} }}";
    }
}

public sealed class DeclaredGroupTriggerFamily : INodeFamily<TriggerDef.DeclaredGroup>
{
    private const string Whenever = "Whenever ";
    private const string AttackPlayer = " attack a player";
    private const string AttackWith = "an opponent attacks ";
    private const string YouWith = "you with ";
    private const string WalkerWith = "a planeswalker you control with ";
    private const string OrMore = " or more creatures";
    private const string When = "When ";
    private const string Equipped = "equipped creature";
    private const string AndAtLeast = " and at least ";
    private const string AndAnother = " and another ";
    private const string Attack = " attack";
    private const string Other = " other ";
    private const string YouAttackWith = "you attack with ";
    private const string AnyoneAttacksWith = "a player attacks with ";
    private const string YourOpponentsAttack = " your opponents control attack";
    private const string YouAttack = "you attack a player";
    private const string PlayerAttacked = "a player is attacked";
    private const string AttackYou = "one or more creatures attack you";

    public string Id => "trigger.declared-group";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.DeclaredGroup);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 508.3b", "CR 508.3d", "CR 508.3e", "CR 508.4", "CR 603.2c");

    public TriggerDef.DeclaredGroup? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text.AsSpan();
        var saysWhen = text.StartsWith(When, StringComparison.Ordinal);
        if (!saysWhen && !text.StartsWith(Whenever, StringComparison.Ordinal)) return null;
        text = text[(saysWhen ? When.Length : Whenever.Length)..];
        if (text.EndsWith(Attack, StringComparison.Ordinal)
            && ReadCompanions(text, phrase, saysWhen) is { } companions) return companions;
        if (text.StartsWith(YouAttackWith, StringComparison.Ordinal)
            && ReadYouAttackWith(text[YouAttackWith.Length..], phrase, saysWhen) is { } counted) return counted;
        if (saysWhen) return null;
        if (text.StartsWith(AnyoneAttacksWith, StringComparison.Ordinal)
            && ReadPluralCount(text[AnyoneAttacksWith.Length..]) is { } any)
            return new(PlayerAttacksWith, any.Filter, any.Count);
        if (text.EndsWith(YourOpponentsAttack, StringComparison.Ordinal)
            && ReadPluralCount(text[..^YourOpponentsAttack.Length]) is { } opponents)
            return new(OpponentsCreaturesAttack, opponents.Filter, opponents.Count);
        if (text is YouAttack) return new(YouAttackPlayer);
        if (text is PlayerAttacked) return new(PlayerIsAttacked);
        if (text is AttackYou) return new(CreaturesAttackYou);

        if (text.EndsWith(AttackPlayer, StringComparison.Ordinal))
        {
            var noun = text[..^AttackPlayer.Length];
            var cut = noun.IndexOf(" or more ", StringComparison.Ordinal);
            if (cut > 0 && LineText.NumberOf(noun[..cut].ToString()) is > 0 and var count
                && PermanentPhrase.Read(noun[(cut + " or more ".Length)..].ToString(), phrase.Card,
                    plural: true, atAttack: true) is { Whose: TriggerPlayer.You, Another: false } subject
                && ObjectAttacksTriggerFamily.IsAttacker(subject.What))
                return new(YourCreaturesAttackPlayer, subject.What, count);
        }

        if (text.StartsWith(AttackWith, StringComparison.Ordinal) && text.EndsWith(OrMore, StringComparison.Ordinal))
        {
            var rest = text[AttackWith.Length..^OrMore.Length];
            if (rest.StartsWith(YouWith, StringComparison.Ordinal)
                && LineText.NumberOf(rest[YouWith.Length..].ToString()) is > 0 and var you)
                return new(OpponentAttacksYou, AtLeast: you);
            if (rest.StartsWith(WalkerWith, StringComparison.Ordinal)
                && LineText.NumberOf(rest[WalkerWith.Length..].ToString()) is > 0 and var walker)
                return new(OpponentAttacksYourPlaneswalker, AtLeast: walker);
        }
        return null;
    }

    private static TriggerDef.DeclaredGroup? ReadCompanions(ReadOnlySpan<char> text, Phrase phrase, bool saysWhen)
    {
        var join = text.IndexOf(AndAtLeast, StringComparison.Ordinal);
        if (join <= 0) return null;
        var others = text[(join + AndAtLeast.Length)..^Attack.Length];
        var at = others.IndexOf(Other, StringComparison.Ordinal);
        if (at <= 0 || LineText.NumberOf(others[..at].ToString()) is not (> 0 and var count)) return null;
        if (ReadNoun(others[(at + Other.Length)..], count) is not { } filter) return null;
        var required = text[..join].ToString();
        if (required == Equipped)
            return new(EquippedCreatureAndOthers, filter == Creature ? null : filter, count) { SaysWhen = saysWhen };
        return SelfReference.IsWholeReference(required, phrase.Card) && required != SelfReference.Mark
            ? new TriggerDef.DeclaredGroup(SourceAndOthers, filter == Creature ? null : filter, count)
                { PrintedReference = required, SaysWhen = saysWhen }
            : null;
    }

    private static TriggerDef.DeclaredGroup? ReadYouAttackWith(ReadOnlySpan<char> rest, Phrase phrase, bool saysWhen)
    {
        const string exactly = "exactly ";
        if (rest.StartsWith(exactly, StringComparison.Ordinal))
        {
            var words = rest[exactly.Length..];
            var cut = words.IndexOf(' ');
            return cut > 0 && LineText.NumberOf(words[..cut].ToString()) is > 0 and var count
                && ReadNoun(words[(cut + 1)..], count) is { } filter
                ? new TriggerDef.DeclaredGroup(YouAttackWithExactly, filter, count) { SaysWhen = saysWhen } : null;
        }
        var and = rest.IndexOf(AndAnother, StringComparison.Ordinal);
        if (and <= 0 || ReadNoun(rest[(and + AndAnother.Length)..], 1) is not { } another) return null;
        var self = rest[..and].ToString();
        return self != SelfReference.Mark && SelfReference.IsWholeReference(self, phrase.Card)
            ? new TriggerDef.DeclaredGroup(YouAttackWithSourceAndAnother, another)
                { PrintedReference = self, SaysWhen = saysWhen }
            : null;
    }

    private static (ObjectFilter Filter, int Count)? ReadPluralCount(ReadOnlySpan<char> text)
    {
        const string orMore = " or more ";
        var cut = text.IndexOf(orMore, StringComparison.Ordinal);
        if (cut <= 0 || LineText.NumberOf(text[..cut].ToString()) is not (> 0 and var count)
            || PlayerAttacksTriggerFamily.Attackers(text[(cut + orMore.Length)..].ToString()) is not { } filter
            || !ObjectAttacksTriggerFamily.IsAttacker(filter)) return null;
        return (filter, count);
    }

    private static readonly ObjectFilter Creature = ObjectFilter.Is(Cards.Types.CardType.Creature);

    private static ObjectFilter? ReadNoun(ReadOnlySpan<char> text, int count) =>
        count == 1
            ? PermanentPhrase.Read("another " + text.ToString(), atAttack: true) is { Whose: TriggerPlayer.APlayer } one
                && ObjectAttacksTriggerFamily.IsAttacker(one.What) ? one.What : null
            : PlayerAttacksTriggerFamily.Attackers(text.ToString()) is { } many
                && ObjectAttacksTriggerFamily.IsAttacker(many) ? many : null;

    private static string? Noun(ObjectFilter filter, int count) => count == 1
        ? PermanentPhrase.Print(new(filter, TriggerPlayer.APlayer, true), atAttack: true)?["another ".Length..]
        : PlayerAttacksTriggerFamily.Noun(filter);

    private static string More(TriggerDef.DeclaredGroup node) => LineText.NumberWord(node.AtLeast) + " or more ";

    internal static string Body(TriggerDef.DeclaredGroup node) => node.Form switch
    {
        YouAttackPlayer => YouAttack,
        PlayerIsAttacked => PlayerAttacked,
        CreaturesAttackYou => AttackYou,
        YourCreaturesAttackPlayer when node.With is { } with => More(node)
            + PermanentPhrase.Print(new(with, TriggerPlayer.You, false), plural: true, atAttack: true) + AttackPlayer,
        OpponentAttacksYou => AttackWith + YouWith + LineText.NumberWord(node.AtLeast) + OrMore,
        OpponentAttacksYourPlaneswalker => AttackWith + WalkerWith + LineText.NumberWord(node.AtLeast) + OrMore,
        EquippedCreatureAndOthers or SourceAndOthers => (node.PrintedReference ?? Equipped) + AndAtLeast
            + LineText.NumberWord(node.AtLeast) + Other + Noun(node.With ?? Creature, node.AtLeast) + Attack,
        YouAttackWithSourceAndAnother => YouAttackWith + node.PrintedReference + AndAnother + Noun(node.With!, 1),
        PlayerAttacksWith => AnyoneAttacksWith + More(node) + PlayerAttacksTriggerFamily.Noun(node.With!),
        OpponentsCreaturesAttack => More(node) + PlayerAttacksTriggerFamily.Noun(node.With!) + YourOpponentsAttack,
        YouAttackWithExactly => YouAttackWith + "exactly " + LineText.NumberWord(node.AtLeast) + " " + Noun(node.With!, node.AtLeast),
        _ => throw new InvalidOperationException($"Unknown declared group: {node}."),
    };

    public string Render(TriggerDef.DeclaredGroup node, IRenderer renderer) => (node.SaysWhen ? When : Whenever) + Body(node);
}
