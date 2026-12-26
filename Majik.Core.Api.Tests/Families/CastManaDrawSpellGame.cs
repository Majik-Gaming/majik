using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CastManaDrawSpellGame : SpellRowGame
{
    internal const string Partition = "cast-mana-draw";
    internal const string Truths = "Painful Truths";
    internal const string Spectrum = "Brilliant Spectrum";
    internal const string Words = "converge — You draw X cards and lose X life, where X is the number of colors of mana spent to cast this spell";
    internal const string DiscardWords = "converge — Draw X cards, where X is the number of colors of mana spent to cast this spell. Then discard two cards";
    private const string Fixture = "Instruction Fixture";
    private const int PaidColors = 3;

    internal override string Row => Partition;

    internal override IEnumerable<string> OtherWords =>
    [
        Words.Replace("this spell", "that spell", StringComparison.Ordinal),
        Words.Replace("number of colors of mana", "amount of mana", StringComparison.Ordinal),
        Words.Replace("lose X life", "gain X life", StringComparison.Ordinal),
        DiscardWords + " at random",
    ];

    // Use the printed reading even when the effect is omitted from the fixture or is wrong.
    private static int DiscardCount(Scene scene) => (string)scene.Facts["words"]! switch
    {
        Words => 0,
        DiscardWords => 2,
        var words => throw new InvalidOperationException($"No fixture expectations for '{words}'."),
    };

    internal override async Task PlaySpell(SpellDef? spell, Scene scene)
    {
        var builder = CardDefinition.Instant(Fixture, "{2}{B}");
        if (spell is not null) builder.Spell(_ => { }, spell.Effect);
        var card = scene.Game.Place(scene.You, DefinitionBuild.Build(builder.Build(), scene.You), ZoneType.Hand);
        // The only cards available to discard are drawn by the first instruction (CR 608.2c).
        foreach (var name in ScenarioKit.Library.Take(DiscardCount(scene)))
            scene.Game.Script(scene.You).QueueFromHand(options => options.Single(choice => choice.Name == name));
        scene.Game.AddMana(scene.You, "BGU");
        (await scene.Game.CastAsync(scene.You, card)).Should().BeTrue();
        await scene.Game.ResolveAsync();
    }

    internal override void Check(Snapshot before, Snapshot after) =>
        throw new InvalidOperationException("A cast mana draw game is checked against the scene's printed reading.");

    internal void Check(Scene scene, Snapshot before, Snapshot after)
    {
        var discarded = DiscardCount(scene);
        after[0].Library.Should().Be(before[0].Library - PaidColors);
        after[0].Hand.Should().Equal(ScenarioKit.Library.Take(PaidColors).Skip(discarded));
        after[0].Graveyard.Should().BeEquivalentTo(ScenarioKit.Library.Take(discarded).Append(Fixture));
        after[0].Life.Should().Be(before[0].Life - (discarded == 0 ? PaidColors : 0));
        ScenarioKit.Unchanged(before, after, Enumerable.Range(1, after.Seats.Count - 1).ToArray());
    }

    internal override async Task PlayCard(string name, Variant variant, int seats = 2)
    {
        using var game = Table.New(variant, ScenarioKit.Library, atLeast: seats);
        var table = Table.Of(game);
        var caster = variant == Variant.Copy ? table.Owner : table.You;
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var loseLife = row.OracleText!.Contains("and lose X life", StringComparison.Ordinal);
        var mana = loseLife ? "BGU" : "UBRG";
        var colors = loseLife ? 3 : 4;
        var helper = table.Foe;
        game.SetTurn(caster);

        if (variant == Variant.Replaced || variant == Variant.Plain)
        {
            await ScenarioKit.PutReplacement(game, helper, ScenarioKit.GraveyardReplacement);
            game.SetTurn(caster);
        }

        var draws = game.Record<CardDrawnEvent>();
        var life = game.Record<LifeChangedEvent>();
        var discards = game.Record<DiscardedEvent>();
        var beforeLife = new List<int>();
        var beforeDiscard = new List<int>();
        game.Services.EventBus.Subscribe<LifeChangedEvent>(change =>
        {
            if (change.Player == caster) beforeLife.Add(draws.Count);
        });
        game.Services.EventBus.Subscribe<DiscardedEvent>(discard =>
        {
            if (discard.Player == caster) beforeDiscard.Add(draws.Count);
        });
        var held = loseLife ? [] : PutDiscards(game, caster);

        Card spell;
        if (variant == Variant.ControlChange)
        {
            spell = game.Place(table.Owner, name, ZoneType.Exile);
            ExilePlayPermission.Grant(spell, caster, PermittedCastPrice.ItsManaCost);
            game.AddMana(caster, mana);
            var way = PlayPermissions.Casts(caster, game.Players, game.Alice, 1).Single(w => w.Card == spell).Cost;
            (await game.ActAsync(caster, new PriorityAction.CastSpell(spell, [], AlternativeCost: way))).Should().BeTrue();
        }
        else
        {
            spell = await ScenarioKit.Cast(game, caster, name, mana);
        }

        var original = (Majik.Core.Spells.Spell)game.Services.Stack.Top!;
        original.ChosenX.Should().BeNull();
        if (variant == Variant.SourceLeaves)
        {
            // Another cast of the same object after a zone change uses the new receipt.
            await ScenarioKit.Cast(game, helper, "Counterspell", "UU", original);
            await game.ResolveAsync();
            draws.Should().BeEmpty();
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand, caster);
            game.AddMana(caster, loseLife ? "2B" : "3U");
            (await game.CastAsync(caster, spell)).Should().BeTrue();
            colors = 1;
        }

        Card[] copyDiscards = [];
        if (variant == Variant.Copy)
        {
            if (!loseLife) copyDiscards = PutDiscards(game, table.You);
            await ScenarioKit.Cast(game, table.You, "Twincast", "UU", original);
        }

        await game.ResolveAsync();

        draws.Should().HaveCount(colors).And.OnlyContain(draw => draw.Player == caster);
        if (loseLife)
        {
            var change = life.Should().ContainSingle().Which;
            change.Player.Should().BeSameAs(caster);
            (change.PreviousLife - change.NewLife).Should().Be(colors);
            beforeLife.Should().Equal(colors);
            discards.Should().BeEmpty();
        }
        else
        {
            life.Should().BeEmpty();
            discards.Select(discard => discard.Card).Should().Equal(copyDiscards.Concat(held));
            beforeDiscard.Should().Equal(colors, colors);
        }
        spell.Zone.Should().Be(variant is Variant.Replaced or Variant.Plain ? ZoneType.Exile : ZoneType.Graveyard);
        original.ManaSpent.DistinctColors.Count.Should().Be(loseLife ? 3 : 4);
    }

    private static Card[] PutDiscards(TestGame game, Player player)
    {
        var plains = game.Place(player, "Plains", ZoneType.Hand);
        var swamp = game.Place(player, "Swamp", ZoneType.Hand);
        game.Script(player).QueueFromHand(plains);
        game.Script(player).QueueFromHand(swamp);
        return [plains, swamp];
    }
}
