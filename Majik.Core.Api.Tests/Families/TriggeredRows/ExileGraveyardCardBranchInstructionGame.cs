using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ExileGraveyardCardBranchInstructionGame : TriggerInstructionGame
{
    internal const string Head = "At the beginning of your first main phase";
    internal const string Instruction = "exile target card from a graveyard. If it was a land card, add {R} or {G}. Otherwise, you gain 2 life and this creature deals 2 damage to each opponent";

    internal override string Id => "exile-graveyard-card-branch";
    internal override IReadOnlyList<string> Words => [Instruction];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        head == Head ? null : "CR 505.1a: this instruction is proved at the controller's first main phase.";

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var cards = Enumerable.Range(0, 4)
            .Select(_ => game.Place(Opponents(game, you)[0], "Grizzly Bears", Majik.Core.Zones.ZoneType.Graveyard)).ToArray();
        foreach (var card in cards) game.Script(you).QueueTargets([card]);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        Life(game, seat => seat == you ? 2 : -2);
}
