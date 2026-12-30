using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A proved loyalty line of a one-face planeswalker (CR 606). Every other printed line must have a whole-line reader,
/// so the games can play the whole generated definition. The citation records the signed change and the instruction.
/// </summary>
public sealed class LoyaltyLineFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "loyalty";

    public LoyaltyLineFamily() : base(FamilyName, "CR 111.2", "CR 111.3", "CR 602.2b", "CR 606.1", "CR 606.3",
        "CR 606.4", "CR 606.6", "CR 707.2") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350773634",
        Form = ProofForm.Scenarios,
    };

    protected override IReadOnlyList<string> RequiredWords { get; } = [": "];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed.Face is not null || card.Faces.Count != 0 || !LineText.HasOneFace(card)
            || card.Layout is not (null or "normal") || !LineText.IsA(card, CardType.Planeswalker.ToString())) return null;
        if (FrameOf(printed.RecordText, card) is not { } frame) return null;
        // The other lines are asked last: this line is already this family's shape.
        foreach (var line in PrintedLines.Of(card))
        {
            if (line.Number == 0 || line.Number == printed.Number || FrameOf(line.RecordText, card) is not null) continue;
            if (!DefinitionGenerator.Readers.Any(f => f.GetType() != typeof(LoyaltyLineFamily) && f.Read(card, line) is not null))
                return null;
        }

        return new LineReading(Name, Parameters(frame), Self: frame.Effect.SelfWords);
    }

    // The frame of a line this family proves, or null.
    private static LoyaltyAbilityDef? FrameOf(string text, CardEntity card) =>
        text.IndexOf(": ", StringComparison.Ordinal) is > 0 and <= 4
        && Grammar.Engine.ReadAbilitySyntax<LoyaltyAbilityDef>(text, card, out _) is { } frame
        && IsProved(frame) && Render(frame) == text ? frame : null;

    private static bool IsProved(LoyaltyAbilityDef frame) => frame is
    {
        Targets.Count: 0, Effect: EffectDef.CreateCreatureTokens tokens,
    } && CreatureTokenEffectFamily.IsFixedSingle(tokens)
        || frame is
        {
            Targets.Count: 0,
            Effect: EffectDef.Sequence
            {
                Steps: [EffectDef.AddManaOfChosenColor, EffectDef.SpellsYouCastCannotBeCounteredThisTurn { Type: CardType.Creature }],
            },
        }
        || frame is
        {
            Targets.Count: 0,
            Effect: EffectDef.RepeatWhile { Action: EffectDef.Mill { Who: Drawers.You }, OnMatch: EffectDef.PutCounters },
        }
        || frame is
        {
            Targets.Count: 0,
            Effect: EffectDef.WhenYouDo { Action: EffectDef.SacrificeOne { Type: CardType.Creature, Optional: true } },
        }
        || frame is { Targets.Count: 0, Effect: EffectDef.LoseLife { Who: LifeLosers.EachOpponent } loss }
            && CountQuantityFamily.CountedWords(loss.Amount) == "the number of creature cards in your graveyard"
        || frame is { Targets.Count: 0, Effect: EffectDef.TakeFromOutsideTheGame { Optional: true, OrFaceUpExile: true, Quality: CostSpellFilter.Type { Value: CardType.Artifact } } }
        || frame is { Targets: [var artifact], Effect: EffectDef.AnimatePermanent animation }
            && ManaValueAnimationEffectFamily.Accepts(animation, artifact)
        || frame is { Effect: EffectDef.Fight { First: 0, Second: 1, MayFight: false } } && TargetedFightEffectFamily.Sources([.. frame.Targets]) is not null;

    private static string Render(LoyaltyAbilityDef frame) => Grammar.Engine.Start().Render(NodeKind.Ability, frame);

    private static string Parameters(LoyaltyAbilityDef frame)
    {
        var session = Grammar.Engine.Start();
        session.UseTargets([.. frame.Targets]);
        var words = LoyaltyFrameFamily.RenderEffect(session, frame.Effect);
        if (frame.Effect.SelfWords is { } self && words.LastIndexOf(" on " + self, StringComparison.Ordinal) is >= 0 and var at)
            words = string.Concat(words.AsSpan(0, at + " on ".Length), SelfReference.Mark,
                words.AsSpan(at + " on ".Length + self.Length));
        // Card records separate citations with commas.
        return $"{frame.Change.ToString(CultureInfo.InvariantCulture)};{SliceInfo.Lower(words).Replace(",", "%2C", StringComparison.Ordinal)}";
    }

    // The frame a citation's parameters stand for: only the canonical spelling, the one the reader writes.
    private LoyaltyAbilityDef? NodeOf(LineReading reading)
    {
        if (reading.Family != Name || reading.Rest is not null) return null;
        var parts = reading.Parameters.Split(';');
        if (parts.Length != 2
            || !int.TryParse(parts[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var change)) return null;
        // A citation names the kind of source even without a specific card from the pool.
        var host = new CardEntity { TypeLine = nameof(CardType.Planeswalker) };
        var session = Grammar.Engine.Start(host);
        var text = parts[1].Replace("%2C", ",", StringComparison.Ordinal);
        var phrase = new Phrase(text, host);
        if ((LoyaltyFrameFamily.ReadEffect(session, phrase)
                ?? LoyaltyFrameFamily.ReadManaThenUncounterable(session, phrase, text)) is not { } effect)
            return null;
        var frame = new LoyaltyAbilityDef(change, new Seq<TargetSpec>(session.Targets), effect);
        return IsProved(frame) && Parameters(frame) == reading.Parameters
            && (reading.Self is null || effect.SelfWords == SelfReference.Mark) ? frame : null;
    }

    protected override string? PrintLine(LineReading reading) => NodeOf(reading) is { } frame ? Render(frame) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        NodeOf(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    public override Seq<AbilityDef>? DefineOn(CardEntity card, LineReading reading) =>
        NodeOf(reading) is { } frame && reading.Self is { } self
            ? Grammar.Engine.ReadAbilitySyntax<LoyaltyAbilityDef>(
                Render(frame).Replace(SelfReference.Mark, self, StringComparison.Ordinal), card, out _) is { } actual
                    ? Seq.Of<AbilityDef>(actual) : null
            : Define(reading);

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not LoyaltyAbilityDef frame || !IsProved(frame)) return null;
        if (frame.Effect is EffectDef.Fight && TargetedFightEffectFamily.Sources([.. frame.Targets]) is var (mine, theirs))
            return AbilitySourceCall.Needing(
                $"WithAbility(new LoyaltyAbilityDef({DefinitionLiterals.Number(frame.Change)}, Seq.Of({mine}, {theirs}), "
                + "new EffectDef.Fight(0, 1)))", ["Majik.Core.Definitions", .. TargetedFightEffectFamily.SourceNamespaces]);
        var writer = new DefinitionSourceWriter(cardName);
        var targets = frame.Targets.Select((target, slot) => TargetSpecSource.TryWrite(target, writer, frame.Effect, slot)).ToArray();
        if (targets.Any(target => target is null) || frame.Effect.SourceIn(writer) is not { } effect) return null;
        var sequence = targets.Length == 0 ? "Seq<TargetSpec>.Empty" : $"Seq.Of({string.Join(", ", targets)})";
        return AbilitySourceCall.Needing(
            $"WithAbility(new LoyaltyAbilityDef({DefinitionLiterals.Number(frame.Change)}, {sequence}, {effect}))",
            [.. writer.Namespaces.Union(["Majik.Core.Definitions", "Majik.Core.Targeting"])]);
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is LoyaltyAbilityDef frame && IsProved(frame) ? Render(frame) : null;
}
