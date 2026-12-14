using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardData.Defined;

/// <summary>
/// Mana Vapors ({1}{U}, Sorcery): "Lands target player controls don't untap during their next untap step."
/// The card is its <see cref="Definition"/>, built by
/// <see cref="DefinitionBuild.Build(CardDefinition, Players.Player)"/> and nothing else.
/// </summary>
[CardName(CardName)]
public static partial class ManaVapors
{
    public const string CardName = "Mana Vapors";

    public static CardDefinition Definition { get; } = CardDefinition.Sorcery(CardName, "{1}{U}")
        .Spell(static t => t.Target("target player"),
            new EffectDef.SkipNextUntapStep(0, Seq.Of(CardType.Land)));
}
