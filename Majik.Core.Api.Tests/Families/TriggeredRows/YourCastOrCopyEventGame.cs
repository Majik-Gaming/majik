using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Whenever you cast or copy [a kind of] spell" (CR 601.2i, 707.10): a matching spell of "you" and a copy of it
/// trigger once each; a copy of it under an opponent's control, a spell of another kind and a matching
/// spell of an opponent do not (CR 603.2).</summary>
internal sealed class YourCastOrCopyEventGame : TriggerEventGame
{
    internal override string Id => "your-cast-or-copy";

    internal override IReadOnlyList<string> Heads => ["Whenever you cast or copy an instant or sorcery spell"];

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        game.SetTurn(you, StepStateType.PreCombatMain);
        var (matching, miss) = CastSpells.Of("Whenever you cast an instant or sorcery spell");
        var opponent = game.Players.First(seat => seat != you);
        var cards = new[] { (you, matching!), (you, miss!), (opponent, matching!) }
            .Select(cast => (cast.Item1, Card: CastSpells.Hold(game, cast.Item1, cast.Item2))).ToArray();
        foreach (var (player, card) in cards)
        {
            await CastSpells.Cast(game, player, card);
            if (card == cards[0].Card) Copy(game, player, card);
        }

        // CR 707.10: a copy of your spell under an opponent's control is that player's.
        using (game.Game.EnterScope())
        {
            var yours = game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().First(spell => spell.Card == cards[0].Card);
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, yours, opponent);
        }

        var happened = watch();
        await game.ResolveAsync();
        happened(2);
    }

    private static void Copy(TestGame game, Player controller, Majik.Core.Cards.Card card)
    {
        using (game.Game.EnterScope())
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack,
                game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().First(spell => !spell.IsCopy && spell.Card == card), controller);
    }
}
