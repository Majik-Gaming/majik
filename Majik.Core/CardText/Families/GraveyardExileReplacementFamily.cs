using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>A permanent's whole "would be put into a graveyard, exile it instead" line (CR 614.1a, 614.6, 616.1). The
/// words are read by <see cref="GraveyardExileClause.Parse"/>, the one reader of this clause.</summary>
public sealed class GraveyardExileReplacementFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "graveyard-exile-replacement";

    private const string FromAnywhere = " from anywhere,";

    public GraveyardExileReplacementFamily() : base(FamilyName, "CR 614.1a", "CR 614.6", "CR 616.1") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=362016589" };

    protected override IReadOnlyList<string> RequiredWords { get; } =
        [" would be put into ", " graveyard", ", exile it instead."];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery") || Frame(text) is not { } frame
            || frame.PrintedText() != text ? null : new(FamilyName, text);

    private static GraveyardExileDef? Frame(string text)
    {
        if (GraveyardExileClause.Parse(text) is not { } clause) return null;
        var fromAnywhere = text.Contains(FromAnywhere, StringComparison.Ordinal);
        var colors = new List<ManaColor>();
        GraveyardExiled? what = clause.Object switch
        {
            "card or token" => GraveyardExiled.CardOrToken,
            "card" => GraveyardExiled.Card,
            "permanent" => GraveyardExiled.Permanent,
            "instant or sorcery card" => GraveyardExiled.InstantOrSorceryCard,
            _ => null,
        };
        if (what is null)
        {
            const string rest = " permanent, spell, or card not on the battlefield";
            if (!clause.Object.EndsWith(rest, StringComparison.Ordinal)) return null;
            foreach (var word in clause.Object[..^rest.Length].Split(" or "))
            {
                ManaColor? color = word switch
                {
                    "white" => ManaColor.White,
                    "blue" => ManaColor.Blue,
                    "black" => ManaColor.Black,
                    "red" => ManaColor.Red,
                    "green" => ManaColor.Green,
                    _ => null,
                };
                if (color is null) return null;
                colors.Add(color.Value);
            }

            what = GraveyardExiled.Colored;
        }

        return new GraveyardExileDef(what.Value, clause.Scope, fromAnywhere, new Seq<ManaColor>(colors));
    }

    protected override string? PrintLine(LineReading reading) => FrameOf(reading)?.PrintedText();

    // A card record separates its citations with commas, and the line holds one.
    public override string Cite(LineReading node) => base.Cite(node).Replace(",", "%2C", StringComparison.Ordinal);

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) =>
        base.UnciteCore(citation.Replace("%2C", ",", StringComparison.Ordinal), card);

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        FrameOf(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    private GraveyardExileDef? FrameOf(LineReading reading) =>
        reading.Family == Name && reading.Rest is null && reading.Self is null
        && Frame(reading.Parameters) is { } frame && frame.PrintedText() == reading.Parameters ? frame : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not GraveyardExileDef frame || frame.PrintedText() is null) return null;
        var writer = new DefinitionSourceWriter(cardName);
        var source = frame.SourceIn(writer);
        return new AbilitySourceCall($"WithAbility({source})", [.. writer.Namespaces]);
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) => ability is GraveyardExileDef frame ? frame.PrintedText() : null;
}
