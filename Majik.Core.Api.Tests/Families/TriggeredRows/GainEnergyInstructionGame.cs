using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"you get {E}" (CR 107.14).</summary>
internal sealed class GainEnergyInstructionGame : TriggerInstructionGame
{
    internal override string Id => "gain-energy";

    internal override IReadOnlyList<string> Words => ["you get {E}", "you get {E}{E}", "you get {E}{E}{E}"];

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var before = you.EnergyCounters;
        var each = words.Split("{E}").Length - 1;
        return times => Assert.Equal(before + times * each, you.EnergyCounters);
    }
}
