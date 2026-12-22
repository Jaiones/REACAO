using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Prédio de aço de 5 pavimentos com laje mista saído do gerador, com cargas e combinações: base para a troca pelo mais
/// leve e para o fluxo até o memorial (frente de testes).
/// </summary>
/// <remarks>
/// Malha 3 × 8 m por 2 × 9 m, pavimentos de 3,5 m, duas secundárias por vão, X nos vãos do meio, MF-75 com 75 mm de
/// capa (f_ck 25 MPa). Cargas de teste, não de projeto: permanente 3,5 kN/m² (laje e revestimento) mais o peso próprio,
/// uso 3,0 kN/m², vento q = 0,6 kN/m² com coeficiente total 1,2 nos pilares da fachada de barlavento. Combinações da
/// ABNT NBR 8681 com γ_g = 1,4, γ_q = 1,5, ψ0 = 0,6 do vento como secundária; serviço com G + Q e G + 0,3 V.
/// Deslocamento entre pavimentos h/500 (ABNT NBR 8800:2024, Tabela C.1). O mesmo prédio montado à mão está em
/// /mnt/project-files/testes-desempenho/predio-aco-5-pavimentos-laje-mista.reacao (frente de testes).
/// </remarks>
public sealed class SteelBuildingTests
{
    private static Section S(string d) => (ProfileCatalogs.FindAll(d).FirstOrDefault(p => p.Designation == d) ?? ProfileCatalogs.FindAll(d).First()).ToCoreSection();

    public static readonly double[] SpansX = [8, 8, 8], SpansY = [9, 9], Heights = [3.5, 3.5, 3.5, 3.5, 3.5];

    /// <summary>O prédio com cargas e combinações, pronto para calcular (reaproveitado pela frente de testes).</summary>
    public static ModelDocument Building()
    {
        var doc = GeneratorEdits.SteelBuilding(new Vec3(0, 0, 0), SpansX, SpansY, Heights, S("HP 310 x 110,0"), S("W 460 x 60,0"), S("W 360 x 51,0"),
            S("W 200 x 26,6"), SteelGrades.A572Grade50.ToCoreMaterial(), SupportType.Pinned, secondaries: 2,
            deck: new DeckSlab(FormHeight: 0.075, TopThickness: 0.075, Fck: 25)).Apply(ModelDocument.Empty());
        var m = ModelBridge.ToModel(doc);
        var (lx, ly, q) = (SpansX.Sum(), SpansY.Sum(), 0.6);
        double Trib(double v, double[] spans)
        {
            var edges = new List<double> { 0 };
            foreach (var s in spans) edges.Add(edges[^1] + s);
            var i = edges.FindIndex(e => Math.Abs(e - v) < 1e-6);
            return ((i > 0 ? spans[i - 1] : 0) + (i < spans.Length ? spans[i] : 0)) / 2;
        }

        bool Column(Member x) => x.Design?.Role == MemberRole.Column || x.Criterion?.Name == "Prédio · pilares";
        var columns = m.Members.Where(Column).ToList();
        void Case(string name, LoadNature nature, bool sw, Func<Member, (LoadDirection, double)?> f)
        {
            var c = new LoadCase(name, sw) { Nature = nature };
            foreach (var x in columns)
                if (f(x) is { } l)
                    c.Add(new MemberUniformLoad(x, l.Item1, l.Item2));
            m.AddLoadCase(c);
        }

        Case("G", LoadNature.Permanent, true, _ => null);
        Case("Q", LoadNature.Variable, false, _ => null);
        Case("VX", LoadNature.Variable, false, x => Math.Abs(x.Start.X) < 1e-6 ? (LoadDirection.GlobalX, 1.2 * q * Trib(x.Start.Y, SpansY)) : null);
        Case("VY", LoadNature.Variable, false, x => Math.Abs(x.Start.Y) < 1e-6 ? (LoadDirection.GlobalY, 1.2 * q * Trib(x.Start.X, SpansX)) : null);
        var d = ModelBridge.FromModel(m);
        int K(int i) => d.LoadCases[i].Key;
        var panels = d.LoadPanels.Keys.ToList();
        d = PanelEdits.SetLoad(panels, K(0), -3.5).Apply(d);
        d = PanelEdits.SetLoad(panels, K(1), -3.0).Apply(d);
        d = PropertyEdits.AddCombination("ELU 01 — 1,4 G + 1,5 Q", [new(K(0), 1.4), new(K(1), 1.5)]).Apply(d);
        d = PropertyEdits.AddCombination("ELU 02 — 1,4 G + 1,5 Q + 0,84 VX", [new(K(0), 1.4), new(K(1), 1.5), new(K(2), 0.84)]).Apply(d);
        d = PropertyEdits.AddCombination("ELU 03 — 1,4 G + 1,5 Q + 0,84 VY", [new(K(0), 1.4), new(K(1), 1.5), new(K(3), 0.84)]).Apply(d);
        d = PropertyEdits.AddCombination("ELU 04 — 1,4 G + 1,05 Q + 1,4 VX", [new(K(0), 1.4), new(K(1), 1.05), new(K(2), 1.4)]).Apply(d);
        d = PropertyEdits.AddCombination("ELU 05 — 1,4 G + 1,05 Q + 1,4 VY", [new(K(0), 1.4), new(K(1), 1.05), new(K(3), 1.4)]).Apply(d);
        d = PropertyEdits.AddCombination("ELS 01 — G + Q", [new(K(0), 1.0), new(K(1), 1.0)]).Apply(d);
        d = PropertyEdits.AddCombination("ELS 02 — G + 0,3 VX", [new(K(0), 1.0), new(K(2), 0.3)]).Apply(d);
        d = PropertyEdits.AddCombination("ELS 03 — G + 0,3 VY", [new(K(0), 1.0), new(K(3), 0.3)]).Apply(d);
        return d;
    }

