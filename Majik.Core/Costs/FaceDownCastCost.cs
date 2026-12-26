using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

/// <summary>CR 702.37, 708.2–4. The keyword lets the card be proposed as a face-down
/// creature spell. The turn-up cost identifies a supported binding and is paid only
/// if the resulting permanent later turns up. The cast itself costs {3}.</summary>
internal sealed record FaceDownCastCost(FaceDownKind Kind, PermittedCast? Grant = null) : IFaceCastCost
{
    private const string MorphId = "morph";
    private static readonly FaceDownCastCost Morph = new(FaceDownKind.Morph);
    private static readonly ManaCost Price = ManaCost.Parse("{3}");

    internal static FaceDownCastCost? Of(ICard card)
    {
        if (card is not Permanent { IsFaceDown: false } permanent) return null;
        // The keyword is read on the card before it takes on the spell's
        // characteristics. A dry run may already be reading the projection.
        using var printed = permanent.HasFaceDownCastFace ? permanent.ReadAsFace(null) : null;
        var abilities = permanent.Abilities;
        for (var i = 0; i < abilities.Count; i++)
        {
            if (abilities[i] is FaceDownCastAbility { Definition: { Kind: FaceDownKind.Morph, TurnUpCost.Cost.Length: > 0 } })
                return Morph;
        }
        return null;
    }

    // Some permission types carry the object's mana cost through the pipeline.
    // CR 118.9: a requirement to use a different alternative price excludes Morph.
    internal static bool CanUse(PermittedCast way) => way.Cost is null
        || way.Cost is not GraveyardCastAlternativeCost { PaysPrintedCost: true }
            && way.Cost.ChargesItsManaCost(way.Card);

    internal bool Matches(PermittedCast way, Player caster) => CanUse(way)
        && (Grant is null ? way.Cost is null : way.Id == Grant.Id)
        && way.Cost?.CanCastFor(way.Card, caster) != false;

    internal string OptionId => Grant is { Zone: Zones.ZoneType.Exile or Zones.ZoneType.Graveyard } way
        ? $"{MorphId}-{way.Id}" : MorphId;

    public string Description => "Morph";
    public string FaceName => "Face-down spell";
    public ManaCost AlternativeManaCost => Price;
    public bool UsesFaceManaCost => false;
    public bool IsSorcerySpeed => false;
    public bool WithoutPayingManaCost => false;
    public bool CanCastFor(ICard card, Player caster) => Of(card)?.Kind == Kind;
    public SpellFace Face(ICard card) => SpellFace.FaceDown;
    public SpellDefinition Definition(ICard card, Player caster, GameContext ctx) => CastDefinitions.PlainPermanent;

    public void OnResolved(ICard card, Player caster) { }
}
