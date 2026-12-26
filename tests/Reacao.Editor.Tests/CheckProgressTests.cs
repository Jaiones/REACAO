using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.IO;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Verificação das barras com andamento: soma certa, um aviso por vez e as mesmas respostas da verificação direta.</summary>
public class CheckProgressTests
{
    private static readonly ResultSet Set = AnalysisRunner.Run(ModelBridge.FromModel(ModelFile.FromJson(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Reacao.App", "Examples", "galpao-20x18.reacao")))), 1);

    [Fact]
    public void Avisos_somam_todas_as_barras_e_o_resultado_e_o_mesmo()
    {
        var (model, forces) = (Set.Model!, new ResultDesignForces(Set));
        var ids = model.Members.Select(m => m.Id).ToList();
        var (counts, inside, overlapped) = (new List<int>(), 0, false);

        var results = ProjectMemorial.CheckWithProgress(new SteelMemberDesigner(), model, forces, ids, n =>
        {
            overlapped |= Interlocked.Increment(ref inside) > 1;
            counts.Add(n);
            Interlocked.Decrement(ref inside);
        }, TestContext.Current.CancellationToken);

        Assert.False(overlapped);
        Assert.Equal(ids.Count, counts.Sum());
        Assert.InRange(counts.Count, 10, 80);
        var direct = new SteelMemberDesigner().Check(model, forces, ids, TestContext.Current.CancellationToken);
        Assert.Equal(direct.Select(r => (r.MemberId, r.Status, r.Utilization)), results.Select(r => (r.MemberId, r.Status, r.Utilization)));
    }

    /// <summary>Cancelar no aviso para a verificação com o erro de cancelamento, que a tela trata.</summary>
    [Fact]
    public void Cancelar_no_meio_para_a_verificacao()
    {
        using var cancel = new CancellationTokenSource();
        var ids = Set.Model!.Members.Select(m => m.Id).ToList();
        Assert.ThrowsAny<OperationCanceledException>(() => ProjectMemorial.CheckWithProgress(new SteelMemberDesigner(), Set.Model!, new ResultDesignForces(Set), ids, _ =>
        {
            cancel.Cancel();
            cancel.Token.ThrowIfCancellationRequested();
        }, cancel.Token));
    }

    /// <summary>A chave guardada é a mesma na segunda vez, e nomes que só diferem na escrita continuam na mesma chave.</summary>
    [Fact]
    public void Chave_do_perfil_guardada_nao_muda()
    {
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal("W310X38.7", ProfileCatalog.Key("W 310x38,70"));
            Assert.Equal("W310X38.7", ProfileCatalog.Key("w310X38.7"));
            Assert.Equal("", ProfileCatalog.Key(null));
        }
    }
}
