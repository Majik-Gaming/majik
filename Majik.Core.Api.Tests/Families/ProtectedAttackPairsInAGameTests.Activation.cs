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
using Xunit.Sdk;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ProtectedAttackPairsInAGameTests
{
    private const string ActivationLine = "{W}: " + Shield;

    public static IPlaysLine LineGame => new CardLineGame(PlayActivationLines);

    [Fact]
    public async Task TheActivationUsesItsResolvingControllerAfterTheSourceLeaves()
    {
        var definition = ActivationFixture();
        var frame = Assert.IsType<ActivatedAbilityDef>(Assert.Single(definition.Faces[0].Abilities));
        await PlayActivationFixture(definition, frame);
    }

    internal static async Task FixtureRejectsActivationRemoval()
    {
        var definition = ActivationFixture();
        var face = Assert.Single(definition.Faces);
        var frame = Assert.IsType<ActivatedAbilityDef>(Assert.Single(face.Abilities));
        await PlayActivationFixture(definition, frame);

        var stripped = new CardDefinition(definition.Name, definition.Layout,
            Seq.Of(new FaceDef(face.Printed, spell: face.Spell)), definition.DefinitionKey);
        await Assert.ThrowsAsync<SingleException>(() => PlayActivationFixture(stripped, frame));
    }

    private static CardDefinition ActivationFixture() =>
        Definition("Shield Adept", "Creature — Human Wizard", ActivationLine);

    private static async Task PlayActivationFixture(CardDefinition definition, ActivatedAbilityDef frame)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
        await PlayActivation(game, source, frame, ActivationLine, removeSource: true);
    }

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
