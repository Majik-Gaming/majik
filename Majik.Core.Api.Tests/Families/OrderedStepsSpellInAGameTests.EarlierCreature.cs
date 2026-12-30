using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OrderedStepsSpellInAGameTests
{
    [GeneratedRegex(@"^(?:Put (?<count>a|two|three|four) \+1/\+1 counters? on target creature(?<mine> you control)?|Target creature(?<mine> you control)? gets (?<p>[+-]\d+)/(?<t>[+-]\d+) until end of turn)\. (?:It|That creature) gains (?<keywords>[a-z ,]+) until end of turn\.(?: You gain (?<life>\d+) life\.)?$")]
    private static partial Regex EarlierCreature();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AGrantToTheEarlierCreatureFailsIfRemovedOrGivenToTheCastersGroup(bool removed)
    {
        const string name = "Snakeskin Veil";
        var printed = EarlierCreature().Match(Family.LinesOf(name).Single().Text);
        await GrantsToEarlierCreature(name, 2, printed);
        using var altered = DefinitionBuild.Altering(definition =>
        {
            if (definition.Name != name) return definition;
            var face = Assert.Single(definition.Faces);
            var spell = face.Spell!;
            var steps = Assert.IsType<EffectDef.Instructions>(spell.Effect).Steps;
            var grant = Assert.IsType<EffectDef.GrantKeywords>(steps[1]);
            var recipients = new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl));
            var changed = removed ? steps[0] : new EffectDef.Sequence(Seq.Of(steps[0], grant.ChangeAbout(recipients)));
            return new CardDefinition(name, definition.Layout, Seq.Of(new FaceDef(face.Printed, face.Abilities,
                new SpellDef(spell.Targets, changed))), definition.DefinitionKey);
        });

        var failure = await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(() => GrantsToEarlierCreature(name, 2, printed));
        Assert.Contains(removed ? "the earlier target gains" : "the bystander gains", failure.Message, StringComparison.Ordinal);
    }

    // CR 601.2c, 608.2b–c: the later instruction still refers to the earlier target, even if a replacement changes
    // the counter instruction. It never declares a new target.
    private static async Task GrantsToEarlierCreature(string name, int seats, Match printed)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var keywords = printed.Groups["keywords"].Value.Replace(", and ", ", ", StringComparison.Ordinal)
            .Split([", ", " and "], StringSplitOptions.RemoveEmptyEntries);
        var counters = printed.Groups["count"].Success ? Count(printed.Groups["count"].Value) : 0;
        int Number(string group) => printed.Groups[group] is { Success: true, Value: var value }
            ? int.Parse(value, CultureInfo.InvariantCulture) : 0;
        var (power, toughness, life) = (Number("p"), Number("t"), Number("life"));
        var ownTarget = printed.Groups["mine"].Success;

        await Play(1);
        await Play(1, leaves: true);
        await Play(1, copied: true);
        if (counters > 0)
        {
            await Play(2);
            await Play(0);
        }
        if (ownTarget) await Play(1, changesControl: true);

        async Task Play(int copiesOfCounter, bool leaves = false, bool changesControl = false, bool copied = false)
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
            var caster = game.Alice;
            var bystander = (Permanent)game.Place(caster, "Hill Giant");
            var target = (Permanent)game.Place(ownTarget || copiesOfCounter == 2 ? caster : game.Players[^1], "Hill Giant");
            if (copiesOfCounter != 1)
                await ScenarioKit.PutReplacement(game, caster, copiesOfCounter == 2 ? "Doubling Season" : "Solemnity");
            var targets = game.Script(caster).TargetRequestsSeen;
            var spell = await ScenarioKit.Cast(game, caster, name, FaceCast.PoolMana(row.ManaCost), target);
            var request = Assert.Single(targets);
            Assert.Equal((1, 1), (request.MinTargets, request.MaxTargets));
            Assert.Contains(target, request.LegalCandidates);
            Assert.Contains(bystander, request.LegalCandidates);
            if (leaves) ScenarioKit.Leave(game, target, ZoneType.Exile);
            if (changesControl) game.Services.Effects.Register(ControlEffects.Gain(target, game.Bob));

            // CR 707.10c: the copy uses its own target for both of its steps.
            if (copied)
            {
                var secondTarget = (Permanent)game.Place(caster, "Hill Giant");
                game.Script(caster).QueueYesNo(true);
                await ScenarioKit.CopyAndResolve(game, caster, [secondTarget]);
                Assert.Equal(counters, secondTarget.Counters.Count(CounterType.PlusOnePlusOne));
                Assert.Equal((3 + counters + power, 3 + counters + toughness),
                    (secondTarget.GetEffectivePower(), secondTarget.GetEffectiveToughness()));
                Assert.All(keywords, keyword => Assert.True(secondTarget.HasEffectiveKeyword(keyword)));
            }
            else await game.ResolveAsync();

            var resolves = !leaves && !changesControl;
            var gained = resolves ? counters * copiesOfCounter : 0;
            Assert.Equal(gained, target.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(0, bystander.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(20 + (resolves ? life * (copied ? 2 : 1) : 0), caster.LifeTotal);
            foreach (var keyword in keywords)
            {
                Assert.True(resolves == target.HasEffectiveKeyword(keyword), $"{name}: the earlier target gains {keyword} only if the spell resolves");
                Assert.False(bystander.HasEffectiveKeyword(keyword), $"{name}: the bystander gains no {keyword}");
            }
            if (!leaves)
                Assert.Equal((3 + gained + (resolves ? power : 0), 3 + gained + (resolves ? toughness : 0)),
                    (target.GetEffectivePower(), target.GetEffectiveToughness()));
            Assert.Equal((3, 3), (bystander.GetEffectivePower(), bystander.GetEffectiveToughness()));

            game.Services.Effects.ExpireEndOfTurn();
            Assert.All(keywords, keyword => Assert.False(target.HasEffectiveKeyword(keyword)));
            if (!leaves) Assert.Equal((3 + gained, 3 + gained), (target.GetEffectivePower(), target.GetEffectiveToughness()));
            Assert.Equal(ZoneType.Graveyard, spell.Zone);
        }
    }
}
