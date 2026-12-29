using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A group of creatures has evolve (CR 611.3a, 613.1f, 702.100d). Each grant supplies its own ability.</summary>
public sealed class GroupEvolveGrantFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "group-evolve-grant";
    private const string Grant = " have evolve.";
    private const string Dash = " — ";

    public GroupEvolveGrantFamily() : base(FamilyName, "CR 207.2", "CR 611.3a", "CR 613.1f", "CR 702.100d") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352462103" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [Grant];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")) return null;
        var bare = LineText.Bare(text);
        if (!bare.EndsWith(Grant, StringComparison.Ordinal)) return null;
        var head = bare[..^Grant.Length];
        var dash = head.IndexOf(Dash, StringComparison.Ordinal);
        var label = dash < 0 ? null : head[..dash];
        if (label is not null && TriggeredFrameFamily.IsRestrictingWord(label)) return null;
        var group = dash < 0 ? head : head[(dash + Dash.Length)..];
        var reading = new LineReading(Name, group, Rest: label);
        return PrintLine(reading) == bare ? reading : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        reading.Self is null && AffectedGroupFamily.ReadDeclarationGroup(reading.Parameters) is not null
            ? (reading.Rest is { } label ? label + Dash : "") + reading.Parameters + Grant : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && PrintLine(reading) is not null
        && AffectedGroupFamily.ReadDeclarationGroup(reading.Parameters) is { } group
            ? Seq.Of<AbilityDef>(new AbilityDef.Static(ContinuousEffectDef.Of(group,
                new LayerPart.Abilities(AbilityChange.AddKeywords(Evolve.Keyword))))) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is AbilityDef.Static { CharacteristicDefining: false, FunctionsIn: null, Effect:
        {
            Affects: ZoneSelector group,
            Parts: [LayerPart.Abilities { Change: AbilityChange.AddAbilities { Added: [AbilityDef.Keyword { Name: Evolve.Keyword, Value: null }] } }],
        } } grant && group == Selector.Permanents(group.Filter) && grant.Effect.Duration == DurationDef.WhileAbilityExists
        && AffectedGroupFamily.PrintDeclarationGroup(group.Filter) is not null
        && TargetSpecSource.WriteFilter(group.Filter) is { } filter
            ? AbilitySourceCall.Needing(
                $"WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Permanents({filter}), "
                + $"new LayerPart.Abilities(AbilityChange.AddKeywords({DefinitionLiterals.Literal(Evolve.Keyword)})))))",
                ["Majik.Core.Cards.Types", "Majik.Core.Layers", "Majik.Core.Targeting", .. TargetSpecSource.NamespacesOf(filter)])
            : null;
}
