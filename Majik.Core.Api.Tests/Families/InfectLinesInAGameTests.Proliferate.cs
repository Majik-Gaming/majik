using System.Text.RegularExpressions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class InfectLinesInAGameTests
{
    [GeneratedRegex(@"^(?<mana>(?:\{[^}]+\})+): Proliferate\.", RegexOptions.Multiline)]
    private static partial Regex ProliferatePrice();

    // CR 702.90b, 701.34a, 704.5c. The same permanent supplies the ninth poison counter in combat and the tenth
    // by activation. Both bots must recognize the activation even with a full opposing life total.
    private static async Task ProliferatesItsOwnInfectDamage(string name, string mana, bool client)
    {
        const int seed = 871;
        using var game = new TestGame(new TestSeat(Deck: ["Grizzly Bears", "Grizzly Bears"]), seed: seed);
        var caster = game.Alice;
        var foe = game.Players[^1];
        var source = (Permanent)game.Place(caster, name);
        foe.AddPoisonCounters(9 - source.GetEffectivePower());
        game.Script(caster).QueueAttackers(new CombatPlan([new(source, foe)]));

        await game.RunTurnAsync(caster);
        Assert.Equal((9, 20), (foe.PoisonCounters, foe.LifeTotal));
        Assert.False(foe.HasLost);
        game.SetTurn(caster, turn: 3);
        game.AddMana(caster, FaceCast.PoolMana(mana));
        var bot = client ? (IPlayerAgent)new BotPlayerAgent(caster, new BotConfig("Default", Strategy: "heuristic", RandomSeed: seed))
            : new HeuristicBotAgent();
        game.SetAgent(caster, bot);

        var chosen = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(caster)));
        Assert.Same(Assert.Single(source.Abilities.OfType<ActivatedAbility>()), chosen.Ability);
        Assert.True(await game.ActAsync(caster, chosen));
        await game.ResolveAsync();

        Assert.True(foe.HasLost);
        Assert.Equal(10, foe.PoisonCounters);
        Assert.All(game.Players.Where(player => player != foe), player => Assert.Equal(0, player.PoisonCounters));
    }
}
