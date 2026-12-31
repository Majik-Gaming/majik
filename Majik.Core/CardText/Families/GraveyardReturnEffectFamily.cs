using Majik.Core.Cards.Types;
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

    public EffectDef.ReturnFromGraveyard? Read(Phrase phrase, IGrammar grammar)
    {
        var suspect = phrase.Text.EndsWith(SuspectIt, StringComparison.Ordinal);
        var printed = suspect ? phrase.Text[..^SuspectIt.Length] : phrase.Text;
        var text = SliceInfo.Lower(printed);
        if (text == ReturnIt && phrase.Referent == Referent.DepartedSource)
            return new(new Affected.DepartedSource(), new ReturnTo.Hand());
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

    public string Render(EffectDef.ReturnFromGraveyard node, IRenderer renderer)
    {
        if (node is { Who: Affected.DepartedSource, To: ReturnTo.Hand, MayReturn: false })
            return ReturnIt;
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
