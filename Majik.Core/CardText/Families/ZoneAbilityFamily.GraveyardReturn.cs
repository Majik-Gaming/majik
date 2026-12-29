using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText;

public sealed partial class ZoneAbilityFamily
{
    private const string FromGraveyard = "this card from your graveyard";
    private const string ReturnToHand = "Return " + FromGraveyard + " to your hand";
    private const string ReturnToBattlefield = "Return " + FromGraveyard + " to the battlefield";
    private const string ReturnTapped = ReturnToBattlefield + " tapped";
    private const string PutOnTop = "Put " + FromGraveyard + " on top of your library";

    // CR 113.6b, 602.2b and 400.7. The printed ability already says which zone to offer it from.
    private static ActivatedAbilityDef? GraveyardReturnFrame(string text)
    {
        if (ReadAbility(text) is not { Zone: ZoneType.Graveyard }) return null;
        var frame = ActivatedFrameFamily.Read(new Phrase(text), Grammar.Engine.Start(), static (phrase, _) =>
        {
            ReturnTo? to = phrase.Text switch
            {
                ReturnToHand => new ReturnTo.Hand(),
                ReturnToBattlefield => new ReturnTo.Battlefield(),
                ReturnTapped => new ReturnTo.Battlefield(Tapped: true),
                PutOnTop => new ReturnTo.LibraryTop(),
                _ => null,
            };
            return to is null ? null : new EffectDef.ReturnFromGraveyard(new Affected.GraveyardSource(), to);
        });
        return frame is null ? null : frame with { ActivatedFrom = ZoneType.Graveyard };
    }

    private static string? GraveyardReturnText(ActivatedAbilityDef frame)
    {
        if (frame is not
            {
                ActivatedFrom: ZoneType.Graveyard, Boast: false, MaxSpeed: false, CostsLess: null,
                SourceParagraph: null, Targets.Count: 0,
                Effect: EffectDef.ReturnFromGraveyard { Who: Affected.GraveyardSource, MayReturn: false } returns,
            }) return null;
        var instruction = returns.To switch
        {
            ReturnTo.Hand => ReturnToHand,
            ReturnTo.Battlefield { UnderOwnersControl: false, Tapped: true } => ReturnTapped,
            ReturnTo.Battlefield { UnderOwnersControl: false } => ReturnToBattlefield,
            ReturnTo.LibraryTop => PutOnTop,
            _ => null,
        };
        if (instruction is null) return null;
        var line = ActivatedFrameFamily.Render(frame with { ActivatedFrom = null }, Grammar.Engine.Start(),
            (_, _) => instruction);
        return GraveyardReturnFrame(line) == frame ? line : null;
    }
}
