using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Passarela em treliça de tubo (fila do coordenador, 26/12): 20 m de vão, 2,5 m de largura e 2 m de altura, Pratt em 8
/// painéis, piso de 1 kN/m² e multidão de 5 kN/m² (ABNT NBR 7188, passarelas), vento de reticulados planos paralelos
/// (NBR 6123:2023, 8.3 e 8.4, V0 35 m/s, categoria III, classe B) perpendicular às treliças, combinações da NBR 8681:2025
/// geradas pelo programa. Todas as barras atendem e a vibração pelo caminhar (NBR 8800:2024, Anexo I, com o modo vertical
/// do cálculo modal) fica abaixo de 0,49 m/s²; o modo lateral (3,9 Hz) fica acima da faixa de 0,5 a 1,2 Hz do
/// caminhar (Sétra 2006).
/// </summary>
public class WalkwayTests
{
    internal const string Chord = "Tubo Ø 139,70 x 6,35", Web = "Tubo Ø 88,90 x 4,75", Floor = "W 150 x 13,0";

    private static Section Find(string n) => ProfileCatalogs.FindAll(n).First(p => p.Designation == n).ToCoreSection();

    internal static ModelDocument Walkway(double v0 = 35)
    {
        var d = GeneratorEdits.Walkway(new Vec3(0, 0, 0), TrussPattern.Pratt, 20, 8, 2, 2.5, Find(Chord), Find(Web), Find(Floor),
            SteelGrades.MR250.ToCoreMaterial(), 1.0, 5.0).Apply(ModelDocument.Empty());
        var m = ModelBridge.ToModel(d);
        var q = MemberWindLoads.Pressure(Nbr6123.Edition2023, v0, 1, TerrainCategory.III, BuildingClass.B, 2);
        foreach (var a in new[] { 90.0, 270 })
            m.AddLoadCase(MemberWindLoads.PlaneLattices($"V{a}", m.Members, Nbr6123.Edition2023, q, a).Case);
        d = ModelBridge.FromModel(m);
        var (combos, notes, failed) = CombinationEdits.Nbr8681(d);
        Assert.False(failed, string.Join(" · ", notes));
        return d with { Combinations = [.. combos] };
    }

    [Fact]
    public void Gera_caixao_com_casos_e_massa_do_modal()
    {
        var d = Walkway();
        // 2 × (8 + 8 banzos, 9 montantes, 8 diagonais) + 9 transversinas e 9 travessas em trechos (as das pontas em 2, as do meio
        // em 3, partidas onde chegam as diagonais de planta) + 2 × 8 diagonais de planta.
        Assert.Equal(2 * 33 + 2 * (2 * 2 + 7 * 3) + 16, d.Members.Count);
        Assert.Equal(4, d.Supports.Count);
        var crowd = d.LoadCases.Single(c => c.Name == "Q multidão");
        Assert.Equal(GeneratorEdits.WalkwayPsiClass, crowd.PsiClass);
        // Multidão inteira no piso: 5 kN/m² × 20 m × 2,5 m.
        Assert.Equal(-5 * 20 * 2.5, crowd.Loads.OfType<MemberUniformLoad>().Sum(l => l.Value * l.Member.Length), 6);
        Assert.Equal([1.0, 0.1], d.AnalysisCases.ModalMass.Select(t => t.Factor));
        Assert.False(d.Analysis.Modal.MaterialMass);
    }

    [Fact]
    public void Barras_atendem_e_vibracao_passa()
    {
        var d = Walkway();
        var set = AnalysisRunner.Run(d, 1, TestContext.Current.CancellationToken);
        var m = set.Model!;
        Assert.True(set.States.Count > 0, string.Join(" · ", set.Messages.Select(x => x.Text)));
        var results = new SteelMemberDesigner().Check(m, new ResultDesignForces(set), cancellationToken: TestContext.Current.CancellationToken);
        var failing = results.Where(r => r.Status != CheckStatus.Ok).Select(r => $"{r.MemberId} {m.GetMember(r.MemberId).Section.Name} {r.Status} {r.Utilization:P0} {r.Governing}").ToList();
        Assert.True(failing.Count == 0, string.Join(" · ", failing));

        var modal = AnalysisRunner.RunModal(d, 1, TestContext.Current.CancellationToken);
        var note = modal.Messages.SingleOrDefault(x => x.Code == "VIBRACAO_PASSARELA");
        Assert.True(note is not null, string.Join(" · ", modal.Messages.Select(x => x.Text)));
        Assert.True(note.Severity == MessageSeverity.Ok, note.Text);
        var lateral = modal.Messages.Single(x => x.Code == "VIBRACAO_LATERAL_PASSARELA");
        Assert.True(lateral.Severity == MessageSeverity.Ok, lateral.Text);
    }

    /// <summary>
    /// Viga biapoiada de 10 m com massa uniforme (só a carga, sem a do material): o 1º modo é a senoide, com
    /// f = (π/2)·√(EI/m̄)/L² e massa modal M = m̄·L/2 para deslocamento máximo 1 (Chopra, Dynamics of Structures, 4ª ed.,
    /// exemplo 17.1 e seção 8.3.2). A verificação lê os dois do cálculo modal; a malha de 20 trechos fica a menos de 1 %.
    /// </summary>
    [Fact]
    public void Modo_da_viga_biapoiada_da_frequencia_e_massa_modal_fechadas()
    {
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var section = Find(Floor);
        var m = new StructuralModel();
        var nodes = Enumerable.Range(0, 21).Select(i => m.AddNode(i + 1, i * 0.5, 0, 0)).ToList();
        for (var i = 0; i < 20; i++)
            m.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], section, steel));
        m.AddSupport(new Support(nodes[0], [true, true, true, true, false, false]));
        m.AddSupport(new Support(nodes[^1], [false, true, true, true, false, false]));
        var q = new LoadCase("Q") { Nature = LoadNature.Variable, PsiClass = GeneratorEdits.WalkwayPsiClass };
        foreach (var b in m.Members)
            q.Add(new MemberUniformLoad(b, LoadDirection.GlobalZ, -9.80665)); // 1 t/m
        m.AddLoadCase(q);
        var modal = Reacao.Solver.ModalAnalysis.Run(m, 6, new Reacao.Solver.ModalOptions
        {
            MaterialMass = false,
            NodalMasses = Reacao.Solver.MassSource.FromLoads(m, [(q, 1.0)], 9.80665),
        });
        var step = WalkwayVibration.Check(m, modal)!;
        var ei = steel.ElasticModulus * Math.Max(section.InertiaY, section.InertiaZ);
        Assert.Equal(Math.PI / 2 * Math.Sqrt(ei / 1.0) / 100, step.Symbols[0].Value, 0.01 * step.Symbols[0].Value);
        Assert.Equal(1000 * 10 / 2.0, step.Symbols[1].Value, 0.01 * 5000);

        // O modo lateral é a mesma senoide no eixo fraco.
        var side = WalkwayVibration.Lateral(m, modal)!;
        Assert.Equal(Math.PI / 2 * Math.Sqrt(steel.ElasticModulus * Math.Min(section.InertiaY, section.InertiaZ) / 1.0) / 100, side.Value, 0.01 * side.Value);
        Assert.Equal(1000 * 10 / 2.0, side.Symbols[1].Value, 0.01 * 5000);
    }
}
