using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The source, its host, or a permanent or player the words name becomes the target of a spell or ability
/// (CR 115.7, 601.2c, 603.2c, 707.10c).
/// </summary>
public sealed class BecomesTargetTriggerFamily : INodeFamily<TriggerDef.BecomesTarget>
{
    private const string Prefix = "Whenever ";
    private const string When = "When ";
    private const string Verb = " becomes the target of ";
    private const string Spell = "a spell";
    private const string SpellOrAbility = "a spell or ability";
    private const string InstantOrSorcery = "an instant or sorcery spell";
    private const string Ability = "an ability";
    private const string AuraSpell = "an Aura spell";
    private const string Opponent = " an opponent controls";
    private const string You = " you control";
    private const string First = " for the first time each turn";
    private const string EnchantedCreature = "enchanted creature";
    private const string YouOrYours = "you and/or at least one permanent you control";
    private const string PlayerOrPermanent = "a player or permanent";

    public string Id => "trigger.becomes-target";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.BecomesTarget);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 115.7", "CR 601.2c", "CR 603.2c", "CR 603.3a", "CR 113.1", "CR 205.2a", "CR 205.3h");

    public TriggerDef.BecomesTarget? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        var prefix = text.StartsWith(Prefix, StringComparison.Ordinal) ? Prefix
            : text.StartsWith(When, StringComparison.Ordinal) ? When : null;
        if (prefix is null) return null;
        var cut = text.IndexOf(Verb, prefix.Length, StringComparison.Ordinal);
        if (cut <= prefix.Length) return null;
        var subject = text[prefix.Length..cut];
        var by = text[(cut + Verb.Length)..];
        if (prefix == When && subject == EnchantedCreature && by is Spell or SpellOrAbility)
            return new(ObjectFilter.Any, Who: TriggerPlayer.APlayer, SpellOnly: by == Spell)
                { SaysWhen = true, EnchantedCreature = true };
        if (SelfReference.IsWholeReference(subject, phrase.Card))
            return Own(new(ObjectFilter.Any, subject), prefix == When, by);

        return prefix == Prefix && Watched(subject, phrase) is { } watched && By(watched, by) is { } node
            && WordsOf(node) == text[prefix.Length..] ? node : null;
    }

    private static TriggerDef.BecomesTarget? Watched(string subject, Phrase phrase) => subject switch
    {
        YouOrYours => new(ObjectFilter.Any) { Players = TriggerPlayer.You, Together = true },
        PlayerOrPermanent => new(ObjectFilter.Any) { Players = TriggerPlayer.APlayer, Whose = TriggerPlayer.APlayer },
        // Asked as it becomes the target, so a counter or another status of that moment is part of the noun (CR 613).
        _ => PermanentPhrase.Read(subject, phrase.Card, either: true, atAttack: true) is { } read
            ? new(read.What) { Whose = read.Whose, Another = read.Another } : null,
    };

    // The source's own event: the same kinds and casters as a watched one, and "for the first time each turn". "When" is
    // printed with the two plain forms only.
    private static TriggerDef.BecomesTarget? Own(TriggerDef.BecomesTarget self, bool saysWhen, string words)
    {
        if (saysWhen) return words is Spell or SpellOrAbility ? By(self, words)! with { SaysWhen = true } : null;
        var first = words.EndsWith(First, StringComparison.Ordinal);
        if (first) words = words[..^First.Length];
        if (By(self, words) is not { } read) return null;
        if (!first) return read;
        // CR 603.2: the turn's history counts every spell and ability, of anybody or of you, so no narrower "first" is read.
        return read is { SpellOnly: false, AbilityOnly: false, Who: not TriggerPlayer.AnOpponent }
            ? read with { FirstEachTurn = true } : null;
    }

    // "a spell or ability an opponent controls": what it is, and then whose.
    private static TriggerDef.BecomesTarget? By(TriggerDef.BecomesTarget watched, string words)
    {
        var who = words.EndsWith(Opponent, StringComparison.Ordinal) ? TriggerPlayer.AnOpponent
            : words.EndsWith(You, StringComparison.Ordinal) ? TriggerPlayer.You : TriggerPlayer.APlayer;
        var kind = who switch
        {
            TriggerPlayer.AnOpponent => words[..^Opponent.Length],
            TriggerPlayer.You => words[..^You.Length],
            _ => words,
        };
        return kind switch
        {
            Spell => watched with { Who = who, SpellOnly = true },
            SpellOrAbility => watched with { Who = who },
            InstantOrSorcery => watched with { Who = who, SpellOnly = true, InstantOrSorcery = true },
            AuraSpell => watched with { Who = who, SpellOnly = true, AuraSpell = true },
            Ability => watched with { Who = who, AbilityOnly = true },
            _ => null,
        };
    }

    public string Render(TriggerDef.BecomesTarget node, IRenderer renderer) =>
        (node.SaysWhen ? When : Prefix) + WordsOf(node);

    internal static string WordsOf(TriggerDef.BecomesTarget node)
    {
        var controller = node.Who switch
        {
            TriggerPlayer.You => You,
            TriggerPlayer.AnOpponent => Opponent,
            _ => "",
        };
        var kind = node.InstantOrSorcery ? InstantOrSorcery : node.AuraSpell ? AuraSpell : node.AbilityOnly ? Ability
            : node.SpellOnly ? Spell : SpellOrAbility;
        if (node.EnchantedCreature) return EnchantedCreature + Verb + kind;
        if (node.PrintedReference is { } self)
            return self + Verb + kind + controller + (node.FirstEachTurn ? First : "");
        var subject = node.Players switch
        {
            TriggerPlayer.You => YouOrYours,
            TriggerPlayer.APlayer => PlayerOrPermanent,
            _ => PermanentPhrase.Print(new(node.What, node.Whose, node.Another), either: true, atAttack: true)
                ?? throw new InvalidOperationException("The permanent has no printed targeting phrase."),
        };
        return subject + Verb + kind + controller;
    }
}
