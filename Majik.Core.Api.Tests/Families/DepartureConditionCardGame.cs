using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal static class DepartureConditionCardGame
{
    internal static bool Plays(TriggeredAbilityDef frame) =>
        frame.When is TriggerDef.DiesSelf or TriggerDef.ObjectLeaves { OneOrMore: false }
        && frame.If is ConditionDef.DepartingPermanent or ConditionDef.DamageToDepartingPermanent or ConditionDef.DepartedWithout or ConditionDef.GraveyardCount
            or ConditionDef.PlayerCount { Measure: ConditionDef.CountMeasure.Hand, Comparison: ConditionDef.CountComparison.None }
            or ConditionDef.YouControl { Filter: ObjectFilter.And
                { A: ObjectFilter.HasCardType { Type: CardType.Planeswalker }, B: ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Vraska } } }
        && (frame.Effect is EffectDef.Draw or EffectDef.PlayersDraw or EffectDef.CreateCreatureTokens
            or EffectDef.CreatePredefinedTokens or EffectDef.GainLife or EffectDef.ModifyPt or EffectDef.PutCounters
            or EffectDef.DealDamage { Recipient: Affected.Target, Amount: QuantityDef.Fixed }
            or EffectDef.MayPay { Price: CostDef.Mana, Then: EffectDef.Draw }
            || frame.When is TriggerDef.DiesSelf && frame.If is ConditionDef.DepartingPermanent
                { Test: ObjectFilter.Not { A: ObjectFilter.IsAToken } }
                && frame.Effect is EffectDef.CreateTokenCopies { Of: CopiedObject.ThisObject, Creator: null, Count: QuantityDef.Fixed });

    internal static Task PlayCard(TestGame game, Table table, string name, TriggeredAbilityDef frame)
    {
        var meets = table.Variant != Variant.Copy || !AsksNontoken(frame);
        return Play(game, table, () => table.Put(name), frame, meets, meetsAfter: meets);
    }

    private static bool AsksNontoken(TriggeredAbilityDef frame) =>
        frame.If is ConditionDef.DepartingPermanent { Test: ObjectFilter.Not { A: ObjectFilter.IsAToken } };

    internal static async Task PlayFixture(TestGame game, TriggeredAbilityDef expected, TriggeredAbilityDef? installed,
        bool sourceLeaves = false, bool deathReplaced = false)
    {
        var table = Table.Of(game);
        Permanent Source() => PlaceSource(meets: true);
        Permanent PlaceSource(bool meets)
        {
            var source = CardDefinition.Creature("Fixture Departing Source", "", 2, 8);
            if (installed is not null) source.WithAbility(installed);
            var permanent = Place(game, table.You, source.Build());
            if (AsksNontoken(expected)) permanent.IsToken = !meets;
            return permanent;
        }

        if (sourceLeaves || deathReplaced)
        {
            if (deathReplaced) await ScenarioKit.PutReplacement(game, table.Foe, ScenarioKit.GraveyardReplacement);
            await Play(game, table, Source, expected, meets: true, meetsAfter: true, sourceLeaves, deathReplaced);
            return;
        }

        await Play(game, table, () => PlaceSource(meets: false), expected, meets: false, meetsAfter: true);
        await Play(game, table, Source, expected, meets: true, meetsAfter: false);
        await Play(game, table, Source, expected, meets: true, meetsAfter: true);
        if (expected.When is TriggerDef.ObjectLeaves watched)
        {
            if (watched.OrSelf)
                await Play(game, table, Source, expected, meets: true, meetsAfter: true, watchedLeaves: true);
            else if (watched.Another)
                await Play(game, table, Source, expected, meets: true, meetsAfter: true, excludedSourceLeaves: true);
        }
    }

    private static async Task Play(TestGame game, Table table, Func<Permanent> put, TriggeredAbilityDef frame,
        bool meets, bool meetsAfter, bool sourceLeaves = false, bool deathReplaced = false,
        bool watchedLeaves = false, bool excludedSourceLeaves = false)
    {
        var you = table.You;
        var source = put();
        var watched = frame.When as TriggerDef.ObjectLeaves;
        var leaving = watched is null || (!watchedLeaves && (watched.OrSelf || excludedSourceLeaves)) ? source
            : TriggerDef.ObjectLeaves.OnlyType(watched.What, CardType.Artifact)
                ? Place(game, you, CardDefinition.Artifact("Fixture Watched Permanent", "").Build())
                : Creature(game, watched.Whose == TriggerPlayer.AnOpponent ? table.Foe : you, "Fixture Watched Permanent");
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

        var flip = Arrange(game, you, source, leaving, frame.If!, meets);
        var price = frame.Effect is EffectDef.MayPay { Price: CostDef.Mana mana }
            ? ManaCost.Parse(mana.Cost).CheapestTotal : 0;
        var payers = Enumerable.Range(0, price).Select(_ => (Permanent)game.Place(you, "Wastes")).ToArray();
        var offers = 0;
        if (payers.Length > 0)
            game.Script(you).OtherDeclarativeYesNoAnswer = _ =>
            {
                offers++;
                return true;
            };
        var hands = game.Players.ToDictionary(seat => seat, seat => seat.Zones.Hand.Count);
        var life = you.LifeTotal;
        var oldTokens = game.Players.SelectMany(seat => Tokens(seat)).ToHashSet();
        var oldPower = target?.GetEffectivePower() ?? 0;
        var oldToughness = target?.GetEffectiveToughness() ?? 0;
        var oldDamage = target?.MarkedDamage ?? 0;
        var counterRecipient = frame.Effect is EffectDef.PutCounters { Who: Affected.ThisObject } ? source : target;
        var counters = frame.Effect is EffectDef.PutCounters putCounters
            ? counterRecipient!.Counters.Count(putCounters.Counter) : 0;
        var power = leaving.GetEffectivePower();

        if (frame.If is ConditionDef.DepartedWithout { Fact: ConditionDef.DepartureFact.Sacrificed })
        {
            if (meets) await Fx.MoveToGraveyardAsync(leaving, ResolutionContext.For(you, null, game.Context(), chosenTargets: null));
            else game.Services.Zones.Sacrifice(leaving);
        }
        else
            game.Leave(leaving, ZoneType.Graveyard);
        if (frame.If is ConditionDef.DepartedWithout { Fact: ConditionDef.DepartureFact.Blocking })
            LiveAttack.End(you);
        if (deathReplaced) Assert.Equal(ZoneType.Exile, leaving.Zone);
        var triggers = meets && !excludedSourceLeaves && (!deathReplaced || watched?.LeavesFor(ZoneType.Exile) == true);
        Assert.Equal(triggers ? 1 : 0, game.Services.Triggers.PendingCount);
        if (excludedSourceLeaves)
        {
            foreach (var payer in payers) game.Leave(payer, ZoneType.Exile);
            return;
        }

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

        var fires = triggers && (meetsAfter || frame.If is ConditionDef.DepartingPermanent or ConditionDef.DamageToDepartingPermanent or ConditionDef.DepartedWithout);
        switch (frame.Effect)
        {
            case EffectDef.MayPay { Then: EffectDef.Draw { Count: QuantityDef.Fixed paidDraw } }:
                Assert.Equal(fires ? 1 : 0, offers);
                Assert.Equal(fires ? price : 0, payers.Count(payer => payer.IsTapped));
                Assert.Equal(hands[you] + (fires ? paidDraw.Value : 0), you.Zones.Hand.Count);
                break;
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
            case EffectDef.CreateTokenCopies copy:
                var copies = NewTokens();
                Assert.Equal(fires ? Assert.IsType<QuantityDef.Fixed>(copy.Count).Value : 0, copies.Length);
                foreach (var token in copies)
                {
                    Assert.Equal(source.Name, token.Name);
                    Assert.Equal(source.PrintedPowerToughness, token.PrintedPowerToughness);
                    Assert.Equal(0, token.Counters.Count(CounterType.PlusOnePlusOne));
                    Assert.Same(you, token.Owner);
                    if (copy.Except is { } except)
                        Assert.All(except.AddTypes, type => Assert.True(token.HasType(type)));

                    // CR 603.4, 707.2: the copy carries the same trigger, but its death cannot satisfy the if.
                    Assert.Contains(token.Abilities.OfType<TriggeredAbility>(), ability => ability.Definition == frame);
                    game.Leave(token, ZoneType.Graveyard);
                    Assert.Equal(0, game.Services.Triggers.PendingCount);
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
            case EffectDef.DealDamage { Amount: QuantityDef.Fixed damage }:
                Assert.Equal(oldDamage + (fires ? damage.Value : 0), target!.MarkedDamage);
                break;
        }

        Assert.All(game.Players.Where(seat => seat != you), seat => Assert.All(Tokens(seat), token => Assert.Contains(token, oldTokens)));

        if (source != leaving && !sourceLeaves) game.Leave(source, ZoneType.Exile);
        foreach (var payer in payers) game.Leave(payer, ZoneType.Exile);

        Permanent[] NewTokens() => Tokens(you).Where(token => !oldTokens.Contains(token)).ToArray();

        void Flip()
        {
            flip!();
            hands[you] = you.Zones.Hand.Count;
        }
    }

    private static Action? Arrange(TestGame game, Player you, Permanent source, Permanent leaving, ConditionDef condition, bool meets)
    {
        switch (condition)
        {
            case ConditionDef.DepartedWithout { Fact: ConditionDef.DepartureFact.Blocking }:
                var foe = game.Players.First(player => player != leaving.Controller);
                var attacker = Creature(game, foe, "Fixture Attacker");
                LiveAttack.Declare(foe, leaving.Controller!, attacker);
                if (meets) LiveAttack.NoBlocks(foe);
                else LiveAttack.Block(leaving, attacker);
                return null;
            case ConditionDef.DepartedWithout:
                return null;
            case ConditionDef.DamageToDepartingPermanent damage:
                MarkDamage(game, you, source, leaving, damage, meets);
                return null;
            case ConditionDef.DepartingPermanent { Test: ObjectFilter.Not { A: ObjectFilter.IsAToken } }:
                Assert.Equal(!meets, leaving.IsToken);
                if (meets) leaving.Counters.Add(CounterType.PlusOnePlusOne);
                return null;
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

    private static void MarkDamage(TestGame game, Player you, Permanent source, Permanent leaving,
        ConditionDef.DamageToDepartingPermanent condition, bool meets)
    {
        using var scope = game.Game.EnterScope();
        var dealer = Creature(game, you, "Fixture Damage Dealer");
        if (condition.Dealer is not null)
        {
            Assert.Equal(1, DamageFunnel.Deal(leaving, 1, meets ? source : dealer, combat: meets,
                events: game.Services.EventBus));
        }
        else
        {
            var total = condition.AtLeast - (meets ? 0 : 1);
            if (total > 1)
            {
                Assert.Equal(2, DamageFunnel.Deal(leaving, 2, dealer, events: game.Services.EventBus));
                total -= 2;
            }
            if (total > 0)
                Assert.Equal(total, DamageFunnel.Deal(leaving, total, null, events: game.Services.EventBus));
        }
        leaving.ClearMarkedDamage();
    }

    private static Permanent Creature(TestGame game, Player seat, string name) =>
        Place(game, seat, CardDefinition.Creature(name, "", 6, 8).Build());

    private static Permanent Place(TestGame game, Player seat, CardDefinition definition) =>
        (Permanent)game.Place(seat, (Card)DefinitionBuild.Build(definition, seat));

    private static IEnumerable<Permanent> Tokens(Player seat) =>
        seat.Zones.Battlefield.CardsView.OfType<Permanent>().Where(permanent => permanent.IsToken);
}
