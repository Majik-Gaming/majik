using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>After milling, cards in the public graveyard may be returned whether or not that mill put them there.</summary>
internal sealed class MillThenReturnInstructionGame : TriggerInstructionGame
{
    internal override string Id => "mill-then-return";

    internal override IReadOnlyList<string> Words =>
    [
        "mill two cards, then you may return a permanent card from your graveyard to your hand",
        "mill three cards, then you may return a land card from your graveyard to your hand",
        "mill two cards. Then return a creature or Vehicle card from your graveyard to your hand",
        "mill three cards. Then return a land card from your graveyard to your hand. If you can't, create a Treasure token",
        "mill three cards, then return a creature or Spacecraft card from your graveyard to your hand",
        "mill five cards, then return an Aura or Equipment card from your graveyard to your hand",
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        MillHandWitness.Stock(game, you, words);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        MillHandWitness.Watch(game, you, words);
}
