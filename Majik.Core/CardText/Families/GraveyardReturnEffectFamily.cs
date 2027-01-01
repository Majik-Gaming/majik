using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "return target creature card from your graveyard to your hand", "return up to two target creature cards from your
/// graveyard to the battlefield tapped" (CR 400.7, 603.6a, 608.2b): the chosen cards of your graveyard move together.
/// The battlefield is only read for a description that names permanent cards (CR 110.4).
/// </summary>
public sealed class GraveyardReturnEffectFamily : INodeFamily<EffectDef.ReturnFromGraveyard>
{
    private const string Verb = "return ";
    private const string ToHand = " to your hand";
    private const string ToBattlefield = " to the battlefield";
    internal const string SuspectIt = ". Suspect it";
    private const string Tapped = " to the battlefield tapped";
    private const string Put = "put ";
    private const string OnBottom = " on the bottom of your library";
    private const string OnTop = " on top of your library";
    private const string ReturnIt = "return it to its owner's hand";
    private const string OpponentChoice = "return a nonland card of an opponent's choice from your graveyard to your hand";
    private const string YourNamedPrefix = "return all ";
    private const string EachNamedPrefix = "each player returns all ";
    private const string YourNamedSuffix = " from your graveyard" + ToBattlefield;
    private const string EachNamedSuffix = " from their graveyard" + ToBattlefield;
    private static readonly Affected.YourGraveyardCards Nonlands = new(!ObjectFilter.Is(CardType.Land));

