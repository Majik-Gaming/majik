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
    private const string Opponent = " an opponent controls";
    private const string You = " you control";
    private const string First = " for the first time each turn";
    private const string EnchantedCreature = "enchanted creature";
    private const string YouOrYours = "you and/or at least one permanent you control";
    private const string PlayerOrPermanent = "a player or permanent";

    public string Id => "trigger.becomes-target";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.BecomesTarget);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 115.7", "CR 601.2c", "CR 603.2c", "CR 603.3a", "CR 113.1", "CR 205.2a");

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
        {
            if (prefix == When)
                return by switch
                {
                    Spell => new(ObjectFilter.Any, subject, TriggerPlayer.APlayer, SpellOnly: true) { SaysWhen = true },
                    SpellOrAbility => new(ObjectFilter.Any, subject, TriggerPlayer.APlayer) { SaysWhen = true },
                    _ => null,
                };
            return by switch
            {
                SpellOrAbility + You + First => new(ObjectFilter.Any, subject, TriggerPlayer.You, FirstEachTurn: true),
                SpellOrAbility + First => new(ObjectFilter.Any, subject, TriggerPlayer.APlayer, FirstEachTurn: true),
                Spell + Opponent => new(ObjectFilter.Any, subject, SpellOnly: true),
                _ => null,
            };
        }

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
        if (node.EnchantedCreature) return EnchantedCreature + Verb + (node.SpellOnly ? Spell : SpellOrAbility);
        if (node.PrintedReference is { } self)
            return self + Verb + (node.SpellOnly ? Spell : SpellOrAbility) + controller + (node.FirstEachTurn ? First : "");
        var subject = node.Players switch
        {
            TriggerPlayer.You => YouOrYours,
            TriggerPlayer.APlayer => PlayerOrPermanent,
            _ => PermanentPhrase.Print(new(node.What, node.Whose, node.Another), either: true, atAttack: true)
                ?? throw new InvalidOperationException("The permanent has no printed targeting phrase."),
        };
        var kind = node.InstantOrSorcery ? InstantOrSorcery : node.AbilityOnly ? Ability : node.SpellOnly ? Spell : SpellOrAbility;
        return subject + Verb + kind + controller;
    }
}
