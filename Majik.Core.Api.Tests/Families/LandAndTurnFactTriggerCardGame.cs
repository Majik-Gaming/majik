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

    internal static Func<Task>? PlanFixture(TestGame game, TriggeredAbilityDef printed, TriggeredAbilityDef? installed)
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
                _ => CardDefinition.Enchantment(name, ""),
            };
            if (installed is not null) definition.WithAbility(installed);
            return (Card)DefinitionBuild.Build(definition.Build(), table.You);
        }

        return Plan(game, table, printed, () => (Permanent)game.Enter(table.You, Build()),
            () => (Permanent)game.Place(table.You, Build()), () => "Forest");
    }

    private static Func<Task>? Plan(TestGame game, Table table, TriggeredAbilityDef printed,
        Func<Permanent> enter, Func<Permanent> put, Func<string> basicType) =>
        (printed.When, printed.If, printed.Effect) switch
        {
            (TriggerDef.EntersSelf { Untapped: true, PrintedReference: "this land" }, _,
                EffectDef.CreateCreatureTokens or EffectDef.CreatePredefinedTokens or EffectDef.ReturnFromGraveyard
                    or EffectDef.PutCounters)
                => () => UntappedEntry(game, table, enter, basicType(), printed),
            (TriggerDef.ObjectEnters { OrSelf: true },
                ConditionDef.CountAtLeast { Count: QuantityDef.InView { Expression: Quantity.DistinctOf }, Minimum: var count },
                EffectDef.CreateCreatureTokens tokens) => () => DistinctLands(game, table, enter, count, tokens),
            (TriggerDef.YourStep { Step: StepStateType.End }, ConditionDef.CountAtLeast { Count: QuantityDef.LifeGainedThisTurn },
                EffectDef.LoseLife { Amount: QuantityDef.Fixed amount }) => () => EndStep(game, table, put, amount.Value, null),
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
                EffectDef.CreateCreatureTokens tokens) => () => EndStep(game, table, put, 0, tokens),
            (TriggerDef.YourStep { Step: StepStateType.Upkeep },
                ConditionDef.YouControlAtLeast { Count: var plains, Filter: ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Plains } },
                EffectDef.ReturnFromGraveyard { To: ReturnTo.Battlefield }) => () => UpkeepReturn(game, table, put, plains),
            (TriggerDef.SpellCast { Who: TriggerPlayer.You, Spell: null, Nth: 2 }, _,
                EffectDef.CreateCreatureTokens { MayAttachEquipment: true } tokens)
                => () => AttachAfterSecondCast(game, table, put, tokens),
            _ => null,
        };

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

    private static async Task DistinctLands(TestGame game, Table table, Func<Permanent> enter, int count, EffectDef.CreateCreatureTokens tokens)
    {
        var lands = new[] { "Plains", "Island", "Swamp", "Mountain", "Forest", "Wastes", "Darksteel Citadel" };
        foreach (var land in lands.Take(count - 1)) game.Place(table.You, land);
        enter();
        await game.ResolveAsync();
        CheckTokens(game, table, tokens);
    }

    private static async Task EndStep(TestGame game, Table table, Func<Permanent> put, int opponentLoss, EffectDef.CreateCreatureTokens? tokens)
    {
        var source = put();
        game.SetTurn(table.You);
        table.You.GainLife(2);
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

    private static async Task AttachAfterSecondCast(TestGame game, Table table, Func<Permanent> put, EffectDef.CreateCreatureTokens tokens)
    {
        var source = put();
        game.SetTurn(table.You);
        game.Script(table.You).QueueYesNo(true);
        for (var i = 0; i < 2; i++)
        {
            var spell = game.Place(table.You, "Memnite", ZoneType.Hand);
            Assert.True(await game.CastAsync(table.You, spell));
            await game.ResolveAsync();
            if (i == 0) Assert.Null(source.AttachedTo);
        }
        var token = CheckTokens(game, table, tokens);
        Assert.Same(token, source.AttachedTo);
    }

    private static Permanent CheckTokens(TestGame game, Table table, EffectDef.CreateCreatureTokens printed)
    {
        var token = Assert.Single(table.You.Zones.Battlefield.GetCards().OfType<Permanent>(),
            card => card.IsToken && printed.Subtypes.All(card.HasSubtype));
        Assert.Equal((printed.Power, printed.Toughness), token.PrintedPowerToughness);
        Assert.Equal(printed.Colors.Order(), token.GetEffectiveColors().Order());
        Assert.Equal(printed.Keywords.Order(StringComparer.OrdinalIgnoreCase),
            game.Services.Effects.Compute(token).Keywords.AsEnumerable().Order(StringComparer.OrdinalIgnoreCase),
            StringComparer.OrdinalIgnoreCase);
        Assert.All(game.Players.Where(seat => seat != table.You),
            seat => Assert.DoesNotContain(seat.Zones.Battlefield.GetCards(), card => card is Permanent { IsToken: true }));
        return token;
    }
}
