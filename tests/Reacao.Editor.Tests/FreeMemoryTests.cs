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
        AnalysisRunner.FreeMemory(collect: true);
        // A parte deste programa no número da coleta: o total da máquina muda com os outros testes que rodam ao lado.
        var after = GC.GetGCMemoryInfo().TotalCommittedBytes;
        Assert.True(held - after > 0.6 * Size, $"{held / 1e9:0.00} GB com a memória presa e {after / 1e9:0.00} depois de solta");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long Hold()
    {
        var blocks = Enumerable.Range(0, (int)(Size / 8000)).Select(_ => new double[1000]).ToList();
        foreach (var b in blocks)
            b.AsSpan().Fill(1);
        GC.Collect();
        GC.Collect(0);
        var committed = GC.GetGCMemoryInfo().TotalCommittedBytes;
        GC.KeepAlive(blocks);
        return committed;
    }
}
