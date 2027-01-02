using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Cargas que os geradores lançam (02/01/2027): o galpão não tinha o peso das telhas, o mezanino não tinha carga nenhuma e a
/// passarela e a treliça espacial, num projeto que já tem o caso "Peso próprio", contavam o peso das barras duas vezes.
/// </summary>
public sealed class GeneratedLoadsTests
{
    private static Section Find(string n) => ProfileCatalogs.FindAll(n).First(p => p.Designation == n).ToCoreSection();

    // O projeto novo da tela já traz um caso com o peso próprio.
    private static ModelDocument WithSelfWeight() => ModelDocument.Empty() with
    {
        LoadCases = [new LoadCaseEntry(1, "Peso próprio", true, 1.0, []) { Nature = LoadNature.Permanent }],
        NextLoadCaseKey = 2,
    };

    private static double Reaction(ModelDocument d, string caseName)
    {
        var set = AnalysisRunner.Run(d, 0, TestContext.Current.CancellationToken);
        var m = ModelBridge.ToModel(d);
        var state = set.States.First(x => x.Name == caseName).State!;
        return m.Supports.Sum(s => state.Reaction(s.Node.Id).Fz);
    }

    [Fact]
    public void Passarela_e_trelica_espacial_contam_o_peso_das_barras_uma_vez()
    {
        var walk = GeneratorEdits.Walkway(new Vec3(0, 0, 0), TrussPattern.Pratt, 20, 8, 2, 2.5, Find(WalkwayTests.Chord), Find(WalkwayTests.Web),
            Find(WalkwayTests.Floor), SteelGrades.MR250.ToCoreMaterial(), 1.0, 5.0).Apply(WithSelfWeight());
        Assert.Single(walk.LoadCases, c => c.IncludeSelfWeight);
        Assert.False(walk.LoadCases.Single(c => c.Name == "G passarela").IncludeSelfWeight);
        // A massa do modal segue com o peso das barras, agora pelo caso do projeto.
        Assert.Equal([1, 0, 0], walk.AnalysisCases.ModalMass.Select(t => t.CaseKey == 1 ? 1 : 0));
        Assert.Equal([1.0, 1.0, 0.1], walk.AnalysisCases.ModalMass.Select(t => t.Factor));

        var truss = GeneratorEdits.SpaceTruss(new Vec3(0, 0, 0), 4, 4, 2, 1.5, Find(SpaceTrussTests.Chord), Find(SpaceTrussTests.Web),
            SteelGrades.MR250.ToCoreMaterial(), 0.15, 0.25).Apply(WithSelfWeight());
        Assert.Single(truss.LoadCases, c => c.IncludeSelfWeight);

        // Sem caso de peso próprio no projeto, o G do gerador continua com ele.
        var alone = GeneratorEdits.Walkway(new Vec3(0, 0, 0), TrussPattern.Pratt, 20, 8, 2, 2.5, Find(WalkwayTests.Chord), Find(WalkwayTests.Web),
            Find(WalkwayTests.Floor), SteelGrades.MR250.ToCoreMaterial(), 1.0, 5.0).Apply(ModelDocument.Empty());
        Assert.True(alone.LoadCases.Single(c => c.Name == "G passarela").IncludeSelfWeight);
    }

    [Fact]
    public void Galpao_leva_o_peso_das_telhas_e_o_mezanino_leva_piso_e_uso()
    {
        // Galpão de 20 m, 3 módulos de 6 m (18 m), pilar de 6 m e cumeeira de 8 m, longarinas e oitões fechados, mezanino de
        // 6 m de largura a 3 m de altura. Conta à mão das áreas: cada água 18 × √(10² + 2²), cada parede 18 × 6 e cada oitão
        // 20 × 6 + 20 × 2 / 2.
        var w = SampleModels.Frame().Members.First();
        var d = GeneratorEdits.Shed(new Vec3(0, 0, 0), 20, [6, 6, 6], 6, 8, 4, w.Section, w.Section, w.Section, w.Section, w.Material,
            SupportType.Fixed, loadPanels: true, sagRods: 1, girtSpaces: 3, gableEnds: true, mezzanineWidth: 6, mezzanineHeight: 3).Apply(WithSelfWeight());
        var area = 2 * 18 * Math.Sqrt(104) + 2 * 18 * 6 + 2 * (20 * 6 + 20.0 * 2 / 2);
        // Telha de aço de 0,5 mm: 0,06 kN/m² (ABNT NBR 6120:2019, Tabela 5).
        Assert.Equal(0.06 * area, Reaction(d, GeneratorEdits.SheetingCase), 0.01 * 0.06 * area);
        // Piso de 1,0 e uso de 5,0 kN/m² (depósitos, NBR 6120:2019, Tabela 10) nos 6 × 18 m do mezanino.
        Assert.Equal(1.0 * 6 * 18, Reaction(d, GeneratorEdits.MezzanineFloorCase), 0.5);
        Assert.Equal(5.0 * 6 * 18, Reaction(d, GeneratorEdits.MezzanineLiveCase), 2.5);

        // Aviso ao abrir: o galpão gravado antes, com mezanino e telhas sem carga, é marcado; o de agora não.
        var stale = d with { LoadCases = d.LoadCases.RemoveAll(c => c.Name is GeneratorEdits.SheetingCase or GeneratorEdits.MezzanineFloorCase or GeneratorEdits.MezzanineLiveCase),
            LoadGroups = [],
            LoadPanels = d.LoadPanels.RemoveRange(d.LoadPanels.Values.Where(p => p.Name == "Piso do mezanino").Select(p => p.Id)) };
        foreach (var name in new[] { "1840a", "1840b" })
        {
            var fix = Reacao.Editor.Session.SafetyFixes.All.Single(f => f.Name == name);
            Assert.False(fix.Applies(ModelBridge.ToModel(d)));
            Assert.True(fix.Applies(ModelBridge.ToModel(stale)));
        }
    }
}
