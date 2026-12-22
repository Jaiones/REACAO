using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Revisão do modelo na tela (aba Análise > Revisar modelo): a mesma lista do assistente, sem o assistente. Viga
/// biapoiada da MemberChecksTests com um caso a mais que não entra em nenhuma combinação: a carga dele aparece como
/// carga sem destino, e os apoios sem fundação como fora das verificações.
/// </summary>
public sealed class ModelReviewTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Revisao_na_tela_lista_a_carga_sem_destino_e_o_que_fica_fora()
    {
        var m = ModelFile.FromJson(MemberChecksTests.Beam());
        var forgotten = m.AddLoadCase(new LoadCase("Esquecido"));
        forgotten.Add(new NodalLoad(m.GetNode(2), 0, 0, -50));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(m));

        Assert.True(_s.Vm.Registry.Run("analysis.review"));
        await _s.Vm.LastOperation;

        var vm = _s.Vm.ModelReview!;
        Assert.False(vm.Report!.Limpo);
        Assert.Contains(vm.Rows, r => r.Group == "Carga sem destino" && r.Item.Contains("Esquecido"));
        Assert.Contains(vm.Rows, r => r.Group == "Fora das verificações");
        Assert.Contains("ponto(s)", vm.Message);
    }
}
