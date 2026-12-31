using Majik.Core.CardData;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>A fixed land animation with the exact quoted self-attack counter trigger.</summary>
public sealed class LandAnimationAttackCounterFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "land-animation-attack-counter";
    private const string Quote = " with \"Whenever this creature attacks, put a +1/+1 counter on it.\"";
    private const string Retention = AnimateArtifactEffectFamily.LandRetention + ".";
    private const string AfterQuote = " It's still a land.";

    internal static readonly TriggeredAbilityDef CounterAttack = new(new TriggerDef.AttacksSelf(),
        new EffectDef.PutCounters(new Affected.ThisObject(), CounterType.PlusOnePlusOne, 1));

    public LandAnimationAttackCounterFamily() : base(FamilyName,
        "CR 113.2c", "CR 400.7", "CR 508.3a", "CR 613.1f", "CR 514.2") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348823767" };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed.Face is not null || !LineText.IsA(card, "Land")
            || !text.EndsWith(Quote + AfterQuote, StringComparison.Ordinal))
            return null;
        var plain = text[..^(Quote.Length + AfterQuote.Length)] + Retention;
        // The original occurrence owns the scope. The body without its quote is a syntax fragment.
        return ReadPlain(plain) is not null ? new LineReading(FamilyName, plain[..^1]) : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        FrameOf(reading) is { } plain ? Render(plain) : null;

    public override string Cite(LineReading reading) => base.Cite(reading).Replace(',', '+');

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) =>
        base.UnciteCore(citation.Replace('+', ','), card);

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        FrameOf(reading) is { } plain ? Seq.Of<AbilityDef>(WithEffect(plain,
            new EffectDef.Sequence(Seq.Of<EffectDef>(plain.Effect, new EffectDef.GrantQuotedThisTurn(CounterAttack, new Affected.ThisObject()))))) : null;

    private static ActivatedAbilityDef? FrameOf(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null } ? ReadPlain(reading.Parameters + ".") : null;

    private static ActivatedAbilityDef? ReadPlain(string plain) =>
        // The quote follows the body, so only the duration-first order has a game.
        LandAnimationFamily.ReadFrame(null, plain)
            is { Effect: EffectDef.AnimateSelf { Keywords.Count: 0, DurationLast: false, AllCreatureTypes: false } } frame
            ? frame : null;

    private static string Render(ActivatedAbilityDef plain) =>
        FixedAnimationFamily.Render(plain)[..^Retention.Length] + Quote + AfterQuote;

    private static (ActivatedAbilityDef Plain, EffectDef.GrantQuotedThisTurn Grant)? ReadAbility(AbilityDef ability)
    {
        if (ability is not ActivatedAbilityDef
            { CostsLess: null, Effect: EffectDef.Sequence { Steps: [EffectDef.AnimateSelf body, EffectDef.GrantQuotedThisTurn grant] } } frame
            || grant.Ability != CounterAttack)
            return null;
        var plain = WithEffect(frame, body);
        return ReadPlain(FixedAnimationFamily.Render(plain)) == plain ? (plain, grant) : null;
    }

    private static ActivatedAbilityDef WithEffect(ActivatedAbilityDef frame, EffectDef effect) =>
        new(frame.Costs, frame.Targets, effect, frame.Timing, frame.FlavorWord)
        {
            Boast = frame.Boast, MaxSpeed = frame.MaxSpeed, ActivatedFrom = frame.ActivatedFrom,
        };

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ReadAbility(ability) is { } read ? Render(read.Plain) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ReadAbility(ability) is not { } read) return null;
        var writer = new DefinitionSourceWriter(cardName);
        if (read.Grant.SourceIn(writer) is not { } source) return null;
        var call = FixedAnimationFamily.Write(read.Plain, source);
        return call with { Namespaces = [.. call.Namespaces, .. writer.Namespaces] };
    }
}
