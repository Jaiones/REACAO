using Reacao.Core.Model;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Antes de resolver uma a uma milhares de combinações (galpão com ponte rolante e tirantes), o cálculo confere se os
/// resultados cabem na memória livre e, se não, avisa sem começar. A estimativa por nó, barra e casca foi medida no
/// galpão com ponte rolante (548 barras, 0,28 MB por combinação) e no prédio de aço com laje mista.
/// </summary>
public sealed class CombinationMemoryTests
{
    [Fact]
    public void Combinacoes_que_nao_cabem_na_memoria_livre_nao_sao_calculadas()
    {
        var model = new StructuralModel();
        for (var i = 1; i <= 273; i++)
            model.AddNode(i, i, 0, 0);
        var steel = new Material("aço", 200e6, 78.5, 77e6);
        var section = new Section("perfil", 0.006, 8e-5, 2e-5, 2e-7);
        for (var i = 1; i < 273; i++)
            model.AddMember(new Member(i, model.GetNode(i), model.GetNode(i + 1), section, steel));

        // ~0,17 MB por combinação neste tamanho: 12 096 combinações pedem ~2 GB.
        Assert.Null(AnalysisRunner.CombinationMemory(model, 12_096, 8_000_000_000));
        var refused = AnalysisRunner.CombinationMemory(model, 12_096, 1_000_000_000);
        Assert.NotNull(refused);
        Assert.Equal(AnalysisRunner.MemoryShortCode, refused!.Code);
        Assert.Equal(MessageSeverity.Error, refused.Severity);
        Assert.Contains("12096", refused.Text);
        // Modelo pequeno com o computador quase cheio: 100 combinações pedem ~17 MB e calculam (antes, "nada foi calculado").
        Assert.Null(AnalysisRunner.CombinationMemory(model, 100, 0));
    }

    /// <summary>A memória do cálculo anterior, já solta mas ainda contada, não pode recusar o cálculo novo.</summary>
    [Fact]
    public void Antes_de_recusar_a_memoria_e_liberada_e_conferida_de_novo()
    {
        var model = new StructuralModel();
        var asked = new List<bool>();
        Func<bool, long> free = collect => { asked.Add(collect); return collect ? 100_000_000_000 : 0; };
        Assert.Null(AnalysisRunner.CombinationMemory(model, 20_000, free));
        Assert.Equal([false, true], asked);
        Assert.NotNull(AnalysisRunner.CombinationMemory(model, 20_000, _ => 0));
    }
}
