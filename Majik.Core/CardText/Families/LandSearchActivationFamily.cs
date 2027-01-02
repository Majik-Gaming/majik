using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A printed line that is one activated ability which searches its controller's library for one land or for several
/// (CR 602.1, 701.23): "[cost]: Search your library for a … card, put it …, then shuffle." The cost is paid as the ability is
/// activated (CR 602.2b), by the shared cost nodes; the search, the move, the shuffle and an untap sentence happen as
/// it resolves, in printed order (CR 608.2c, <see cref="EffectDef.SearchForLands"/>). "You" is whoever controls the
/// ability (CR 109.5), so a player who took the source searches their own library.
/// </summary>
/// <remarks>
/// The citation is "partition;costs;quality;word" (<see cref="LandSearchSource.Sought"/>), with "+" between costs and
/// "|" between land types, since a record's proofs are separated by commas; an untap line adds its number. The lines that
/// <see cref="SacrificeForABasicLandFamily"/> and <see cref="FetchLandFamily"/> read stay theirs.
/// </remarks>
public sealed partial class LandSearchActivationFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "land-search-activation";

    public const string Battlefield = "battlefield";
    public const string Tapped = "tapped";
    public const string Hand = "hand";
    public const string Untap = "untap";

    private static readonly WholeLineFamily[] Older = [new SacrificeForABasicLandFamily(), new FetchLandFamily()];

    public LandSearchActivationFamily() : base(FamilyName, "CR 109.5", "CR 602.2", "CR 602.2b", "CR 608.2c", "CR 701.23",
        "CR 701.23b", "CR 701.24a") => Info = Info with
    {
        Item = "Majik-Gaming/majik#6431",
        Form = ProofForm.Scenarios,
        Partitions = [Battlefield, Tapped, Hand, Untap],
    };

    public static string PartitionOf(LineReading reading) => reading.Parameters.Split(';')[0];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        // Every other line is rejected on an ordinal search, before the grammar runs.
        if (card is null || !text.Contains(": Search your library for ", StringComparison.Ordinal)
            || card.Faces.Count != 0 || !LineText.HasOneFace(card) || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))
            return null;
        return Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>(text, card, out _) is { } frame
            && Render(frame) == text && ParametersOf(frame) is { } parameters
            && FrameOf(parameters) == frame
                ? new LineReading(Name, parameters)
                : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: null, Rest: null } && FrameOf(reading.Parameters) is { } frame ? Render(frame) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        FrameOf(reading.Parameters) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is ActivatedAbilityDef frame && Owns(frame) ? LandSearchSource.Write(frame, cardName) : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef frame && Owns(frame) ? Render(frame) : null;

    private static bool Owns(ActivatedAbilityDef frame) =>
        ParametersOf(frame) is { } parameters && FrameOf(parameters) == frame;

    private static string Render(ActivatedAbilityDef frame) => Grammar.Engine.Start().Render(NodeKind.Ability, frame);

    // The citation of a frame, or null when it is not one activation that is a land search.
    private static string? ParametersOf(ActivatedAbilityDef frame)
    {
        if (frame is not { Effect: EffectDef.SearchForLands search, Targets.Count: 0 }
            || LandSearchSource.Sought(search) is not { } sought) return null;
        // No cost row reads "Pay N life": the fetch lands' family reads and prints that line whole.
        if (frame.Costs.Any(static cost => cost is CostDef.Life)) return null;
        var renderer = Grammar.Engine.Start();
        var costs = frame.Costs.Select(cost => renderer.Render(NodeKind.Cost, cost)).ToArray();
        // No card prints a search with an X in its cost, so no game proves what paying it would mean.
        if (costs.Any(cost => cost.IndexOfAny([',', '+', ';']) >= 0 || cost.Contains("{X}", StringComparison.Ordinal))) return null;
        var partition = search.UntapFoundIf is not null ? Untap : search.To switch
        {
            FoundLandsGo.OntoTheBattlefield => Battlefield,
            FoundLandsGo.OntoTheBattlefieldTapped => Tapped,
            FoundLandsGo.IntoYourHand => Hand,
            _ => null,
        };
        if (partition is null) return null;
        var parameters = $"{partition};{string.Join('+', costs)};{sought}";
        return search.UntapFoundIf is ConditionDef.YouControlAtLeast lands
            ? $"{parameters};{DefinitionLiterals.Number(lands.Count)}"
            : parameters;
    }

    /// <summary>The frame a citation's parameters stand for, or null when they are not ones the family reads.</summary>
    internal static ActivatedAbilityDef? FrameOf(string parameters)
    {
        var parts = parameters.Split(';');
        if (parts.Length < 4 || (parts[0] == Untap && parts.Length != 5)) return null;
        FoundLandsGo? to = parts[0] switch
        {
            Battlefield => FoundLandsGo.OntoTheBattlefield,
            Tapped or Untap => FoundLandsGo.OntoTheBattlefieldTapped,
            Hand => FoundLandsGo.IntoYourHand,
            _ => null,
        };
        if (to is null) return null;

        // An untap line ends with its number, after the search of one land.
        var soughtEnd = parts[0] == Untap ? 4 : parts.Length;
        if (LandSearchSource.SearchOf(to.Value, parts.AsSpan(2, soughtEnd - 2)) is not { } found) return null;

        ConditionDef? untapIf = null;
        if (parts[0] == Untap)
        {
            if (!int.TryParse(parts[4], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var count)
                || count < 2 || LineText.NumberWord(count) is null) return null;
            untapIf = new ConditionDef.YouControlAtLeast(count, ObjectFilter.Is(Cards.Types.CardType.Land));
        }

        var grammar = Grammar.Engine.Start();
        var costs = new List<CostDef>();
        foreach (var part in parts[1].Split('+'))
        {
            if (grammar.Read<CostDef>(NodeKind.Cost, new Phrase(part, Host(part))) is not { } cost || cost is CostDef.PutCounters) return null;
            costs.Add(cost);
        }
        var search = found with { UntapFoundIf = untapIf };
        var frame = new ActivatedAbilityDef(new Seq<CostDef>(costs), Seq<TargetSpec>.Empty, search, TimingDef.AnyTime);
        // A cost with no spelling in a definition is one no card can be written with.
        if (LandSearchSource.Write(frame, "") is null) return null;
        var line = Render(frame);
        return Older.Any(family => family.Read((CardEntity?)null, line) is not null) ? null : frame;
    }

    // "Sacrifice this land" is read on a card that is a land; any other words name no card.
    private static CardEntity Host(string cost)
    {
        const string This = "Sacrifice this ";
        var noun = cost.StartsWith(This, StringComparison.Ordinal) && cost.Length > This.Length ? cost[This.Length..] : "creature";
        return new() { Name = "Source", TypeLine = char.ToUpperInvariant(noun[0]) + noun[1..] };
    }
}

