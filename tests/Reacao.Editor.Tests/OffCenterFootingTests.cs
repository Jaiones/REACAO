using Reacao.Codes.Concrete;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Sapata isolada fora do centro do pilar (divisa sem viga alavanca): o apoio do cálculo fica no centro dela. Pilar vertical de
/// 4 m com 100 kN no topo, travado na horizontal em cima; contas fechadas de estática.
/// </summary>
public sealed class OffCenterFootingTests
{
    private const double E = 0.30;

    private static StructuralModel Model(bool pinned, double ex = E, double ey = 0)
    {
        var model = new StructuralModel();
        var (foot, top) = (model.AddNode(1, 2, 3, 0), model.AddNode(2, 2, 3, 4));
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        model.AddMember(new Member(1, foot, top, Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(0.3, 0.3)), concrete)
        { Design = new MemberDesign { Role = MemberRole.Column } });
        model.AddSupport(pinned ? new Support(foot, [true, true, true, false, false, true]) : Support.Fixed(foot));
        model.AddSupport(new Support(top, [true, true, false, false, false, false]));
        var dead = model.AddLoadCase(new LoadCase("G") { Nature = LoadNature.Permanent });
        dead.Add(new NodalLoad(top, Fz: -100));
        model.AddCombination(new LoadCombination("ELU", [(dead, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        model.AddCombination(new LoadCombination("ELS", [(dead, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        model.Foundations = [new Foundation(1, FoundationKind.Footing, [new(1, 0.3, 0.3)], 1.0, 1.0, 0.5, 0.05, 30_000) { SoilPressure = 300, OffsetX = ex, OffsetY = ey }];
        return model;
    }

    private static ResultSet Solve(StructuralModel m) => AnalysisRunner.Run(ModelBridge.FromModel(m), 1, default, null, false);

    [Theory]
    [InlineData(E, 0)]
    [InlineData(0, E)]
    [InlineData(-E, 0.1)]
    public void A_pinned_footing_returns_the_whole_moment_to_the_column(double ex, double ey)
    {
        var model = Model(pinned: true, ex, ey);
        var set = Solve(model);
        // Rótula no centro da sapata: o pé do pilar recebe N·e e a reação horizontal é N·e/ℓ.
        var foot = new ResultDesignForces(set).Stations(1, "ELS")[0];
        Assert.Equal(100 * Math.Sqrt(ex * ex + ey * ey), Math.Sqrt(foot.My * foot.My + foot.Mz * foot.Mz), 4);
        var r = set.States.Single(s => s.Name == "ELS").State!.Reaction(1);
        Assert.Equal(100, r.Fz, 6);
        Assert.Equal(100 * ex / 4, Math.Abs(r.Fx) * Math.Sign(ex), 4);
        Assert.Equal(100 * ey / 4, Math.Abs(r.Fy) * Math.Sign(ey), 4);
        // O solo vê a carga centrada mais H·h: σ = (100 + 12,5)/1 + 6·(H·0,5)/1.
        var soil = FoundationChecks.Run(model, set).Single().Result.Checks.Single(c => c.Id == "SOLO");
        Assert.Equal((112.5 + 6 * 0.5 * 100 * (Math.Abs(ex) + Math.Abs(ey)) / 4) / 300, soil.Utilization, 5);
    }

    [Fact]
    public void A_fixed_footing_keeps_the_moment_in_the_soil()
    {
        var model = Model(pinned: false);
        var set = Solve(model);
        // Engaste: o giro do centro é zero, o do pé do pilar também, e o pilar com carga centrada não tem momento.
        var foot = new ResultDesignForces(set).Stations(1, "ELS")[0];
        Assert.Equal(0, Math.Sqrt(foot.My * foot.My + foot.Mz * foot.Mz), 5);
        Assert.Equal(100 * E, Math.Abs(set.States.Single(s => s.Name == "ELS").State!.Reaction(1).My), 5);
        // e = 30/112,5 = 0,2667 > a/6: σmáx = 2·112,5/(3·(0,5 − 0,2667)) = 321,43 kPa.
        Assert.Equal(321.4286 / 300, FoundationChecks.Run(model, set).Single().Result.Checks.Single(c => c.Id == "SOLO").Utilization, 5);
    }

    // Resultado de antes do deslocamento (apoio ainda no eixo do pilar): N·e entra no solo, e a sapata não passa calada.
    [Fact]
    public void Results_from_before_the_offset_put_the_moment_in_the_soil()
    {
        var old = Solve(Model(pinned: true, 0, 0));
        Assert.Equal(321.4286 / 300, FoundationChecks.Run(Model(pinned: true), old).Single().Result.Checks.Single(c => c.Id == "SOLO").Utilization, 5);
    }

    [Fact]
    public void The_users_model_does_not_change_and_a_load_on_the_node_stays_on_the_column()
    {
        var model = Model(pinned: true);
        model.LoadCases[0].Add(new NodalLoad(model.GetNode(1), Fz: -50));
        var built = AnalysisModel.Build(model).Model;
        Assert.Equal((2.0, 2 + E), (model.GetNode(1).X, built.GetNode(1).X));
        Assert.Equal(0, (built.GetMember(1).StartPoint - new Vector3(2, 3, 0)).Length, 9);
        // Mais 50 kN no eixo do pilar: 15 kN·m a mais no centro, equilibrados pelo pilar. H·ℓ = 150·0,30.
        var h = Solve(model).States.Single(s => s.Name == "ELS").State!.Reaction(1).Fx;
        Assert.Equal(150 * E / 4, Math.Abs(h), 4);
        // Montar de novo a partir da cópia não desloca outra vez.
        Assert.Equal(2 + E, AnalysisModel.Build(built).Model.GetNode(1).X);
    }

    [Fact]
    public void A_slab_on_the_node_stops_the_analysis_with_the_reason()
    {
        var model = Model(pinned: true);
        model.SetPlate(new Plate(1, [new(2, 3, 0), new(5, 3, 0), new(5, 6, 0), new(2, 6, 0)], 0.1, model.GetMember(1).Material, 1.0));
        Assert.Contains(Solve(model).Messages, m => m.Code == "MODELO_DE_ANALISE" && m.Text.Contains("nó 1"));
    }
}
