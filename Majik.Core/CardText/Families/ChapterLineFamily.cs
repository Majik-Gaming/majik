using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A whole chapter line (<see cref="ChapterFrameFamily"/>) of a one-face Saga that is no creature, whose effect has a game
/// in a chapter: one or two fixed creature tokens, plain or flying (CR 111.2, 714.2). Another effect joins
/// <see cref="IsProved"/> only with such a game. A card the hand-written chapter bodies drive is not read
/// (<see cref="SagaBinder.LegacyBodyNames"/>): its chapters are not what this reading says. The parameters are the
/// chapter numbers joined by "+" (a citation parameter holds no comma) and the effect, such as
/// "I+II;create a 1/1 white Soldier creature token".
/// </summary>
public sealed class ChapterLineFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "chapter";

    public ChapterLineFamily() : base(FamilyName, "CR 111.2", "CR 111.3", "CR 707.2", "CR 714.2", "CR 714.2c",
        "CR 714.3", "CR 714.4") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348736817",
        Form = ProofForm.Scenarios,
    };

    protected override bool ReadsChapters => true;

    /// <summary>No pool Saga has every chapter read yet, so no game of a card plays a line. The first pool card that does makes the claim guard ask for this to go.</summary>
    public override bool ClaimsNoCardYet => true;

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed.Face is not null || !IsEnchantmentSaga(card)
            || SagaBinder.LegacyBodyNames.Contains(card.Name)) return null;
        return Grammar.Engine.ReadAbilitySyntax<ChapterDef>(printed.RecordText, card, out _) is { } frame
            && IsProved(frame) && Render(frame) == printed.RecordText
            ? new LineReading(Name, Parameters(frame)) : null;
    }

    // A Saga of its one face that is not a creature (the creature Sagas come later).
    internal static bool IsEnchantmentSaga(CardEntity card) =>
        card.Layout == "saga" && card.Faces.Count == 0 && LineText.HasOneFace(card)
        && LineText.IsA(card, CardType.Enchantment.ToString()) && !LineText.IsA(card, CardType.Creature.ToString());

    /// <summary>The effect nodes this family claims. A node joins only with a real game of it in a chapter.</summary>
    private static bool IsProved(ChapterDef frame) => frame is
    {
        Targets.Count: 0, Effect: EffectDef.CreateCreatureTokens tokens,
    } && CreatureTokenEffectFamily.IsFixedWithOptionalFlying(tokens);

    private static string Render(ChapterDef frame) => Grammar.Engine.Start().Render(NodeKind.Ability, frame);

    private static string Parameters(ChapterDef frame) =>
        $"{ChapterDef.LabelOf(frame.Chapters).Replace(", ", "+", StringComparison.Ordinal)};"
        + Grammar.Engine.Start().Render(NodeKind.Effect, frame.Effect!);

    // The frame a citation's parameters stand for: only the canonical spelling, the one the reader writes.
    private ChapterDef? NodeOf(LineReading reading)
    {
        if (reading.Family != Name || reading.Self is not null || reading.Rest is not null) return null;
        var parts = reading.Parameters.Split(';');
        if (parts.Length != 2 || ChapterDef.TryNumbersOf(parts[0].Replace("+", ", ", StringComparison.Ordinal)) is not { } chapters
            || Grammar.Engine.Start().Read<EffectDef>(NodeKind.Effect, new Phrase(parts[1], null)) is not { } effect) return null;
        var frame = new ChapterDef(chapters, "chapter", effect);
        if (!IsProved(frame) || Parameters(frame) != reading.Parameters) return null;
        return new ChapterDef(chapters, Render(frame), effect);
    }

    protected override string? PrintLine(LineReading reading) => NodeOf(reading)?.Text;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        NodeOf(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not ChapterDef frame || !IsProved(frame)) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return ((EffectDef.CreateCreatureTokens)frame.Effect!).SourceIn(writer) is { } effect
            ? AbilitySourceCall.Needing(
                $"WithAbility(new ChapterDef(Seq.Of({string.Join(", ", frame.Chapters.Select(n => DefinitionLiterals.Number(n)))}), "
                    + $"{DefinitionLiterals.Literal(frame.Text)}, {effect}))",
                [.. writer.Namespaces.Union(["Majik.Core.Definitions"])])
            : null;
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ChapterDef frame && IsProved(frame) ? Render(frame) : null;
}
