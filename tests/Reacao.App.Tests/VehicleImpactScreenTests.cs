using Reacao.Codes.Nbr;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

// Choque de veículo em pilar de garagem (NBR 6120:2019, 6.6.1, Tabelas 13 e 14): forças da tabela, casos excepcionais e momento
// no pé contra a solução fechada do engaste e apoio (Hibbeler, Análise das Estruturas, 8. ed., 2013, momentos de engastamento).
public sealed class VehicleImpactScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    // Pilar 30 × 50 de 3 m, engastado no pé e apoiado no topo, com 500 kN permanentes.
    private static string Column()
    {
        var m = new StructuralModel();
        var c30 = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        var section = Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(0.30, 0.50));
        var (foot, top) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, 0, 0, 3));
        m.AddMember(new Member(1, foot, top, section, c30) { Design = new MemberDesign { Role = MemberRole.Column } });
        m.AddSupport(Support.Fixed(foot));
        m.AddSupport(new Support(top, [true, true, false, false, false, false]));
        var dead = new LoadCase("G") { Nature = LoadNature.Permanent };
        dead.Add(new NodalLoad(top, Fz: -500));
        m.AddLoadCase(dead);
        return ModelFile.ToJson(m);
    }

    [Fact]
    public void Selected_columns_get_the_exceptional_cases()
    {
        _s.Vm.Session.OpenJson(Column());
        Assert.True(_s.Vm.Registry.Run("loads.vehicleImpact"));
        var vm = _s.Vm.VehicleImpact!;
        vm.ApplyCommand.Execute(null);
        Assert.Single(_s.Vm.Session.Document.LoadCases); // nada selecionado
        _s.Vm.Interaction.Selection = Reacao.Editor.Editing.SelectionSet.Of(members: [1]);
        vm.Flow = vm.Flows[1];
        vm.NearRamp = true;
        vm.ApplyCommand.Execute(null);

        // Categoria I junto à rampa, fluxo em Y: 200 kN em Y e 100 kN em X, a 0,5 m do piso.
        var cases = _s.Vm.Session.Document.LoadCases.Where(c => c.Nature == LoadNature.Exceptional).ToList();
        Assert.Equal(4, cases.Count);
        var loads = cases.SelectMany(c => c.Loads).Cast<MemberPointLoad>().ToList();
        Assert.Equal([100, -100, 200, -200], loads.Select(p => p.Value));
        Assert.All(loads, p => Assert.Equal(0.5, p.Position, 9));

        // De novo, sem a rampa: refaz os mesmos casos.
        vm.NearRamp = false;
        vm.ApplyCommand.Execute(null);
        Assert.Equal(5, _s.Vm.Session.Document.LoadCases.Count);

        // M no pé do engaste e apoio: P·a·b·(b + L)/(2L²), com a = 0,5 m do engaste; a cortante flexível da seção não entra em 1 %.
        var set = AnalysisRunner.Run(_s.Vm.Session.Document, 1, TestContext.Current.CancellationToken);
        var state = set.States.Single(x => x.Name == "Choque P1 +Y").State!;
        var f = state.InternalForcesAt(1, 0);
        const double m0 = 100 * 0.5 * 2.5 * (2.5 + 3) / (2 * 9);
        Assert.InRange(Math.Max(Math.Abs(f.My), Math.Abs(f.Mz)), 0.97 * m0, 1.03 * m0);
        _s.Vm.Session.History.Undo();
        _s.Vm.Session.History.Undo();
        Assert.Single(_s.Vm.Session.Document.LoadCases);
    }

    [Fact]
    public void One_impact_at_a_time_in_the_exceptional_combinations()
    {
        var model = ModelFile.FromJson(Column());
        foreach (var c in VehicleImpact.Of("I").Cases(model.Members))
            model.AddLoadCase(c);
        var session = new Reacao.Editor.Session.DocumentSession();
        session.OpenJson(ModelFile.ToJson(model));
        Assert.True(Proposal.Create(session.Document, "teste", "", [new GenerateCombinationsOp()]).Apply(session.History, [0]));
        var document = session.Document;
        var impact = document.Combinations.Where(c => c.Kind == CombinationKind.UltimateExceptional).ToList();
        Assert.NotEmpty(impact);
        var keys = document.LoadCases.Where(c => c.Nature == LoadNature.Exceptional).Select(c => c.Key).ToHashSet();
        Assert.All(impact, c => Assert.Single(c.Terms, k => keys.Contains(k.CaseKey)));
        Assert.Equal(4, impact.SelectMany(c => c.Terms).Select(k => k.CaseKey).Where(keys.Contains).Distinct().Count());
    }

    [Fact]
    public void Street_forces_fall_with_the_distance_and_the_floor_moves_the_height()
    {
        // Tabela 14: 200 e 100 kN sem proteção a 1,0 m, linear até zero a 10 m.
        var street = VehicleImpact.Of("sem-protecao", distance: 4);
        Assert.Equal((120.0, 60.0, 1.0), (street.Along, street.Across, street.Height));
        var column = ModelFile.FromJson(Column()).Members.Single();
        Assert.Equal(1.8, street.Cases([column], floor: 0.8)[0].PointLoads[0].Position, 9);
        Assert.Throws<ArgumentException>(() => street.Cases([column], floor: 2.5)); // acima do topo do lance
        Assert.Throws<ArgumentException>(() => VehicleImpact.Of("sem-protecao", distance: 10).Cases([column]));
        Assert.Throws<ArgumentException>(() => VehicleImpact.Of("VI"));
    }

    [Fact]
    public void Assistant_proposal_makes_the_same_cases()
    {
        _s.Vm.Session.OpenJson(Column());
        var d = _s.Vm.Session.Document;
        var p = Proposal.Create(d, "teste", "", [new VehicleImpactOp([1], "I", "x")]);
        Assert.Equal(4, p.Changes[0].Count);
        Assert.Contains("100 kN", p.Changes[0][0].Depois);
        Assert.True(p.Apply(_s.Vm.Session.History, [0]));
        Assert.Equal(4, _s.Vm.Session.Document.LoadCases.Count(c => c.Nature == LoadNature.Exceptional));
        Assert.Throws<ProposalException>(() => Proposal.Create(d, "teste", "", [new VehicleImpactOp([1], "I", "")]));
        Assert.Throws<ProposalException>(() => Proposal.Create(d, "teste", "", [new VehicleImpactOp([9], "I", "x")]));
    }
}
