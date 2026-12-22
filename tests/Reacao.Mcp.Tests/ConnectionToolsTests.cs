using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Mcp.Tools;
using Xunit;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Ligações pelo assistente: a leitura devolve a verificação do <see cref="ConnectionChecks"/> sobre os esforços do
/// solver, sem conta própria. A viga biapoiada leva q·L/2 na ponta (Martha, cap. 2); a verificação tem de ser a mesma
/// da chamada direta com essa cortante.
/// </summary>
public sealed class ConnectionToolsTests
{
    private const double L = 6, Q = 20;

    private static (string Path, StructuralModel Model) Saved()
    {
        Section Of(string designation) =>
            (ProfileCatalogs.Gerdau.TryFind(designation, out var p) ? p : throw new InvalidOperationException()).ToCoreSection();
        var steel = SteelGrades.A572Grade50.ToCoreMaterial();
        var m = new StructuralModel();
        var top = m.AddNode(1, 0, 0, 3);
        var far = m.AddNode(2, L, 0, 3);
        var foot = m.AddNode(3, 0, 0, 0);
        m.AddMember(new Member(1, foot, top, Of("W 250 x 73,0"), steel));
        var beam = m.AddMember(new Member(2, top, far, Of("W 460 x 52,0"), steel) { ConnectionAtStart = EndConnection.Pinned });
        m.AddSupport(Support.Fixed(foot));
        m.AddSupport(new Support(far, [true, true, true, true, false, false]));
        var load = m.AddLoadCase(new LoadCase("Q"));
        load.Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -Q));
        m.AddCombination("ELU", (load, 1.0));
        var bolts = new BoltGroup(0.019, "ASTM F3125 A325", 3, 1, 0.075, 0, 0.04, 0.035);
        m.Connections = [new DoubleAngleConnection(1, 1, 1, 2, SupportFace.ColumnFlange, new AngleCleat(0.076, 0.076, 0.008, 0.23, "ASTM A36"), bolts, bolts)];
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "reacao-lig-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = System.IO.Path.Combine(dir, "ligacao.reacao");
        ModelFile.Save(m, path);
        return (path, ModelFile.Load(path));
    }

    [Fact]
    public void Leitura_traz_a_verificacao_na_combinacao_ultima()
    {
        var (path, model) = Saved();

        var row = ConnectionTools.Connections(path).Ligacoes.Single();

        Assert.Equal("ELU", row.Combinacao);
        Assert.Equal(Q * L / 2, row.Cortante!.Value, 1e-3);
        Assert.Null(row.Problema);
        Assert.Null(row.Trilha);
        var direct = ConnectionChecks.Check(model, model.Connections[0], row.Cortante.Value).Trail!.Verdict!;
        Assert.Equal((direct.Utilization, direct.Ok), (row.Aproveitamento!.Value, row.Atende!.Value));

        Assert.NotNull(ConnectionTools.Connections(path, ligacao: 1).Ligacoes.Single().Trilha);
    }

    [Fact]
    public void Quantitativo_traz_as_ligacoes_do_catalogo()
    {
        var (path, model) = Saved();
        var direct = Reacao.Connections.Model.ConnectionQuantities.Of(model);

        var q = QuantityTools.Quantities(path).Ligacoes!;

        Assert.Equal(direct.Bolts.Sum(b => b.Count), q.Parafusos.Sum(b => b.Quantidade));
        Assert.Equal(Math.Round(direct.SteelMass, 2), q.MassaAco);
        Assert.Equal(direct.Plates.Sum(p => p.Count), q.Chapas.Sum(p => p.Quantidade));
        Assert.Empty(q.DeFora);
    }
}
