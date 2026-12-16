using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A fixed mana activation that makes its source a creature through cleanup while retaining land.</summary>
public sealed class LandAnimationFamily() : FixedAnimationFamily(FamilyName, CardType.Land, "Majik-Gaming/majik#6326")
{
    public const string FamilyName = "land-animation";

    internal static bool Candidate(string text) => IsCandidate(text, CardType.Land);

    internal static ActivatedAbilityDef? ReadFrame(CardEntity? card, string line) =>
        ReadFrame(card, line, CardType.Land);
}
