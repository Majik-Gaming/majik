using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ActivatedRestrictionTests
{
    [Fact]
    public async Task CancellingAtTargetsKeepsTheUseAndTheCosts()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Millstone", "Plains"]), new Seat(Battlefield: ["Grizzly Bears"]));
        using var facade = table.Facade;
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Millstone");
        var line = Line(YourTurnOnce, "{1}, {T}: Target creature gets +7/+7 until end of turn.");
        var ability = Install(source, table.Alice, line);
        var land = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Plains");
        var target = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        table.PreferTargets.Add(target.InstanceId);
        var cancelled = false;
        table.CancelAt = p =>
        {
            if (cancelled || !p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))) return false;
            cancelled = true;
            return true;
        };

        ActivateAbilityCommand Command() => new(source.InstanceId, ability.Id);
        await table.RunAsync(table.InMain(() => Command(), () =>
        {
            Assert.True(cancelled);
            Assert.False(source.IsTapped);
            Assert.False(land.IsTapped);
            Assert.Equal(0, table.Alice.ManaPool.Total);
            Assert.Equal(0, table.StackCount);
            Assert.False(ability.IsUsedUpOnTurn(1));
            return Command();
        }));
        Assert.Empty(table.Problems);
        Assert.True(ability.IsUsedUpOnTurn(1));
        Assert.True(source.IsTapped);
    }

    [Fact]
    public async Task ReplayingACombinedRestrictionKeepsTheUseUntilTheNextTurn()
    {
        const int seed = 6145;
        var line = Line(YourTurnOnce);
        LiveTable Position()
        {
            var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears", "Plains"]), new Seat());
            table.KeepOpeningHands = true;
            Install((Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears"), table.Alice, line);
            return table;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        GameSnapshot? saved = null;
        string? fingerprint = null;
        table.Observe = prompt =>
        {
            if (saved is not null || prompt.PlayerId != table.Alice.Id ||
                !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)) || table.StackCount != 0 ||
                !ability.IsUsedUpOnTurn(1)) return;
            saved = live.SaveSnapshot();
            fingerprint = StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount);
        };
        // The restored game keeps this turn limit (#6381): room for the turn after the restore.
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, ability.Id)), maxTurns: 3);
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            facade => facade.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        Assert.Equal(fingerprint, StateFingerprint.Of(restored.Seats, restored.LiveStack, restored.Triggers.PendingCount));
        var rebuilt = restored.Alice.Zones.Battlefield.GetCards().Single(card => card.Name == source.Name);
        var replayed = Assert.Single(rebuilt.Abilities.OfType<ActivatedAbility>());
        Assert.True(replayed.IsUsedUpOnTurn(1));
        var current = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) current = later;
        while (restored.CurrentTurn < 3)
        {
            var command = current.ExpectedKinds.Contains(nameof(DeclareAttackersCommand))
                ? new DeclareAttackersCommand([]) : SnapshotReplayTests.NextCommand(restored, current);
            await restored.SubmitAsync(command with { PlayerId = current.PlayerId }).WaitAsync(HangGuard.Bound);
            current = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        }
        Assert.False(replayed.IsUsedUpOnTurn(3));
        Assert.True(ActivationLegality.Check(replayed, restored.Alice, restored.Driver!.ContextFor(restored.Alice)).IsValid);
    }

    [Fact]
    public async Task ARestrictedManaAbilityStillSpendsItsUseWithoutUsingTheStack()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var source = game.Place(game.Alice, "Wall of Roots");
        var mana = Assert.Single(source.Abilities.OfType<ManaAbility>());
        Assert.NotNull(mana.OnceEachTurnLine);
        var action = new PriorityAction.ActivateManaAbility(source, mana);
        Assert.True(await game.ActAsync(game.Alice, action));
        Assert.False(mana.CanActivate());
        await game.ActAsync(game.Alice, action);
        Assert.Equal(1, game.Alice.ManaPool.Total);
        Assert.Equal(0, game.Services.Stack.Count);
        game.SetTurn(game.Bob, turn: 2);
        Assert.True(mana.CanActivate());
        await game.ActAsync(game.Alice, action);
        Assert.Equal(2, game.Alice.ManaPool.Total);
    }
}

[Trait("Category", "Guard")]
public sealed class ActivatedRestrictionPoolGuardTests(ITestOutputHelper output)
{
    private static readonly Regex RestrictedMana = new(
        """(?:^|")([^:"\r\n]+: Add [^"\r\n]*?Activate only [^."\r\n]+\.)""", RegexOptions.CultureInvariant);

    [Fact]
    public void TheFrameReadsTheWholeSupportedPoolLineAndLeavesRestrictedManaAlone()
    {
        var whole = 0;
        var mana = 0;
        foreach (var card in AbilityCatalog.Pool())
        {
            // Count a granted mana line on the card that prints it, without counting
            // mana in quoted token text as part of the surrounding activation.
            IEnumerable<string?> paragraphs = card.Faces.Count == 0 ? [card.OracleText] : card.Faces.Select(face => face.OracleText);
            foreach (var oracle in paragraphs)
            foreach (var paragraph in (oracle ?? "").Split('\n'))
            foreach (Match match in RestrictedMana.Matches(LineSplitter.WithoutReminderText(paragraph)))
            {
                Assert.Null(Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>(match.Groups[1].Value, card, out _));
                mana++;
            }

            foreach (var printed in PrintedLines.Of(card))
            {
                var text = printed.Text;
                var restriction = text.IndexOf(". " + ActivationRestrictionText.Prefix, StringComparison.Ordinal);
                if (!LineText.IsUnconditional(printed) || restriction < 0 || !text.EndsWith('.')) continue;
                var rider = text[(restriction + 2 + ActivationRestrictionText.Prefix.Length)..^1];
                if (ActivationRestrictionText.Read(rider) is not { } timing ||
                    Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>(text[..(restriction + 1)], card, out _) is not { Boast: false }) continue;
                var frame = Grammar.Engine.ReadLine<ActivatedAbilityDef>(printed, card, out var session);
                Assert.True(frame is not null, $"{card.Name}: the frame refused '{text}'.");
                Assert.Same(timing, frame.Timing);
                Assert.Equal(text, session.Render(NodeKind.Ability, frame));
                whole++;
            }
        }

        output.WriteLine($"Whole restricted lines: {whole}. Restricted mana lines refused: {mana}.");
        Assert.True(whole >= 54, $"Only {whole} whole lines round-tripped.");
        Assert.True(mana >= 60, $"Only {mana} restricted mana lines checked.");
    }
}
