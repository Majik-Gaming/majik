using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "R")]
public sealed class LeylineOfResonanceFactoryTests
{
    [Fact]
    public void LeylineHasItsPrintedShapeAndOpeningHandAction() =>
        LeylineOfResonanceFactory.Create(owner).Abilities.OfType<Majik.Core.Abilities.OpeningHandAbility>()
            .Should().ContainSingle().Which.Action.Effect.Should().BeNull("it may begin the game on the battlefield (CR 103.6a)");

    public enum Aim { OwnCreature, SameCreatureTwice, TwoCreatures, OpponentsCreature, OpponentsCast, Player }

    [Theory]
    [InlineData(Aim.OwnCreature, true)]
    [InlineData(Aim.SameCreatureTwice, true)]
    [InlineData(Aim.TwoCreatures, false)]
    [InlineData(Aim.OpponentsCreature, false)]
    [InlineData(Aim.OpponentsCast, false)]
    [InlineData(Aim.Player, false)]
    public async Task CopiesTheControllersSpellAimedAtOneDistinctCreatureTheyControl(Aim aim, bool makesCopy)
    {
        using var game = new TestGame();
        game.Place(game.Alice, LeylineOfResonanceFactory.CardName);
        var friend = game.Place(game.Alice, "Grizzly Bears");
        var foe = game.Place(game.Bob, "Grizzly Bears");
        var caster = aim == Aim.OpponentsCast ? game.Bob : game.Alice;
        game.SetTurn(caster);
        object[] targets = aim switch
        {
            Aim.OwnCreature => [friend],
            Aim.SameCreatureTwice => [friend, friend],
            Aim.TwoCreatures => [friend, game.Place(game.Alice, "Grizzly Bears")],
            Aim.OpponentsCreature or Aim.OpponentsCast => [foe],
            Aim.Player => [game.Alice],
            _ => throw new ArgumentOutOfRangeException(nameof(aim)),
        };
        var slots = Seq.Of(targets.Select(_ => TargetSpec.AnyTarget()).ToArray());
        var definition = CardDefinition.Instant("Fixture Leyline Spell", "{R}")
            .WithSpell(new SpellDef(slots, new EffectDef.GainLife(QuantityDef.Of(0)))).Build();
        var card = game.Place(caster, DefinitionBuild.Build(definition, caster), ZoneType.Hand);
        var copies = game.Record<SpellCopiedEvent>();
        game.AddMana(caster, "R");
        Assert.True(await game.CastAsync(caster, card, targets));
        var original = Assert.Single(game.Services.Stack.GetAll().OfType<Spell>());
        if (makesCopy)
            for (var slot = 0; slot < targets.Length; slot++) game.Script(caster).QueueTargets([]);

        await game.ResolveAsync();

        if (!makesCopy) Assert.Empty(copies);
        else
        {
            var copy = Assert.Single(copies);
            Assert.Same(original, copy.Original);
            var spell = Assert.IsType<Spell>(copy.Spell);
            Assert.Same(game.Alice, spell.Controller);
            Assert.Equal(targets, spell.ChosenTargets);
        }
    }
}
