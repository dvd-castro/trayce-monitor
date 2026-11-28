using Trayce.Core;

namespace Trayce.Linux;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Contains("--print")) return Print(args);
        if (args.Contains("--panel")) return new Panel.PanelApp().Run();
        var app = new App(m => Console.Error.WriteLine($"{DateTime.Now:HH:mm:ss} {m}"));
        return app.RunAsync().GetAwaiter().GetResult();
    }

    /// <summary>Diagnostico: duas leituras separadas por 1 s e o Snapshot v1 em JSON. Nao abre indicador nem janela.</summary>
    private static int Print(string[] args)
    {
        // Latencia so para o GATEWAY (--gateway-ping); a internet (1.1.1.1) nunca e tocada pelo diagnostico.
        using var gpu = GpuProbe.Default();
        LatencyProbe? lat = args.Contains("--gateway-ping") ? new LatencyProbe(new IcmpEcho(), useDefaultInternet: false) : null;
        lat?.RunTick();
        var sampler = new LinuxSampler(gpu: gpu, latency: lat);
        sampler.Sample();
        Thread.Sleep(1000);
        var s = sampler.Sample();
        if (lat is not null) s = s with { LatencyEnabled = true };
        Console.WriteLine(SnapshotV1.From(s, SnapshotState.Ok, 1, DateTimeOffset.UtcNow, 1000).ToJson(indented: true));
        return 0;
    }
}
