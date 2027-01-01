using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DeclarationActivationBoard(TestGame game, Player you, Permanent source, string words)
{
    private readonly Permanent _rival = DeclarationWitness.Place(game, InstructionGame.Opponent(game, you));
    private readonly Permanent? _host = source.AttachedTo;

    internal void Choose()
    {
        if (words.StartsWith("target creature ", StringComparison.OrdinalIgnoreCase))
            game.Script(you).QueueTargets([_rival]);
        else if (words.Contains("target player controls", StringComparison.Ordinal))
            game.Script(you).QueueTargets([_rival.Controller!]);
    }

    internal void Check(int times)
    {
        if (words.Contains(" blocks ", StringComparison.Ordinal) || words.EndsWith(" do so", StringComparison.Ordinal))
        {
            Assert.Equal(source.IsPresentOnBattlefield ? times : 0, DeclarationWitness.Blocks(game, _rival, source));
            return;
        }

        var attacker = words.StartsWith("enchanted creature ", StringComparison.OrdinalIgnoreCase)
            ? _host! : _rival;
        attacker.ClearSummoningSickness();
        var defender = game.Players.Last(player => player != attacker.Controller && (player == you
            || words.StartsWith("enchanted creature ", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(times, DeclarationWitness.Attacks(game, attacker, defender));
    }
}
