using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("each Aura's lines resolve together at two and four seats beside a response, a replacement, or a control change")]
public sealed class ControllerAuraCardsInAGameTests
{
    private const string Host = StaticBonusLinesInAGameTests.Host;
    private const string EnchantOwn = "Enchant " + ControllerAuraClauseInAGameTests.Own;
    private static readonly StaticBonusFamily Bonus = new();

    private static bool ReturnsOnDeparture(CardEntity row) => PrintedLines.Of(row).Any(line =>
        line.RecordText == "When this Aura is put into a graveyard from the battlefield, return it to its owner's hand.");

    internal static bool Selects(CardEntity row) =>
        row.TypeLine.Contains("Aura", StringComparison.Ordinal)
        && AuraEnchant.Clause(row.OracleText) == ControllerAuraClauseInAGameTests.Own
        && NamedCardFactory.DeclaredDefinitionOf(row.Name)?.Faces is [var face]
        && face.Abilities.OfType<EnchantCreatureFamily.EnchantCreatureDef>().Any(enchant => enchant.Words == EnchantOwn)
        && (PrintedLines.Of(row).Count(line => Bonus.Read(row, line) is not null) == 1 || ReturnsOnDeparture(row));

    public static TheoryData<string, int> Cards()
    {
        var data = new TheoryData<string, int>();
        foreach (var row in EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
                     .Where(row => !row.IsAnotherPrinting && Selects(row)))
        {
            data.Add(row.Name, 2);
            data.Add(row.Name, 4);
        }
        return data;
    }

    [SlicedTheory(CardRows = true)]
    [MemberData(nameof(Cards))]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task TheDeckBuiltAuraPlaysAllItsLinesBesideAnotherEffect(string name, int seats) => Play(name, seats);

    [Theory]
    [InlineData(Variant.ControlChange)]
    [InlineData(Variant.Copy)]
    public async Task TheAttachedAndGroupBonusesUseTheChangedOrCopiedAura(Variant variant)
    {
        await Play("Cartouche of Solidarity", 4, variant);
        await Play("Emblem of the Warmind", 4, variant);
    }

