using CpuSim.Serialization.LegacyXml;

if (args.Length >= 2 && args[0] == "-m")
{
    var loader = new LegacyCpuXmlLoader();
    var machine = loader.Load(args[1]);
    Console.WriteLine($"Loaded Machine: {machine.Name}");
    Console.WriteLine($"Registers ({machine.Registers.Count}): {string.Join(", ", machine.Registers.Values.Select(r => $"{r.Name}({r.Width}b)"))}");
    Console.WriteLine($"RAMs ({machine.Rams.Count}): {string.Join(", ", machine.Rams.Values.Select(r => $"{r.Name}({r.AddressableCells}x{r.CellSizeBits}b)"))}");
    Console.WriteLine($"Instructions ({machine.Instructions.Count}): {string.Join(", ", machine.Instructions.Select(i => i.Name))}");
    return;
}

Console.WriteLine("CpuSimNext CLI");
Console.WriteLine("Usage: dotnet run --project src/CpuSim.Cli -- -m <path-to-machine.cpu>");
