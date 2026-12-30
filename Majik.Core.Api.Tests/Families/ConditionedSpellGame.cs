using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ConditionedSpellGame : BoardSpellGame
{
    internal override string Row => ConditionedSpellRow.Name;
    internal override string Words => "Fixture deals 2 damage to target creature ^ "
        + "Threshold — Fixture deals 5 damage instead if there are seven or more cards in your graveyard";
    internal override IEnumerable<string> OtherWords =>
        [Words.Replace("instead if", "even though", StringComparison.Ordinal)];

    internal override Board ArrangeFixture(Scene scene, string words) =>
        Arrange(scene.Game, [scene.You], scene.Game.Bob, words, fixture: true);

    // CR 601.2c, 608.2c: "that creature" is the target of an earlier paragraph. Alone on a fixture, the spell declares it.
    internal override Task PlaySpell(SpellDef? spell, Scene scene) => base.PlaySpell(
        spell is not null && SpellParagraphs.LeansOnATarget(spell)
            ? new SpellDef(Seq.Of(TargetSpec.Creature()), spell.Effect) : spell, scene);

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words) =>
        Arrange(game, casters, foe, words, fixture: false);

    private protected override Board ArrangePrinted(TestGame game, IReadOnlyList<Player> casters, Player foe,
        CardEntity card, string words)
    {
        // CR 601.2c: the card's own first paragraph says what the spell targets.
        var victim = card.OracleText?.StartsWith("Destroy target artifact or enchantment.", StringComparison.Ordinal) == true
            ? "Ornithopter" : "Ancient Brontodon";
        var board = Arrange(game, casters, foe, words, fixture: false, victim);
        // CR 601.2c: the separate damage paragraph announces a target even when the graveyard rider won't apply.
        if (!SpellParagraphsInAGameTests.DamagesThenExilesWithDelirium(card.Name)) return board;
        return board with { Chosen = [Put(game, foe, "Ancient Brontodon")] };
    }

    private static Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words, bool fixture,
        string victim = "Ancient Brontodon")
    {
        if (words.Contains(LinkedDamageSpellRow.Landfall, StringComparison.Ordinal))
            return LinkedDamageSpellGame.LinkedBoard(game, casters, foe, landfall: game.Players.Count != 4);
        var subject = words.IndexOf(" deals ", StringComparison.Ordinal);
        var name = subject > 0 ? words[..subject] : "Fixture";
        var label = name.IndexOf(" — ", StringComparison.Ordinal);
        if (label >= 0) name = name[(label + 3)..];
        var face = new CardEntity { Name = name, TypeLine = "Instant", ManaCost = "{R}" };
        var effect = new ConditionedSpellRow().ReadSpell(words, face)!.Value.Spell.Effect;
        var enabled = game.Players.Count != 4;
        var condition = effect is EffectDef.InsteadIf choice ? choice.If : ((EffectDef.Conditional)effect).Condition;
        if (enabled && condition is ConditionDef.GraveyardCount graveyard)
            foreach (var caster in casters.Distinct()) GraveyardCountArrangement.Enable(game, caster, graveyard);

        if (words.Contains("add {", StringComparison.OrdinalIgnoreCase))
        {
            var riders = words.Split(ConditionedSpellRow.BasisSeparator);
            return AddManaSpellGame.Held(game, casters, AddManaSpellGame.Printed(enabled ? riders[^1] : riders[0]));
        }

        // Revolt: a permanent of each caster's leaves first.
        if (enabled && condition is ConditionDef.CountAtLeast
            { Count: QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.Departures } })
            foreach (var caster in casters.Distinct()) game.Leave(game.Place(caster, "Ornithopter"), ZoneType.Graveyard);

        // The target's mana value of 4 is within the raised bound only.
        if (words.StartsWith("Destroy target creature if it has mana value ", StringComparison.Ordinal))
        {
            var giant = Put(game, foe, "Hill Giant");
            return new(() => ((Permanent)giant).IsPresentOnBattlefield.ToString(), (!enabled).ToString()) { Chosen = [giant] };
        }

        if (words.Contains("search your library", StringComparison.OrdinalIgnoreCase))
        {
            var count = enabled && words.Contains("up to three basic land cards", StringComparison.Ordinal) ? 3 : 1;
            foreach (var caster in casters)
                for (var i = 0; i < count; i++) game.Script(caster).QueueLibraryPick(offered => offered[0]);
            var before = casters.Distinct().Sum(caster => caster.Zones.Library.Count);
            return new(() => (before - casters.Distinct().Sum(caster => caster.Zones.Library.Count)).ToString(CultureInfo.InvariantCulture),
                (count * casters.Count).ToString(CultureInfo.InvariantCulture));
        }

        if (words.Contains("create a 4/4 white Angel creature token", StringComparison.OrdinalIgnoreCase))
        {
            var flying = words.Contains("with flying", StringComparison.OrdinalIgnoreCase);
            // CR 608.2c: the original can exile the copy's token, so observe each token on its entry.
            var createdBy = new List<Player>();
            game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
            {
                if (move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true } card
                    && card.HasSubtype(CardSubtype.Angel) && card.GetEffectivePower() == 4
                    && card.GetEffectiveToughness() == 4 && CombatAbilities.HasKeyword(card, "Flying") == flying
                    && card.Controller is { } caster)
                    createdBy.Add(caster);
            });
            return new(() => string.Join("/", game.Players.Select(player => createdBy.Count(caster => caster == player))),
                string.Join("/", game.Players.Select(player => enabled ? casters.Count(caster => caster == player) : 0)));
        }

        if (words.Contains("exile the top card of your library", StringComparison.OrdinalIgnoreCase))
        {
            var tops = casters.Distinct().Select(caster => (Caster: caster, Cards:
                caster.Zones.Library.GetCards().OfType<Card>().Take(casters.Count(player => player == caster)).ToArray())).ToArray();
            return new(() => string.Join("/", tops.Select(top => top.Cards.Count(card =>
                    card.Zone == ZoneType.Exile && card.RuntimeExileCastAllowedCaster == top.Caster))),
                string.Join("/", tops.Select(top => enabled ? top.Cards.Length : 0)));
        }

        if (words.Contains("creatures you control gain indestructible", StringComparison.OrdinalIgnoreCase))
        {
            var creatures = game.Players.ToDictionary(player => player, player => (Permanent)Put(game, player, "Grizzly Bears"));
            return new(() => string.Join("/", creatures.Values.Select(CombatAbilities.HasIndestructible)),
                string.Join("/", creatures.Keys.Select(player => enabled && casters.Contains(player))));
        }

        if (Regex.IsMatch(words, @"\bscry \d+\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            var scries = game.Record<KeywordActionEvent>();
            var count = Number(@"\bscry (\d+)\b", words);
            return new(() => string.Join("/", casters.Distinct().Select(caster =>
                    scries.Where(action => action.Action == KeywordActionFamilies.Scry && action.Player == caster)
                        .Sum(action => action.Amount))),
                string.Join("/", casters.Distinct().Select(caster => enabled ? count * casters.Count(one => one == caster) : 0)));
        }

        // CR 601.2c, 608.2c: the paragraph before chose the creature and gave it +1/+0 and first strike.
        if (words.EndsWith("that creature gains double strike until end of turn", StringComparison.OrdinalIgnoreCase))
        {
            var pumped = (Permanent)Put(game, foe, "Grizzly Bears");
            // The fixture plays this paragraph alone.
            var before = fixture ? "2 False" : $"{2 + casters.Count} True";
            return new(() => $"{pumped.GetEffectivePower()} {CombatAbilities.HasKeyword(pumped, "First strike")} "
                + $"{CombatAbilities.HasKeyword(pumped, "Double strike")}", $"{before} {enabled}")
            { Chosen = [pumped] };
        }

        var target = Put(game, foe, victim);
        if (GainsLife(words))
        {
            var before = casters.Distinct().Sum(caster => caster.LifeTotal);
            var life = enabled ? Number(@"gain (\d+) life", words) : 0;
            int Gained() => casters.Distinct().Sum(caster => caster.LifeTotal) - before;
            // The fixture plays the rider on its own. The named card also destroys its announced target.
            if (fixture) return new(() => Gained().ToString(CultureInfo.InvariantCulture), life.ToString(CultureInfo.InvariantCulture));
            return new(() => $"{Gained()}/{target.IsPresentOnBattlefield}",
                $"{life}/False") { Chosen = [target] };
        }

        var hits = game.Record<DamageDealtEvent>();
        var counts = Regex.Matches(words, @"deals (\d+) damage").Select(match => int.Parse(match.Groups[1].Value,
            CultureInfo.InvariantCulture)).ToArray();
        var sweep = words.Contains("each creature without flying", StringComparison.Ordinal);
        if (sweep) Put(game, foe, "Wind Drake");
        var amount = (enabled ? counts[^1] : sweep ? 0 : counts[0]) * casters.Count;
        return new(() => $"{hits.Where(hit => hit.TargetCard == target).Sum(hit => hit.Amount)}"
            + $"/{hits.Where(hit => hit.TargetCard != target).Sum(hit => hit.Amount)}",
            $"{amount}/0") { Chosen = sweep ? [] : [target] };
    }

    private static int Number(string pattern, string words) =>
        int.Parse(Regex.Match(words, pattern, RegexOptions.IgnoreCase).Groups[1].Value, CultureInfo.InvariantCulture);

    private static bool GainsLife(string words) => words.Contains("you gain ", StringComparison.OrdinalIgnoreCase);
}

[Trait("Category", "Guard")]
public sealed class ConditionedSpellProofTests(ITestOutputHelper output)
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Row = ConditionedSpellRow.Name;
    private static readonly ConditionedSpellGame Game = new();

    [Fact]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Row)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof())
        .Baseline(new LineReading(InstructionSpellFamily.FamilyName, $"{Row};{Game.Words}", Self: "Fixture"));

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Row)]
    public Task ControlChange() => Sweep(Variant.ControlChange);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Row)]
    public Task ThreeSeats() => Sweep(Variant.ThreeSeats);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(Family, Scenario.Copy, Partition = Row)]
    public Task Copy() => Sweep(Variant.Copy);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Row)]
    public Task Countered() => new InstructionSpellProof().Sweep(Row, Variant.Plain, Game.CounteredThenCastAgain, output);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Row)]
    public Task Replacement() => new InstructionSpellProof().Sweep(Row, Variant.Plain,
        (name, variant) => Game.Play(name, variant, 4, restInPeace: true), output);

    private Task Sweep(Variant variant) => new InstructionSpellProof().Sweep(Row, variant,
        (name, layout) => Game.PlayCard(name, layout), output);
}
