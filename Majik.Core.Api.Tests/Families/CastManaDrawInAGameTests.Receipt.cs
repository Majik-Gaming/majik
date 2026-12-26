using FluentAssertions;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CastManaDrawInAGameTests
{
    [Theory]
    [InlineData(Truths, 3, 3)]
    [InlineData(Spectrum, 4, 0)]
    public async Task ACopyOfACardThatIsCastReadsItsOwnPayment(string name, int colors, int life)
    {
        string[] lands = name == Truths ? ["Swamp", "Forest", "Island"] : ["Island", "Swamp", "Forest", "Mountain"];
        var table = LiveTable.Create(new Seat(Battlefield: ["Demilich", .. lands], Graveyard: [name]), new Seat());
        var lich = table.In(table.Alice, ZoneType.Battlefield, "Demilich");
        var original = table.In(table.Alice, ZoneType.Graveyard, name);
        table.Attack.Add(lich.InstanceId);
        table.PreferTargets.Add(original.InstanceId);
        table.PreferTargets.Add(table.Bob.Id);

        using var facade = table.Facade;
        var cast = new List<Spell>();
        facade.EventBus.Subscribe<SpellCastEvent>(e =>
        {
            if (e.Spell is Spell spell && spell.Card.Name == name) cast.Add(spell);
        });
        await table.RunAsync(_ => null);

        table.Problems.Should().BeEmpty();
        var copy = cast.Should().ContainSingle().Which;
        copy.Card.Should().NotBeSameAs(original);
        copy.ManaSpent.DistinctColors.Should().HaveCount(colors);
        copy.ManaSpent.Total.Should().Be(colors);
        table.Alice.LifeTotal.Should().Be(20 - life);
        original.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    public async Task ConvokeAndTheSpellsColorDoNotAddColorsToItsPayment()
    {
        using var game = NewGame();
        var fixture = CardDefinition.Sorcery("Convoke Receipt Fixture", "{2}{B}")
            .WithKeyword("Convoke")
            .Spell(static _ => { }, new EffectDef.Draw(new QuantityDef.CastManaSpent.Colors()))
            .Build();
        var card = game.Place(game.Alice, DefinitionBuild.Build(fixture, game.Alice), ZoneType.Hand);
        game.Place(game.Alice, "Llanowar Elves");
        game.Place(game.Alice, "Savannah Lions");
        game.Script(game.Alice).QueueChoice(options => options);
        game.AddMana(game.Alice, "B");

        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        ((Spell)game.Services.Stack.Top!).ManaSpent.Total.Should().Be(1);
        ((Card)card).SetColorIndicator([ManaColor.White, ManaColor.Green, ManaColor.Blue]);
        CurrentCharacteristics.Colors(card).Should().Contain([ManaColor.White, ManaColor.Green, ManaColor.Blue]);
        var draws = game.Record<CardDrawnEvent>();
        await game.ResolveAsync();
        draws.Should().ContainSingle();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(20)]
    public async Task ASpellAndAHundredCopiesReadTheirOwnTotalAndColorlessSpend(int paid)
    {
        using var game = new TestGame(alice: new(Deck: [.. Enumerable.Repeat("Island", 50)]), bob: new(Deck: ScenarioKit.Library));
        var fixture = CardDefinition.Sorcery("Receipt Fixture", $"{{{paid}}}")
            .Spell(static _ => { }, new EffectDef.Sequence(Seq.Of<EffectDef>(
                new EffectDef.Draw(new QuantityDef.CastManaSpent.Total()),
                new EffectDef.Draw(new QuantityDef.CastManaSpent.OfColor(ManaColor.Colorless)))))
            .Build();
        var card = game.Place(game.Alice, DefinitionBuild.Build(fixture, game.Alice), ZoneType.Hand);
        var draws = game.Record<CardDrawnEvent>();
        game.AddMana(game.Alice, "C" + new string('B', paid - 1));
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        var original = (Spell)game.Services.Stack.Top!;
        using (game.Game.EnterScope())
            for (var copy = 0; copy < 100; copy++) SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original, game.Bob);

        await game.ResolveAsync();
        draws.Should().HaveCount(paid + 1).And.OnlyContain(draw => draw.Player == game.Alice);
        original.ManaSpent.Total.Should().Be(paid);
    }
}
