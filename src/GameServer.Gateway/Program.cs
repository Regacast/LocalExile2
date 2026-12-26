using GameServer.Core.Diagnostics;
using GameServer.Core.Protocol.Instance;

GameServer.Core.World.Poe2LiveRules.Apply(Environment.GetEnvironmentVariable, Environment.SetEnvironmentVariable);   // first: the switches are read once
if (!GameServer.Core.Protocol.Poe2Build.AcceptsClient(Environment.GetEnvironmentVariable("Game_CLIENT")))
{
    Console.Error.WriteLine("Only PoE2 is supported. Unset Game_CLIENT or use poe2.");
    return 2;
}

ServerLog.Install("gateway");
if (Environment.GetEnvironmentVariable("Game_POE2_HEADLESS") == "1") return await RunPoe2Headless();
int port = int.TryParse(Environment.GetEnvironmentVariable("Game_GATEWAY_PORT"), out var p) ? p : 6112;
var keyring = InstanceKeyring.LoadOrCreate(Environment.GetEnvironmentVariable("Game_INSTANCE_SECRET")
    ?? Path.Combine("data", "instance-secret.bin"));
return await RunPoe2Gateway(port, keyring);
