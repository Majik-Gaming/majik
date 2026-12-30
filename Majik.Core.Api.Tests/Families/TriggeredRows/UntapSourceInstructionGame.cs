using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class UntapSourceInstructionGame : TriggerInstructionGame
{
    internal override string Id => UntapSourceRow.Partition;
    internal override IReadOnlyList<string> Words => ["untap this creature", "you may untap this creature"];

    internal override string? Excludes(TriggerEventGame at, string head, string words) => at.CannotChangeSource;

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        if (source.IsPresentOnBattlefield && !source.IsTapped) source.Tap();
        if (words.StartsWith("you may ", StringComparison.Ordinal)) words = words[8..];
        return new InstructionGame(words == "untap it" ? "untap this creature" : words).Watch(game, you, source, null);
    }
}
