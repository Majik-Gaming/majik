using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed record GroupAttackRequirementCase(string Subject)
{
    public static GroupAttackRequirementCase? Of(LineReading reading) =>
        reading.Parameters.Split(';') is [var group, "each combat if able"] ? new(group) : null;

    private static readonly StaticCombatRestrictionFamily Family = new();

    public static GroupAttackRequirementCase? On(CardEntity card, PrintedLine line) =>
        Family.Read(card, line) is { } reading ? Of(reading) : null;

    public static bool Exists(CardEntity card) =>
        PrintedLines.Of(card).Any(line => On(card, line) is not null);

    public static bool Enchants(CardEntity card) => EmbeddedCardRepository.HasFactory(card.Name)
        && PrintedLines.Of(card).Any(line => On(card, line) is { Subject: "Enchanted creature" });

    public static async Task CastAura(CardEntity card)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var aura = (Permanent)await ScenarioKit.Cast(game, game.Alice, card.Name, card.ManaCost!, host);
        await game.ResolveAsync();
        Assert.Same(host, aura.AttachedTo);
        Assert.Same(game.Alice, aura.Controller);
    }

    private bool Attached => Subject is "Enchanted creature" or "Equipped creature";

    // CR 109.5, 508.1d, 613.11. Predict from the printed group and the probe's live traits.
    private bool Matches(Permanent source, Permanent creature) => Subject switch
    {
        "All creatures" or "Creatures" => true,
        "Creatures your opponents control" => source.Controller is { } you && creature.Controller is { } other
            && you.Game!.AreOpponents(you.Id, other.Id),
        "Goblin creatures" => CurrentCharacteristics.HasSubtype(creature, CardSubtype.Goblin),
        "Other Goblin creatures you control" => creature != source && creature.Controller == source.Controller
            && CurrentCharacteristics.HasSubtype(creature, CardSubtype.Goblin),
        "Juggernauts you control" => creature.Controller == source.Controller
            && CurrentCharacteristics.HasSubtype(creature, CardSubtype.Juggernaut),
        "Enchanted creature" or "Equipped creature" => creature == source.AttachedTo,
        _ => throw new InvalidOperationException($"No group attack game for {Subject}."),
    };

    private static AttackRequest Request(TestGame game, Player active) =>
        new(active, CombatDeclarationRules.EligibleAttackers(active, game.Players, game.Services.Effects),
            game.Players, game.Services.Effects, game.Services.AttackRestrictions);

    private void Setup(TestGame game, Permanent source, Player? attachTo)
    {
        if (Subject == "Other Goblin creatures you control" && source.IsEffectivelyCreature())
            game.Services.Effects.Register(TypeEffects.AddSubtype(source, CardSubtype.Goblin));
        foreach (var player in game.Players)
        {
            var bears = (Permanent)game.Place(player, "Grizzly Bears");
            var goblin = (Permanent)game.Place(player, "Grizzly Bears");
            var juggernaut = (Permanent)game.Place(player, "Grizzly Bears");
            game.Services.Effects.Register(TypeEffects.AddSubtype(goblin, CardSubtype.Goblin));
            game.Services.Effects.Register(TypeEffects.AddSubtype(juggernaut, CardSubtype.Juggernaut));
            foreach (var sample in new[] { bears, goblin, juggernaut }) sample.ClearSummoningSickness();
            if (Attached && player == attachTo) source.AttachTo(bears);
        }
    }

    public async Task Observe(TestGame game, Permanent source, Scene scene)
    {
        Setup(game, source, scene.Game.Bob);
        var expected = game.Players.SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>()
            .Where(c => c.IsEffectivelyCreature() && Matches(source, c)).ToList();
        var offered = new List<Permanent>();
        var attacks = game.Record<CreatureAttacksEvent>();
        var turn = 2;
        foreach (var player in game.Players)
        {
            var asked = false;
            game.Script(player).QueueAttackers(_ =>
            {
                asked = true;
                var request = Request(game, player);
                offered.AddRange(request.MustAttack);
                return request.Repair(CombatPlan.None);
            });
            await game.RunTurnAsync(player, turn++);
            Assert.True(asked, $"{player.Name} reached declare attackers");
        }
        scene.Facts["GroupAttackExpected"] = expected;
        scene.Facts["GroupAttackOffered"] = offered;
        scene.Facts["GroupAttackDeclared"] = attacks.Select(e => e.Attacker).ToList();
    }

    public static void CheckScene(Scene scene)
    {
        var expected = (List<Permanent>)scene.Facts["GroupAttackExpected"]!;
        Assert.Equal(expected, (List<Permanent>)scene.Facts["GroupAttackOffered"]!);
        Assert.Equal(expected, (List<Permanent>)scene.Facts["GroupAttackDeclared"]!);
    }

    public static async Task Play(string name, Variant variant, bool omitLine = false, bool textRoute = false)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var printed = PrintedLines.Of(card);
        var reading = Assert.Single(printed.Select(line => On(card, line)).OfType<GroupAttackRequirementCase>());
        var attacker = reading.Subject == "Creatures your opponents control" || reading.Attached ? table.Foe : table.You;
        var defender = attacker == table.You ? table.Foe : table.You;
        var source = reading.Attached
            ? AttachedCombatRestrictionInAGameTests.PlaceAura(game, table, name,
                (Permanent)game.Place(attacker, "Grizzly Bears"), textRoute)
            : textRoute ? game.Place(table.You, (Permanent)new ScryfallCardFactory(EmbeddedCardRepository.Shared, effects: game.Services.Effects)
                .Create(name, table.You)) : table.Put(name);
        reading.Setup(game, source, attachTo: null);
        if (omitLine) game.Services.Effects.Register(AbilityEffects.LoseAll(source));
        var request = Request(game, attacker);

        var required = request.Eligible.Where(c => reading.Matches(source, c)).ToArray();
        Assert.NotEmpty(required);
        Assert.Equal(required, request.MustAttack);
        Assert.Equal(required.Length, request.RequirementsToObey);
        Assert.NotNull(request.Check(CombatPlan.None));
        var attack = new CombatPlan(required.Select(c => new AttackerDeclaration(c, defender)).ToArray());
        Assert.Null(request.Check(attack));

        foreach (var pair in printed.Select(line => StaticCombatPairCase.On(card, line)).OfType<StaticCombatPairCase>())
        {
            // A pair clause sharing the required group also constrains its blockers (CR 509.1b).
            Assert.Equal(reading.Subject, pair.Subject);
            Assert.Equal("Walls", pair.Other);
            Assert.False(pair.BlockerSide || pair.Except);
            var wall = (Permanent)game.Place(defender, "Wall of Stone");
            var ordinary = (Permanent)game.Place(defender, "Grizzly Bears");
            foreach (var creature in required)
            {
                Assert.False(BlockLegality.CanBlock(wall, creature, out _));
                Assert.True(BlockLegality.CanBlock(ordinary, creature, out _));
            }
        }

        var attacks = game.Record<CreatureAttacksEvent>();
        Permanent[]? atCombat = null;
        game.Script(attacker).QueueAttackers(eligible =>
        {
            // CR 508.1a, 508.1d: an earlier step may have added an eligible member of the printed group.
            atCombat = eligible.Where(creature => reading.Matches(source, creature)).ToArray();
            var liveRequest = Request(game, attacker);
            Assert.Equal(atCombat, liveRequest.MustAttack);
            return new CombatPlan(atCombat.Select(creature => new AttackerDeclaration(creature, defender)).ToArray());
        });
        await game.RunTurnAsync(attacker);
        Assert.NotNull(atCombat);
        // A later step may add a member; none that had to attack before the turn may drop out.
        Assert.All(required, creature => Assert.Contains(creature, atCombat));
        Assert.Equal(atCombat, attacks.Select(e => e.Attacker));
    }
}
