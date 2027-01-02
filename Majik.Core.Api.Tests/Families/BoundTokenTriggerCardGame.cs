using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Spells;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal static class BoundTokenTriggerCardGame
{
    internal static Func<Task>? Plan(TestGame game, Table table, CardEntity card, TriggeredAbilityDef printed) =>
        Plan(game, table, printed, () => table.Put(card.Name),
            () => game.Place(table.Owner, card.Name, ZoneType.Hand));

    internal static Func<Task>? PlanFixture(TestGame game, TriggeredAbilityDef printed, TriggeredAbilityDef? installed,
        bool doubled = false, bool sourceLeaves = false)
    {
        var table = Table.Of(game);
        Card Build(ZoneType zone)
        {
            const string name = "Fixture Source";
            var definition = printed.When is TriggerDef.ObjectEnters
                ? CardDefinition.Artifact(name, "{2}")
                : CardDefinition.Creature(name, "{2}{R}", 3, 4);
            if (installed is not null) definition.WithAbility(installed);
            return game.Place(table.You, (Card)DefinitionBuild.Build(definition.Build(), table.You), zone);
        }

        return Plan(game, table, printed, () => (Permanent)Build(ZoneType.Battlefield), () => Build(ZoneType.Hand),
            doubled, sourceLeaves);
    }

    private static Func<Task>? Plan(TestGame game, Table table, TriggeredAbilityDef printed,
        Func<Permanent> put, Func<Card> spell, bool doubled = false, bool sourceLeaves = false) =>
        (printed.When, printed.Effect) switch
    {
        (TriggerDef.AttacksSelf, EffectDef.Instructions { Steps: [EffectDef.PutCounters, EffectDef.CreateCreatureTokens tokens] })
            when tokens.Count is QuantityDef.SourcePower => () => Attack(game, table, put, tokens, doubled, sourceLeaves),
        (TriggerDef.AttacksSelf, EffectDef.FlipCoins flip)
            when flip.TokensPerWin() is { } tokens => () => AttackWithFlips(game, table, put, tokens, doubled, sourceLeaves),
        (TriggerDef.AttacksSelf, EffectDef.CreateCreatureTokens tokens)
            when CreatureTokenEffectFamily.CountsNonFaerieAttackers(tokens)
                => () => AttackWithNonFaeries(game, table, put, tokens, doubled, sourceLeaves),
        (TriggerDef.AttacksSelf, EffectDef.CreateCreatureTokens tokens)
            when CreatureTokenEffectFamily.IsCountedAttackingBatch(tokens) => () => AttackWithGraveyard(game, table, put, tokens, doubled, sourceLeaves),
        (TriggerDef.CombatDamageSelf, EffectDef.CreatePredefinedTokens tokens)
            when PredefinedTokensRow.HitArtifactCount(tokens) is not null => () => HitArtifactController(game, table, put, tokens, doubled, sourceLeaves),
        (TriggerDef.CombatDamageSelf, EffectDef.Instructions joined)
            when JoinedRow.IsCombatDamageTokenJoin(joined) => () => CombatHit(game, table, put, joined, doubled, sourceLeaves),
        (TriggerDef.EntersSelf, EffectDef.CreateCreatureTokens tokens)
            when tokens.Count is QuantityDef.Scaled { Inner: QuantityDef.CommanderCastCount }
                => () => EnterAfterCommanderCasts(game, table, spell, tokens, doubled, sourceLeaves),
        (TriggerDef.ObjectEnters, EffectDef.Instructions { Steps: [EffectDef.SacrificeSource, EffectDef.CreateCreatureTokens tokens] })
            when tokens.Count is QuantityDef.TriggeringPermanentManaValue { SaysCreature: true }
                => () => SacrificeForEntry(game, table, put, tokens, doubled, sourceLeaves),
        (TriggerDef.SpellCast, EffectDef.Instructions { Steps: [EffectDef.CounterTriggeringCast, EffectDef.CreateCreatureTokens tokens] })
            when tokens.Count is QuantityDef.TriggeringCastManaSpent { SaysCastIt: false }
                => () => CounterOwnCast(game, table, put, tokens, doubled, sourceLeaves),
        (TriggerDef.SelfCast, EffectDef.CreateCreatureTokens { Count: QuantityDef.TriggeringCastManaSpent { SaysCastIt: true } } tokens)
            => () => AtCast(game, table, spell, tokens, doubled),
        (TriggerDef.LeavesSelf, EffectDef.CreateCreatureTokens { Count: QuantityDef.SourcePower } tokens)
            => () => Leave(game, table, put, tokens, doubled),
        (TriggerDef.DiesSelf, EffectDef.CreatePredefinedTokens { Count: QuantityDef.SourcePower } tokens)
            => () => Die(game, table, put, tokens, doubled),
        _ => null,
    };

    private static async Task Attack(TestGame game, Table table, Func<Permanent> put, EffectDef.CreateCreatureTokens tokens,
        bool doubled, bool sourceLeaves)
    {
        var source = put();
        var power = source.GetEffectivePower();
        var counters = source.Counters.Count(CounterType.PlusOnePlusOne);
        if (!doubled) game.Place(table.You, "Hardened Scales");
        game.SetTurn(table.You);
        source.ClearSummoningSickness();
        await DefendingPlayerDamageInAGameTests.Declare(game, table.You, (source, table.Foe));
        if (sourceLeaves) await DepartWithTriggerWaiting(game, table.You, source);
        await game.ResolveAsync();

        var added = sourceLeaves ? 0 : 2;
        if (!sourceLeaves) Assert.Equal(counters + added, source.Counters.Count(CounterType.PlusOnePlusOne));
        Check(game, table.You, tokens, (power + added) * (doubled ? 2 : 1), source);
    }

    private static async Task AttackWithGraveyard(TestGame game, Table table, Func<Permanent> put,
        EffectDef.CreateCreatureTokens tokens,
        bool doubled, bool sourceLeaves)
    {
        var source = put();
        game.SetTurn(table.You);
        source.ClearSummoningSickness();
        var removed = game.Place(table.You, "Memnite", ZoneType.Graveyard);
        game.Place(table.You, "Opt", ZoneType.Graveyard);
        game.Place(table.Foe, "Grizzly Bears", ZoneType.Graveyard);
        var alternate = table.Bystanders.FirstOrDefault() ?? table.Foe;
        var count = doubled ? 4 : 2;
        for (var i = 0; i < count; i++) game.Script(table.You).QueueChoice(options => [Assert.Single(options, seat => seat == alternate)]);

        await DefendingPlayerDamageInAGameTests.Declare(game, table.You, (source, table.Foe));
        await DefendingPlayerDamageInAGameTests.Announce(game, table.You);
        if (sourceLeaves) game.Leave(source, ZoneType.Exile);
        game.Services.Zones.MoveCard(removed, ZoneType.Graveyard, ZoneType.Exile, table.You);
        game.Place(table.You, "Llanowar Elves", ZoneType.Graveyard);
        game.Place(table.You, "Elvish Mystic", ZoneType.Graveyard);
        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();

        Check(game, table.You, tokens, count, source);
        CheckAttackingBatch(game, moves, alternate, count);
    }

    private static async Task AttackWithNonFaeries(TestGame game, Table table, Func<Permanent> put,
        EffectDef.CreateCreatureTokens tokens, bool doubled, bool sourceLeaves)
    {
        var source = put();
        var cagebreakers = (Permanent)game.Place(table.You, "Kessig Cagebreakers");
        var faerie = (Permanent)game.Place(table.You, "Faerie Duelist");
        var departing = (Permanent)game.Place(table.You, "Grizzly Bears");
        game.Place(table.You, "Memnite", ZoneType.Graveyard);
        game.SetTurn(table.You);
        foreach (var attacker in new[] { source, cagebreakers, faerie, departing }) attacker.ClearSummoningSickness();

        game.Script(table.You).QueueTriggerOrder(order => [.. order.OrderBy(trigger => trigger.Source == cagebreakers ? 1 : 0)]);
        var defender = table.Bystanders.FirstOrDefault() ?? table.Foe;
        var wolves = doubled ? 2 : 1;
        // Count the other attacker, the Wolves already attacking, and the source if it still attacks (CR 508.4).
        var faerieCount = (1 + wolves + (sourceLeaves ? 0 : 1)) * (doubled ? 2 : 1);
        for (var i = 0; i < wolves + faerieCount; i++)
            game.Script(table.You).QueueChoice(options => [Assert.Single(options, seat => seat == defender)]);
        await DefendingPlayerDamageInAGameTests.Declare(game, table.You,
            (source, table.Foe), (cagebreakers, table.Foe), (faerie, table.Foe), (departing, table.Foe));
        await DefendingPlayerDamageInAGameTests.Announce(game, table.You);
        game.Leave(departing, ZoneType.Exile);
        if (sourceLeaves) game.Leave(source, ZoneType.Exile);
        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();

        CheckAttackingBatch(game, moves.Where(move => move.ArrivedCard.Name == "Wolf Token"), defender, wolves);
        var faeries = moves.Where(move => move.ArrivedCard.Name == "Faerie Token").ToArray();
        CheckAttackingBatch(game, faeries, defender, faerieCount);
        CheckCreatures(faeries.Select(move => (Permanent)move.ArrivedCard), table.You, tokens, faerieCount);
    }

    private static async Task AttackWithFlips(TestGame game, Table table, Func<Permanent> put,
        EffectDef.CreateCreatureTokens tokens,
        bool doubled, bool sourceLeaves)
    {
        var source = put();
        game.SetTurn(table.You);
        source.ClearSummoningSickness();
        game.Services.Replacements.Register(new CoinFlipRulesInAGameTests.Replaces(table.You,
            flip => flip with { ForcedFace = flip.Index < 2 ? CoinFace.Heads : CoinFace.Tails }));
        for (var i = 0; i < 3; i++) game.Script(table.You).QueueMode((int)CoinFace.Heads);
        var count = doubled ? 4 : 2;
        for (var i = 0; i < count; i++) game.Script(table.You).QueueChoice(options => [Assert.Single(options, seat => seat == table.Foe)]);
        var flips = game.Record<CoinFlippedEvent>();
        var moves = game.Record<CardMovedEvent>();
        await DefendingPlayerDamageInAGameTests.Declare(game, table.You, (source, table.Foe));
        if (sourceLeaves) await DepartWithTriggerWaiting(game, table.You, source);
        await game.ResolveAsync();

        Assert.Equal(new bool?[] { true, true, false }, flips.Select(flip => flip.Won));
        Assert.All(flips, flip => Assert.Same(table.You, flip.Flipper));
        Check(game, table.You, tokens, count, source);
        CheckAttackingBatch(game, moves, table.Foe, count);
    }

    private static void CheckAttackingBatch(TestGame game, IEnumerable<CardMovedEvent> moves, Player defender, int count)
    {
        var entries = moves.Where(move => move.ToZone == ZoneType.Battlefield
            && move.ArrivedCard is Permanent { IsToken: true }).ToArray();
        Assert.Equal(count, entries.Length);
        if (count > 1) Assert.NotNull(Assert.Single(entries.Select(move => move.Simultaneous).Distinct()));
        Assert.All(entries, entry =>
        {
            var token = (Permanent)entry.ArrivedCard;
            Assert.True(token.IsTapped);
            var attack = Assert.IsType<Attack>(game.Game.Combat!.AttackOf(token));
            Assert.False(attack.Declared);
            Assert.Equal(AttackTarget.Player(defender), attack.Target);
        });
    }

    private static async Task CombatHit(TestGame game, Table table, Func<Permanent> put, EffectDef.Instructions joined,
        bool doubled, bool sourceLeaves)
    {
        if (doubled && joined.Steps[0] is EffectDef.SacrificeSource)
            await ScenarioKit.PutReplacement(game, table.Foe, ScenarioKit.GraveyardReplacement);
        var source = put();
        game.SetTurn(table.You);
        source.ClearSummoningSickness();
        if (!CurrentCharacteristics.HasType(source, CardType.Creature))
        {
            var pilot = game.Place(table.You, "Hill Giant");
            var crew = Assert.Single(source.EffectiveAbilities.OfType<ActivatedAbility>(),
                ability => ability.Label?.StartsWith("Crew ", StringComparison.Ordinal) == true);
            game.Script(table.You).QueuePriorityAt(StepStateType.PreCombatMain, _ => new PriorityAction.ActivateAbility(crew, []));
            game.Script(table.You).QueueChoice(options => [Assert.Single(options, candidate => candidate == pilot)]);
        }

        var expected = source.PrintedPowerToughness!.Value.Power;
        var before = source.Counters.Count(CounterType.PlusOnePlusOne);
        var moves = game.Record<CardMovedEvent>();
        var damage = game.Record<CombatDamageDealtEvent>();
        game.Script(table.You).QueueAttackers(new CombatPlan([new(source, table.Foe)]));
        if (sourceLeaves)
            game.Script(table.You).QueuePriorityAt(StepStateType.CombatDamage, _ =>
            {
                game.Leave(source, ZoneType.Exile);
                return PriorityAction.Pass;
            });
        await game.RunTurnAsync(table.You);

        Assert.Equal(expected, Assert.Single(damage, hit => hit.SourceCard == source).Amount);
        var count = expected * (doubled ? 2 : 1);
        if (joined.Steps[0] is EffectDef.CreateCreatureTokens creatures)
        {
            if (!sourceLeaves) Assert.Equal(before + (doubled ? 2 : 1), source.Counters.Count(CounterType.PlusOnePlusOne));
            Check(game, table.You, creatures, count, source);
        }
        else
        {
            var predefined = (EffectDef.CreatePredefinedTokens)joined.Steps[1];
            Assert.False(source.IsPresentOnBattlefield);
            var arrivals = CheckPredefinedBatch(moves, table.You, predefined, count);
            var departure = Assert.Single(moves, move => move.Card == source);
            Assert.Equal(doubled || sourceLeaves ? ZoneType.Exile : ZoneType.Graveyard, departure.ToZone);
            Assert.True(moves.ToList().IndexOf(departure) < moves.ToList().IndexOf(arrivals[0]));
        }
    }

    private static CardMovedEvent[] CheckPredefinedBatch(IEnumerable<CardMovedEvent> moves, Player owner,
        EffectDef.CreatePredefinedTokens tokens, int expected)
    {
        var arrivals = moves.Where(move => move.ToZone == ZoneType.Battlefield
            && move.ArrivedCard is Permanent { IsToken: true }).ToArray();
        Assert.Equal(expected, arrivals.Length);
        Assert.All(arrivals, move =>
        {
            Assert.Equal(tokens.Token.TokenName, move.ArrivedCard.Name);
            Assert.Same(owner, move.ArrivedCard.Owner);
        });
        return arrivals;
    }

    private static async Task HitArtifactController(TestGame game, Table table, Func<Permanent> put,
        EffectDef.CreatePredefinedTokens tokens,
        bool doubled, bool sourceLeaves)
    {
        var source = put();
        var removed = game.Place(table.Foe, "Darksteel Citadel");
        game.Place(table.Foe, "Memnite");
        game.Place(table.Foe, "Grizzly Bears");
        game.Place(table.You, "Sol Ring");
        foreach (var bystander in table.Bystanders) game.Place(bystander, "Sol Ring");
        game.SetTurn(table.You);

        using (game.Game.EnterScope())
            Assert.Equal(3, DamageFunnel.Deal(table.Foe, 3, source, combat: true, events: game.Services.EventBus));
        await DefendingPlayerDamageInAGameTests.Announce(game, table.You);
        if (sourceLeaves) game.Leave(source, ZoneType.Exile);
        game.Leave(removed, ZoneType.Exile);
        game.Place(table.Foe, "Sol Ring");
        game.Place(table.Foe, "Ornithopter");
        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();

        CheckPredefinedBatch(moves, table.You, tokens, doubled ? 6 : 3);
    }

    private static async Task EnterAfterCommanderCasts(TestGame game, Table table, Func<Card> spell,
        EffectDef.CreateCreatureTokens tokens,
        bool doubled, bool sourceLeaves)
    {
        async Task CastCommander(Player seat, Card card, string cost)
        {
            game.SetTurn(seat);
            game.AddMana(seat, cost);
            Assert.True(await game.CastAsync(seat, card));
            await game.ResolveAsync();
        }

        var own = game.Place(table.You, "Isamaru, Hound of Konda", ZoneType.Command);
        var other = game.Place(table.Foe, "Isamaru, Hound of Konda", ZoneType.Command);
        game.Game.Commanders.Designate(own, table.You, game.Services.Cards);
        game.Game.Commanders.Designate(other, table.Foe, game.Services.Cards);
        await CastCommander(table.Foe, other, "W");
        await CastCommander(table.You, own, "W");
        game.Place(table.You, own, ZoneType.Command);
        await CastCommander(table.You, own, "2W");
        var handCommander = game.Place(table.You, "Kari Zev, Skyship Raider", ZoneType.Hand);
        game.Game.Commanders.Designate(handCommander, table.You, game.Services.Cards);
        await CastCommander(table.You, handCommander, "1R");

        var card = spell();
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Battlefield, table.You);
        if (sourceLeaves) await DepartWithTriggerWaiting(game, table.You, card);
        await game.ResolveAsync();
        Check(game, table.You, tokens, doubled ? 4 : 2, (Permanent)card);
    }

    private static async Task SacrificeForEntry(TestGame game, Table table, Func<Permanent> put,
        EffectDef.CreateCreatureTokens tokens, bool doubled, bool sourceLeaves)
    {
        if (doubled) await ScenarioKit.PutReplacement(game, table.Foe, ScenarioKit.GraveyardReplacement);
        var source = put();
        await game.EnterAsync(table.Foe, "Darksteel Citadel");
        await game.ResolveAsync();
        Assert.True(source.IsPresentOnBattlefield);
        Check(game, table.You, tokens, 0, source);

        var moves = game.Record<CardMovedEvent>();
        var entrant = await game.EnterAsync(table.Foe, "Hill Giant");
        await DefendingPlayerDamageInAGameTests.Announce(game, table.You);
        game.Leave(entrant, ZoneType.Exile);
        if (sourceLeaves) game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();

        // CR 113.7a, 609.3, 614.6: the batch is still created if the source is gone or its sacrifice sends it to exile.
        var departure = Assert.Single(moves, move => move.Card == source);
        Assert.Equal(doubled || sourceLeaves ? ZoneType.Exile : ZoneType.Graveyard, departure.ToZone);
        var batch = moves.Where(move => move.ArrivedCard is Permanent { IsToken: true }
            && move.ToZone == ZoneType.Battlefield).ToArray();
        var count = doubled ? 8 : 4;
        Assert.Equal(count, batch.Length);
        Assert.True(moves.ToList().IndexOf(departure) < moves.ToList().IndexOf(batch[0]));
        Assert.NotNull(Assert.Single(batch.Select(move => move.Simultaneous).Distinct()));
        Check(game, table.You, tokens, count, source);
    }

    private static async Task CounterOwnCast(TestGame game, Table table, Func<Permanent> put,
        EffectDef.CreateCreatureTokens tokens,
        bool doubled, bool sourceLeaves)
    {
        var source = put();
        game.SetTurn(table.You);
        var bear = await ScenarioKit.Cast(game, table.You, "Grizzly Bears", "1G");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, bear.Zone);
        Check(game, table.You, tokens, 0, source);

        var crypt = await ScenarioKit.Cast(game, table.You, "Tormod's Crypt", "");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, crypt.Zone);
        Check(game, table.You, tokens, 0, source);

        var life = table.Foe.LifeTotal;
        var shock = await ScenarioKit.Cast(game, table.You, "Shock", "R", table.Foe);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, shock.Zone);
        Assert.Equal(life, table.Foe.LifeTotal);
        Check(game, table.You, tokens, doubled ? 2 : 1, source);

        var spell = await ScenarioKit.Cast(game, table.You, "Abrupt Decay", "BG", bear);
        if (sourceLeaves) await DepartWithTriggerWaiting(game, table.You, source);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(ZoneType.Graveyard, bear.Zone);
        Check(game, table.You, tokens, doubled ? 6 : 3, source);
    }

    private static async Task AtCast(TestGame game, Table table, Func<Card> spell, EffectDef.CreateCreatureTokens tokens,
        bool doubled)
    {
        var card = spell();
        game.SetTurn(table.You);
        var tax = game.Place(table.Foe, "Sphere of Resistance");
        var original = await SelfCastEventGame.CastWithExtraMana(game, table.You, card, "{1}");
        var paid = ManaCostValue(card) + 1;
        Assert.Equal(paid, original.ManaSpent.Total);
        game.Leave(tax, ZoneType.Graveyard);
        var copying = table.Variant == Variant.Copy;
        if (copying) await SelfCastEventGame.CopyTrigger(game, table.You);
        await ScenarioKit.Cast(game, table.Foe, "Counterspell", "UU", original);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Check(game, table.You, tokens, paid * (copying ? 2 : 1) * (doubled ? 2 : 1));
    }

    private static int ManaCostValue(Card card) => Majik.Core.ValueObjects.ManaCost.Parse(card.ManaCost).TotalValue;

    private static async Task Die(TestGame game, Table table, Func<Permanent> put,
        EffectDef.CreatePredefinedTokens printed, bool doubled)
    {
        var source = put();
        source.Counters.Add(CounterType.PlusOnePlusOne, 2);
        var power = source.GetEffectivePower();
        var moves = game.Record<CardMovedEvent>();
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        var arrivals = CheckPredefinedBatch(moves, table.You, printed, power * (doubled ? 2 : 1));
        Assert.All(arrivals, move => Assert.Equal(printed.Tapped, move.EnteredTapped));
    }

    private static async Task Leave(TestGame game, Table table, Func<Permanent> put, EffectDef.CreateCreatureTokens tokens,
        bool doubled)
    {
        var source = put();
        var counters = source.Counters.Count(CounterType.PlusOnePlusOne);
        source.Counters.Add(CounterType.PlusOnePlusOne, 2);
        var power = source.GetEffectivePower();
        Assert.Equal(counters + 2, source.Counters.Count(CounterType.PlusOnePlusOne));
        game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();

        Check(game, table.You, tokens, power * (doubled ? 2 : 1), source);
    }

    private static async Task DepartWithTriggerWaiting(TestGame game, Player controller, Card source)
    {
        await DefendingPlayerDamageInAGameTests.Announce(game, controller);
        game.Leave(source, ZoneType.Exile);
    }

    private static void Check(TestGame game, Player controller, EffectDef.CreateCreatureTokens printed, int count,
        Permanent? source = null)
    {
        var created = game.Players.SelectMany(player => player.Zones.Battlefield.CardsView).OfType<Permanent>()
            .Where(card => card.IsToken && card != source).ToArray();
        CheckCreatures(created, controller, printed, count);
    }

    private static void CheckCreatures(IEnumerable<Permanent> created, Player controller, EffectDef.CreateCreatureTokens printed, int count)
    {
        Assert.Equal(count, created.Count());
        foreach (var token in created)
        {
            Assert.Same(controller, token.Owner);
            Assert.Same(controller, token.Controller);
            Assert.Equal(printed.Named ?? string.Join(" ", printed.Subtypes) + " Token", token.Name);
            Assert.Equal(printed.Subtypes.Order(), token.GetEffectiveSubtypes().Order());
            Assert.Equal((printed.Power, printed.Toughness), token.PrintedPowerToughness);
            Assert.Equal(printed.Colors.Order(), token.GetEffectiveColors().Order());
            Assert.Equal(printed.Keywords.Select(keyword => keyword.ToLowerInvariant()).Order(StringComparer.Ordinal),
                StaticBonusProof.Keywords(token));
        }
    }
}
