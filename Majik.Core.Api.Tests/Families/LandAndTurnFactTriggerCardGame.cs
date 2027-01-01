using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal static class LandAndTurnFactTriggerCardGame
{
    internal static Func<Task>? Plan(TestGame game, Table table, CardEntity card, TriggeredAbilityDef printed) =>
        Plan(game, table, printed,
            () => TriggeredLineProofTests.Entry(game, table, card.Name), () => table.Put(card.Name), () =>
                new[] { "Plains", "Island", "Swamp", "Mountain", "Forest" }
                    .Single(type => card.TypeLine?.EndsWith(" " + type, StringComparison.Ordinal) == true));

    internal static Func<Task>? PlanFixture(TestGame game, TriggeredAbilityDef printed, TriggeredAbilityDef? installed,
        bool doubled = false, bool sourceLeaves = false)
    {
        const string name = "Fixture Source";
        var table = Table.Of(game);
        Card Build()
        {
            var definition = printed.When switch
            {
                TriggerDef.EntersSelf { PrintedReference: "this land" } or TriggerDef.ObjectEnters => CardDefinition.Land(name),
                TriggerDef.EntersSelf => CardDefinition.Creature(name, "", 2, 2),
                TriggerDef.SpellCast => CardDefinition.Artifact(name, "").WithSubtypes(CardSubtype.Equipment),
                TriggerDef.LandPlayed { Another: false } => CardDefinition.Creature(name, "", 3, 4),
                _ => CardDefinition.Enchantment(name, ""),
            };
            if (installed is not null) definition.WithAbility(installed);
            return (Card)DefinitionBuild.Build(definition.Build(), table.You);
        }

        return Plan(game, table, printed, () => (Permanent)game.Enter(table.You, Build()),
            () => (Permanent)game.Place(table.You, Build()), () => "Forest", doubled, sourceLeaves);
    }

    private static Func<Task>? Plan(TestGame game, Table table, TriggeredAbilityDef printed,
        Func<Permanent> enter, Func<Permanent> put, Func<string> basicType,
        bool doubled = false, bool sourceLeaves = false)
    {
        if (printed.Effect is EffectDef.CreateCreatureTokens tokens)
        {
            if (printed.When is TriggerDef.ObjectEnters { OrSelf: true }
                && printed.If is ConditionDef.CountAtLeast
                    { Count: QuantityDef.InView { Expression: Quantity.DistinctOf }, Minimum: var count })
                return () => DistinctLands(game, table, enter, count, tokens, doubled, sourceLeaves);
            if (printed.When is TriggerDef.SpellCast { Who: TriggerPlayer.You, Spell: null, Nth: 2 } && tokens.Attachment is not null)
                return () => AttachAfterSecondCast(game, table, put, tokens, doubled, sourceLeaves);
        }
        if (doubled || sourceLeaves) return null;

        return (printed.When, printed.If, printed.Effect) switch
        {
            (TriggerDef.LandPlayed { Another: false, Nonbasic: false } watched, null,
                EffectDef.PlayersDraw or EffectDef.ReturnSelfToOwnersHand or EffectDef.PutCounters or EffectDef.MayPutFromHand)
                => () => LandPlay(game, table, put, watched.Who, printed.Effect),
            (TriggerDef.EntersSelf { Untapped: true, PrintedReference: "this land" }, _,
                EffectDef.CreateCreatureTokens or EffectDef.CreatePredefinedTokens or EffectDef.ReturnFromGraveyard
                    or EffectDef.PutCounters)
                => () => UntappedEntry(game, table, enter, basicType(), printed),
            (TriggerDef.YourStep { Step: StepStateType.End },
                ConditionDef.CountAtLeast { Count: QuantityDef.LifeGainedThisTurn, Minimum: var life },
                EffectDef.LoseLife { Amount: QuantityDef.Fixed amount })
                => () => EndStep(game, table, put, amount.Value, null, life),
            (TriggerDef.YourStep { Step: StepStateType.End },
                ConditionDef.CountAtLeast { Count: QuantityDef.LifeGainedThisTurn, Minimum: var life },
                EffectDef.Draw { Count: QuantityDef.Fixed draw }) => () => EndStepDraw(game, table, put, life, draw.Value, false),
            (TriggerDef.YourStep { Step: StepStateType.End },
                ConditionDef.CountAtLeast { Count: QuantityDef.LifeGainedThisTurn, Minimum: var life },
                EffectDef.MayPay { Price: CostDef.Mana, Then: EffectDef.Draw { Count: QuantityDef.Fixed draw } })
                => () => EndStepDraw(game, table, put, life, draw.Value, true),
            (TriggerDef.YourStep { Step: StepStateType.End } or TriggerDef.EntersSelf,
                ConditionDef.CountAtLeast { Count: QuantityDef.LifeGainedThisTurn, Minimum: var life },
                EffectDef.ReturnFromGraveyard { To: ReturnTo.Hand or ReturnTo.Battlefield } returning)
                => () => ReturnAfterLifeGain(game, table, printed.When is TriggerDef.EntersSelf ? enter : put,
                    printed.When is TriggerDef.YourStep, life, returning.To),
            (TriggerDef.YourStep { Step: StepStateType.End }, ConditionDef.Joined { Either: false,
                Left: ConditionDef.CountAtLeast { Count: QuantityDef.LifeGainedThisTurn },
                Right: ConditionDef.CountAtLeast { Count: QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.YourLifeLost } } },
                EffectDef.CreateCreatureTokens bat) => () => EndStep(game, table, put, 0, bat),
            (TriggerDef.YourStep { Step: StepStateType.Upkeep },
                ConditionDef.YouControlAtLeast { Count: var plains, Filter: ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Plains } },
                EffectDef.ReturnFromGraveyard { To: ReturnTo.Battlefield }) => () => UpkeepReturn(game, table, put, plains),
            _ => null,
        };
    }

    // CR 305.1, 305.4, 603.2: a land put onto the battlefield was not played. Each player's land play is then watched.
    private static async Task LandPlay(TestGame game, Table table, Func<Permanent> put, TriggerPlayer who, EffectDef effect)
    {
        var you = table.You;
        var source = put();
        await game.EnterAsync(game.Players.Last(player => player != you), "Island");
        await game.ResolveAsync();
        Assert.True(source.IsPresentOnBattlefield);
        Assert.Equal(0, source.Counters.Count(Majik.Core.Counters.CounterType.PlusOnePlusOne));

        foreach (var by in new[] { you, game.Players.Last(player => player != you) })
        {
            var fires = who == TriggerPlayer.APlayer || by != you;
            if (!source.IsPresentOnBattlefield) source = put();
            var held = effect is EffectDef.MayPutFromHand ? game.Place(you, "Swamp", ZoneType.Hand) : null;
            if (held is not null && fires)
            {
                game.Script(you).QueueYesNo(true);
                game.Script(you).QueueFromHand(held);
            }

            game.SetTurn(by);
            game.Services.LandDrops.SetMaxLandDropsThisTurn(by, 9);
            var land = game.Place(by, "Forest", ZoneType.Hand);
            game.Place(by, "Plains", ZoneType.Library);
            var hands = game.Players.ToDictionary(player => player, player => player.Zones.Hand.CardsView.Count);
            var counters = source.Counters.Count(Majik.Core.Counters.CounterType.PlusOnePlusOne);
            Assert.True(await game.ActAsync(by, new Majik.Core.Players.Agents.PriorityAction.PlayLand(land)));
            await game.ResolveAsync();

            var draws = fires && effect is EffectDef.PlayersDraw;
            var returns = fires && effect is EffectDef.ReturnSelfToOwnersHand;
            foreach (var player in game.Players)
            {
                var expected = hands[player] - (player == by ? 1 : 0) + (draws && player == by ? 1 : 0)
                    // CR 111.7: a returned token ceases to exist instead of staying in the hand.
                    + (returns && !source.IsToken && player == source.Owner ? 1 : 0) - (fires && held is not null && player == you ? 1 : 0);
                Assert.Equal(expected, player.Zones.Hand.CardsView.Count);
            }

            Assert.Equal(!returns, source.IsPresentOnBattlefield);
            if (returns && !source.IsToken) Assert.Equal(ZoneType.Hand, source.Zone);
            if (!returns)
                Assert.Equal(counters + (fires && effect is EffectDef.PutCounters ? 1 : 0),
                    source.Counters.Count(Majik.Core.Counters.CounterType.PlusOnePlusOne));
            if (held is not null) Assert.Equal(fires ? ZoneType.Battlefield : ZoneType.Hand, held.Zone);
        }
    }

    private static async Task UntappedEntry(TestGame game, Table table, Func<Permanent> enter, string subtype, TriggeredAbilityDef printed)
    {
        for (var i = 0; i < 3; i++) game.Place(table.You, subtype);
        var effect = printed.Effect;
        var graveyard = effect is EffectDef.ReturnFromGraveyard;
        var card = printed.Targets is [var targetSpec]
            && targetSpec.Description.Contains("instant or sorcery", StringComparison.Ordinal) ? "Shock" : "Grizzly Bears";
        var target = effect is EffectDef.PutCounters || graveyard
            ? game.Place(table.You, card, graveyard ? ZoneType.Graveyard : ZoneType.Battlefield) : null;
        if (target is not null) game.Script(table.You).QueueTargets([target]);
        if (graveyard) game.Script(table.You).QueueYesNo(true);
        var land = enter();
        Assert.False(land.IsTapped);
        await game.ResolveAsync();

        if (effect is EffectDef.CreateCreatureTokens creature) CheckTokens(game, table, creature);
        else if (effect is EffectDef.CreatePredefinedTokens token)
            Assert.Single(table.You.Zones.Battlefield.GetCards(), c => c is Permanent { IsToken: true } && c.Name == token.Token.TokenName);
        else if (effect is EffectDef.PutCounters counter)
            Assert.Equal(counter.Count, Assert.IsAssignableFrom<Permanent>(target).Counters.Count(counter.Counter));
        else Assert.Same(target, table.You.Zones.Library.GetCards().First());
    }

    private static async Task DistinctLands(TestGame game, Table table, Func<Permanent> enter, int count,
        EffectDef.CreateCreatureTokens tokens, bool doubled, bool sourceLeaves)
    {
        var lands = new[] { "Plains", "Island", "Swamp", "Mountain", "Forest", "Wastes", "Darksteel Citadel" };
        // CR 603.4: the seven names still have to be there when the trigger resolves without its source.
        foreach (var land in lands.Take(sourceLeaves ? count : count - 1)) game.Place(table.You, land);
        var source = enter();
        if (sourceLeaves) game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();
        CheckTokens(game, table, tokens, doubled);
    }

    private static async Task EndStep(TestGame game, Table table, Func<Permanent> put, int opponentLoss,
        EffectDef.CreateCreatureTokens? tokens, int life = 1)
    {
        var source = put();
        game.SetTurn(table.You);
        table.You.GainLife(Math.Max(life, 2));
        if (tokens is not null) table.You.LoseLife(1);
        var others = game.Players.Where(seat => seat != table.You).ToDictionary(seat => seat, seat => seat.LifeTotal);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Same(table.You, source.Controller);
        if (tokens is null)
            Assert.All(others, pair => Assert.Equal(pair.Value - opponentLoss, pair.Key.LifeTotal));
        else CheckTokens(game, table, tokens);
    }

    private static async Task EndStepDraw(TestGame game, Table table, Func<Permanent> put, int life, int draws, bool pay)
    {
        put();
        game.SetTurn(table.You);
        table.You.GainLife(life);
        for (var i = 0; i < draws; i++) game.Place(table.You, "Swamp", ZoneType.Library);
        if (pay)
        {
            game.Place(table.You, "Wastes");
            game.Place(table.You, "Wastes");
            game.Script(table.You).QueueYesNo(true);
        }

        var before = table.You.Zones.Hand.Count;
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(before + draws, table.You.Zones.Hand.Count);
    }

    private static async Task ReturnAfterLifeGain(TestGame game, Table table, Func<Permanent> getSource, bool atEnd,
        int life, ReturnTo destination)
    {
        game.SetTurn(table.You);
        table.You.GainLife(Math.Max(life, 2));
        var creature = game.Place(table.You, "Grizzly Bears", ZoneType.Graveyard);
        game.Script(table.You).QueueTargets([creature]);
        game.Script(table.You).QueueYesNo(true);
        getSource();
        if (atEnd) await game.BeginStepAsync(StepStateType.End);
        else await game.ResolveAsync();
        Assert.Equal(destination is ReturnTo.Hand ? ZoneType.Hand : ZoneType.Battlefield, creature.Zone);
    }

    private static async Task UpkeepReturn(TestGame game, Table table, Func<Permanent> put, int plains)
    {
        put();
        for (var i = 0; i < plains; i++) game.Place(table.You, "Temple Garden");
        var target = game.Place(table.You, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(table.Foe, "Hill Giant", ZoneType.Graveyard);
        game.Place(table.You, "Shock", ZoneType.Graveyard);
        game.Script(table.You).QueueTargets([target]);
        game.Script(table.You).QueueYesNo(true);
        game.SetTurn(table.You);

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Same(target, Assert.Single(Assert.Single(game.Script(table.You).TargetRequestsSeen).LegalCandidates));
        Assert.Equal(ZoneType.Battlefield, target.Zone);
    }

    private static async Task AttachAfterSecondCast(TestGame game, Table table, Func<Permanent> put,
        EffectDef.CreateCreatureTokens tokens, bool doubled, bool sourceLeaves)
    {
        var source = put();
        game.SetTurn(table.You);
        var script = game.Script(table.You);
        // A changed cast condition can offer the attachment on the first spell, too.
        script.QueueYesNo(true);
        var first = game.Place(table.You, "Memnite", ZoneType.Hand);
        Assert.True(await game.CastAsync(table.You, first));
        await game.ResolveAsync();
        Assert.DoesNotContain(table.You.Zones.Battlefield.GetCards(),
            card => card is Permanent { IsToken: true } token && token.IsEffectivelyCreature());
        Assert.Null(source.AttachedTo);

        var second = game.Place(table.You, "Ornithopter", ZoneType.Hand);
        Assert.True(await game.CastAsync(table.You, second));
        ICard? chosen = null;
        if (sourceLeaves) game.Leave(source, ZoneType.Exile);
        else
        {
            script.QueueYesNo(true);
            if (doubled) script.QueueFromBattlefield(options => chosen = options[1]);
        }
        await game.ResolveAsync();

        var created = CheckTokens(game, table, tokens, doubled);
        if (sourceLeaves) Assert.Null(source.AttachedTo);
        else Assert.Same(chosen ?? Assert.Single(created), source.AttachedTo);
    }

    private static Permanent[] CheckTokens(TestGame game, Table table, EffectDef.CreateCreatureTokens printed, bool doubled = false)
    {
        var created = table.You.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Where(card => card.IsToken && card.IsEffectivelyCreature()).ToArray();
        Assert.Equal(Assert.IsType<QuantityDef.Fixed>(printed.Count).Value * (doubled ? 2 : 1), created.Length);
        foreach (var token in created)
        {
            Assert.All(printed.Subtypes, kind => Assert.True(token.HasSubtype(kind)));
            Assert.Equal((printed.Power, printed.Toughness), token.PrintedPowerToughness);
            Assert.Equal(printed.Colors.Order(), token.GetEffectiveColors().Order());
            Assert.Equal(printed.Keywords.Order(StringComparer.OrdinalIgnoreCase),
                token.AbilitiesOnUpFace.Select(KeywordAbility.NameOf).OfType<string>().Order(StringComparer.OrdinalIgnoreCase),
                StringComparer.OrdinalIgnoreCase);
        }
        Assert.All(game.Players.Where(seat => seat != table.You),
            seat => Assert.DoesNotContain(seat.Zones.Battlefield.GetCards(), card => card is Permanent { IsToken: true }));
        return created;
    }
}
