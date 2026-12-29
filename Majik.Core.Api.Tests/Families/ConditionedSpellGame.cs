using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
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

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words) =>
        Arrange(game, casters, foe, words, fixture: false);

    private static Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words, bool fixture)
    {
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

        if (words.Contains("search your library", StringComparison.OrdinalIgnoreCase))
        {
            var count = enabled && words.Contains("up to three basic land cards", StringComparison.Ordinal) ? 3 : 1;
            foreach (var caster in casters)
                for (var i = 0; i < count; i++) game.Script(caster).QueueLibraryPick(offered => offered[0]);
            var before = casters.Distinct().Sum(caster => caster.Zones.Library.Count);
            return new(() => (before - casters.Distinct().Sum(caster => caster.Zones.Library.Count)).ToString(CultureInfo.InvariantCulture),
                (count * casters.Count).ToString(CultureInfo.InvariantCulture));
        }

        var target = Put(game, foe, "Ancient Brontodon");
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
