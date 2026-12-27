using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Live stack entries whose effects let a game distinguish what was countered (CR 701.6a).</summary>
internal static class CounterAbilityGame
{
    internal const string DrawSource = "Elvish Visionary";
    internal const string PumpSource = "Shivan Dragon";

    internal static bool NamesAbilities(string noun) => noun is
        "activated ability" or "activated or triggered ability" or "spell, activated ability, or triggered ability";

    internal static async Task<(Card Source, StackEntry Entry)> Draw(TestGame game, Player controller)
    {
        var source = await game.EnterAsync(controller, DrawSource);
        await PutPending(game, controller);
        return (source, (StackEntry)game.Services.Stack.TargetableOnStack()[^1]);
    }

    internal static async Task PutPending(TestGame game, Player viewer)
    {
        using var scope = game.Game.EnterScope();
        var context = game.Context(viewer);
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(context.ActivePlayer,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), context);
    }

    internal static async Task<StackEntry> Pump(TestGame game, Player controller, ICard source)
    {
        game.AddMana(controller, "R");
        var ability = source.Abilities.OfType<IActivatedAbility>().Should().ContainSingle().Subject;
        (await game.ActivateAsync(controller, ability)).Should().BeTrue("the dragon can pump its power");
        return (StackEntry)game.Services.Stack.TargetableOnStack()[^1];
    }

    internal static BoardSpellGame.Board Arrange(TestGame game, Player caster, Player foe, string noun)
    {
        var dragon = (Permanent)game.Place(foe, PumpSource);
        var activated = Pump(game, foe, dragon).GetAwaiter().GetResult();
        game.EnterAsync(foe, "Lone Missionary").GetAwaiter().GetResult();
        PutPending(game, foe).GetAwaiter().GetResult();
        var triggered = (StackEntry)game.Services.Stack.TargetableOnStack()[^1];
        ScenarioKit.Cast(game, foe, "Shock", "R", caster).GetAwaiter().GetResult();
        var damaging = game.Services.Stack.Top!;
        var rivalLife = foe.LifeTotal;
        var life = caster.LifeTotal;
        var power = dragon.GetEffectivePower();
        bool activatedOnly = noun == "activated ability";
        var chosen = activatedOnly ? activated : triggered;
        object[] named = noun switch
        {
            "activated ability" => [activated],
            "activated or triggered ability" => [activated, triggered],
            _ => [activated, triggered, damaging],
        };
        return new(
            () => $"{dragon.GetEffectivePower() - power}/{foe.LifeTotal - rivalLife}/{life - caster.LifeTotal}",
            activatedOnly ? "0/4/2" : "1/0/2")
        {
            Chosen = [chosen],
            Named = named,
            CheckAtResolution = () => !game.Services.Stack.Contains(chosen)
                && (activatedOnly ? dragon.GetEffectivePower() == power : foe.LifeTotal == rivalLife),
        };
    }

    internal static async Task ResolveTop(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
    }
}
