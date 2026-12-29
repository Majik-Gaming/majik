using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Tokens;

namespace Majik.Core.CardText.Families;

/// <summary>Standing replacements that multiply a creation or make additional tokens alongside it (CR 614.16).</summary>
public sealed partial class TokenCreationReplacementFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "token-creation-replacement";
    private const string EffectPrefix = "If an effect would create one or more ";
    private const string PassivePrefix = "If one or more ";
    private const string ActivePrefix = "If you would create one or more ";
    private const string Yours = " would be created under your control, ";
    private const string Any = " would be created, ";
    private const string Plus = "those tokens plus ";
    private const string Additional = " additional ";
    private const string PerToken = "that many ";

    public TokenCreationReplacementFamily() : base(FamilyName, "CR 614.5", "CR 614.16", "CR 616.1") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360776295" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [" would ", "tokens", "instead"];

    [GeneratedRegex(@"^(?<factor>twice|three times) that many of those tokens", RegexOptions.CultureInvariant)]
    private static partial Regex Factor();

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery") || Read(text) is null
            ? null : new(FamilyName, text);

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Read(reading.Parameters) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    protected override string? PrintLine(LineReading reading) =>
        Read(reading.Parameters) is { } frame ? Print(frame) : null;

    // The card record uses commas to separate proof citations.
    public override string Cite(LineReading reading) => base.Cite(reading).Replace(",", "%2C", StringComparison.Ordinal);

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) =>
        base.UnciteCore(citation.Replace("%2C", ",", StringComparison.Ordinal), card);

    private static TokenCreationReplacementDef? Read(string text)
    {
        var wording = text.StartsWith(EffectPrefix, StringComparison.Ordinal) ? TokenCreationWording.EffectUnderYourControl
            : text.StartsWith(ActivePrefix, StringComparison.Ordinal) ? TokenCreationWording.YouWouldCreate
            : text.StartsWith(PassivePrefix, StringComparison.Ordinal) ? TokenCreationWording.UnderYourControl
            : (TokenCreationWording?)null;
        if (wording is null) return null;
        var start = wording == TokenCreationWording.EffectUnderYourControl ? EffectPrefix.Length
            : wording == TokenCreationWording.YouWouldCreate ? ActivePrefix.Length : PassivePrefix.Length;
        var join = wording == TokenCreationWording.EffectUnderYourControl ? " under your control, it creates "
            : wording == TokenCreationWording.YouWouldCreate ? ", instead create " : Yours;
        var at = text.IndexOf(join, start, StringComparison.Ordinal);
        if (at < 0 && wording == TokenCreationWording.UnderYourControl)
        {
            wording = TokenCreationWording.AnyPlayer;
            join = Any;
            at = text.IndexOf(join, start, StringComparison.Ordinal);
        }
        if (at < 0) return null;
        var noun = text[start..at];
        if (!noun.EndsWith("tokens", StringComparison.Ordinal)) return null;
        CardType? type = null;
        PredefinedToken? kind = null;
        if (noun != "tokens")
        {
            var modifier = noun[..^" tokens".Length];
            type = modifier switch { "creature" => CardType.Creature, "artifact" => CardType.Artifact, _ => null };
            if (type is null && (kind = PredefinedToken.All.FirstOrDefault(t => t.Name == modifier)) is null) return null;
        }
        var result = text[(at + join.Length)..];
        var ending = wording == TokenCreationWording.EffectUnderYourControl ? " instead."
            : wording == TokenCreationWording.YouWouldCreate ? "." : " are created instead.";
        if (!result.EndsWith(ending, StringComparison.Ordinal)) return null;
        result = result[..^ending.Length];
        if (Factor().Match(result) is { Success: true } factor && factor.Length == result.Length)
            return new(wording.Value, factor.Groups["factor"].Value == "twice" ? 2 : 3, type, kind);
        if (!result.StartsWith(Plus, StringComparison.Ordinal)) return null;
        var clause = result[Plus.Length..];
        var perToken = clause.StartsWith(PerToken, StringComparison.Ordinal);
        var additional = clause.Contains(Additional, StringComparison.Ordinal);
        var words = perToken ? ToSingle(clause[PerToken.Length..])
            : additional ? WithoutAdditional(clause) : clause;
        var session = Grammar.Engine.Start();
        var phrase = new Phrase("create " + words, null);
        var extra = (EffectDef?)session.Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, phrase)
            ?? session.Read<EffectDef.CreatePredefinedTokens>(NodeKind.Effect, phrase);
        if (extra is not (EffectDef.CreateCreatureTokens { Count: QuantityDef.Fixed { Value: 1 } }
            or EffectDef.CreatePredefinedTokens { Count: QuantityDef.Fixed { Value: 1 } })
            || !EffectDef.CreateTokensTogether.Supports(extra)) return null;
        var frame = new TokenCreationReplacementDef(wording.Value, Type: type, Kind: kind,
            Extra: extra, PerMatchingToken: perToken, AdditionalWord: additional);
        return Print(frame) == text ? frame : null;
    }

    private static string WithoutAdditional(string clause)
    {
        var start = clause.IndexOf(Additional, StringComparison.Ordinal) + Additional.Length;
        var noun = clause[start..];
        return SliceInfo.Article(noun) + " " + noun;
    }

    private static string ToSingle(string clause)
    {
        var at = clause.IndexOf(" tokens", StringComparison.Ordinal);
        return at < 0 ? clause : SliceInfo.Article(clause) + " " + clause.Remove(at + " token".Length, 1);
    }

    private static string? Print(TokenCreationReplacementDef frame)
    {
        var qualifier = frame.Kind is { } kind ? kind.Name + " "
            : frame.Type is { } type ? type.ToString().ToLowerInvariant() + " " : "";
        var noun = qualifier + "tokens";
        var (prefix, ending) = frame.Wording switch
        {
            TokenCreationWording.EffectUnderYourControl => (EffectPrefix + noun + " under your control, it creates ", " instead."),
            TokenCreationWording.UnderYourControl => (PassivePrefix + noun + Yours, " are created instead."),
            TokenCreationWording.AnyPlayer => (PassivePrefix + noun + Any, " are created instead."),
            _ => (ActivePrefix + noun + ", instead create ", "."),
        };
        if (frame.Extra is null)
            return frame.Multiplier switch
            {
                2 => prefix + "twice that many of those tokens" + ending,
                3 => prefix + "three times that many of those tokens" + ending,
                _ => null,
            };
        var clause = Grammar.Engine.Start().Render(NodeKind.Effect, frame.Extra)["create ".Length..];
        if (frame.PerMatchingToken)
        {
            var body = clause[(clause.IndexOf(' ') + 1)..];
            var at = body.IndexOf(" token", StringComparison.Ordinal);
            if (at < 0) return null;
            clause = PerToken + body.Insert(at + " token".Length, "s");
        }
        else if (frame.AdditionalWord)
            clause = "an" + Additional + clause[(clause.IndexOf(' ') + 1)..];
        return prefix + Plus + clause + ending;
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TokenCreationReplacementDef frame || Print(frame) is null) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return frame.SourceIn(writer) is { } code ? new($"WithAbility({code})", [.. writer.Namespaces]) : null;
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is TokenCreationReplacementDef frame ? Print(frame) : null;
}