    internal static async Task Play(string name, int seats = 2, Variant variant = Variant.Plain)
    {
        using var game = new TestGame(alice: new(Deck: [name, .. KeywordLines.Library]),
            carol: seats >= 3 ? new() : null, dave: seats == 4 ? new() : null, playersGame: true);
        Table.Count();
        var foe = game.Players[^1];
        game.Place(foe, "Island", ZoneType.Library);
        var aura = (Permanent)game.Alice.Zones.Library.GetCards().First();
        Assert.True(CardImplementation.IsPlayable(aura, out var refusal), refusal);
        game.Services.Zones.MoveCard(aura, ZoneType.Library, ZoneType.Hand);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var printed = PrintedLines.Of(row);
        var flash = printed.Any(line => line.Text == "Flash");
        var trigger = printed.Select(line => line.Text).SingleOrDefault(text => text.StartsWith("When this Aura enters, ", StringComparison.Ordinal));
        const string entry = "When this Aura enters, ";
        var discard = trigger is { } enters ? DiscardInstructionGame.Read(enters[entry.Length..].TrimEnd('.')) : null;
        if (discard is { Targets: true }) DiscardInstructionGame.FillHands(game);
        var createsWarriors = trigger?.Contains("Warrior creature token", StringComparison.Ordinal) == true;
        var draws = trigger?.EndsWith("draw a card.", StringComparison.Ordinal) == true;
        var marksDamage = trigger?.Contains("deals 4 damage", StringComparison.Ordinal) == true;
        var stopsBlocking = trigger?.Contains("can't block this turn", StringComparison.Ordinal) == true;
        var hexproof = trigger?.Contains("gains hexproof until end of turn", StringComparison.Ordinal) == true;
        var recentHexproof = printed.Any(line => line.Text == "As long as this Aura entered this turn, enchanted creature has hexproof.");
        var holdsEnemy = trigger is { } holds
            && (holds.StartsWith("When this Aura enters, exile target creature an opponent controls until ", StringComparison.Ordinal)
                || holds.StartsWith("When this Aura enters, exile target nonland permanent an opponent controls until ", StringComparison.Ordinal));
        var bonus = printed.Select(line => Bonus.Read(row, line)).OfType<LineReading>().SingleOrDefault();
        var parts = bonus is null ? null : StaticBonusFamily.Parse(bonus.Parameters)!;
        string[] shown = parts is null ? [] : StaticBonusProof.Shown(parts).ToArray();
        var groupBonus = parts?.IsGroup == true;

        var host = (Permanent)game.Place(game.Alice, Host);
        var other = (Permanent)game.Enter(game.Alice, Host);
        var enemy = (Permanent)game.Place(foe, Host);
        var walker = marksDamage && game.Players.Count >= 4 ? game.Enter(foe, new Planeswalker("Fixture walker", "{6}", 6)) : null;
        game.Place(game.Alice, "Forest");
        var secondAura = (Permanent)game.Place(game.Bob, "Pacifism", ZoneType.Hand);
        game.Services.Zones.MoveCard(secondAura, ZoneType.Hand, ZoneType.Battlefield, game.Bob,
            auraEntry: AuraEntry.AttachedTo(host));
        if (createsWarriors) await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        var dredger = draws ? game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard) : null;
        var milled = game.Alice.Zones.Library.GetCards().Take(5).ToArray();
        if (draws) game.Script(game.Alice).QueueYesNo(true);
        KeywordLines.Give(game, game.Alice, KeywordLines.Mana(row.ManaCost));
        if (flash) game.SetTurn(foe, StepStateType.Upkeep);
        Assert.Contains(aura.InstanceId, PriorityLegalActions.Build(game.Context(game.Alice)).CastableCardIds);
        var offered = await KeywordLines.TargetsOffered(game, () => game.CastAsync(game.Alice, aura, host));
        Assert.True(offered.ToHashSet().SetEquals([host, other]));
        Assert.True(game.Alice.ManaPool.IsEmpty);
        Assert.Equal((3, 5), StaticBonusProof.Stats(host));
        Assert.All(shown, keyword => Assert.False(host.HasEffectiveKeyword(keyword), keyword));
        if (marksDamage || stopsBlocking || holdsEnemy) game.Script(game.Alice).QueueTargets([walker ?? enemy]);
        var discarded = game.Record<Majik.Core.Events.DiscardedEvent>();
        if (discard is { Targets: true }) game.Script(game.Alice).QueueTargets([foe]);
        if (hexproof)
        {
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(foe));
            Assert.Same(host, aura.AttachedTo);
            Assert.False(host.HasEffectiveKeyword("Hexproof"));
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(foe,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context(foe));
            await ScenarioKit.Cast(game, foe, "Lightning Bolt", "R", host);
        }
        await game.ResolveAsync();

        if (discard is { Targets: true })
        {
            Assert.Equal(discard.Count, discarded.Count);
            Assert.All(discarded, item => Assert.Same(foe, item.Player));
        }
        Assert.Equal(ZoneType.Battlefield, aura.Zone);
        Assert.Same(host, aura.AttachedTo);
        Assert.Same(host, secondAura.AttachedTo);
        Assert.Equal(holdsEnemy ? ZoneType.Exile : ZoneType.Battlefield, enemy.Zone);
        var (power, toughness) = parts?.Change ?? (0, 0);
        Assert.Equal((3 + power, 5 + toughness), StaticBonusProof.Stats(host));
        Assert.All(shown, keyword => Assert.True(host.HasEffectiveKeyword(keyword), keyword));
        var grantsHexproof = hexproof || recentHexproof
            || shown.Contains("Hexproof", StringComparer.OrdinalIgnoreCase);
        Assert.Equal(grantsHexproof, host.HasEffectiveKeyword("Hexproof"));
        if (hexproof) Assert.Equal(3, host.MarkedDamage);
        if (grantsHexproof)
        {
            var targets = TargetEvaluator.Candidates(TargetSpec.CreaturePermanent, game.Context(foe), new TargetChooser(foe));
            Assert.DoesNotContain(host, targets);
            Assert.Contains(other, targets);
        }
        Assert.Equal(groupBonus, other.HasEffectiveKeyword("Haste"));
        Assert.Equal(groupBonus, BlockLegality.CanAttack(other, out _));
        Assert.False(enemy.HasEffectiveKeyword("Haste"));
        Assert.Equal(marksDamage && walker is null ? 4 : 0, enemy.MarkedDamage);
        if (walker is not null) Assert.Equal(2, walker.Loyalty);
        Assert.Equal(stopsBlocking, game.Services.Effects.HasRestriction(enemy, CombatRestriction.CannotBlock));
        Assert.False(game.Services.Effects.HasRestriction(other, CombatRestriction.CannotBlock));
        if (dredger is not null)
        {
            Assert.Same(dredger, Assert.Single(game.Alice.Zones.Hand.GetCards()));
            Assert.Equal(milled, game.Alice.Zones.Graveyard.GetCards());
            Assert.Equal(0, game.Alice.CardsDrawnThisTurn);
        }
        if (createsWarriors)
        {
            var tokens = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken).ToArray();
            Assert.Equal(2, tokens.Length);
            Assert.All(tokens, token =>
            {
                Assert.Equal((1, 1), StaticBonusProof.Stats(token));
                Assert.Contains(CardSubtype.Warrior, token.GetEffectiveSubtypes());
                Assert.Equal([ManaColor.White], token.TokenColorsOverride);
                Assert.True(CombatAbilities.HasKeyword(token, "Vigilance"));
            });
        }

        if (variant == Variant.Copy)
        {
            if (groupBonus)
            {
                aura.ChangeController(foe);
                host.ChangeController(foe);
            }
            var triggers = game.Services.Triggers;
            var mark = triggers.PendingCount;
            var copies = TokenFactory.CreateCopies(aura, game.Alice, 1, game.Services.Zones,
                auraEntry: AuraEntry.AttachedTo(other));
            triggers.Withdraw(triggers.QueuedSince(mark));
            Assert.Equal(createsWarriors ? 2 : 1, copies.Count);
            Assert.All(copies, copy => Assert.Same(other, copy.AttachedTo));
            Assert.Equal((3 + copies.Count * power, 5 + copies.Count * toughness), StaticBonusProof.Stats(other));
            Assert.All(shown, keyword => Assert.True(other.HasEffectiveKeyword(keyword), keyword));
            if (recentHexproof) Assert.True(other.HasEffectiveKeyword("Hexproof"));
            foreach (var copy in copies) game.Leave(copy, ZoneType.Graveyard);
            if (groupBonus)
            {
                Assert.False(other.HasEffectiveKeyword("Haste"));
                aura.ChangeController(game.Alice);
                host.ChangeController(game.Alice);
            }
        }
        if (variant == Variant.ControlChange)
        {
            aura.ChangeController(foe);
            host.ChangeController(foe);
            game.CheckStateBasedActions();
            Assert.Same(host, aura.AttachedTo);
            Assert.Equal((3 + power, 5 + toughness), StaticBonusProof.Stats(host));
            Assert.Equal(groupBonus, enemy.HasEffectiveKeyword("Haste"));
            Assert.False(other.HasEffectiveKeyword("Haste"));
            aura.ChangeController(game.Alice);
            host.ChangeController(game.Alice);
        }

        // CR 704.5m: the theft removes the controller-restricted Aura, while the other Aura stays attached.
        host.ChangeController(foe);
        game.CheckStateBasedActions();
        Assert.Same(foe, host.Controller);
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        if (ReturnsOnDeparture(row))
        {
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Hand, aura.Zone);
            Assert.Contains(aura, game.Alice.Zones.Hand.CardsView);
        }
        Assert.Equal(ZoneType.Battlefield, enemy.Zone);
        Assert.Equal(ZoneType.Battlefield, secondAura.Zone);
        Assert.Same(secondAura, Assert.Single(host.Attachments));
        Assert.Equal((3, 5), StaticBonusProof.Stats(host));
        Assert.False(BlockLegality.CanAttack(other, out _));
        if (hexproof || stopsBlocking)
        {
            await game.RunTurnAsync(foe);
            Assert.False(host.HasEffectiveKeyword("Hexproof"));
            Assert.False(game.Services.Effects.HasRestriction(enemy, CombatRestriction.CannotBlock));
        }
    }
}
