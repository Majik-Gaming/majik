using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal static class DepartureConditionCardGame
{
    internal static bool Plays(TriggeredAbilityDef frame) =>
        frame.When is TriggerDef.DiesSelf or TriggerDef.ObjectLeaves { OneOrMore: false }
        && frame.If is ConditionDef.DepartingPermanent or ConditionDef.GraveyardCount
            or ConditionDef.PlayerCount { Measure: ConditionDef.CountMeasure.Hand, Comparison: ConditionDef.CountComparison.None }
            or ConditionDef.YouControl { Filter: ObjectFilter.And
                { A: ObjectFilter.HasCardType { Type: CardType.Planeswalker }, B: ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Vraska } } }
        && frame.Effect is EffectDef.Draw or EffectDef.PlayersDraw or EffectDef.CreateCreatureTokens
            or EffectDef.CreatePredefinedTokens or EffectDef.GainLife or EffectDef.ModifyPt or EffectDef.PutCounters;

    internal static Task PlayCard(TestGame game, Table table, string name, TriggeredAbilityDef frame) =>
        Play(game, table, () => table.Put(name), frame, meets: true, meetsAfter: true);

    internal static async Task PlayFixture(TestGame game, TriggeredAbilityDef expected, TriggeredAbilityDef? installed,
        bool sourceLeaves = false, bool deathReplaced = false)
    {
        var table = Table.Of(game);
        Permanent Source()
        {
            var source = CardDefinition.Creature("Fixture Departing Source", "", 2, 8);
            if (installed is not null) source.WithAbility(installed);
            return Place(game, table.You, source.Build());
        }

        if (sourceLeaves || deathReplaced)
        {
            if (deathReplaced) await ScenarioKit.PutReplacement(game, table.Foe, ScenarioKit.GraveyardReplacement);
            await Play(game, table, Source, expected, meets: true, meetsAfter: true, sourceLeaves, deathReplaced);
            return;
        }

        await Play(game, table, Source, expected, meets: false, meetsAfter: true);
        await Play(game, table, Source, expected, meets: true, meetsAfter: false);
        await Play(game, table, Source, expected, meets: true, meetsAfter: true);
    }

    private static async Task Play(TestGame game, Table table, Func<Permanent> put, TriggeredAbilityDef frame,
        bool meets, bool meetsAfter, bool sourceLeaves = false, bool deathReplaced = false)
    {
        var you = table.You;
        var source = put();
        var watched = frame.When as TriggerDef.ObjectLeaves;
        var leaving = watched is { OrSelf: false } ? Creature(game, you, "Fixture Watched Permanent") : source;
        var target = frame.Targets.Count > 0 ? Creature(game, table.Foe, "Fixture Target") : null;
        var prompts = 0;
        if (target is not null)
            game.Script(you).OtherTargets = request =>
            {
                prompts++;
                Assert.Equal((1, 1), (request.MinTargets, request.MaxTargets));
                Assert.Contains(target, request.LegalCandidates);
                return [target];
            };

        var flip = Arrange(game, you, leaving, frame.If!, meets);
        var hands = game.Players.ToDictionary(seat => seat, seat => seat.Zones.Hand.Count);
        var life = you.LifeTotal;
        var oldTokens = game.Players.SelectMany(seat => Tokens(seat)).ToHashSet();
        var oldPower = target?.GetEffectivePower() ?? 0;
        var oldToughness = target?.GetEffectiveToughness() ?? 0;
        var counterRecipient = frame.Effect is EffectDef.PutCounters { Who: Affected.ThisObject } ? source : target;
        var counters = frame.Effect is EffectDef.PutCounters putCounters
            ? counterRecipient!.Counters.Count(putCounters.Counter) : 0;
        var power = leaving.GetEffectivePower();

        game.Leave(leaving, ZoneType.Graveyard);
        if (deathReplaced) Assert.Equal(ZoneType.Exile, leaving.Zone);
        var triggers = meets && (!deathReplaced || watched?.LeavesFor(ZoneType.Exile) == true);
        Assert.Equal(triggers ? 1 : 0, game.Services.Triggers.PendingCount);

        if (sourceLeaves && source != leaving)
        {
            game.Leave(source, ZoneType.Exile);
            if (counterRecipient == source && frame.Effect is EffectDef.PutCounters onSource)
                counters = source.Counters.Count(onSource.Counter);
        }

        if (meetsAfter != meets && flip is not null)
        {
            if (meets)
                game.Script(you).QueuePriorityAt(game.Game.CurrentStep!.Value, _ =>
                {
                    Assert.Equal(1, game.Services.Stack.Count);
                    Flip();
                    return PriorityAction.Pass;
                });
            else
                Flip();
        }
        await game.ResolveAsync();
        Assert.Equal(target is null || !triggers ? 0 : 1, prompts);

        var fires = triggers && (meetsAfter || frame.If is ConditionDef.DepartingPermanent);
        switch (frame.Effect)
        {
            case EffectDef.Draw or EffectDef.PlayersDraw:
                var draw = frame.Effect is EffectDef.Draw ownDraw ? ownDraw.Count : ((EffectDef.PlayersDraw)frame.Effect).Count;
                foreach (var seat in game.Players)
                    Assert.Equal(hands[seat] + (fires && seat == you ? Assert.IsType<QuantityDef.Fixed>(draw).Value : 0),
                        seat.Zones.Hand.Count);
                break;
            case EffectDef.GainLife gain:
                var amount = gain.Amount is QuantityDef.Fixed fixedAmount ? fixedAmount.Value : power;
                Assert.Equal(life + (fires ? amount : 0), you.LifeTotal);
                break;
            case EffectDef.CreateCreatureTokens created:
                var tokens = NewTokens();
                Assert.Equal(fires ? Assert.IsType<QuantityDef.Fixed>(created.Count).Value : 0, tokens.Length);
                foreach (var token in tokens)
                {
                    Assert.Equal((created.Power, created.Toughness), token.PrintedPowerToughness);
                    Assert.All(created.Subtypes, subtype => Assert.True(token.HasSubtype(subtype)));
                    Assert.Equal(created.Colors.Order(), token.GetEffectiveColors().Order());
                    Assert.Equal(created.Keywords.Order(StringComparer.OrdinalIgnoreCase),
                        token.AbilitiesOnUpFace.Select(KeywordAbility.NameOf).OfType<string>().Order(StringComparer.OrdinalIgnoreCase),
                        StringComparer.OrdinalIgnoreCase);
                }
                break;
            case EffectDef.CreatePredefinedTokens made:
                var predefined = NewTokens();
                Assert.Equal(fires ? Assert.IsType<QuantityDef.Fixed>(made.Count).Value : 0, predefined.Length);
                Assert.All(predefined, token => Assert.Equal(made.Token.TokenName, token.Name));
                break;
            case EffectDef.ModifyPt change:
                Assert.Equal(oldPower + (fires ? Assert.IsType<QuantityDef.Fixed>(change.Power).Value : 0), target!.GetEffectivePower());
                Assert.Equal(oldToughness + (fires ? Assert.IsType<QuantityDef.Fixed>(change.Toughness).Value : 0), target.GetEffectiveToughness());
                break;
            case EffectDef.PutCounters counterEffect:
                var placesCounters = fires && counterRecipient!.IsPresentOnBattlefield;
                Assert.Equal(counters + (placesCounters ? counterEffect.Count : 0),
                    counterRecipient!.Counters.Count(counterEffect.Counter));
                break;
        }

        Assert.All(game.Players.Where(seat => seat != you), seat => Assert.All(Tokens(seat), token => Assert.Contains(token, oldTokens)));

        if (source != leaving && !sourceLeaves) game.Leave(source, ZoneType.Exile);

        Permanent[] NewTokens() => Tokens(you).Where(token => !oldTokens.Contains(token)).ToArray();

        void Flip()
        {
            flip!();
            hands[you] = you.Zones.Hand.Count;
        }
    }

    private static Action? Arrange(TestGame game, Player you, Permanent leaving, ConditionDef condition, bool meets)
    {
        switch (condition)
        {
            case ConditionDef.DepartingPermanent { Test: ObjectFilter.PowerCompared power }:
                using (game.Game.EnterScope())
                {
                    var wanted = power.Value + (meets ? 0 : power.AtLeast ? -1 : 1);
                    var difference = wanted - leaving.GetEffectivePower();
                    if (difference > 0) leaving.Counters.Add(CounterType.PlusOnePlusOne, difference);
                    if (difference < 0) leaving.Counters.Add(CounterType.MinusOneMinusOne, -difference);
                }
                return null;
            case ConditionDef.DepartingPermanent { Test: ObjectFilter.WithCounters marker }:
                if (meets || marker.AtLeast > 1)
                    leaving.Counters.Add(marker.Kind ?? CounterType.Charge, meets ? marker.AtLeast : marker.AtLeast - 1);
                return null;
            case ConditionDef.DepartingPermanent { Test: ObjectFilter.Not { A: ObjectFilter.WithCounters marker } }:
                if (!meets) leaving.Counters.Add(marker.Kind ?? CounterType.Charge, marker.AtLeast);
                return null;
            case ConditionDef.GraveyardCount graveyard:
                // Use a fresh graveyard witness each time so successive fixture scenarios stay independent.
                foreach (var card in you.Zones.Graveyard.CardsView.OfType<Card>().ToArray())
                    GraveyardCountArrangement.Move(game, you, card, ZoneType.Exile);
                if (meets) return GraveyardCountArrangement.Enable(game, you, graveyard);
                GraveyardCountArrangement.PrepareFalse(game, you, graveyard);
                return () => GraveyardCountArrangement.Enable(game, you, graveyard);
            case ConditionDef.PlayerCount:
                foreach (var card in you.Zones.Hand.CardsView.OfType<Card>().ToArray())
                    GraveyardCountArrangement.Move(game, you, card, ZoneType.Exile);
                if (meets) return () => game.Place(you, "Forest", ZoneType.Hand);
                var held = game.Place(you, "Forest", ZoneType.Hand);
                return () => GraveyardCountArrangement.Move(game, you, held, ZoneType.Exile);
            case ConditionDef.YouControl:
                const string walker = "Fixture Vraska";
                foreach (var previous in you.Zones.Battlefield.CardsView.OfType<Permanent>()
                    .Where(permanent => permanent.Name == walker).ToArray())
                    game.Leave(previous, ZoneType.Exile);
                Permanent PutVraska() => Place(game, you, CardDefinition.Planeswalker(walker, "", 4)
                    .WithSubtypes(CardSubtype.Vraska).Build());
                if (!meets) return () => PutVraska();
                var vraska = PutVraska();
                return () => game.Leave(vraska, ZoneType.Exile);
            default:
                throw new NotSupportedException($"There is no departure witness for {condition}.");
        }
    }

    private static Permanent Creature(TestGame game, Player seat, string name) =>
        Place(game, seat, CardDefinition.Creature(name, "", 6, 8).Build());

    private static Permanent Place(TestGame game, Player seat, CardDefinition definition) =>
        (Permanent)game.Place(seat, (Card)DefinitionBuild.Build(definition, seat));

    private static IEnumerable<Permanent> Tokens(Player seat) =>
        seat.Zones.Battlefield.CardsView.OfType<Permanent>().Where(permanent => permanent.IsToken);
}
