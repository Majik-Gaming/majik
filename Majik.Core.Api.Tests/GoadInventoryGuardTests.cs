using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>CR 701.15 — each goad instruction feeds the same designation and attack judge.</summary>
[Trait("Category", "Guard")]
public sealed class GoadInventoryGuardTests
{
    [Fact]
    public async Task OrdinaryLastingConditionalStaticAndRemovalShareOnePublicDesignation()
    {
        CounterType duty = new("duty");
        var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears", "Hill Giant", "Memnite", "Raging Goblin"]),
            new Seat(), new Seat(Battlefield: ["Bonesplitter"]));
        using var facade = table.Facade;
        var ordinary = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var lasting = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Hill Giant");
        var conditional = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Memnite");
        var continuouslyGoaded = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Raging Goblin");
        var source = new Creature("Goad source", "{1}", 2, 2);
        var staticSource = (Permanent)table.In(table.Carol, ZoneType.Battlefield, "Bonesplitter");
        staticSource.AttachTo(continuouslyGoaded);
        RuleEffects.StaticGoad(Selector.AttachedTo).Materialize(
            new FrameBuildContext(staticSource, faceOrdinal: 0, effects: facade.Services.Effects));

        var resolved = false;
        source.AddAbility(new ActivatedAbility(source, table.Bob, effects:
            [Effect.WithContext("Apply and remove goad variants", context =>
            {
                var before = Fingerprint();
                Assert.Null(Shown(ordinary));
                Assert.Single(new GoadEffect(DurationDef.UntilYourNextTurn).Apply(context, [ordinary]));
                Assert.NotEqual(before, Fingerprint());
                Assert.Single(new GoadEffect(DurationDef.Indefinite).Apply(context, [lasting]));
                conditional.Counters.Add(duty);
                var duration = new DurationDef.Conditional(
                    [new(DurationObject.Affected, DurationState.HasCounter) { Counter = duty }]);
                Assert.Single(new GoadEffect(duration).Apply(context, [conditional]));
                Assert.Single(new GoadEffect(DurationDef.Indefinite).Apply(context, [continuouslyGoaded]));
                Assert.Equal(new[] { table.Bob.Id }, Shown(ordinary));
                Assert.Equal(new[] { table.Bob.Id }, Shown(lasting));
                Assert.Equal(new[] { table.Bob.Id }, Shown(conditional));
                Assert.Equal(new[] { table.Bob.Id, table.Carol.Id }, Shown(continuouslyGoaded));

                conditional.Counters.Remove(duty);
                Assert.Null(Shown(conditional));
                Assert.Equal(new[] { ordinary, continuouslyGoaded },
                    GoadEffect.RemoveResolved(context, [ordinary, continuouslyGoaded, ordinary, conditional]));
                Assert.Null(Shown(ordinary));
                Assert.Equal(new[] { table.Carol.Id }, Shown(continuouslyGoaded));
                staticSource.Unattach();
                Assert.Null(Shown(continuouslyGoaded));
                resolved = true;
            })]));
        table.PlaceBuilt(table.Bob, source);
        var activated = false;
        table.AttackAnswer = p => new DeclareAttackersCommand(p.PlayerId == table.Alice.Id
            ? [new(lasting.InstanceId, table.Carol.Id)] : []);
        await table.RunAsync(_ => null, p =>
        {
            if (activated || p.PlayerId != table.Bob.Id
                || p.LegalActions?.ActivatableAbilities.SingleOrDefault() is not { } offer)
                return null;
            activated = true;
            return new ActivateAbilityCommand(offer.PermanentInstanceId, offer.AbilityId);
        });

        Assert.True(resolved);
        Assert.Empty(table.Problems);
        Assert.Equal(new[] { table.Bob.Id }, Shown(lasting));
        Assert.Equal(17, table.Carol.LifeTotal);
        var cards = facade.GetState().Players[0].Battlefield.Cards;
        Assert.DoesNotContain("goaderIds", JsonSerializer.Serialize(
            cards.Single(c => c.InstanceId == ordinary.InstanceId), JsonSerializerOptions.Web));
        Assert.Contains("goaderIds", JsonSerializer.Serialize(
            cards.Single(c => c.InstanceId == lasting.InstanceId), JsonSerializerOptions.Web));

        IReadOnlyList<Guid>? Shown(Permanent card) => facade.GetStateFor(table.Carol.Id)!.Players[0]
            .Battlefield.Cards.Single(c => c.InstanceId == card.InstanceId).GoaderIds;
        string Fingerprint() => StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
    }

    [Fact]
    public void OnlyTheEngineAttackRequestCallsTheDeclarationJudge()
    {
        var root = Path.Combine(Path.GetDirectoryName(ThisFile())!, "..");
        var judge = new Regex(@"\bCombatDeclarationRules\.(?:ValidateAttacks|RepairAttacks)\b");
        var designation = new Regex(@"\b(?:GoadersOf|OrdinaryGoaders|LastingGoaders|GoaderIdsInTurnOrder)\b");
        var failures = new List<string>();
        foreach (var project in new[] { "Majik.Core", "Majik.Core.Api", "Majik.Bot" })
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, project), "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.StartsWith($"{project}/obj/", StringComparison.Ordinal)
                || relative.StartsWith($"{project}/bin/", StringComparison.Ordinal)) continue;
            foreach (var line in File.ReadLines(file).Select(line => line.TrimStart()).Where(line => !line.StartsWith("//")))
            {
                if (judge.IsMatch(line) && relative != "Majik.Core/Combat/AttackRequest.cs"
                    || project != "Majik.Core" && designation.IsMatch(line)
                        && (relative != "Majik.Core.Api/StateSnapshotter.cs" || !line.Contains(".GoaderIdsInTurnOrder(")))
                    failures.Add($"{relative}: {line}");
            }
        }
        Assert.Empty(failures);
    }

    private static string ThisFile([CallerFilePath] string path = "") => path;
}
