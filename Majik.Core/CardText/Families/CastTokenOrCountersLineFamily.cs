using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>Two independent cast triggers with fixed effects: a creature spell makes a Beast; a noncreature spell puts
/// counters on a creature the ability's controller controls. Each trigger goes above its spell (CR 601.2i, 603.3),
/// and an illegal sole target stops the counter trigger on resolution (CR 603.3d, 608.2b).</summary>
public sealed class CastTokenOrCountersLineFamily : WholeLineFamily, IAbilitySourceWriter
{
    internal const string FamilyName = "cast-token-or-counters";
    private const string Beast = "creature-beast";
    private const string Counters = "noncreature-counters";

    private static readonly TriggeredAbilityDef CreateBeast = new(
        new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.Type(CardType.Creature)),
        new EffectDef.CreateCreatureTokens(QuantityDef.Of(1), 3, 3, ManaColor.Green, Seq.Of(CardSubtype.Beast), default));

    private static readonly TriggeredAbilityDef PutCounters = new(
        new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.Except(new CostSpellFilter.Type(CardType.Creature))),
        new EffectDef.PutCounters(new Affected.Target(0), CounterType.PlusOnePlusOne, 3),
        Seq.Of(TargetPhraseFamily.Describe(new TargetSpec(
            Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl), 1, 1, new()))));

    public CastTokenOrCountersLineFamily() : base(FamilyName, "CR 601.2i", "CR 603.3a", "CR 603.3d", "CR 608.2b", "CR 111.3", "CR 122.6") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349284762" };

    internal static bool MayRead(string text) =>
        text.StartsWith("Whenever you cast a creature spell, create ", StringComparison.Ordinal)
        || text.StartsWith("Whenever you cast a noncreature spell, put ", StringComparison.Ordinal);

    internal static bool IsNoncreatureCounters(TriggeredAbilityDef frame) => frame == PutCounters;

    internal static bool IsCreatureBeast(TriggeredAbilityDef frame) => frame == CreateBeast;

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (!MayRead(text) || printed.Face is not null || card.Faces.Count != 0 || !LineText.HasOneFace(card)) return null;
        return Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(text, card, out _) is { } frame
            && PartitionOf(frame) is { } partition && Print(frame) == text
            ? new LineReading(Name, partition) : null;
    }

    private static string? PartitionOf(TriggeredAbilityDef frame) =>
        frame == CreateBeast ? Beast : IsNoncreatureCounters(frame) ? Counters : null;

    internal static TriggeredAbilityDef? Frame(LineReading reading) => reading switch
    {
        { Family: FamilyName, Parameters: Beast, Self: null, Rest: null } => CreateBeast,
        { Family: FamilyName, Parameters: Counters, Self: null, Rest: null } => PutCounters,
        _ => null,
    };

    private static string Print(TriggeredAbilityDef frame) => Grammar.Engine.Start().Render(NodeKind.Ability, frame);

    protected override string? PrintLine(LineReading reading) => Frame(reading) is { } frame ? Print(frame) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Frame(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is TriggeredAbilityDef frame && PartitionOf(frame) is not null ? Print(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TriggeredAbilityDef frame || PartitionOf(frame) is null) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return TriggeredLineFamily.SourceOf(frame, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces])
            : null;
    }
}
