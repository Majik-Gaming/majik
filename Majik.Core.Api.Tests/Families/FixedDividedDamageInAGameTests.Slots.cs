using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class FixedDividedDamageInAGameTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DivisionBelongsToItsOwnSlotBesideAnotherTargetRequirement(bool damageFirst)
    {
        const string name = "Divided Damage with Two Targets";
        const string divide = name + " deals 4 damage divided as you choose among any number of targets.";
        const string tap = "Tap two target permanents.";
        var text = damageFirst ? $"{divide}\n{tap}" : $"{tap}\n{divide}";
        var card = new CardEntity { Name = name, ManaCost = "{R}", TypeLine = "Instant", Layout = "normal", OracleText = text };
        var generated = DefinitionGenerator.Generate(card);
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        using var game = Seats(2);
        var spell = game.Place(game.Alice, DefinitionBuild.Build(generated.Card!.Definition, game.Alice), ZoneType.Hand);
        var first = (Permanent)game.Place(game.Bob, "Island");
        var second = (Permanent)game.Place(game.Bob, "Forest");
        object[] permanents = [first, second];
        object[] recipients = [game.Bob];
        game.Script(game.Alice).QueueTargets(damageFirst ? recipients : permanents);
        game.Script(game.Alice).QueueTargets(damageFirst ? permanents : recipients);
        game.Script(game.Alice).QueueDamageDivision(4);
        game.AddMana(game.Alice, "R");
        Assert.True(await game.CastAsync(game.Alice, spell));
        var stack = Assert.IsType<StackSpell>(game.Services.Stack.Top);
        Assert.Equal(damageFirst ? 0 : 1, stack.DamageDivisionSlot);
        Assert.Equal(4, Assert.Single(stack.ChosenDamageDivision!).Amount);
        await game.ResolveAsync();
        Assert.True(first.IsTapped);
        Assert.True(second.IsTapped);
        Assert.Equal(16, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task ProtectionGainedAfterAnnouncementRemovesOnlyThatShare()
    {
        using var game = Seats(2);
        var target = (Permanent)game.Place(game.Bob, "Wall of Omens");
        var spell = game.Place(game.Alice, "Pyrotechnics", ZoneType.Hand);
        await Cast(game, spell, "4R", [target, game.Bob], [3, 1]);
        game.Script(game.Bob).QueueChoiceIndex(3); // Red.
        await ScenarioKit.Cast(game, game.Bob, "Brave the Elements", "W");
        await game.ResolveAsync();
        Assert.Equal(0, target.MarkedDamage);
        Assert.Equal(19, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task ReplacementDoublesEachAnnouncedShareAfterDivision()
    {
        using var game = Seats(4);
        game.Place(game.Alice, "Furnace of Rath");
        var spell = game.Place(game.Alice, "Boulderfall", ZoneType.Hand);
        await Cast(game, spell, "6RR", [game.Bob, game.Carol], [4, 1]);
        var hits = game.Record<DamageDealtEvent>();
        await game.ResolveAsync();
        Assert.Equal(new[] { 8, 2 }, hits.Select(hit => hit.Amount));
        Assert.Equal(12, game.Bob.LifeTotal);
        Assert.Equal(18, game.Carol.LifeTotal);
    }
}
