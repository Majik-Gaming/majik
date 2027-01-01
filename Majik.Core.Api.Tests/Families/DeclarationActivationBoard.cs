using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DeclarationActivationBoard
{
    private readonly TestGame _game;
    private readonly Player _you;
    private readonly string _words;
    private readonly Permanent _rival;
    private readonly Permanent _opposite;
    private readonly Permanent? _host;
    private readonly Permanent? _nonartifact;
    private readonly bool _choosesOpposite;

    internal DeclarationActivationBoard(TestGame game, Player you, Permanent source, string words)
    {
        (_game, _you, _words, _host) = (game, you, words, source.AttachedTo);
        var foe = InstructionGame.Opponent(game, you);
        if (words.StartsWith("target artifact creature ", StringComparison.OrdinalIgnoreCase))
        {
            _nonartifact = DeclarationWitness.Place(game, foe);
            _rival = (Permanent)game.Place(foe, "Memnite");
        }
        else _rival = DeclarationWitness.Place(game, foe);
        _choosesOpposite = words.Contains(" blocks target creature ", StringComparison.Ordinal);
        _opposite = _choosesOpposite ? DeclarationWitness.Place(game, you) : source;
    }

    internal void Choose()
    {
        var script = _game.Script(_you);
        if (_nonartifact is { } nonartifact)
            script.QueueTargetChoice(request =>
            {
                Assert.Contains(_rival, request.LegalCandidates);
                Assert.DoesNotContain(nonartifact, request.LegalCandidates);
                return [_rival];
            });
        else if (_words.StartsWith("target creature ", StringComparison.OrdinalIgnoreCase))
            script.QueueTargets([_rival]);
        else if (_words.Contains("target player controls", StringComparison.Ordinal))
            script.QueueTargets([_rival.Controller!]);
        if (_choosesOpposite) script.QueueTargets([_opposite]);
    }

    internal void Check(int times)
    {
        if (_words.Contains(" blocks ", StringComparison.Ordinal) || _words.EndsWith(" do so", StringComparison.Ordinal))
        {
            Assert.Equal(_opposite.IsPresentOnBattlefield ? times : 0, DeclarationWitness.Blocks(_game, _rival, _opposite));
            return;
        }

        var enchanted = _words.StartsWith("enchanted creature ", StringComparison.OrdinalIgnoreCase);
        var attacker = enchanted
            ? _host! : _rival;
        attacker.ClearSummoningSickness();
        var defender = _game.Players.Last(player => player != attacker.Controller && (player == _you || enchanted));
        Assert.Equal(times, DeclarationWitness.Attacks(_game, attacker, defender));
    }
}
