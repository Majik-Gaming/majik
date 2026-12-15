using Majik.Core.Tokens;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class PredefinedTokenCase : RecordCase<PredefinedToken>
{
    // A predefined token is a class compared by reference: there is one Treasure, so two examples are one object (CR 111.10).
    internal override bool OneInstance => true;

    protected override PredefinedToken Make() => PredefinedToken.Treasure;
}