/// <summary>What the families of a land search share: how a citation spells the search and how a definition writes it.</summary>
internal static class LandSearchSource
{
    private const string It = "it";
    private const string ThatCard = "that card";
    private const string Them = "them";
    private const string ThoseCards = "those cards";
    private const string UpTo = "up to ";
    private const string Shared = "shared";
    private const string BasicWord = "basic ";

    /// <summary>
    /// What a citation says of the search beside where the lands go: "quality;word", the word being the one the line
    /// calls what was found by; for several lands "quality;word;number" or "quality;word;up to number", then ";shared"
    /// when they share a land type. Null for a search no citation spells. An untap condition is not part of it.
    /// </summary>
    internal static string? Sought(EffectDef.SearchForLands search)
    {
        if (search.ManaValue is not null || search.Searchers != LibrarySearchers.You || search.SecondArticle) return null;
        var quality = Quality(search.Finds);
        if (quality is null && search.To == FoundLandsGo.TopAfterShuffle)
            quality = search.Finds == ObjectFilter.Any ? "card" : LibrarySearchQuality.Words(search.Finds);
        if (quality is null) return null;
        if (search.Count == 1)
            return search is { UpTo: false, ShareALandType: false } ? $"{quality};{(search.SaysCard ? ThatCard : It)}" : null;
        if (search.Count < 1 || LineText.NumberWord(search.Count) is null) return null;
        var number = $"{(search.UpTo ? UpTo : "")}{DefinitionLiterals.Number(search.Count)}";
        return $"{quality};{(search.SaysCard ? ThoseCards : Them)};{number}{(search.ShareALandType ? $";{Shared}" : "")}";
    }

    /// <summary>The search <see cref="Sought"/> spells that way, or null when it spells none that way.</summary>
    internal static EffectDef.SearchForLands? SearchOf(FoundLandsGo to, ReadOnlySpan<string> sought)
    {
        if (sought.Length is < 2 or > 4) return null;
        var finds = FilterOf(sought[0]);
        if (finds is null && to == FoundLandsGo.TopAfterShuffle)
            finds = sought[0] == "card" ? ObjectFilter.Any : LibrarySearchQuality.Read(sought[0], allowAlternatives: true);
        if (finds is null) return null;
        var search = new EffectDef.SearchForLands(finds, to) { SaysCard = sought[1] is ThatCard or ThoseCards };
        if (sought.Length > 2)
        {
            var upTo = sought[2].StartsWith(UpTo, StringComparison.Ordinal);
            if (!int.TryParse(upTo ? sought[2][UpTo.Length..] : sought[2], System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out var count)) return null;
            search = search with { Count = count, UpTo = upTo, ShareALandType = sought.Length == 4 };
        }

        // Every word must be the one the search is written back with: the word for one against several included.
        return Sought(search) is { } written && sought.SequenceEqual(written.Split(';')) ? search : null;
    }

