using System.Runtime.CompilerServices;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Exemplos da aba Arquivo montados pelos geradores do programa (pedido do João, 19/12: mostrar o que o programa faz).
/// Cada exemplo sai igual, byte a byte, ao arquivo embutido em src/Reacao.App/Examples; com REACAO_EXEMPLOS=1 o teste
/// regrava o arquivo (depois de mudar gerador, catálogo ou formato).
/// </summary>
public sealed class ExampleModelsTests(ITestOutputHelper output)
{
    private static string ExamplePath(string name, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Reacao.App", "Examples", name));

    private static Section S(string d) => ShedSweepTests.S(d);

    /// <summary>
    /// Galpão de 20 × 24 m (4 módulos de 6 m), pé-direito 8 m, base engastada, ponte rolante de 100 kN com controle pendente
    /// a 6 m (NBR 6120:2019, Anexo C), vento da NBR 6123:2023 gerado pelos panos (Belém, V0 = 30 m/s, categoria III),
    /// combinações da NBR 8681. Perfis do mais leve por grupo no ShedCraneTests (39,5 kg/m²).
    /// </summary>
    internal static ModelDocument CraneShed(CancellationToken cancellationToken)
    {
        var (span, bay, bays, eave, ridge) = (20.0, 6.0, 4, 8.0, 9.0);
        var rafter = Math.Sqrt(span * span / 4 + 1);
        var purlinSpaces = (int)Math.Ceiling(rafter / 2.2);
        var girtSpaces = (int)Math.Ceiling(eave / 2.2);
        var annexes = Nbr6120.Edition2019.Rules.Annexes;
        var op = CraneOperation.PendantOrRemote;
        var wheels = new CraneWheels([0.0, 2.5], 55, 20, annexes.CraneVerticalImpact(op), annexes.CraneTransverseForce(op, 100, 15).Force,
            annexes.CraneLongitudinalForce(2 * 55));
        var doc = GeneratorEdits.Shed(new Vec3(0, 0, 0), span, Enumerable.Repeat(bay, bays).ToList(), eave, ridge, purlinSpaces,
            S("W 410 x 60,0"), S("W 410 x 38,8"), S("Ue 250 x 85 x 25 x 2,00"), S("Redondo 14,29"), SteelGrades.A572Grade50.ToCoreMaterial(),
            SupportType.Fixed, loadPanels: true, sagRods: 1, sagRod: S("Redondo 14,29"), girtSpaces: girtSpaces, girt: S("Ue 250 x 85 x 25 x 2,00"),
            gableEnds: true, gablePost: S("W 150 x 18,0"), simplySupportedPurlins: true, steelSheeting: true,
            crane: new GeneratorEdits.ShedCrane(6.0, S("W 610 x 92,0"), wheels, Step: 12.0, Bracket: S("W 310 x 23,8"))).Apply(ModelDocument.Empty());
        doc = CriteriaEdits.SetProject(new ProjectInfo
        {
            Work = "Galpão 20 × 24 m com ponte rolante (exemplo)",
            Location = "Belém-PA",
            Description = "Exemplo do Reação montado pelo gerador de galpão: pórticos de aço com base engastada, terças e longarinas "
                + "formadas a frio, contraventamento em X, ponte rolante de 100 kN (NBR 6120:2019, Anexo C), vento da NBR 6123:2023 "
                + "pelos panos e perfis escolhidos pela troca pelo mais leve por grupo.",
        }).Apply(doc);

        // Cargas nas terças: telhas e fixações 0,15 kN/m² (G) e sobrecarga de cobertura 0,25 kN/m² (Q, NBR 6120 6.4).
        var spacing = rafter / purlinSpaces;
        var purlins = doc.Members.Values.Where(m => m.Design?.Role == MemberRole.Purlin && m.RollAngle == 0).Select(m => m.Id).ToList();
        doc = PropertyEdits.AddLoadCase("G — permanente", LoadNature.Permanent).Apply(doc);
        var g = doc.LoadCases[^1].Key;
        doc = PropertyEdits.UpdateLoadCase(g, c => c with { IncludeSelfWeight = true }).Apply(doc);
        doc = PropertyEdits.AddLoadCase("Q — sobrecarga de cobertura", LoadNature.Variable).Apply(doc);
        var q = doc.LoadCases[^1].Key;
        doc = DrawEdits.AddMemberLoads(g, purlins, LoadDirection.GlobalZ, -0.15 * spacing).Apply(doc);
        doc = DrawEdits.AddMemberLoads(q, purlins, LoadDirection.GlobalZ, -0.25 * spacing).Apply(doc);

        var wind = new WindSettings { V0 = 30, Category = "III", Cpi = [0.2, -0.3], Directions = [0, 90] };
        var generated = WindCaseGenerator.Generate(ModelBridge.ToModel(doc with { Wind = wind }));
        doc = WindEdits.ApplyGenerated(wind, generated.Cases.Select(c => c.Case).ToList()).Apply(doc);
        // Só ELU normal e ELS frequente (deslocamentos): com as seis famílias o galpão passa de 1.600 combinações.
        doc = CriteriaEdits.SetLevel(CriteriaLevel.Advanced).Apply(doc);
        doc = CriteriaEdits.SetOption(Codes.Nbr.Nbr8681.OptionKeys.Families, "elu-normal, els-frequente").Apply(doc);
        var (entries, notes, failed) = CombinationEdits.Nbr8681(doc);
        Assert.False(failed, string.Join(" | ", notes));
        doc = PropertyEdits.ReplaceGenerated(entries).Apply(doc);

        return doc;
    }

    [Fact]
    public void Galpao_com_ponte_rolante_sai_do_gerador_igual_ao_exemplo() => Matches("galpao-ponte-rolante.reacao", CraneShed);

    /// <summary>
    /// Prédio de aço de 5 pavimentos (3 × 8 m por 2 × 9 m) com laje mista MF-75, saído do gerador com as cargas e as
    /// combinações do SteelBuildingTests (cargas de teste, não de projeto).
    /// </summary>
    internal static ModelDocument SteelDeckBuilding(CancellationToken cancellationToken) =>
        CriteriaEdits.SetProject(new ProjectInfo
        {
            Work = "Prédio de aço de 5 pavimentos com laje mista (exemplo)",
            Location = "Belém-PA",
            Description = "Exemplo do Reação montado pelo gerador de prédio de aço: pilares contínuos, vigas rotuladas, secundárias mistas "
                + "com steel deck MF-75 e conectores, contraventamento em X nos vãos do meio e diafragma em cada piso. Cargas de teste: "
                + "3,5 kN/m² de permanente, 3,0 kN/m² de uso e vento de 0,6 kN/m² nos pilares da fachada.",
        }).Apply(SteelBuildingTests.Building());

    /// <summary>
    /// Prédio de concreto de 3 pavimentos (2 × 5 m por 2 × 4 m, pé-direito 3 m) saído do gerador de pórtico espacial:
    /// pilares 20 × 40 e vigas 20 × 50 de C30 engastados na base, panos de carga nos pisos (laje e revestimento 4,0 kN/m²,
    /// uso 2,0 kN/m², NBR 6120 Tabela 10 para escritórios), vento de 0,6 kN/m² com coeficiente 1,2 nos pilares da
    /// fachada, combinações da NBR 8681 e sapatas sob os pilares (σ_adm = 250 kPa, μ = 0,5). Cargas de teste, não de projeto.
    /// </summary>
    internal static ModelDocument ConcreteBuilding(CancellationToken cancellationToken)
    {
        double[] spansX = [5, 5], spansY = [4, 4], heights = [3, 3, 3];
        var c30 = Concrete.FromFck(30).ToCoreMaterial();
        var doc = GeneratorEdits.SpaceFrame(new Vec3(0, 0, 0), spansX, spansY, heights, new Reacao.Catalogs.Sections.RectangleSection(0.20, 0.40).ToCoreSection(),
            new Reacao.Catalogs.Sections.RectangleSection(0.20, 0.50).ToCoreSection(), c30, SupportType.Fixed, loadPanels: true).Apply(ModelDocument.Empty());
        doc = CriteriaEdits.SetProject(new ProjectInfo
        {
            Work = "Prédio de concreto de 3 pavimentos (exemplo)",
            Location = "Belém-PA",
            Description = "Exemplo do Reação montado pelo gerador de pórtico espacial: pilares e vigas de concreto C30, panos de carga nos "
                + "pisos, vento nos pilares da fachada, combinações da NBR 8681 e sapatas. Abra o módulo Concreto para o detalhamento, "
                + "o quantitativo e a padronização das armaduras, e o módulo Fundações para as sapatas. Cargas de teste.",
        }).Apply(doc);

        doc = PropertyEdits.AddLoadCase("G — permanente", LoadNature.Permanent).Apply(doc);
        var g = doc.LoadCases[^1].Key;
        doc = PropertyEdits.UpdateLoadCase(g, c => c with { IncludeSelfWeight = true }).Apply(doc);
        doc = PropertyEdits.AddLoadCase("Q — uso", LoadNature.Variable).Apply(doc);
        var q = doc.LoadCases[^1].Key;
        var panels = doc.LoadPanels.Keys.ToList();
        doc = PanelEdits.SetLoad(panels, g, -4.0).Apply(doc);
        doc = PanelEdits.SetLoad(panels, q, -2.0).Apply(doc);
        var columns = doc.Members.Values.Where(m => m.Design?.Role == MemberRole.Column).ToList();
        double Trib(double v, double[] spans)
        {
            var edges = new List<double> { 0 };
            foreach (var s in spans) edges.Add(edges[^1] + s);
            var i = edges.FindIndex(e => Math.Abs(e - v) < 1e-6);
            return ((i > 0 ? spans[i - 1] : 0) + (i < spans.Length ? spans[i] : 0)) / 2;
        }

        foreach (var (name, x, dir) in new[] { ("Vento X", true, LoadDirection.GlobalX), ("Vento Y", false, LoadDirection.GlobalY) })
        {
            doc = PropertyEdits.AddLoadCase(name, LoadNature.Variable).Apply(doc);
            var key = doc.LoadCases[^1].Key;
            foreach (var c in columns.Where(c => Math.Abs(x ? c.Start.X : c.Start.Y) < 1e-6))
                doc = DrawEdits.AddMemberLoads(key, [c.Id], dir, 1.2 * 0.6 * Trib(x ? c.Start.Y : c.Start.X, x ? spansY : spansX)).Apply(doc);
        }

        var (entries, notes, failed) = CombinationEdits.Nbr8681(doc);
        Assert.False(failed, string.Join(" | ", notes));
        doc = PropertyEdits.ReplaceGenerated(entries).Apply(doc);

        var id = 1;
        foreach (var n in doc.Supports.Keys.Order())
            doc = FoundationEdits.Set(new Foundation(id++, FoundationKind.Footing, [new(n, 0.20, 0.40)], 1.8, 1.8, 0.6, 0.05, 30_000) { SoilPressure = 250, SoilFriction = 0.5, Bars = [new("a", 0.010, 12), new("b", 0.010, 12)] })
                .Apply(doc);
        return doc;
    }

    [Fact]
    public void Predio_de_concreto_sai_do_gerador_igual_ao_exemplo() => Matches("predio-concreto.reacao", ConcreteBuilding);

    [Fact]
    public void Predio_de_aco_com_laje_mista_sai_do_gerador_igual_ao_exemplo() => Matches("predio-aco-laje-mista.reacao", SteelDeckBuilding);

    private void Matches(string name, Func<CancellationToken, ModelDocument> build)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var json = ModelFile.ToJson(ModelBridge.ToModel(build(TestContext.Current.CancellationToken)));
        output.WriteLine($"{name}: {json.Length / 1024} KiB, montado em {watch.Elapsed.TotalSeconds:0.0} s");
        var path = ExamplePath(name);
        if (Environment.GetEnvironmentVariable("REACAO_EXEMPLOS") == "1")
            File.WriteAllText(path, json);
        Assert.Equal(File.ReadAllText(path), json);
    }
}
