using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Caixa d'água de 1.000 L na laje (NBR 6120:2019, Tabela 10, barrilete: carga na projeção do reservatório). Conta à mão:
/// base de 1,2 × 1,2 m = 1,44 m²; água 10 kN/m³ · 1,0 m³ = 10 kN, caixa vazia 0,3 kN; q = 10,3 / 1,44 = 7,153 kN/m², e as
/// reações da laje somam 10,3 kN. O caso é variável com ψ = 1,0 (NBR 8681, Tabela 6, nota de silos e reservatórios).
/// </summary>
public class ReservoirLoadTests
{
    private static ModelDocument Slab()
    {
        var m = new StructuralModel();
        var concrete = new Material("C25", 25e6, 0, 10.4e6) { Kind = MaterialKind.CastInPlaceConcrete };
        var n = new[] { m.AddNode(1, 0, 0, 3), m.AddNode(2, 4, 0, 3), m.AddNode(3, 4, 5, 3), m.AddNode(4, 0, 5, 3) };
        foreach (var p in n)
            m.AddSupport(p.Id == 1 ? Support.Fixed(p) : Support.Pinned(p));
        m.SetPlate(new Plate(5, n.Select(p => new Vector3(p.X, p.Y, p.Z)).ToList(), 0.1, concrete, 0.5));
        return ModelBridge.FromModel(m);
    }

    private static readonly double[][] Base = [[1.3, 1.9, 3], [2.5, 1.9, 3], [2.5, 3.1, 3], [1.3, 3.1, 3]];

    [Fact]
    public void Tank_goes_on_its_footprint_with_full_psi()
    {
        var op = new ReservoirLoadOp(Base, 1000, 0.3);
        Assert.Contains(op.Describe(Slab()), c => c.Depois.Contains("7.1528 kN/m²") && c.Depois.Contains("total 10.3 kN"));

        var d = op.ToEdit(Slab()).Apply(Slab());
        var c = Assert.Single(d.LoadCases, x => x.Name == "Reservatório");
        Assert.Equal(LoadNature.Variable, c.Nature);
        Assert.Equal("silo-reservatorio", c.PsiClass);

        var model = AnalysisModel.Build(ModelBridge.ToModel(d));
        Assert.Empty(model.LostLoads);
        var r = Reacao.Solver.LinearStaticAnalysis.Run(model.Model, model.Model.LoadCases.Single(x => x.Name == "Reservatório"));
        Assert.Equal(10.3, r.Equilibrium.Reactions.Fz, 6);
    }

    [Fact]
    public void Existing_case_with_building_psi_is_flagged()
    {
        var d = Slab();
        d = d with { LoadCases = d.LoadCases.Add(new LoadCaseEntry(d.NextLoadCaseKey, "Reservatório", false, 1, []) { Nature = LoadNature.Variable }), NextLoadCaseKey = d.NextLoadCaseKey + 1 };
        Assert.Contains(new ReservoirLoadOp(Base, 500).Describe(d), c => c.Alvo == "aviso" && c.Depois.Contains("reduzida"));
        Assert.Throws<ProposalException>(() => new ReservoirLoadOp(Base, 0).Describe(d));
    }
}