    /// <summary>The quality as a citation spells it ("basic land", "Plains|Island"): a record's proofs are separated by
    /// commas, so land types are separated by "|". Null for a filter no search names.</summary>
    private static string? Quality(ObjectFilter finds) =>
        LandQuality.Words(finds) is { } words
            ? words[..^" card".Length]
                .Replace(", or ", "|", StringComparison.Ordinal).Replace(" or ", "|", StringComparison.Ordinal)
                .Replace(", ", "|", StringComparison.Ordinal)
            : null;

    /// <summary>The filter a citation's quality stands for, or null.</summary>
    private static ObjectFilter? FilterOf(string quality)
    {
        var basic = quality.StartsWith(BasicWord, StringComparison.Ordinal);
        var named = basic ? quality[BasicWord.Length..] : quality;
        var types = new List<Cards.Types.CardSubtype>();
        if (named != "land")
            foreach (var word in named.Split('|'))
            {
                if (!Enum.TryParse<Cards.Types.CardSubtype>(word, out var type) || type.ToString() != word) return null;
                types.Add(type);
            }
        var finds = LandQuality.Of(basic, types);
        return LandQuality.Words(finds) is null ? null : finds;
    }

    internal static string WithMember(string effect, string member) =>
        effect.EndsWith(" }", StringComparison.Ordinal) ? $"{effect[..^2]}, {member} }}" : $"{effect} {{ {member} }}";

    /// <summary>The C# of the effect, or null when a filter or a condition of it has no spelling.</summary>
    internal static string? Effect(EffectDef.SearchForLands search, DefinitionSourceWriter? writer = null)
    {
        if ((TargetSpecSource.WriteFilter(search.Finds) ?? writer?.Filter(search.Finds)) is not { } finds) return null;
        var set = new List<string>(5);
        if (search.Count != 1) set.Add($"Count = {DefinitionLiterals.Number(search.Count)}");
        if (search.UpTo) set.Add("UpTo = true");
        if (search.ShareALandType) set.Add("ShareALandType = true");
        if (search.UntapFoundIf is { } condition)
        {
            if (condition is not ConditionDef.YouControlAtLeast lands || TargetSpecSource.WriteFilter(lands.Filter) is not { } filter)
                return null;
            set.Add($"UntapFoundIf = new ConditionDef.YouControlAtLeast({DefinitionLiterals.Number(lands.Count)}, {filter})");
        }
        if (search.SaysCard) set.Add("SaysCard = true");
        if (search.May) set.Add("May = true");
        if (search.TheCardOnTop) set.Add("TheCardOnTop = true");
        if (search.TopInAnyOrder) set.Add("TopInAnyOrder = true");
        if (search.Amount is { } amount)
        {
            if (writer is null || amount.SourceIn(writer) is not { } quantity) return null;
            set.Add($"Amount = {quantity}");
        }
        if (search.Zones != Zones.SearchZones.Library)
            set.Add(search.Zones == (Zones.SearchZones.Library | Zones.SearchZones.Graveyard)
                ? "Zones = SearchZones.Library | SearchZones.Graveyard" : $"Zones = SearchZones.{search.Zones}");
        if (search.Reveal is { } reveal) set.Add($"Reveal = {(reveal ? "true" : "false")}");
        if (search.ConditionalShuffle) set.Add("ConditionalShuffle = true");
        if (search.GraveyardFirst) set.Add("GraveyardFirst = true");
        if (search.ThenPutInHand) set.Add("ThenPutInHand = true");
        if (search.Searchers != LibrarySearchers.You) set.Add($"Searchers = LibrarySearchers.{search.Searchers}");
        if (search.SecondArticle) set.Add("SecondArticle = true");
        var rest = set.Count == 0 ? "" : $" {{ {string.Join(", ", set)} }}";
        return $"new EffectDef.SearchForLands({finds}, FoundLandsGo.{search.To}){rest}";
    }

    internal static AbilitySourceCall? Write(ActivatedAbilityDef frame, string cardName)
    {
        if (frame.Effect is not EffectDef.SearchForLands search || frame.Targets.Count != 0 || frame.Timing != TimingDef.AnyTime
            || Effect(search) is not { } effect) return null;
        var namespaces = new SortedSet<string>(StringComparer.Ordinal) { "Majik.Core.Cards.Types", "Majik.Core.Targeting" };
        var costs = new List<string>(frame.Costs.Count);
        foreach (var cost in frame.Costs)
        {
            if (ActivationCostSource.Write(cost, cardName, namespaces) is not { } source) return null;
            costs.Add(source);
        }

        return AbilitySourceCall.Needing(
            $"WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>({string.Join(", ", costs)}),\n"
            + "            Seq<TargetSpec>.Empty,\n"
            + $"            {effect}, TimingDef.AnyTime))",
            [.. namespaces]);
    }
}
