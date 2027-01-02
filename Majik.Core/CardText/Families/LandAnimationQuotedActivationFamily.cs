using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A fixed land animation whose creature has a quoted activated ability through cleanup (CR 113.2c, 602.1, 611.2c,
/// 613.1f): "{cost}: Until end of turn, this land becomes a ... creature with "[ability]" It's still a land.". Read when
/// the animation reads without the quote and the quote is an activated ability with no target that prints back exactly.
/// </summary>
public sealed class LandAnimationQuotedActivationFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "land-animation-quoted-activation";
    private const string With = " with \"";
    private const string Retention = AnimateArtifactEffectFamily.LandRetention + ".";
    private const string AfterQuote = "\" It's still a land.";

    public LandAnimationQuotedActivationFamily() : base(FamilyName,
        "CR 113.2c", "CR 400.7", "CR 602.1", "CR 611.2c", "CR 613.1f", "CR 514.2") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=362027400" };

    protected override IReadOnlyList<string> RequiredWords => [With, AfterQuote];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed.Face is not null || !LineText.IsA(card, "Land") || Split(text) is not var (plain, quote)
            || Frame(plain, quote) is null) return null;
        return new LineReading(FamilyName, $"{plain[..^1]};{quote}");
    }

    private static (string Plain, string Quote)? Split(string text)
    {
        if (!text.EndsWith(AfterQuote, StringComparison.Ordinal)) return null;
        var at = text.IndexOf(With, StringComparison.Ordinal);
        if (at < 0 || at + With.Length >= text.Length - AfterQuote.Length) return null;
        var quote = text[(at + With.Length)..^AfterQuote.Length];
        return quote.Contains('"', StringComparison.Ordinal) ? null : (text[..at] + Retention, quote);
    }

    // The quote follows the body, so only the duration-first order has a game.
    private static ActivatedAbilityDef? Frame(string plain, string quote)
    {
        if (LandAnimationFamily.ReadFrame(null, plain)
                is not { Effect: EffectDef.AnimateSelf { Keywords.Count: 0, DurationLast: false, AllCreatureTypes: false } animation } frame
            || ReadQuotedActivation(quote) is not ActivatedAbilityDef
                { Targets.Count: 0 } activation) return null;
        return WithEffect(frame, animation with { Grants = activation });
    }

    internal static FrameDef? ReadQuotedActivation(string quote)
    {
        var bearer = new CardEntity { Name = "", TypeLine = "Land Creature", OracleText = quote };
        if (QuotedAbility.Read(quote, bearer) is { } frame) return frame;
        return PrintedLines.Of(bearer) is [_, var line]
            && SimpleActivationFamily.ReadSharedFrame(bearer, line) is
                { Effect: EffectDef.SwitchPowerAndToughness { Who: Affected.ThisObject } } activation
            && StaticActivatedAbilityGrant.Words(activation) == quote ? activation : null;
    }

    private static ActivatedAbilityDef? FrameOf(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null }
        && reading.Parameters.Split(';', 2) is [var plain, var quote] ? Frame(plain + ".", quote) : null;

    protected override string? PrintLine(LineReading reading) =>
        FrameOf(reading) is { Effect: EffectDef.AnimateSelf { Grants: { } activation } animation } frame
            ? Render(WithEffect(frame, animation with { Grants = null }), activation) : null;

    private static string Render(ActivatedAbilityDef plain, ActivatedAbilityDef quoted) =>
        FixedAnimationFamily.Render(plain)[..^Retention.Length] + With + StaticActivatedAbilityGrant.Words(quoted) + AfterQuote;

    public override string Cite(LineReading reading) => base.Cite(reading).Replace(",", "%2C", StringComparison.Ordinal);

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) =>
        base.UnciteCore(citation.Replace("%2C", ",", StringComparison.Ordinal), card);

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        FrameOf(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    private static ActivatedAbilityDef WithEffect(ActivatedAbilityDef frame, EffectDef effect) =>
        new(frame.Costs, frame.Targets, effect, frame.Timing, frame.FlavorWord)
        {
            Boast = frame.Boast, MaxSpeed = frame.MaxSpeed, ActivatedFrom = frame.ActivatedFrom,
        };

    private static (ActivatedAbilityDef Plain, ActivatedAbilityDef Quoted)? ReadAbility(AbilityDef ability)
    {
        if (ability is not ActivatedAbilityDef
            { CostsLess: null, Effect: EffectDef.AnimateSelf { Grants: { } quoted } animation } frame) return null;
        var plain = WithEffect(frame, animation with { Grants = null });
        var words = FixedAnimationFamily.Render(plain);
        return Frame(words, StaticActivatedAbilityGrant.Words(quoted)) == frame ? (plain, quoted) : null;
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ReadAbility(ability) is { } read ? Render(read.Plain, read.Quoted) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ReadAbility(ability) is not { } read) return null;
        var writer = new DefinitionSourceWriter(cardName);
        if (ActivatedLineFamily.SourceOf(read.Quoted, writer) is not { } quoted) return null;
        var call = FixedAnimationFamily.Write(read.Plain, rider: null, grants: quoted);
        return call with { Namespaces = [.. call.Namespaces, .. writer.Namespaces] };
    }
}