    public string Id => "effect.return-from-graveyard";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.ReturnFromGraveyard);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 110.4", "CR 115.1", "CR 400.7e", "CR 401.4", "CR 603.6a", "CR 608.2b"],
        Item = GraveyardReturnSpellFamily.Item,
        // The enclosing whole-line family's games prove it.
        Form = ProofForm.PerCardGames,
    };

    private const string ReturnItEntering = "return it to the battlefield ";
    private const string OwnersControl = "under its owner's control";
    private const string TappedWord = "tapped ";
    private const string With = " with ";
    private const string OnIt = " counter on it";

    // CR 400.7e, 603.6c: what a creature's own death trigger does with the card it became.
    private static ReturnTo? ReadOwnReturn(string text)
    {
        if (text == ReturnIt) return new ReturnTo.Hand();
        if (!text.StartsWith(ReturnItEntering, StringComparison.Ordinal)) return null;
        var words = text[ReturnItEntering.Length..];
        var tapped = words.StartsWith(TappedWord, StringComparison.Ordinal);
        if (tapped) words = words[TappedWord.Length..];
        if (!words.StartsWith(OwnersControl, StringComparison.Ordinal)) return null;
        words = words[OwnersControl.Length..];
        CounterType? counter = null;
        if (words.Length > 0)
        {
            if (!words.StartsWith(With, StringComparison.Ordinal) || !words.EndsWith(OnIt, StringComparison.Ordinal)
                || words.Length <= With.Length + OnIt.Length
                || words[With.Length..^OnIt.Length].Split(' ') is not [var article, var word]
                || CounterWords.Of(word) is not { } kind || article != CounterWords.Article(word)) return null;
            counter = kind.Counter;
        }

        return new ReturnTo.Battlefield(tapped) { UnderOwnersControl = true, WithCounter = counter };
    }

    private static string? PrintOwnReturn(ReturnTo to) => to switch
    {
        ReturnTo.Hand => ReturnIt,
        ReturnTo.Battlefield { UnderOwnersControl: true, WithCounter: null } back =>
            ReturnItEntering + (back.Tapped ? TappedWord : "") + OwnersControl,
        ReturnTo.Battlefield { UnderOwnersControl: true, WithCounter: { } counter } back when CounterWords.Of(counter) is { Word: var word } =>
            ReturnItEntering + (back.Tapped ? TappedWord : "") + OwnersControl + With + CounterWords.Article(word) + " " + word + OnIt,
        _ => null,
    };

    public EffectDef.ReturnFromGraveyard? Read(Phrase phrase, IGrammar grammar)
    {
        var suspect = phrase.Text.EndsWith(SuspectIt, StringComparison.Ordinal);
        var printed = suspect ? phrase.Text[..^SuspectIt.Length] : phrase.Text;
        var text = SliceInfo.Lower(printed);
        if (!suspect && text.Contains(NamedQualityWords.NameMarker, StringComparison.Ordinal) && ReadNamedReturn(text, phrase.Card) is { } named)
            return named;
        if (phrase.Referent == Referent.DepartedSource && ReadOwnReturn(text) is { } own)
            return new(new Affected.DepartedSource(), own);
        if (text == OpponentChoice && phrase.AsStep)
            return new(Nonlands, new ReturnTo.Hand()) { OpponentChoosesOne = true };
        var verb = text.StartsWith(Put, StringComparison.Ordinal) ? Put : Verb;
        if (!text.StartsWith(verb, StringComparison.Ordinal)) return null;
        var definition = GraveyardTargetPhrase.DefinitionStart(printed);
        QuantityDef? definedX = null;
        if (definition >= 0)
        {
            definedX = GraveyardTargetPhrase.ReadDefinition(GraveyardTargetPhrase.DefinitionWords(printed, definition), phrase);
            if (definedX is null) return null;
            printed = printed[..definition];
            text = text[..definition];
        }
        var (suffix, to) = verb == Put
            ? text.EndsWith(OnTop, StringComparison.Ordinal) ? (OnTop, (ReturnTo)new ReturnTo.LibraryTop())
            : text.EndsWith(OnBottom, StringComparison.Ordinal) ? (OnBottom, new ReturnTo.LibraryBottom()) : ("", null!)
            : text.EndsWith(Tapped, StringComparison.Ordinal) ? (Tapped, new ReturnTo.Battlefield(Tapped: true))
            : text.EndsWith(ToBattlefield, StringComparison.Ordinal) ? (ToBattlefield, new ReturnTo.Battlefield())
            : text.EndsWith(ToHand, StringComparison.Ordinal) ? (ToHand, new ReturnTo.Hand())
            : ("", null!);
        // The words between are read with their own case: a creature type is capitalised.
        if (to is null || printed.Length <= verb.Length + suffix.Length
            || GraveyardTargetPhrase.Read(printed[verb.Length..^suffix.Length], phrase, definedX) is not { } spec
            || to is ReturnTo.Battlefield && !GraveyardTargetPhrase.NamesPermanentCards(spec)
            || suspect && (to is not ReturnTo.Battlefield { Tapped: false } || spec is not
                { Min: 1, Max: 1, Description: "target creature card from your graveyard" })) return null;
        return new EffectDef.ReturnFromGraveyard(
            new Affected.Target(grammar.DeclareTarget(spec), Distributive: spec.Max > 1), to) { SuspectReturned = suspect };
    }

    private static EffectDef.ReturnFromGraveyard? ReadNamedReturn(string text, Majik.Core.CardData.CardEntity? card)
    {
        if (text.StartsWith(YourNamedPrefix, StringComparison.Ordinal) && text.EndsWith(YourNamedSuffix, StringComparison.Ordinal)
            && NamedQualityWords.ReadCard(text.AsSpan(YourNamedPrefix.Length, text.Length - YourNamedPrefix.Length - YourNamedSuffix.Length), plural: true, card: card)
                is ObjectFilter.HasName yours)
            return new(new Affected.YourGraveyardCards(yours), new ReturnTo.Battlefield());
        if (text.StartsWith(EachNamedPrefix, StringComparison.Ordinal) && text.EndsWith(EachNamedSuffix, StringComparison.Ordinal)
            && NamedQualityWords.ReadCard(text.AsSpan(EachNamedPrefix.Length, text.Length - EachNamedPrefix.Length - EachNamedSuffix.Length), plural: true, card: card)
                is ObjectFilter.HasName each)
            return new(new Affected.AllGraveyardCards(each), new ReturnTo.Battlefield { UnderOwnersControl = true });
        return null;
    }

    internal static string? PrintNamedReturn(EffectDef.ReturnFromGraveyard node)
    {
        if (node is not { To: ReturnTo.Battlefield { Tapped: false, WithCounter: null } destination,
            MayReturn: false, OpponentChoosesOne: false, SuspectReturned: false }) return null;
        if (destination.UnderOwnersControl && node.Who is Affected.AllGraveyardCards { Filter: ObjectFilter.HasName each })
            return EachNamedPrefix + NamedQualityWords.PrintCard(each, plural: true) + EachNamedSuffix;
        if (!destination.UnderOwnersControl && node.Who is Affected.YourGraveyardCards
            { Filter: ObjectFilter.HasName yours, ExceptSacrificed: false, NamesDestinationInArrival: false })
            return YourNamedPrefix + NamedQualityWords.PrintCard(yours, plural: true) + YourNamedSuffix;
        return null;
    }

    public string Render(EffectDef.ReturnFromGraveyard node, IRenderer renderer)
    {
        if (PrintNamedReturn(node) is { } named) return named;
        if (node is { Who: Affected.DepartedSource, MayReturn: false } && PrintOwnReturn(node.To) is { } own)
            return own;
        if (node is { OpponentChoosesOne: true, To: ReturnTo.Hand, MayReturn: false } && node.Who == Nonlands)
            return OpponentChoice;
        if (node.Who is not Affected.Target { JoinedSource: null } target
            || renderer.Target(target.Slot) is var spec && target.Distributive != spec.Max > 1
            || GraveyardTargetPhrase.Print(spec) is not { } words
            || node.To is ReturnTo.Battlefield && !GraveyardTargetPhrase.NamesPermanentCards(spec))
            throw new InvalidOperationException($"\"Return\" names chosen graveyard targets, not {node}.");
        var destination = node.To switch
        {
            ReturnTo.Hand => ToHand,
            ReturnTo.LibraryTop => OnTop,
            ReturnTo.LibraryBottom => OnBottom,
            ReturnTo.Battlefield { Tapped: true } => Tapped,
            _ => ToBattlefield,
        };
        return (node.To is ReturnTo.LibraryTop or ReturnTo.LibraryBottom ? Put : Verb) + words + destination
            + GraveyardTargetPhrase.PrintDefinition(spec) + (node.SuspectReturned ? SuspectIt : "");
    }
}
