using Trayce.Core;

namespace Trayce.Linux;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Contains("--print")) return Print(args);
        Console.Error.WriteLine("trayce-monitor: use --print para uma leitura em JSON (o indicador entra na fatia S3).");
        return 2;
    }

    /// <summary>Diagnostico: duas leituras separadas por 1 s e o Snapshot v1 em JSON. Nao abre indicador nem janela.</summary>
    private static int Print(string[] args)
    {
        var sampler = new LinuxSampler();
        sampler.Sample();
        Thread.Sleep(1000);
        var s = sampler.Sample();
        Console.WriteLine(SnapshotV1.From(s, SnapshotState.Ok, 1, DateTimeOffset.UtcNow, 1000).ToJson(indented: true));
        return 0;
    }
}
