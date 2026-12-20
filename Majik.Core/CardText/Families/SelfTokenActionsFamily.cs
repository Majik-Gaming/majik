using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>A permanent's own entry creates two 2/2 green Cat creature tokens together, or its declared attack
/// makes one copy of a controlled token (CR 111.4, 508.3a, 603.3d, 608.2b, 701.7a, 707.2).</summary>
public sealed class SelfTokenActionsFamily()
    : WholeLineFamily(FamilyName, "CR 111.4", "CR 508.3a", "CR 603.3d", "CR 608.2b", "CR 701.7a", "CR 707.2"),
        IAbilitySourceWriter
{
    public const string FamilyName = "self-token-actions";
    private const string Entry = "enters;";
    private const string AttackCopy = "attacks-copy-controlled-token";
    private const string Copy = "create a token that's a copy of target token you control";
    private const string Delimiter = ", ";

    private static readonly EffectDef.CreateCreatureTokens CatPair = new(QuantityDef.Of(2), 2, 2,
        ManaColor.Green, Seq.Of(CardSubtype.Cat), default);
    private static readonly TargetSpec CopyTarget = TargetPhraseFamily.Describe(new TargetSpec(
        Selector.Permanents(ObjectFilter.Token & ObjectFilter.YouControl), 1, 1, new TargetRules()));
    private static readonly EffectDef.CreateTokenCopy CopyEffect = new(new Affected.Target(0));

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is not { Faces.Count: 0, Layout: null or "normal" } || !text.StartsWith("When", StringComparison.Ordinal)
            || !(text.Contains(", create two ", StringComparison.Ordinal) || text.Contains(Copy, StringComparison.Ordinal))) return null;
        var bare = LineText.Bare(text);
        if (!bare.EndsWith('.') || !LineText.HasOneFace(card) || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")
            || LineText.UnconditionalParagraph(card, bare) is not { Face: null }) return null;

        var comma = bare.IndexOf(Delimiter, StringComparison.Ordinal);
        while (comma >= 0)
        {
            var head = Grammar.Engine.Start(card).Read<TriggerDef>(NodeKind.Trigger, new Phrase(bare[..comma], card));
            var body = bare[(comma + Delimiter.Length)..^1];
            var reading = head switch
            {
                TriggerDef.EntersSelf { PrintedReference: { } self } => new LineReading(Name, Entry + body, self),
                TriggerDef.AttacksSelf { While: null, PrintedReference: { } self } when body == Copy =>
                    new LineReading(Name, AttackCopy, self),
                _ => null,
            };
            if (reading is not null && PrintLine(reading) == bare) return reading;
            comma = bare.IndexOf(Delimiter, comma + Delimiter.Length, StringComparison.Ordinal);
        }
        return null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (Frame(reading) is not { } frame || BodyOf(frame) is not { } body) return null;
        return $"{Grammar.Engine.Start().Render(NodeKind.Trigger, frame.When)}{Delimiter}{body}.";
    }

    private static TriggeredAbilityDef? Frame(LineReading reading)
    {
        if (reading is not { Family: FamilyName, Self: { Length: > 0 } self, Rest: null }) return null;
        if (reading.Parameters == AttackCopy)
            return new(new TriggerDef.AttacksSelf(self), CopyEffect, Seq.Of(CopyTarget));
        if (!reading.Parameters.StartsWith(Entry, StringComparison.Ordinal)) return null;
        var renderer = Grammar.Engine.Start();
        var body = reading.Parameters[Entry.Length..];
        return renderer.Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, new Phrase(body)) == CatPair
            && renderer.Render(NodeKind.Effect, CatPair) == body ? new(new TriggerDef.EntersSelf(self), CatPair) : null;
    }

    private static string? BodyOf(TriggeredAbilityDef frame)
    {
        if (frame.Optional || frame.If is not null || frame.Word is not null) return null;
        if (frame is { When: TriggerDef.EntersSelf { PrintedReference: not null }, Targets.Count: 0 } && frame.Effect == CatPair)
            return Grammar.Engine.Start().Render(NodeKind.Effect, CatPair);
        return frame is { When: TriggerDef.AttacksSelf { While: null, PrintedReference: not null }, Targets: [var target] }
            && frame.Effect == CopyEffect && target == CopyTarget ? Copy : null;
    }

    public override LineReading? Uncite(string citation, CardEntity? card = null) => card is not null
        && ReadDistinctPrintedLines(card).Where(reading => Cite(reading) == citation).ToArray() is [var match]
        ? match : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Frame(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TriggeredAbilityDef frame || BodyOf(frame) is null) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return TriggeredLineFamily.SourceOf(frame, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces]) : null;
    }
}
