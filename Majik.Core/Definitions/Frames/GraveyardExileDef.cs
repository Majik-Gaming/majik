using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>Which objects a <see cref="GraveyardExileDef"/> takes (CR 108.2, 110.1, 111.1).</summary>
public enum GraveyardExiled
{
    CardOrToken,
    Card,
    Permanent,
    InstantOrSorceryCard,

    /// <summary>A permanent, spell, or card not on the battlefield of one of the printed colours (CR 105.2).</summary>
    Colored,
}

/// <summary>"If a [object] would be put into [a / your / an opponent's] graveyard [from anywhere], exile it instead."
/// while the source is on the battlefield (CR 614.1a, 614.6). The replacement is the one
/// <see cref="GraveyardExileClause"/> reads from these words.</summary>
public sealed record GraveyardExileDef(
    GraveyardExiled What, GraveyardScope Scope, bool FromAnywhere, Seq<ManaColor> Colors = default) : FrameDef
{
    internal override string SourceIn(DefinitionSourceWriter writer)
    {
        writer.Namespaces.Add("Majik.Core.Effects");
        var colors = "";
        if (Colors.Count > 0)
        {
            writer.Namespaces.Add("Majik.Core.ValueObjects");
            colors = $", Seq.Of({string.Join(", ", Colors.Select(color => "ManaColor." + color))})";
        }

        return $"new GraveyardExileDef(GraveyardExiled.{What}, GraveyardScope.{Scope}, FromAnywhere: {(FromAnywhere ? "true" : "false")}{colors})";
    }

    internal string? PrintedText()
    {
        var what = (What, Colors.Count) switch
        {
            (GraveyardExiled.CardOrToken, 0) => "a card or token",
            (GraveyardExiled.Card, 0) => "a card",
            (GraveyardExiled.Permanent, 0) => "a permanent",
            (GraveyardExiled.InstantOrSorceryCard, 0) => "an instant or sorcery card",
            (GraveyardExiled.Colored, > 0) => "a " + string.Join(" or ", Colors.Select(ColorWord))
                + " permanent, spell, or card not on the battlefield",
            _ => null,
        };
        var whose = Scope switch
        {
            GraveyardScope.Any => "a",
            GraveyardScope.Yours => "your",
            GraveyardScope.Opponents => "an opponent's",
            _ => null,
        };
        return what is null || whose is null ? null
            : $"If {what} would be put into {whose} graveyard{(FromAnywhere ? " from anywhere" : "")}, exile it instead.";
    }

    private static string ColorWord(ManaColor color) => color switch
    {
        ManaColor.White => "white",
        ManaColor.Blue => "blue",
        ManaColor.Black => "black",
        ManaColor.Red => "red",
        _ => "green",
    };

    internal override void Materialize(FrameBuildContext context)
    {
        var ability = context.Add(new FrameBuildContext.StaticAbility());
        var clause = GraveyardExileClause.Parse(PrintedText())
            ?? throw new NotSupportedException($"{context.Card.Name}: no replacement reads these words.");
        context.Replace(new GraveyardExileReplacement((Permanent)context.Card, clause, ability));
    }
}
