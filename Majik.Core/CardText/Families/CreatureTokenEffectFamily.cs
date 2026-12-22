using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>One to four creature tokens with identical printed characteristics (CR 111.2, 111.3, 701.7a).</summary>
public sealed partial class CreatureTokenEffectFamily : INodeFamily<EffectDef.CreateCreatureTokens>
{
    [GeneratedRegex(@"\A[Cc]reate (?<count>a|two|three|four) (?<power>0|[1-9][0-9]*)/(?<toughness>[1-9][0-9]*) (?<color>white|blue|black|red|green) (?<subtypes>[A-Z][A-Za-z]*(?: [A-Z][A-Za-z]*)?) creature token(?<plural>s)?(?: with (?<keyword>flying|reach|defender))?\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex Printed();

    public string Id => "effect.create-creature-token";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.CreateCreatureTokens);

    public FamilyInfo Info { get; } = new()
    {
        Item = "Majik-Gaming/majik#6546",
        Rules = ["CR 111.2", "CR 111.3", "CR 614.16", "CR 701.7a"],
        // The enclosing whole-line family's games prove the effect and its entry conditions together.
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.CreateCreatureTokens? Read(Phrase phrase, IGrammar grammar)
    {
        if (!phrase.Text.StartsWith("create ", StringComparison.Ordinal)
            && !phrase.Text.StartsWith("Create ", StringComparison.Ordinal)) return null;
        // CR 111.3: the words in quotes are an ability the token is created with.
        var split = QuotedAbility.TrySplit(phrase.Text, out var head, out var join, out var quoted);
        var match = Printed().Match(split ? head : phrase.Text);
        // "with flying and", or "with" alone when no keyword is printed.
        if (!match.Success || split && match.Groups["keyword"].Success != (join == "and")) return null;
        var count = match.Groups["count"].Value switch { "two" => 2, "three" => 3, "four" => 4, _ => 1 };
        if ((count > 1) != match.Groups["plural"].Success
            || !int.TryParse(match.Groups["power"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var power)
            || !int.TryParse(match.Groups["toughness"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var toughness)
            || Subtypes(match.Groups["subtypes"].Value) is not { } subtypes) return null;

        var color = Enum.Parse<ManaColor>(match.Groups["color"].Value, ignoreCase: true);
        Seq<string> keywords = default;
        if (match.Groups["keyword"] is { Success: true } keyword)
        {
            if (grammar.Read<AbilityDef.Keyword>(NodeKind.Keyword, new Phrase(keyword.Value, phrase.Card)) is not { } read) return null;
            keywords = Seq.Of(read.Name);
        }

        Seq<FrameDef> abilities = default;
        if (split)
        {
            if (QuotedAbility.Read(quoted, subtypes) is not { } frame || !IsTokenAbility(frame)) return null;
            abilities = Seq.Of(frame);
        }

        var token = new EffectDef.CreateCreatureTokens(QuantityDef.Of(count), power, toughness, color,
            subtypes, keywords) { Abilities = abilities };
        return CanWrite(token) ? token : null;
    }

    // Each word is one creature type that prints back, so "Time Lord" is never read as two (CR 205.3m).
    private static Seq<CardSubtype>? Subtypes(string words)
    {
        var read = new List<CardSubtype>(2);
        foreach (var word in words.Split(' '))
        {
            if (CreatureTypes.ToSubtype(word) is not { } subtype || !CreatureTypes.IsCreatureType(subtype)
                || subtype.ToString() != word || read.Contains(subtype)) return null;
            read.Add(subtype);
        }

        return Seq.Of([.. read]);
    }

    internal static bool IsFixedSingle(EffectDef.CreateCreatureTokens node) =>
        node.Count is QuantityDef.Fixed { Value: 1 } && IsFixedWithOptionalFlying(node);

    /// <summary>A fixed token of one subtype with no ability in quotes: what the games of the older token readers prove.</summary>
    internal static bool IsFixedWithOptionalFlying(EffectDef.CreateCreatureTokens node) =>
        node is { Count: QuantityDef.Fixed { Value: 1 or 2 }, Subtypes.Count: 1, Keywords: [] or ["Flying"], Abilities.Count: 0 }
        && CanWrite(node);

    /// <summary>The one ability in quotes a token can be written with: "{cost}: This token gets +P/+T until end of turn."
    /// (CR 602.1, 514.2).</summary>
    internal static bool IsTokenActivation(FrameDef frame) => frame is ActivatedAbilityDef activated
        && PumpUntilEndOfTurnFamily.Activation.Of(activated) is { Limited: false, Self: { } self }
        && string.Equals(self, "this token", StringComparison.OrdinalIgnoreCase);

    /// <summary>The abilities a token can be written with: its fixed self-pump activation, or "When this token dies, create
    /// [a token]." whose token has at most that activation (CR 603.6c, 700.4), so a quote is at most two levels deep.</summary>
    internal static bool IsTokenAbility(FrameDef frame) => IsTokenActivation(frame) || frame is TriggeredAbilityDef
    {
        When: TriggerDef.DiesSelf { PrintedReference: { } self },
        Effect: EffectDef.CreateCreatureTokens { Count: QuantityDef.Fixed { Value: 1 } } made,
        FunctionsIn: ZoneType.Battlefield, If: null, Optional: false, Word: null, Targets.Count: 0,
    } && string.Equals(self, "this token", StringComparison.OrdinalIgnoreCase)
        && (made.Abilities.Count == 0 || IsTokenActivation(made.Abilities[0])) && CanWrite(made);

    internal static bool IsFixedReachSpider(EffectDef.CreateCreatureTokens node) => node is
    {
        Count: QuantityDef.Fixed { Value: 1 }, Power: 1, Toughness: 2, Color: ManaColor.Green,
        Subtypes: [CardSubtype.Spider], Keywords: ["Reach"], Abilities.Count: 0,
    };

    internal static bool CanWrite(EffectDef.CreateCreatureTokens node) => node is
    {
        Power: >= 0,
        Toughness: > 0,
        Color: ManaColor.White or ManaColor.Blue or ManaColor.Black or ManaColor.Red or ManaColor.Green,
        Subtypes: [_] or [_, _],
    } && node.Subtypes.All(CreatureTypes.IsCreatureType) && node.Subtypes.Distinct().Count() == node.Subtypes.Count
        && (IsFixedReachSpider(node) || node is
        { Count: QuantityDef.Fixed { Value: >= 1 and <= 4 }, Keywords: [] or ["Flying"] or ["Defender"] }
        or { Count: QuantityDef.CreaturesAttackingYou, Keywords: ["Reach"], Abilities.Count: 0 })
        && (node.Abilities.Count == 0 || IsTokenAbility(node.Abilities[0]));

    public string Render(EffectDef.CreateCreatureTokens node, IRenderer renderer)
    {
        if (node.Count is not QuantityDef.Fixed { Value: var count } || !CanWrite(node))
            throw new InvalidOperationException($"{Id} does not write {node}.");
        var number = count switch { 2 => "two", 3 => "three", 4 => "four", _ => "a" };
        var keyword = node.Keywords.Count == 0 ? "" : " with " + renderer.Render(NodeKind.Keyword, new AbilityDef.Keyword(node.Keywords[0]));
        var ability = node.Abilities.Count == 0 ? ""
            : $" {(keyword.Length == 0 ? "with" : "and")} \"{QuotedAbility.Render(node.Abilities[0], node.Subtypes)}\"";
        return $"create {number} {DefinitionLiterals.Number(node.Power)}/{DefinitionLiterals.Number(node.Toughness)} "
            + $"{SliceInfo.Lower(node.Color.ToString())} {string.Join(' ', node.Subtypes)} creature token{(count > 1 ? "s" : "")}{keyword}{ability}";
    }
}
