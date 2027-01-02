using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

public sealed class HiddenCollectorsTests
{
    /// <summary>
    /// Pórtico plano de dois vãos com X de um lado e o vento no nó oposto. Com o diafragma rígido, a normal das vigas da
    /// linha do contraventamento é nula e o aviso as cita; sem ele, a viga leva a força até a diagonal e não há aviso. A
    /// viga perpendicular, fora da linha, nunca é citada.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Diafragma_rigido_esconde_a_forca_da_viga_que_alimenta_o_contraventamento(bool diaphragm)
    {
        var model = new StructuralModel();
        var steel = new Material("Aço", 200e6, 0.3, 78.5);
        var section = new Section("S", 0.006, 1e-4, 1e-4, 1e-6);
        Node N(int id, double x, double y, double z) => model.AddNode(id, x, y, z);
        Node[] top = [N(1, 0, 0, 3), N(2, 6, 0, 3), N(3, 12, 0, 3), N(4, 0, 5, 3)];
        Node[] foot = [N(5, 0, 0, 0), N(6, 6, 0, 0), N(7, 12, 0, 0), N(8, 0, 5, 0)];
        for (var i = 0; i < 4; i++)
        {
            model.AddMember(new Member(i + 1, foot[i], top[i], section, steel));
            model.AddSupport(Support.Fixed(foot[i]));
        }

        model.AddMember(new Member(5, top[0], top[1], section, steel));
        model.AddMember(new Member(6, top[1], top[2], section, steel));
        model.AddMember(new Member(7, top[0], top[3], section, steel));
        model.AddMember(new Member(8, foot[0], top[1], section, steel, behavior: MemberBehavior.Truss));
        if (diaphragm)
            model.AddDiaphragm("Piso 1", top);
        var wind = new LoadCase("V", false);
        wind.Add(new NodalLoad(top[2], Fx: -100));
        model.AddLoadCase(wind);
        model.AddCombination(new LoadCombination("ELU", [(wind, 1)]));

        var set = AnalysisRunner.Run(ModelBridge.FromModel(model), 1, TestContext.Current.CancellationToken);
        var warning = set.Messages.Where(m => m.Code == "COLETOR_NO_DIAFRAGMA").ToList();
        var n = Math.Abs(set.States[0].State!.InternalForcesAt(6, 0).N);
        if (diaphragm)
        {
            Assert.Equal([5, 6], Assert.Single(warning).Entities.Select(e => e.Number));
            Assert.True(n < 1e-3, $"{n}");
            // Estática: a viga da ponta leva o vento de 100 kN menos a cortante do pilar 3, e a outra, só a do pilar 1.
            var forces = new ResultDesignForces(set);
            double Shear(int column) => Math.Abs(set.States[0].State!.InternalForcesAt(column, 3) is var f ? double.Hypot(f.Vy, f.Vz) : 0);
            var beam = forces.Stations(6, "ELU").Select(f => f.N).ToList();
            Assert.Equal(-(100 - Shear(3)), beam[^1], 0.05);
            Assert.InRange(beam[0], beam[^1], beam[^1] + Shear(4) + 0.05); // no caminho a laje só tira o que vai ao pilar 4
            Assert.Equal(Shear(1), Math.Abs(forces.Stations(5, "ELU")[0].N), 0.05);
        }
        else
        {
            Assert.Empty(warning);
            Assert.True(n > 50, $"{n}");
        }
    }

    /// <summary>
    /// Dois pórticos contraventados iguais, com 100 kN aplicados no meio do piso: cada linha recolhe 50 kN por igual ao longo
    /// dos 6 m (estática), e a viga vai de zero na ponta sem diagonal ao valor da diagonal na outra.
    /// </summary>
    [Fact]
    public void Coletora_recolhe_a_forca_do_piso_por_igual_ate_a_diagonal()
    {
        var model = new StructuralModel();
        var steel = new Material("Aço", 200e6, 0.3, 78.5);
        var section = new Section("S", 0.006, 1e-6, 1e-6, 1e-6);
        var top = new List<Node>();
        var id = 0;
        foreach (var y in new[] { 0.0, 5.0 })
        {
            Node[] n = [model.AddNode(++id, 0, y, 3), model.AddNode(++id, 6, y, 3), model.AddNode(++id, 0, y, 0), model.AddNode(++id, 6, y, 0)];
            top.AddRange(n[..2]);
            var at = id * 10;
            model.AddMember(new Member(at, n[2], n[0], section, steel));
            model.AddMember(new Member(at + 1, n[3], n[1], section, steel));
            model.AddMember(new Member(at + 2, n[0], n[1], section, steel));
            model.AddMember(new Member(at + 3, n[2], n[1], section, steel, behavior: MemberBehavior.Truss));
            model.AddSupport(Support.Fixed(n[2]));
            model.AddSupport(Support.Fixed(n[3]));
        }

        var middle = model.AddNode(++id, 0, 2.5, 3);
        model.AddMember(new Member(1, top[0], middle, section, steel));
        model.AddMember(new Member(2, middle, top[2], section, steel));
        model.AddDiaphragm("Piso 1", [.. top, middle]);
        var wind = new LoadCase("V", false);
        wind.Add(new NodalLoad(middle, Fx: 100));
        model.AddLoadCase(wind);
        model.AddCombination(new LoadCombination("ELU", [(wind, 1)]));

        var set = AnalysisRunner.Run(ModelBridge.FromModel(model), 1, TestContext.Current.CancellationToken);
        var forces = new ResultDesignForces(set);
        foreach (var beam in new[] { 42, 82 })
        {
            var n = forces.Stations(beam, "ELU").Select(f => (f.X, f.N)).ToList();
            Assert.Equal(0, n[0].N, 0.5); // só a cortante dos pilares, finos
            Assert.Equal(-50, n[^1].N, 0.5);
            Assert.Equal((n[0].N + n[^1].N) / 2, n[n.Count / 2].N, 1e-6);
        }
    }
}
