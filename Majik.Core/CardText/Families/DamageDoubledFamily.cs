using Majik.Core.Layers;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>CR 614.1a, 616.1. A standing replacement doubles an event described by the
/// damage source, its recipient, and whether the damage is combat damage.</summary>
public sealed partial class DamageDoubledFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "damage-doubled";
    protected override IReadOnlyList<string> RequiredWords { get; } = [" would deal ", " deals double that damage"];

    public DamageDoubledFamily() : base(FamilyName, "CR 120.1", "CR 608.2h", "CR 614.1a", "CR 616.1") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360724942" };

    [GeneratedRegex(@"\AIf (?<source>.+?) would deal (?<combat>combat )?damage(?<to> to .+?)?, (?<pronoun>it|that source) deals double that damage(?<repeat> to .+?)? instead\.\z")]
    private static partial Regex Shape();

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && LineText.HasOneFace(card) && !LineText.IsA(card, "Instant") && !LineText.IsA(card, "Sorcery")
            && Parse(text) is not null ? new(Name, text.Replace(',', '^')) : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: null, Rest: null } && Parse(reading.Parameters.Replace('^', ',')) is not null
            ? reading.Parameters.Replace('^', ',') : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => reading.Family == Name
        && Parse(reading.Parameters.Replace('^', ',')) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    private static DamageDoubledDef? Parse(string text)
    {
        var match = Shape().Match(text);
        if (!match.Success) return null;
        var whom = match.Groups["to"].Value;
        var repeat = match.Groups["repeat"].Value;
        var recipient = whom switch
        {
            "" or " to a permanent or player" => DoubledDamageRecipient.Any,
            " to an opponent" => DoubledDamageRecipient.Opponent,
            " to an opponent or a permanent an opponent controls" => DoubledDamageRecipient.OpponentOrTheirPermanent,
            " to you" => DoubledDamageRecipient.You,
            " to this creature" => DoubledDamageRecipient.ThisPermanent,
            " to a player" => DoubledDamageRecipient.Player,
            _ => (DoubledDamageRecipient?)null,
        };
        if (recipient is null || repeat.Length > 0 && repeat != (recipient switch
            {
                DoubledDamageRecipient.Opponent or DoubledDamageRecipient.Player => " to that player",
                DoubledDamageRecipient.OpponentOrTheirPermanent => " to that player or permanent",
                DoubledDamageRecipient.Any when whom.Length > 0 => " to that permanent or player",
                _ => whom,
            })) return null;

        var words = match.Groups["source"].Value;
        var combat = match.Groups["combat"].Success;
        return ReadSource(words) is { } source && TargetSpecSource.WriteFilter(source) is not null
            && (match.Groups["pronoun"].Value == "it" || words.Contains("source", StringComparison.Ordinal))
                ? new(source, recipient.Value, combat, SelfOnly: words == "this creature") : null;
    }

    // CR 109.2. A noun without "source" or "spell" names a permanent on the battlefield. Only a creature is judged that way
    // (DamageIntent.SourceIsCreature), so any other noun is refused rather than read as a source in every zone.
    private static ObjectFilter? ReadSource(string words)
    {
        const string you = " you control";
        if (words == "this creature") return ObjectFilter.Any;
        var yours = words.EndsWith(you, StringComparison.Ordinal);
        if (yours) words = words[..^you.Length];
        var noun = words switch
        {
            "a source" => ObjectFilter.Any,
            _ when words.EndsWith(" source", StringComparison.Ordinal) => ReadSubtypeSource(words),
            _ => ReadSpellSource(words) ?? (PermanentPhrase.Read(words) is
                { Whose: TriggerPlayer.APlayer, Another: false, What: ObjectFilter.HasCardType { Type: CardType.Creature } creature } ? creature : null),
        };
        if (noun is null || !DamageDoubledDef.Supports(noun)) return null;
        return yours ? noun & ObjectFilter.YouControl : noun;
    }

    private static ObjectFilter? ReadSubtypeSource(string words) =>
        PermanentNounFamily.ReadWords(words[..^" source".Length]) is ObjectFilter.HasCardSubtype subtype ? subtype : null;

    private static ObjectFilter? ReadSpellSource(string words)
    {
        if (words.Split(' ') is not ["a", var color, "instant", "or", "sorcery", "spell"]
            || !Enum.TryParse<ManaColor>(color, ignoreCase: true, out var mana)
            || mana is ManaColor.Generic or ManaColor.Colorless || mana.ToString().ToLowerInvariant() != color) return null;
        return ObjectFilter.Is(mana) & (ObjectFilter.Is(CardType.Instant) | ObjectFilter.Is(CardType.Sorcery));
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is DamageDoubledDef frame && TargetSpecSource.WriteFilter(frame.Sources) is { } filter
            ? AbilitySourceCall.Needing(
                $"WithAbility(new DamageDoubledDef({filter}, DoubledDamageRecipient.{frame.Recipients}, {(frame.CombatOnly ? "true" : "false")}, {(frame.SelfOnly ? "true" : "false")}))",
                "Majik.Core.Definitions", "Majik.Core.Targeting", "Majik.Core.Cards.Types", "Majik.Core.ValueObjects")
            : null;
}
