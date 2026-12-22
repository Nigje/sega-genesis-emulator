Action[] checks =
[
    HardwareChecks.CheckCpu,
    HardwareChecks.CheckVideoAndMemory,
    HardwareChecks.CheckController,
    HardwareChecks.CheckSound,
    AssetChecks.CheckBitmap,
    AssetChecks.CheckCartridgeHeader
];

foreach (Action check in checks)
    check();
Console.WriteLine($"Passed {checks.Length} emulator smoke checks.");