    [Fact]
    public void Predio_gerado_tem_vigas_rotuladas_diafragmas_e_calcula()
    {
        var d = Building();
        string? C(Member m) => m.Criterion?.Name;
        // Por piso: 12 pilares, 3 eixos × 3 vãos × 3 partes de principal, 4 × 2 vigas em Y, 6 × 2 secundárias, 8 diagonais.
        Assert.Equal(5 * (12 + 27 + 8 + 12 + 8), d.Members.Count);
        Assert.Equal(5 * 12, d.Members.Values.Count(m => C(m) == "Prédio · pilares"));
        Assert.Equal(5 * 12, d.Members.Values.Count(m => C(m) == "Prédio · vigas secundárias"));
        Assert.Equal(5, d.Diaphragms.Count);
        Assert.All(d.Diaphragms, x => Assert.Equal(12 + 3 * 6, x.Nodes.Count)); // pilares e pontas das secundárias
        Assert.Equal(5 * 6, d.LoadPanels.Count);
        Assert.Equal(5 * 9, d.Pieces.Count);

        // Secundária: torção solta no início, rotulada no fim; viga mista com fôrma perpendicular e conectores até o meio do vão.
        var s = d.Members.Values.First(m => C(m) == "Prédio · vigas secundárias");
        Assert.Equal((new EndConnection(Mx: 0, My: 0, Mz: 0), EndConnection.Pinned), (s.ConnectionAtStart, s.ConnectionAtEnd));
        var crit = d.DesignCriteria.Single(c => c.Name == "Prédio · vigas secundárias");
        Assert.Equal("2", crit.Options!["composite.slab.kind"]);
        Assert.Equal(350, crit.Design.Deflection!.Total!.Ratio);
        Assert.Equal("15", s.Criterion!.Options!["composite.stud.count"]); // 4,5 m / 0,3 m
        Assert.Equal("3", d.DesignCriteria.Single(c => c.Name == "Prédio · vigas principais").Options!["composite.slab.kind"]);
        // Principal travada nas secundárias, continua entre as partes.
        var main = d.Members.Values.Where(m => C(m) == "Prédio · vigas principais" && m.Start.Y == 0 && m.Start.Z == 3.5 && m.Start.X < 8).OrderBy(m => m.Start.X).ToList();
        Assert.Equal(3, main.Count);
        Assert.Equal(EndConnection.Rigid, main[1].ConnectionAtStart);
        Assert.Equal(["lateralBuckling.top"], main[0].Criterion!.Own);

        // Sem mecanismo: o prédio calcula em todas as combinações.
        var set = Reacao.Editor.Results.AnalysisRunner.Run(d, 0, TestContext.Current.CancellationToken);
        Assert.False(set.HasErrors, string.Join(" | ", set.Messages.Where(m => m.Severity == Reacao.Editor.Results.MessageSeverity.Error).Select(m => m.Text)));
        Assert.Throws<ArgumentException>(() => GeneratorEdits.SteelBuilding(new Vec3(0, 0, 0), SpansX, SpansY, Heights, d.Members.Values.First().Section,
            d.Members.Values.First().Section, d.Members.Values.First().Section, d.Members.Values.First().Section, d.Members.Values.First().Material,
            SupportType.Pinned, bracedX: [3]));
    }
}
