using System.Runtime.CompilerServices;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

[CollectionDefinition(nameof(FreeMemoryTests), DisableParallelization = true)]
public sealed class FreeMemoryCollection;

/// <summary>
/// A memória de um cálculo já solto conta como livre antes de recusar o próximo: o número da coleta que soltou ainda era o de antes dela, e
/// o galpão com ponte rolante era recusado depois de outros projetos na mesma sessão.
/// </summary>
[Collection(nameof(FreeMemoryTests))]
public sealed class FreeMemoryTests
{
    private const long Size = 1_000_000_000;

    [Fact]
    public void Memory_already_released_counts_as_free()
    {
        var held = Hold();
        var after = AnalysisRunner.FreeMemory(collect: true);
        // Outros programas da máquina mexem no número: basta a maior parte ter voltado.
        Assert.True(after - held > 0.6 * Size, $"{held / 1e9:0.00} GB livres com a memória presa e {after / 1e9:0.00} depois de solta");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long Hold()
    {
        var blocks = Enumerable.Range(0, (int)(Size / 8000)).Select(_ => new double[1000]).ToList();
        foreach (var b in blocks)
            b.AsSpan().Fill(1);
        GC.Collect();
        var free = AnalysisRunner.FreeMemory(collect: false);
        GC.KeepAlive(blocks);
        return free;
    }
}
