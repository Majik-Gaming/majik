using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal static partial class TriggeredLineGames
{
    private static async Task PlayBecomesTapped(TestGame game, Player you, Player foe, TriggeredWords words,
        Permanent source, Board board, bool sourceLeaves)
    {
        game.SetTurn(you);
        var tapped = TapSubject(game, you, foe, words.Trigger, source);
        await Happens(game, you, words, source, board, () =>
        {
            using var scope = game.Game.EnterScope();
            if (tapped.IsTapped) tapped.Untap();
            Fx.Tap(tapped, foe);
        }, sourceLeaves);
    }

    // CR 603.2e. The witness is made from the printed noun, independently of what the engine's filter matches.
    private static Permanent TapSubject(TestGame game, Player you, Player foe, string head, Permanent source)
    {
        var words = head[(head.IndexOf(' ') + 1)..^" becomes tapped".Length];
        if (words == "~") return source;

        var controller = you;
        if (words.EndsWith(" an opponent controls", StringComparison.Ordinal))
        {
            words = words[..^" an opponent controls".Length];
            controller = foe;
        }
        else if (words.EndsWith(" you control", StringComparison.Ordinal))
            words = words[..^" you control".Length];
        else if (words == "enchanted creature"
            && AuraEnchant.Clause(EmbeddedCardRepository.Shared.GetByName(source.Name)?.OracleText) == "creature an opponent controls")
            controller = foe;

        var name = words switch
        {
            "a creature" or "another creature" or "enchanted creature" or "equipped creature" => "Grizzly Bears",
            "a land" or "enchanted land" or "a Forest" or "enchanted permanent" => "Forest",
            "an artifact" or "enchanted artifact" => "Ornithopter",
            "an Island" => "Island",
            "a Mountain" => "Mountain",
            "a Dwarf" => "Seven Dwarves",
            "a Merfolk" => "Merfolk of the Pearl Trident",
            _ => throw new NotSupportedException($"The tap game has no witness for '{head}'."),
        };
        var subject = (Permanent)game.Place(controller, name);
        if (words.StartsWith("enchanted ", StringComparison.Ordinal) || words.StartsWith("equipped ", StringComparison.Ordinal))
            source.AttachTo(subject);
        return subject;
    }
}
