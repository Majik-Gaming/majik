using Majik.Core.Definitions;
using Majik.Core.Abilities;
using Majik.Core.Cards.Types;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever you attack", "Whenever you attack with [N] or more [creatures]" and "Whenever one or more [creatures]
/// you control attack", and the direct declaration against an enchanted player (CR 508.3, 603.2).</summary>
public sealed class PlayerAttacksTriggerFamily : INodeFamily<TriggerDef.PlayerAttacks>
{
    private const string YouAttack = "Whenever you attack";
    internal const string SuspectedAttack = "Whenever one or more suspected creatures you control attack";
    private static readonly ObjectFilter SuspectedCreatures = ObjectFilter.Is(CardType.Creature) & ObjectFilter.Suspected;
    private const string GoadedAttack = "Whenever one or more goaded creatures attack";

    internal static TriggerDef.PlayerAttacks GoadedDeclaration { get; } = new() { ByAnyPlayer = true, Goaded = true };
    private const string OpponentAttacks = "Whenever an opponent attacks with creatures";
    private const string EnchantedPlayerAttacked = "Whenever enchanted player is attacked";
    private const string With = "Whenever you attack with ";
    private const string OneOrMore = "Whenever one or more ";
    private const string OrMore = " or more ";
    private const string YouControlWith = OneOrMore + "creatures you control with ";
    private const string YouControlAttack = " you control attack";
    private const string Attack = " attack";
    private const string All = "all ";

    public string Id => "trigger.player-attacks";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.PlayerAttacks);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 508.1", "CR 508.3", "CR 508.4", "CR 603.2", "CR 603.3a");

    public TriggerDef.PlayerAttacks? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (text == YouAttack) return new();
        if (text.StartsWith(YouAttack + ConditionPhrases.While, StringComparison.Ordinal))
            return ConditionPhrases.AtDeclaration(phrase, YouAttack.Length) is { } qualification
                ? new() { While = qualification } : null;
        if (text == SuspectedAttack) return new(SuspectedCreatures, ByCreatures: true);
        if (text == GoadedAttack) return GoadedDeclaration;
        if (text == OpponentAttacks) return new() { ByOpponent = true };
        if (text == EnchantedPlayerAttacked) return new() { AgainstEnchantedPlayer = true };
        if (text.StartsWith(With, StringComparison.Ordinal))
        {
            var rest = text[With.Length..];
            var cut = rest.IndexOf(OrMore, StringComparison.Ordinal);
            if (cut <= 0 || LineText.NumberOf(rest[..cut]) is not (> 0 and var atLeast)) return null;
            return Attackers(rest[(cut + OrMore.Length)..]) is { } counted ? new(counted, atLeast) : null;
        }
        if (text.StartsWith(YouControlWith, StringComparison.Ordinal) && text.EndsWith(Attack, StringComparison.Ordinal)
            && text.Length > YouControlWith.Length + Attack.Length)
        {
            var keyword = text[YouControlWith.Length..^Attack.Length];
            return KeywordNames.TryCanonical(keyword, out var canonical) && SliceInfo.Lower(canonical) == keyword
                ? new(ObjectFilter.Is(CardType.Creature) & ObjectFilter.HasKeyword(canonical), ByCreatures: true)
                : null;
        }
        if (text.StartsWith(OneOrMore, StringComparison.Ordinal) && text.EndsWith(Attack, StringComparison.Ordinal)
            && !text.EndsWith(YouControlAttack, StringComparison.Ordinal) && text.Length > OneOrMore.Length + Attack.Length)
            return Attackers(text[OneOrMore.Length..^Attack.Length]) is { } anyones
                ? new(anyones, ByCreatures: true) { ByAnyPlayer = true } : null;
        return text.StartsWith(OneOrMore, StringComparison.Ordinal) && text.EndsWith(YouControlAttack, StringComparison.Ordinal)
            && text.Length > OneOrMore.Length + YouControlAttack.Length
            && Attackers(text[OneOrMore.Length..^YouControlAttack.Length]) is { } subject
            ? new(subject, ByCreatures: true) : null;
    }

    public string Render(TriggerDef.PlayerAttacks node, IRenderer renderer)
    {
        if (node == new TriggerDef.PlayerAttacks(SuspectedCreatures, ByCreatures: true)) return SuspectedAttack;
        if (node == GoadedDeclaration) return GoadedAttack;
        if (node.Goaded) throw new InvalidOperationException($"{Id} does not write {node}.");
        if (node is { AgainstEnchantedPlayer: true, ByOpponent: false, ByAnyPlayer: false, With: null, AtLeast: 1, ByCreatures: false })
            return EnchantedPlayerAttacked;
        if (node.AgainstEnchantedPlayer) throw new InvalidOperationException($"{Id} does not write {node}.");
        if (node.ByOpponent) return OpponentAttacks;
        if (node is { With: null, AtLeast: 1, ByCreatures: false })
            return YouAttack + ConditionPhrases.PrintWhile(node.While, renderer);
        if (node is
            {
                ByCreatures: true, ByAnyPlayer: false, AtLeast: 1,
                With: ObjectFilter.And(ObjectFilter.HasCardType { Type: CardType.Creature }, ObjectFilter.WithKeyword keyword),
            })
            return YouControlWith + SliceInfo.Lower(keyword.Keyword) + Attack;
        if (node.With is { } filter && Noun(filter) is { } noun)
        {
            if (node is { ByCreatures: true, AtLeast: 1 }) return OneOrMore + noun + (node.ByAnyPlayer ? Attack : YouControlAttack);
            if (!node.ByCreatures && node.AtLeast > 0 && LineText.NumberWord(node.AtLeast) is { } number)
                return With + number + OrMore + noun;
        }
        throw new InvalidOperationException($"{Id} does not write {node}.");
    }

    // The plural noun of the attackers, read as the group of a sweep is. Whose they are is said by the event, so a noun that
    // names a controller is not one.
    internal static ObjectFilter? Attackers(string noun) =>
        AffectedGroupFamily.ReadSweepGroup(All + noun) is { ManaValue: null, Filter: ZoneSelector { Filter: var filter } }
            && Noun(filter) == noun
            && !noun.Contains(" control", StringComparison.Ordinal) ? filter : null;

    internal static string? Noun(ObjectFilter filter) =>
        AffectedGroupFamily.PrintSweepGroup(new Affected.Each(Selector.Permanents(filter))) is { } printed
            && printed.StartsWith(All, StringComparison.Ordinal) ? printed[All.Length..] : null;
}
