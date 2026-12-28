using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ProtectedAttackPairsInAGameTests
{
    public static IPlaysLine LineGame => new CardLineGame(PlayActivationLines);

    private static async Task PlayActivationLines(string name, IReadOnlyList<FoundLine> lines)
    {
        var family = new ForbidAttackActivationFamily();
        foreach (var line in lines)
        {
            using var game = Table.New();
            var source = (Permanent)game.Place(game.Alice, name);
            var frame = Assert.IsType<ActivatedAbilityDef>(family.From(line.Reading));
            await PlayActivation(game, source, frame, line.Text);
        }
    }

    private static async Task PlayActivation(TestGame game, Permanent source, ActivatedAbilityDef frame,
        string line, bool removeSource = false)
    {
        var rule = Assert.IsType<EffectDef.ForbidAttack>(frame.Effect);
        var chosen = (Permanent)game.Place(game.Bob, "Wind Drake");
        var other = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var walker = (Permanent)game.Place(game.Alice, "Jace Beleren");
        var costs = line[..line.IndexOf(':')].Split(", ", StringSplitOptions.None);
        ActivationCostGame.Stock(source, costs);
        if (ActivationCostGame.FodderNoun(costs) is { } noun)
            ActivationCostGame.Fodder(game, game.Alice, noun);
        if (ActivationCostGame.Mana(costs) is { Length: > 0 } mana)
            game.AddMana(game.Alice, mana);
        game.Script(game.Alice).QueueX(ActivationCostGame.X);
        source.ClearSummoningSickness();
        if (rule.Duration is DurationDef.Conditional { Conditions: [{ Counter: { } counter }] })
            (rule.Who is Affected.ThisObject ? source : chosen).Counters.Add(counter);
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>(), ability => ability.Definition == frame);
        Assert.True(await game.ActivateAsync(game.Alice, ability, rule.Who is Affected.Target ? [chosen] : []));
        if (removeSource && source.IsPresentOnBattlefield) game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        var effects = game.Services.Effects;
        foreach (var attacker in new[] { source, chosen, other })
        {
            var affected = attacker.IsPresentOnBattlefield && (rule.Who switch
            {
                Affected.Each group => group.Includes(attacker, game.Alice),
                Affected.Target => attacker == chosen,
                Affected.ThisObject => attacker == source,
                _ => throw new InvalidOperationException("An attack restriction needs a source, target or group."),
            });
            Assert.Equal(affected, effects.ForbiddenAttack(attacker, game.Alice) is not null);
            Assert.Equal(affected && (rule.Attacked & AttackedKinds.Planeswalker) != 0,
                effects.ForbiddenAttack(attacker, walker) is not null);
            Assert.Null(effects.ForbiddenAttack(attacker, game.Bob));
        }
    }
}
