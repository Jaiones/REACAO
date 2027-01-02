using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Assistant;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Guarda-corpo de varanda residencial (NBR 6120:2019, 6.3, Tabela 12: 1,0 kN/m a 1,1 m do piso) na viga de borda. Conta à mão:
/// a força F = (0, 1, 0) kN/m aplicada 1,1 m acima do eixo, r = (0, 0, 1,1), dá o momento r × F = (−1,1; 0; 0) kN·m/m; na viga
/// do outro lado, F = (0, −1, 0) e o momento troca de sinal. Numa viga de 4 m engastada nas pontas, cada apoio segura 2,0 kN
/// para fora e 2,2 kN·m de torção.
/// </summary>
public class BarrierLoadTests
{
    private static ModelDocument Balcony()
    {
        var m = new StructuralModel();
        var steel = new Material("Aço", 200e6, 0.3, 78.5);
        var section = new Section("V", 0.01, 1e-4, 1e-4, 1e-5);
        var n = new[] { m.AddNode(1, 0, 0, 3), m.AddNode(2, 4, 0, 3), m.AddNode(3, 4, 3, 3), m.AddNode(4, 0, 3, 3) };
        for (var i = 0; i < 4; i++)
            m.AddMember(new Member(i + 1, n[i], n[(i + 1) % 4], section, steel));
        foreach (var node in n)
            m.AddSupport(new Support(node, [true, true, true, true, true, true]));
        return ModelBridge.FromModel(m);
    }

    [Fact]
    public void Residential_barrier_pushes_out_and_twists_the_edge_beam()
    {
        var force = Nbr6120.Edition2019.Rules.BarrierForces.Single(b => b.Id == "areas-privativas").Force;
        Assert.Equal(1.0, force);
        Assert.Equal(1.1, Nbr6120.Edition2019.Rules.BarrierForceHeight);

        // Barra 3 vai de (4, 3) a (0, 3): borda de y = 3, para fora é +Y. Barra 1, em y = 0, para fora é −Y.
        var d = BarrierLoadEdits.Put([3, 1], "Guarda-corpo", force).Apply(Balcony());
        var c = Assert.Single(d.LoadCases, x => x.Name == "Guarda-corpo");
        Assert.Equal(LoadNature.Variable, c.Nature);
        var push = c.Loads.OfType<MemberUniformLoad>().ToDictionary(l => l.Member.Id);
        var twist = c.Loads.OfType<MemberDistributedMoment>().ToDictionary(l => l.Member.Id);
        Assert.Equal((LoadDirection.GlobalY, 1.0), (push[3].Direction, push[3].Value));
        Assert.Equal((LoadDirection.GlobalX, -1.1), (twist[3].Direction, Math.Round(twist[3].StartValue, 12)));
        Assert.Equal((LoadDirection.GlobalY, -1.0), (push[1].Direction, push[1].Value));
        Assert.Equal((LoadDirection.GlobalX, 1.1), (twist[1].Direction, Math.Round(twist[1].StartValue, 12)));

        // Reações da viga 3 só com o guarda-corpo: 4,0 kN para fora e 4,4 kN·m de torção no total.
        var model = ModelBridge.ToModel(BarrierLoadEdits.Put([3], "Guarda-corpo", force).Apply(Balcony()));
        var result = Reacao.Solver.LinearStaticAnalysis.Run(model, model.LoadCases.Single(x => x.Name == "Guarda-corpo"));
        var r = result.Reactions.Where(x => x.NodeId is 3 or 4).ToList();
        Assert.Equal(-4.0, r.Sum(x => x.Fy), 6);
        Assert.Equal(4.4, r.Sum(x => x.Mx), 6);
    }

    [Fact]
    public void Columns_and_bad_input_are_left_alone()
    {
        var d = Balcony();
        Assert.Same(d, BarrierLoadEdits.Put([3], "Guarda-corpo", 0).Apply(d));
        Assert.Same(d, BarrierLoadEdits.Put([99], "Guarda-corpo", 1).Apply(d));
    }

    [Fact]
    public void Assistant_takes_the_force_from_table_12()
    {
        var d = Balcony();
        var change = Assert.Single(new BarrierLoadOp([3], "escadas-panoramicas", CargaVertical: 0).Describe(d));
        Assert.Contains("2 kN/m para fora a 1.1 m", change.Depois);
        Assert.Contains("torção de 2.2 kN·m/m", change.Depois);
        Assert.Throws<ProposalException>(() => new BarrierLoadOp([3], "varanda").Describe(d));
        Assert.Throws<ProposalException>(() => new BarrierLoadOp([3]).Describe(d));
        Assert.Throws<ProposalException>(() => new BarrierLoadOp([9], Forca: 1).Describe(d));
    }

    /// <summary>
    /// Sacada residencial (NBR 6120:2019, Tabela 10, nota de balcões e varandas): além da força horizontal, 2 kN/m verticais na
    /// borda. Conta à mão na viga 3, de 4 m: 2 · 4 = 8 kN para baixo nas reações, com os 4 kN para fora e 4,4 kN·m de torção.
    /// Sem a carga vertical informada, a proposta avisa.
    /// </summary>
    [Fact]
    public void Balcony_edge_also_takes_the_vertical_line_load()
    {
        var d = Balcony();
        Assert.Contains(new BarrierLoadOp([3], "areas-privativas").Describe(d), c => c.Alvo == "aviso" && c.Depois.Contains("2 kN/m vertical"));
        var op = new BarrierLoadOp([3], "areas-privativas", CargaVertical: 2);
        Assert.DoesNotContain(op.Describe(d), c => c.Alvo == "aviso");
        var model = ModelBridge.ToModel(op.ToEdit(d).Apply(d));
        var result = Reacao.Solver.LinearStaticAnalysis.Run(model, model.LoadCases.Single(x => x.Name == "Guarda-corpo"));
        var r = result.Reactions.Where(x => x.NodeId is 3 or 4).ToList();
        Assert.Equal(8.0, r.Sum(x => x.Fz), 6);
        Assert.Equal(-4.0, r.Sum(x => x.Fy), 6);
        Assert.Equal(4.4, r.Sum(x => x.Mx), 6);
        Assert.Throws<ProposalException>(() => new BarrierLoadOp([3], "areas-privativas", CargaVertical: -1).Describe(d));
    }
}
