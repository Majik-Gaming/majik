using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "Guard")]
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("that every printed entry keyword of the pool makes its token once and attaches, and costs what it prints")]
public sealed class EquipmentEntryPoolGuardTests
{
    private static readonly EmbeddedCardRepository Repo = new();

    // Compare with the printed pool independently of KeywordBinder and its trigger tags.
    public static TheoryData<string, string, int> PrintedEntries()
    {
        var entries = new TheoryData<string, string, int>();
        foreach (var card in Repo.Search(q: null, implementedOnly: false, limit: int.MaxValue))
        {
            var texts = card.Faces.Count == 0 ? [card.OracleText] : card.Faces.Select(face => face.OracleText);
            var keywords = texts.SelectMany(text => (text ?? "").Split('\n'))
                .Select(line => Regex.Replace(line, @"\([^()]*\)", "").Trim())
                .Where(line => line is "Living weapon" or "For Mirrodin!" or "Job select");
            foreach (var group in keywords.GroupBy(line => line))
                entries.Add(card.Name, group.Key, group.Count());
        }
        return entries;
    }

    [Theory]
    [MemberData(nameof(PrintedEntries))]
    public async Task PrintedEntry_BindsOncePerInstance_AndLivingWeaponCreatesAGerm(string name, string keyword, int count)
    {
        using var faults = EngineDiagnostics.Collect();
        using var game = new TestGame();
        var equipment = Assert.IsAssignableFrom<Permanent>(game.Game.CreateCard(game.Alice, name));
        Assert.Equal(count, equipment.Abilities.OfType<TriggeredAbility>().Count(a => a.KeywordName == keyword));
        if (keyword != "Living weapon") return;

        var lord = (Permanent)game.Place(game.Alice, "Wastes");
        game.Services.Effects.Register(PtEffects.Lord(lord, (CardSubtype?)null));
        var moves = game.Record<CardMovedEvent>();
        await game.EnterAsync(game.Alice, equipment);
        Assert.Equal(count, game.Services.Triggers.PendingCount);
        Assert.Empty(EquipmentEntryInAGameTests.GermEntries(moves));
        await game.ResolveAsync();

        var germs = EquipmentEntryInAGameTests.GermEntries(moves);
        Assert.Equal(count, germs.Length);
        foreach (var entry in germs)
        {
            var germ = Assert.IsType<Creature>(entry.Card);
            Assert.Same(game.Alice, germ.Controller);
            EquipmentEntryInAGameTests.AssertGerm(germ);
            Assert.Single(moves, move => move.Card == germ);
        }
        EquipmentEntryInAGameTests.AssertAttached(equipment, (Permanent)germs[^1].Card);
        Assert.Empty(faults.Faults);
    }

    public static IEnumerable<object[]> ImplementedLivingWeapon() => PrintedEntries()
        .Where(row => (string)row[1] == "Living weapon" && ImplementedCardNames.All.Contains((string)row[0]))
        .Select(row => new[] { row[0] });

    [Theory]
    [MemberData(nameof(ImplementedLivingWeapon))]
    public Task ImplementedLivingWeapon_CastsWithItsPrintedCost(string name)
    {
        if (name == TangleweaveArmorInAGameTests.Armor) return TangleweaveArmorInAGameTests.CastAndReequip();
        // A counted Germ lives only if something is counted; its own class seats that board.
        if (LivingWeaponInAGameTests.CountedGerms.ContainsKey(name))
            return LivingWeaponInAGameTests.ACountedLivingWeaponIsOnItsGerm(name, 2);
        var cost = Repo.GetByName(name)!.ManaCost switch
        {
            "{3}" => 3,
            "{5}" => 5,
            "{7}" => 7,
            var printed => throw new InvalidOperationException($"Add a cast fixture for {name}'s printed cost {printed}."),
        };
        int? size = name switch
        {
            "Batterskull" => 4,
            "Kaldra Compleat" => 5,
            "Nettlecyst" => 1,
            _ => null,
        };
        return EquipmentEntryInAGameTests.CastEquipment_StacksOneTriggerBeforeCreatingAndAttaching(name, cost, size);
    }
}
