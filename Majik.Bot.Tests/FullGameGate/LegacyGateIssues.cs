using System.Collections.Frozen;

namespace Majik.Bot.Tests.FullGameGate;

/// <summary>
/// GitHub node IDs for legacy issues still cited by the game gate or a card
/// refusal. Only identities are recorded here. State is read from GitHub.
/// </summary>
internal static class LegacyGateIssues
{
    internal const string Repository = "Majik-Gaming/majik";

    /// <summary>
    /// Issues that are closed, or gone because they became a Project draft, while a
    /// Project item carries on their work: the issue, and the number in the item's URL.
    /// A refusal may go on citing them. They cannot be reopened, and the gate's token
    /// cannot read the Project, so whoever sets such an item to Done removes its row
    /// here and the reasons that cite it.
    /// </summary>
    internal static readonly FrozenDictionary<int, long> CarriedOn = new Dictionary<int, long>
    {
        [4074] = 348745506,
        [4788] = 348745323,
        [4802] = 354494331,
    }.ToFrozenDictionary();

    internal static readonly FrozenDictionary<int, string> NodeIds = new Dictionary<int, string>
    {
        [3606] = "I_kwDOQo1KOs8AAAABja9H8g",
        [3661] = "I_kwDOQo1KOs8AAAABjc7qbA",
        [3860] = "I_kwDOQo1KOs8AAAABjlJwuQ",
        [3897] = "I_kwDOQo1KOs8AAAABjl_ZUQ",
        [3899] = "I_kwDOQo1KOs8AAAABjl_ifQ",
        [3902] = "I_kwDOQo1KOs8AAAABjmABTg",
        [3941] = "I_kwDOQo1KOs8AAAABjnUHfA",
        [3942] = "I_kwDOQo1KOs8AAAABjnUIXQ",
        [3943] = "I_kwDOQo1KOs8AAAABjnUJHA",
        [3944] = "I_kwDOQo1KOs8AAAABjnUJ8g",
        [3945] = "I_kwDOQo1KOs8AAAABjnUKiQ",
        [3946] = "I_kwDOQo1KOs8AAAABjnULWQ",
        [3947] = "I_kwDOQo1KOs8AAAABjnUMDw",
        [3968] = "I_kwDOQo1KOs8AAAABjn10Bw",
        [4021] = "I_kwDOQo1KOs8AAAABjqmG2g",
        [4036] = "I_kwDOQo1KOs8AAAABjq6rbA",
        [4043] = "I_kwDOQo1KOs8AAAABjrMH7Q",
        [4074] = "I_kwDOQo1KOs8AAAABjsrbpQ",
        [4147] = "I_kwDOQo1KOs8AAAABjxTiYA",
        [4162] = "I_kwDOQo1KOs8AAAABjzX_jQ",
        [4163] = "I_kwDOQo1KOs8AAAABjzYcew",
        [4164] = "I_kwDOQo1KOs8AAAABjzY8EQ",
        [4167] = "I_kwDOQo1KOs8AAAABjzZ8bA",
        [4168] = "I_kwDOQo1KOs8AAAABjzar4w",
        [4170] = "I_kwDOQo1KOs8AAAABjzcAhA",
        [4229] = "I_kwDOQo1KOs8AAAABj83_8Q",
        [4230] = "I_kwDOQo1KOs8AAAABj84RTQ",
        [4231] = "I_kwDOQo1KOs8AAAABj84yRQ",
        [4232] = "I_kwDOQo1KOs8AAAABj85L4Q",
        [4233] = "I_kwDOQo1KOs8AAAABj85ZHg",
        [4236] = "I_kwDOQo1KOs8AAAABj86Ohw",
        [4237] = "I_kwDOQo1KOs8AAAABj86mpA",
        [4292] = "I_kwDOQo1KOs8AAAABkAVLrQ",
        [4354] = "I_kwDOQo1KOs8AAAABlYm3Vw",
        [4401] = "I_kwDOQo1KOs8AAAABl27MQA",
        [4411] = "I_kwDOQo1KOs8AAAABl3CGBQ",
        [4412] = "I_kwDOQo1KOs8AAAABl3CG-A",
        [4424] = "I_kwDOQo1KOs8AAAABl3dyug",
        [4446] = "I_kwDOQo1KOs8AAAABl6HP1g",
        [4447] = "I_kwDOQo1KOs8AAAABl6HSIw",
        [4495] = "I_kwDOQo1KOs8AAAABl7y2OA",
        [4695] = "I_kwDOQo1KOs8AAAABmFwM-w",
        [4696] = "I_kwDOQo1KOs8AAAABmFwQfA",
        [4731] = "I_kwDOQo1KOs8AAAABmGpWVg",
        [4786] = "I_kwDOQo1KOs8AAAABmIROHg",
        [4787] = "I_kwDOQo1KOs8AAAABmIRYcg",
        [4788] = "I_kwDOQo1KOs8AAAABmIRf5A",
        [4789] = "I_kwDOQo1KOs8AAAABmIRoVw",
        [4790] = "I_kwDOQo1KOs8AAAABmIR17A",
        [4791] = "I_kwDOQo1KOs8AAAABmIR-Qw",
        [4796] = "I_kwDOQo1KOs8AAAABmIhhyQ",
        [4797] = "I_kwDOQo1KOs8AAAABmIhjxQ",
        [4798] = "I_kwDOQo1KOs8AAAABmIhmAA",
        [4801] = "I_kwDOQo1KOs8AAAABmIjCJw",
        [4824] = "I_kwDOQo1KOs8AAAABmJeuTw",
        [4858] = "I_kwDOQo1KOs8AAAABmLLkoQ",
        [4859] = "I_kwDOQo1KOs8AAAABmLPZ5g",
        [4868] = "I_kwDOQo1KOs8AAAABmL3wpQ",
        [4873] = "I_kwDOQo1KOs8AAAABmMTmlQ",
        [4877] = "I_kwDOQo1KOs8AAAABmMUntg",
        [4878] = "I_kwDOQo1KOs8AAAABmMUvxg",
        [4895] = "I_kwDOQo1KOs8AAAABmM0PSg",
        [4905] = "I_kwDOQo1KOs8AAAABmNRIbA",
        [4912] = "I_kwDOQo1KOs8AAAABmOQTlA",
        [4913] = "I_kwDOQo1KOs8AAAABmOQW9g",
        [4931] = "I_kwDOQo1KOs8AAAABmQHYYg",
        [4986] = "I_kwDOQo1KOs8AAAABmTed_w",
        [5293] = "I_kwDOQo1KOs8AAAABm5nJsg",
    }.ToFrozenDictionary();
}
