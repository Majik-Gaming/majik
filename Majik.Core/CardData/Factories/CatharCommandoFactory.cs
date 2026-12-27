using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>The original factory entry points for the generated Cathar Commando definition.</summary>
public static class CatharCommandoFactory
{
    public const string CardName = "Cathar Commando";
    public const string ActivationManaCost = "{1}";

    public static Creature Create(Player owner, ContinuousEffectsService? effects) => Create(owner);

    public static Creature Create(Player owner) => NamedCardFactory.BuildRequired<Creature>(CardName, owner);
}
